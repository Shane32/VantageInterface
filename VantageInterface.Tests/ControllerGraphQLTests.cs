using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace VantageInterface.Tests;

public sealed partial class ControllerGraphQLTests
{
    [Fact]
    public async Task LoadQueryReadsOnlyConfiguredLoadsOwnedByRequesterAsync()
    {
        await using var host = new ControllerTestHost();
        using var client = host.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(10);
        var homeId = await AddTestHomeAsync(client);

        var unauthorized = await SendAsync(client, "bob", $$"""
            { load(homeId: "{{homeId}}", loadId: 42) { level } }
            """);
        AssertError(unauthorized, "HOME_NOT_FOUND");

        var unconfigured = await SendAsync(client, "alice", $$"""
            { load(homeId: "{{homeId}}", loadId: 43) { level } }
            """);
        AssertError(unconfigured, "LOAD_NOT_FOUND");
        Assert.Equal(0, host.Manager.ConnectCount);

        var response = await SendAsync(client, "alice", $$"""
            { load(homeId: "{{homeId}}", loadId: 42) { level } }
            """);
        Assert.False(response.TryGetProperty("errors", out _), response.ToString());
        Assert.Equal(37.5f, response.GetProperty("data").GetProperty("load").GetProperty("level").GetSingle());
        Assert.Equal(1, host.Manager.ConnectCount);
        Assert.Equal("GETLOAD 42", Assert.Single(host.Manager.Controller.Writes));
    }

    private static async Task<string> AddTestHomeAsync(HttpClient client)
        => await AddTestHomeAsync(client, "192.168.42.15", 42);

    private static async Task<string> AddTestHomeAsync(HttpClient client, string endpoint, params int[] loadIds)
    {
        var response = await SendAsync(client, "alice", $$"""
            mutation { addHome(label: "Home", controllerAddress: "{{endpoint}}", loadIds: [{{string.Join(",", loadIds)}}]) { id } }
            """);
        Assert.False(response.TryGetProperty("errors", out _), response.ToString());
        return response.GetProperty("data").GetProperty("addHome").GetProperty("id").GetString()!;
    }

    private static async Task<JsonElement> SendAsync(HttpClient client, string subject, string query)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/graphql") { Content = JsonContent.Create(new { query }) };
        request.Headers.Add("Test-Subject", subject);
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static void AssertError(JsonElement response, string code)
    {
        Assert.True(response.TryGetProperty("errors", out var errors), response.ToString());
        Assert.Equal(code, errors[0].GetProperty("extensions").GetProperty("code").GetString());
    }

    private sealed class ControllerTestHost(GraphQL.IGraphQLTextSerializer? serializer = null) : WebApplicationFactory<VantageApi.Program>
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("vantage-load-");
        private string RegistryFile => Path.Combine(_directory.FullName, "homes.json");

        public TestConnectionManager Manager { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?> {
                ["Homes:FilePath"] = RegistryFile,
                ["Homes:ControllerNetworks:0:Subject"] = "alice",
                ["Homes:ControllerNetworks:0:Cidr"] = "192.168.42.0/24",
            }));
            builder.ConfigureTestServices(services => {
                services.RemoveAll<VConnectionManager>();
                services.AddSingleton<VConnectionManager>(_ => Manager);
                services.AddAuthentication("Test")
                    .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("Test", _ => { });
                if (serializer != null)
                    services.Replace(ServiceDescriptor.Singleton(serializer));
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            File.Delete(RegistryFile);
            _directory.Delete();
        }
    }

    private sealed class TestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var subject = Request.Headers["Test-Subject"].ToString();
            if (string.IsNullOrWhiteSpace(subject))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity([new Claim("sub", subject)], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    private sealed class TestConnectionManager : VConnectionManager
    {
        private readonly ConcurrentDictionary<string, RecordingController> _controllers = new();
        private readonly Clock _clock;
        private int _connectCount;
        public int ConnectCount => Volatile.Read(ref _connectCount);
        public RecordingController Controller => GetController("192.168.42.15");

        public TestConnectionManager() : this(new Clock())
        {
        }

        private TestConnectionManager(Clock clock) : base(clock.UtcNow) => _clock = clock;

        public RecordingController GetController(string endpoint) => _controllers.GetOrAdd(endpoint, _ => new RecordingController());

        public RecordingController ReplaceController(string endpoint, float level)
        {
            var replacement = new RecordingController(level);
            _controllers[endpoint] = replacement;
            return replacement;
        }

        public Task ExpireIdleAsync()
        {
            _clock.Advance();
            return SweepIdleConnectionsAsync();
        }

        protected override Task<IVConnection> CreateNewConnectionAsync(string host, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _connectCount);
            return Task.FromResult<IVConnection>(GetController(host));
        }

        private sealed class Clock
        {
            private long _ticks = DateTime.UtcNow.Ticks;
            public DateTime UtcNow() => new(Interlocked.Read(ref _ticks), DateTimeKind.Utc);
            public void Advance() => Interlocked.Add(ref _ticks, TimeSpan.FromMinutes(2).Ticks);
        }
    }

    private sealed class RecordingController(float level = 37.5f) : IVConnection
    {
        private readonly List<ChannelWriter<string>> _listeners = [];
        private bool _connected = true;

        public bool Connected => Volatile.Read(ref _connected);
        public IAsyncEnumerable<string> AsyncNotifications => ListenAsync();
        public ConcurrentQueue<string> Writes { get; } = new();
        public bool HoldLoadReply { get; set; }
        public TaskCompletionSource LoadRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WriteLineAsync(string text, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Writes.Enqueue(text);
            if (text.StartsWith("GETLOAD ", StringComparison.Ordinal)) {
                LoadRequested.TrySetResult();
                if (!HoldLoadReply)
                    Publish(FormattableString.Invariant($"R:{text} {level}"));
            }
            return Task.CompletedTask;
        }

        public void ReplyToLoad() => Publish(FormattableString.Invariant($"R:GETLOAD 42 {level}"));

        public void Publish(string notification)
        {
            lock (_listeners) {
                foreach (var listener in _listeners)
                    listener.TryWrite(notification);
            }
        }

        public ValueTask DisposeAsync()
        {
            lock (_listeners) {
                Volatile.Write(ref _connected, false);
                foreach (var listener in _listeners)
                    listener.TryComplete();
                _listeners.Clear();
            }
            return ValueTask.CompletedTask;
        }

        private async IAsyncEnumerable<string> ListenAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var notifications = Channel.CreateUnbounded<string>();
            lock (_listeners) {
                if (!Connected)
                    yield break;
                _listeners.Add(notifications.Writer);
            }
            try {
                await foreach (var notification in notifications.Reader.ReadAllAsync(cancellationToken))
                    yield return notification;
            } finally {
                lock (_listeners)
                    _listeners.Remove(notifications.Writer);
            }
        }
    }
}
