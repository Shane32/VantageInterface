using System.IdentityModel.Tokens.Jwt;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using GraphQL.Types;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace VantageInterface.Tests;

public sealed class GraphQLWebSocketTests
{
    private const string ISSUER = "https://issuer.example";
    private const string AUDIENCE = "vantage-test";
    private static readonly SymmetricSecurityKey _signingKey = new(RandomNumberGenerator.GetBytes(32));

    [Fact]
    public async Task InitializationAuthenticatesAndRunsGraphQLOperationAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var host = new WebApplicationFactory<VantageApi.Program>();
        await using var testHost = ConfigureTestHost(host);
        using var socket = await ConnectAsync(testHost, deadline.Token);

        await AuthenticateAsync(socket, deadline.Token);
        await AssertStatusAsync(socket, "status", deadline.Token);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, deadline.Token);
    }

    [Fact]
    public async Task StreamErrorCompletesOnlyTheFailedOperationAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var host = new WebApplicationFactory<VantageApi.Program>();
        await using var testHost = ConfigureTestHost(host, services => {
            services.Replace(ServiceDescriptor.Singleton<ISchema>(provider => new Schema(provider) {
                Query = new AutoRegisteringObjectGraphType<VantageApi.Query>(),
                Subscription = new FailingSubscription(),
            }));
        });
        using var socket = await ConnectAsync(testHost, deadline.Token);

        await AuthenticateAsync(socket, deadline.Token);
        await SendAsync(socket, new { id = "first", type = "subscribe", payload = new { query = "subscription { failure }" } }, deadline.Token);
        var error = await ReceiveOperationAsync(socket, "next", "first", deadline.Token);
        Assert.NotEmpty(error.GetProperty("payload").GetProperty("errors").EnumerateArray());
        await ReceiveOperationAsync(socket, "complete", "first", deadline.Token);

        await AssertStatusAsync(socket, "second", deadline.Token);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, deadline.Token);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Bearer invalid-token")]
    public async Task InitializationRejectsUnauthorizedConnectionsAsync(string? authorization)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var host = new WebApplicationFactory<VantageApi.Program>();
        await using var testHost = ConfigureTestHost(host);
        using var socket = await ConnectAsync(testHost, deadline.Token);

        object? payload = authorization == null ? null : new { Authorization = authorization };
        await SendAsync(socket, new { type = "connection_init", payload }, deadline.Token);

        var result = await ReceiveAsync(socket, deadline.Token);
        Assert.Equal(WebSocketMessageType.Close, result.Type);
    }

    private static WebApplicationFactory<VantageApi.Program> ConfigureTestHost(
        WebApplicationFactory<VantageApi.Program> host, Action<IServiceCollection>? configure = null) =>
        host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => {
            services.Configure<JwtBearerOptions>("WebSocketBearer", options => {
                options.Configuration = new OpenIdConnectConfiguration();
                options.TokenValidationParameters = new TokenValidationParameters {
                    ValidIssuer = ISSUER,
                    ValidAudience = AUDIENCE,
                    IssuerSigningKey = _signingKey,
                };
            });
            configure?.Invoke(services);
        }));

    private static Task<WebSocket> ConnectAsync(WebApplicationFactory<VantageApi.Program> host, CancellationToken cancellationToken)
    {
        var client = host.Server.CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        return client.ConnectAsync(new Uri("ws://localhost/graphql"), cancellationToken);
    }

    private static async Task AuthenticateAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var token = new JwtSecurityToken(ISSUER, AUDIENCE, expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256));
        var encodedToken = new JwtSecurityTokenHandler().WriteToken(token);

        Assert.Equal("graphql-transport-ws", socket.SubProtocol);
        await SendAsync(socket, new { type = "connection_init", payload = new { Authorization = $"Bearer {encodedToken}" } }, cancellationToken);
        var ack = await ReceiveAsync(socket, cancellationToken);
        Assert.Equal(WebSocketMessageType.Text, ack.Type);
        Assert.Equal("connection_ack", ack.Payload.GetProperty("type").GetString());
    }

    private static async Task AssertStatusAsync(WebSocket socket, string id, CancellationToken cancellationToken)
    {
        await SendAsync(socket, new { id, type = "subscribe", payload = new { query = "{ status }" } }, cancellationToken);
        var next = await ReceiveOperationAsync(socket, "next", id, cancellationToken);
        Assert.Equal("ok", next.GetProperty("payload").GetProperty("data").GetProperty("status").GetString());
        await ReceiveOperationAsync(socket, "complete", id, cancellationToken);
    }

    private static async Task<JsonElement> ReceiveOperationAsync(WebSocket socket, string type, string id, CancellationToken cancellationToken)
    {
        var message = await ReceiveAsync(socket, cancellationToken);
        Assert.Equal(WebSocketMessageType.Text, message.Type);
        Assert.Equal(type, message.Payload.GetProperty("type").GetString());
        Assert.Equal(id, message.Payload.GetProperty("id").GetString());
        return message.Payload;
    }

    private static ValueTask SendAsync(WebSocket socket, object message, CancellationToken cancellationToken) =>
        socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message).AsMemory(), WebSocketMessageType.Text, true, cancellationToken);

    private static async Task<(WebSocketMessageType Type, JsonElement Payload)> ReceiveAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var message = new MemoryStream();

        while (true) {
            var frame = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
            if (frame.MessageType != WebSocketMessageType.Text)
                return (frame.MessageType, default);

            message.Write(buffer, 0, frame.Count);
            if (frame.EndOfMessage) {
                message.Position = 0;
                using var document = await JsonDocument.ParseAsync(message, cancellationToken: cancellationToken);
                return (frame.MessageType, document.RootElement.Clone());
            }
        }
    }

    private sealed class FailingSubscription : ObjectGraphType
    {
        public FailingSubscription()
        {
            Field<StringGraphType>("failure").ResolveStream(_ => new FailingStream());
        }
    }

    private sealed class FailingStream : IObservable<string>, IDisposable
    {
        public IDisposable Subscribe(IObserver<string> observer)
        {
            observer.OnError(new InvalidOperationException("Test stream failed."));
            return this;
        }

        public void Dispose()
        {
        }
    }
}
