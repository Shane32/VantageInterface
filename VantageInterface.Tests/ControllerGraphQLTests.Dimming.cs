using Xunit;

namespace VantageInterface.Tests;

public sealed partial class ControllerGraphQLTests
{
    [Fact]
    public async Task DimmingMutationValidatesBeforeConnectingAndAcknowledgesSendAsync()
    {
        await using var host = new ControllerTestHost();
        using var client = host.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(10);
        var homeId = await AddTestHomeAsync(client);

        var unauthorized = await SendAsync(client, "bob", $$"""
            mutation { setLoadLevel(homeId: "{{homeId}}", loadId: 42, level: 60) { sent } }
            """);
        AssertError(unauthorized, "HOME_NOT_FOUND");
        var unconfigured = await SendAsync(client, "alice", $$"""
            mutation { setLoadLevel(homeId: "{{homeId}}", loadId: 43, level: 60) { sent } }
            """);
        AssertError(unconfigured, "LOAD_NOT_FOUND");
        var invalidLevel = await SendAsync(client, "alice", $$"""
            mutation { setLoadLevel(homeId: "{{homeId}}", loadId: 42, level: 101) { sent } }
            """);
        AssertError(invalidLevel, "INVALID_LOAD_LEVEL");
        var invalidRamp = await SendAsync(client, "alice", $$"""
            mutation { setLoadLevel(homeId: "{{homeId}}", loadId: 42, level: 60, rampSeconds: -1) { sent } }
            """);
        AssertError(invalidRamp, "INVALID_RAMP_TIME");
        Assert.Equal(0, host.Manager.ConnectCount);

        var response = await SendAsync(client, "alice", $$"""
            mutation { setLoadLevel(homeId: "{{homeId}}", loadId: 42, level: 60, rampSeconds: 1.5) { sent } }
            """);
        Assert.False(response.TryGetProperty("errors", out _), response.ToString());
        Assert.True(response.GetProperty("data").GetProperty("setLoadLevel").GetProperty("sent").GetBoolean());
        Assert.Equal(1, host.Manager.ConnectCount);
        Assert.Equal("RAMPLOAD 42 60 1.5", Assert.Single(host.Manager.Controller.Writes));
    }
}
