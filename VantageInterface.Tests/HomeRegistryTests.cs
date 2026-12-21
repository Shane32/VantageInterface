using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace VantageInterface.Tests;

public sealed class HomeRegistryTests
{
    [Fact]
    public async Task HomesPersistAfterHostRestartAndStayPrivateToTheirOwnerAsync()
    {
        var directory = Directory.CreateTempSubdirectory("vantage-homes-");
        var path = Path.Combine(directory.FullName, "homes.json");
        try {
            string? homeId;
            await using (var host = CreateHost(path)) {
                using var client = host.CreateClient();
                var aliceAdd = GraphQLAsync(client, "alice", """
                    mutation { addHome(label: "Main home", controllerAddress: "192.168.42.15", loadIds: [42, 43]) { id } }
                    """);
                var bobAdd = GraphQLAsync(client, "bob", """
                    mutation { addHome(label: "Other home", controllerAddress: "192.168.43.15", loadIds: []) { id } }
                    """);
                var results = await Task.WhenAll(aliceAdd, bobAdd);
                var added = results[0];
                Assert.False(added.TryGetProperty("errors", out _), added.ToString());
                Assert.False(results[1].TryGetProperty("errors", out _), results[1].ToString());
                homeId = added.GetProperty("data").GetProperty("addHome").GetProperty("id").GetString();
                Assert.True(Guid.TryParse(homeId, out _));

                var denied = await GraphQLAsync(client, "bob", """
                    mutation { addHome(label: "Other home", controllerAddress: "192.168.42.15", loadIds: []) { id } }
                    """);
                Assert.Equal("INVALID_CONTROLLER_ADDRESS", denied.GetProperty("errors")[0].GetProperty("extensions").GetProperty("code").GetString());
            }

            await using var restarted = CreateHost(path);
            using var restartedClient = restarted.CreateClient();
            var aliceHomes = await GraphQLAsync(restartedClient, "alice", "{ homes { id label controllerAddress loadIds } }");
            Assert.False(aliceHomes.TryGetProperty("errors", out _), aliceHomes.ToString());
            var aliceHome = Assert.Single(aliceHomes.GetProperty("data").GetProperty("homes").EnumerateArray());
            Assert.Equal(homeId, aliceHome.GetProperty("id").GetString());
            Assert.Equal("Main home", aliceHome.GetProperty("label").GetString());
            Assert.Equal("192.168.42.15", aliceHome.GetProperty("controllerAddress").GetString());
            Assert.Collection(aliceHome.GetProperty("loadIds").EnumerateArray(),
                first => Assert.Equal(42, first.GetInt32()), second => Assert.Equal(43, second.GetInt32()));

            var bobHomes = await GraphQLAsync(restartedClient, "bob", "{ homes { label } }");
            Assert.False(bobHomes.TryGetProperty("errors", out _), bobHomes.ToString());
            var bobHome = Assert.Single(bobHomes.GetProperty("data").GetProperty("homes").EnumerateArray());
            Assert.Equal("Other home", bobHome.GetProperty("label").GetString());
        } finally {
            File.Delete(path);
            directory.Delete();
        }
    }

    [Fact]
    public async Task RemoveHomePersistsAnOwnedDeletionAndPreservesUnrelatedHomesAsync()
    {
        var directory = Directory.CreateTempSubdirectory("vantage-homes-remove-");
        var path = Path.Combine(directory.FullName, "homes.json");
        try {
            string? survivorId;
            await using (var host = CreateHost(path)) {
                using var client = host.CreateClient();
                var target = await GraphQLAsync(client, "alice", """
                    mutation { addHome(label: "Remove me", controllerAddress: "192.168.42.15", loadIds: [42]) { id } }
                    """);
                Assert.False(target.TryGetProperty("errors", out _), target.ToString());
                var targetId = target.GetProperty("data").GetProperty("addHome").GetProperty("id").GetString();

                var survivor = await GraphQLAsync(client, "alice", """
                    mutation { addHome(label: "Keep me", controllerAddress: "192.168.42.15", loadIds: [43]) { id } }
                    """);
                Assert.False(survivor.TryGetProperty("errors", out _), survivor.ToString());
                survivorId = survivor.GetProperty("data").GetProperty("addHome").GetProperty("id").GetString();

                var remove = $$"""mutation { removeHome(homeId: "{{targetId}}") { id } }""";
                var foreign = await GraphQLAsync(client, "bob", remove);
                var foreignError = foreign.GetProperty("errors")[0];
                Assert.Equal("HOME_NOT_FOUND", foreignError.GetProperty("extensions").GetProperty("code").GetString());

                var removed = await GraphQLAsync(client, "alice", remove);
                Assert.False(removed.TryGetProperty("errors", out _), removed.ToString());
                Assert.Equal(targetId, removed.GetProperty("data").GetProperty("removeHome").GetProperty("id").GetString());

                var missing = await GraphQLAsync(client, "alice", remove);
                var missingError = missing.GetProperty("errors")[0];
                Assert.Equal("HOME_NOT_FOUND", missingError.GetProperty("extensions").GetProperty("code").GetString());
                Assert.Equal(foreignError.GetProperty("message").GetString(), missingError.GetProperty("message").GetString());
            }

            await using var restarted = CreateHost(path);
            using var restartedClient = restarted.CreateClient();
            var response = await GraphQLAsync(restartedClient, "alice", "{ homes { id label } }");
            Assert.False(response.TryGetProperty("errors", out _), response.ToString());
            var remaining = Assert.Single(response.GetProperty("data").GetProperty("homes").EnumerateArray());
            Assert.Equal(survivorId, remaining.GetProperty("id").GetString());
            Assert.Equal("Keep me", remaining.GetProperty("label").GetString());
        } finally {
            File.Delete(path);
            directory.Delete();
        }
    }

    private static WebApplicationFactory<VantageApi.Program> CreateHost(string path)
        => new WebApplicationFactory<VantageApi.Program>().WithWebHostBuilder(builder => {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?> {
                ["Homes:FilePath"] = path,
                ["Homes:ControllerNetworks:0:Subject"] = "alice",
                ["Homes:ControllerNetworks:0:Cidr"] = "192.168.42.0/24",
                ["Homes:ControllerNetworks:1:Subject"] = "bob",
                ["Homes:ControllerNetworks:1:Cidr"] = "192.168.43.0/24",
            }));
            builder.ConfigureTestServices(services => services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("Test", _ => { }));
        });

    private static async Task<JsonElement> GraphQLAsync(HttpClient client, string subject, string query)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/graphql") { Content = JsonContent.Create(new { query }) };
        request.Headers.Add("Test-Subject", subject);
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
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
}
