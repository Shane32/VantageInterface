using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using VantageApi;
using Xunit;

namespace VantageInterface.Tests;

public sealed partial class ControllerGraphQLTests
{
    [Fact]
    public async Task RemoveHomeEndsOnlyItsSubscriptionOnASharedControllerAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        await using var host = new ControllerTestHost();
        using var http = host.CreateClient();
        http.Timeout = TimeSpan.FromSeconds(10);
        var removedHome = await AddTestHomeAsync(http);
        var remainingHome = await AddTestHomeAsync(http);
        Assert.NotEqual(removedHome, remainingHome);

        using var socket = await ConnectAsync(host, "alice", token);
        await SubscribeAsync(socket, "removed", removedHome, token);
        await SubscribeAsync(socket, "remaining", remainingHome, token);

        var awaitingSnapshot = new Dictionary<string, string> {
            ["removed"] = removedHome,
            ["remaining"] = remainingHome,
        };
        while (awaitingSnapshot.Count > 0) {
            var message = await ReceiveAsync(socket, token);
            var update = ReadRemovalTestUpdate(message);
            var id = message.GetProperty("id").GetString()!;
            if (awaitingSnapshot.Remove(id, out var homeId)) {
                Assert.Equal(homeId, update.GetProperty("homeId").GetString());
                Assert.Equal(37.5f, update.GetProperty("level").GetSingle());
            }
        }
        Assert.Equal(1, host.Manager.ConnectCount);

        var removal = await SendAsync(http, "alice", $$"""
            mutation { removeHome(homeId: "{{removedHome}}") { id } }
            """);
        Assert.False(removal.TryGetProperty("errors", out _), removal.ToString());
        Assert.Equal(removedHome, removal.GetProperty("data").GetProperty("removeHome").GetProperty("id").GetString());

        while (true) {
            var message = await ReceiveAsync(socket, token);
            if (message.GetProperty("type").GetString() == "complete") {
                Assert.Equal("removed", message.GetProperty("id").GetString());
                break;
            }
            ReadRemovalTestUpdate(message);
        }

        Assert.True(host.Manager.Controller.Connected);
        host.Manager.Controller.Publish("S:LOAD 42 61.5");
        while (true) {
            var message = await ReceiveAsync(socket, token);
            Assert.Equal("remaining", message.GetProperty("id").GetString());
            var update = ReadRemovalTestUpdate(message);
            Assert.Equal(remainingHome, update.GetProperty("homeId").GetString());
            if (update.GetProperty("level").GetSingle() == 61.5f)
                break;
        }

        await SubscribeAsync(socket, "retry", removedHome, token);
        var denied = await ReceiveAsync(socket, token);
        Assert.Equal("retry", denied.GetProperty("id").GetString());
        Assert.Equal("next", denied.GetProperty("type").GetString());
        AssertError(denied.GetProperty("payload"), "HOME_NOT_FOUND");
        var retryComplete = await ReceiveAsync(socket, token);
        Assert.Equal("retry", retryComplete.GetProperty("id").GetString());
        Assert.Equal("complete", retryComplete.GetProperty("type").GetString());

        var listed = await SendAsync(http, "alice", "{ homes { id } }");
        Assert.False(listed.TryGetProperty("errors", out _), listed.ToString());
        var home = Assert.Single(listed.GetProperty("data").GetProperty("homes").EnumerateArray());
        Assert.Equal(remainingHome, home.GetProperty("id").GetString());
        Assert.Equal(1, host.Manager.ConnectCount);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
    }

    [Fact]
    public async Task RemoveHomeDrainsAnInFlightSnapshotWithoutDisconnectingTheSharedControllerAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        await using var host = new ControllerTestHost();
        using var http = host.CreateClient();
        http.Timeout = TimeSpan.FromSeconds(10);
        var remainingHome = await AddTestHomeAsync(http);
        var removedHome = await AddTestHomeAsync(http);

        using var socket = await ConnectAsync(host, "alice", token);
        await SubscribeAsync(socket, "remaining", remainingHome, token);
        var initial = await ReceiveAsync(socket, token);
        Assert.Equal("remaining", initial.GetProperty("id").GetString());
        Assert.Equal(37.5f, ReadRemovalTestUpdate(initial).GetProperty("level").GetSingle());

        var controller = host.Manager.Controller;
        controller.HoldLoadReply = true;
        await SubscribeAsync(socket, "removed", removedHome, token);
        while (controller.Writes.Count < 2)
            await Task.Delay(25, token);

        var activity = host.Services.GetRequiredService<HomeActivity>();
        await using var removalObserver = activity.Enter(Guid.Parse(removedHome), subscription: true);
        var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = removalObserver.RemovalToken.Register(() => committed.TrySetResult());
        var removing = SendAsync(http, "alice", $$"""
            mutation { removeHome(homeId: "{{removedHome}}") { id } }
            """);
        try {
            await committed.Task.WaitAsync(token);
            await removalObserver.DisposeAsync();
            Assert.False(removing.IsCompleted);
        } finally {
            controller.ReplyToLoad();
            await removalObserver.DisposeAsync();
        }

        var removal = await removing.WaitAsync(token);
        Assert.False(removal.TryGetProperty("errors", out _), removal.ToString());
        Assert.Equal(removedHome, removal.GetProperty("data").GetProperty("removeHome").GetProperty("id").GetString());
        Assert.True(controller.Connected);
        Assert.Equal(1, host.Manager.ConnectCount);

        while (true) {
            var message = await ReceiveAsync(socket, token);
            if (message.GetProperty("type").GetString() == "complete") {
                Assert.Equal("removed", message.GetProperty("id").GetString());
                break;
            }
            ReadRemovalTestUpdate(message);
        }
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
    }

    private static JsonElement ReadRemovalTestUpdate(JsonElement message)
    {
        Assert.Equal("next", message.GetProperty("type").GetString());
        var payload = message.GetProperty("payload");
        Assert.False(payload.TryGetProperty("errors", out _), payload.ToString());
        var update = payload.GetProperty("data").GetProperty("loadUpdates");
        Assert.False(update.GetProperty("resubscribeRequired").GetBoolean());
        return update;
    }
}
