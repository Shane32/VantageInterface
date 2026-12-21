using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using GraphQL.SystemTextJson;
using GraphQL.Transport;
using Xunit;

namespace VantageInterface.Tests;

public sealed partial class ControllerGraphQLTests
{
    [Fact]
    public async Task HomeSubscriptionsAuthorizeAndReleaseIndependentDemandOnOneSocketAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        await using var host = new ControllerTestHost();
        using var http = host.CreateClient();
        var firstHome = await AddTestHomeAsync(http);
        var secondHome = await AddTestHomeAsync(http, "192.168.42.16", 43);

        using (var unauthorized = await ConnectAsync(host, "bob", token)) {
            await SubscribeAsync(unauthorized, "denied", firstHome, token);
            var error = await ReceiveAsync(unauthorized, token);
            Assert.Equal("next", error.GetProperty("type").GetString());
            AssertError(error.GetProperty("payload"), "HOME_NOT_FOUND");
            Assert.Equal("complete", (await ReceiveAsync(unauthorized, token)).GetProperty("type").GetString());
            Assert.Equal(0, host.Manager.ConnectCount);
            await unauthorized.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
        }

        using var socket = await ConnectAsync(host, "alice", token);
        await SubscribeAsync(socket, "first", firstHome, token);
        await SubscribeAsync(socket, "second", secondHome, token);

        var snapshots = new HashSet<string>();
        while (snapshots.Count < 2) {
            var message = await ReceiveAsync(socket, token);
            snapshots.Add(message.GetProperty("id").GetString()!);
            Assert.Equal(37.5f, LoadUpdate(message).GetProperty("level").GetSingle());
        }

        var firstController = host.Manager.Controller;
        var secondController = host.Manager.GetController("192.168.42.16");
        var expected = new Dictionary<string, (string HomeId, string LoadId, float Level)> {
            ["first"] = (firstHome, "42", 21.5f),
            ["second"] = (secondHome, "43", 73.5f),
        };
        using (var publishing = CancellationTokenSource.CreateLinkedTokenSource(token)) {
            var updates = PublishUntilCancelledAsync(() => {
                firstController.Publish("S:LOAD 999 99");
                firstController.Publish("S:LOAD 42 21.5");
                secondController.Publish("S:LOAD 43 73.5");
            }, publishing.Token);
            try {
                var seen = new HashSet<string>();
                while (seen.Count < expected.Count) {
                    var message = await ReceiveAsync(socket, token);
                    var id = message.GetProperty("id").GetString()!;
                    Assert.Equal("next", message.GetProperty("type").GetString());
                    var update = message.GetProperty("payload").GetProperty("data").GetProperty("loadUpdates");
                    Assert.Equal(expected[id].HomeId, update.GetProperty("homeId").GetString());
                    Assert.Equal(expected[id].LoadId, update.GetProperty("loadId").GetString());
                    Assert.Equal(expected[id].Level, update.GetProperty("level").GetSingle());
                    Assert.False(update.GetProperty("resubscribeRequired").GetBoolean());
                    seen.Add(id);
                }
            } finally {
                await publishing.CancelAsync();
                await updates;
            }
        }
        Assert.Equal(2, host.Manager.ConnectCount);

        await SendSocketAsync(socket, new { id = "first", type = "complete" }, token);
        await WaitForIdleCloseAsync(host.Manager, firstController, token);
        Assert.True(secondController.Connected);

        for (int level = 0; level < 40; level++) {
            secondController.Publish($"S:LOAD 43 {level}");
            while (true) {
                var message = await ReceiveAsync(socket, token);
                var update = message.GetProperty("payload").GetProperty("data").GetProperty("loadUpdates");
                Assert.False(update.GetProperty("resubscribeRequired").GetBoolean());
                if (update.GetProperty("level").GetSingle() == level) {
                    Assert.Equal("second", message.GetProperty("id").GetString());
                    break;
                }
            }
        }

        socket.Abort();
        await WaitForIdleCloseAsync(host.Manager, secondController, token);
    }

    [Fact]
    public async Task SlowSocketReceivesResubscribeSignalAndReleasesDemandAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        var serializer = new SlowSocketSerializer();
        await using var host = new ControllerTestHost(serializer);
        using var http = host.CreateClient();
        var home = await AddTestHomeAsync(http);
        using var socket = await ConnectAsync(host, "alice", token);
        await SubscribeAsync(socket, "slow", home, token);

        var controller = host.Manager.Controller;
        using (var publishing = CancellationTokenSource.CreateLinkedTokenSource(token)) {
            var updates = PublishUntilCancelledAsync(() => controller.Publish("S:LOAD 42 30"), publishing.Token);
            try {
                await serializer.Blocked.Task.WaitAsync(token);
            } finally {
                await publishing.CancelAsync();
                await updates;
            }
        }

        try {
            for (int index = 0; index < 128; index++)
                controller.Publish("S:LOAD 42 50");
            await WaitForIdleCloseAsync(host.Manager, controller, token);
        } finally {
            serializer.Release.TrySetResult();
        }

        var updatesReceived = 0;
        while (true) {
            var message = await ReceiveAsync(socket, token);
            Assert.Equal("slow", message.GetProperty("id").GetString());
            Assert.Equal("next", message.GetProperty("type").GetString());
            var update = message.GetProperty("payload").GetProperty("data").GetProperty("loadUpdates");
            if (update.GetProperty("resubscribeRequired").GetBoolean()) {
                Assert.Equal(JsonValueKind.Null, update.GetProperty("loadId").ValueKind);
                Assert.Equal(JsonValueKind.Null, update.GetProperty("level").ValueKind);
                break;
            }

            updatesReceived++;
        }

        Assert.Equal(32, updatesReceived);
        var complete = await ReceiveAsync(socket, token);
        Assert.Equal("complete", complete.GetProperty("type").GetString());
        Assert.Equal("slow", complete.GetProperty("id").GetString());
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
    }

    [Fact]
    public async Task ActiveSubscriptionGetsCurrentLevelsAfterControllerReconnectsAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        await using var host = new ControllerTestHost();
        using var http = host.CreateClient();
        var home = await AddTestHomeAsync(http);
        using var socket = await ConnectAsync(host, "alice", token);
        await SubscribeAsync(socket, "watch", home, token);

        var initial = await ReceiveAsync(socket, token);
        Assert.Equal("watch", initial.GetProperty("id").GetString());
        Assert.Equal("42", LoadUpdate(initial).GetProperty("loadId").GetString());
        Assert.Equal(37.5f, LoadUpdate(initial).GetProperty("level").GetSingle());
        Assert.True(LoadUpdate(initial).GetProperty("controllerAvailable").GetBoolean());

        var original = host.Manager.Controller;
        var replacement = host.Manager.ReplaceController("192.168.42.15", 76.5f);
        await original.DisposeAsync();

        var offline = await ReceiveAsync(socket, token);
        Assert.Equal("watch", offline.GetProperty("id").GetString());
        Assert.False(LoadUpdate(offline).GetProperty("controllerAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, LoadUpdate(offline).GetProperty("level").ValueKind);

        var recovered = await ReceiveAsync(socket, token);
        Assert.Equal("watch", recovered.GetProperty("id").GetString());
        Assert.Equal("42", LoadUpdate(recovered).GetProperty("loadId").GetString());
        Assert.Equal(76.5f, LoadUpdate(recovered).GetProperty("level").GetSingle());
        Assert.True(LoadUpdate(recovered).GetProperty("controllerAvailable").GetBoolean());
        Assert.Equal("GETLOAD 42", Assert.Single(replacement.Writes));
        Assert.Equal(2, host.Manager.ConnectCount);

        replacement.Publish("S:LOAD 42 90");
        var update = await ReceiveAsync(socket, token);
        Assert.Equal("watch", update.GetProperty("id").GetString());
        Assert.Equal(90f, LoadUpdate(update).GetProperty("level").GetSingle());
        await SendSocketAsync(socket, new { id = "watch", type = "complete" }, token);
        await WaitForIdleCloseAsync(host.Manager, replacement, token);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
    }

    [Fact]
    public async Task LargeInitialSnapshotIsPacedToSocketDeliveryAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        var serializer = new SlowSocketSerializer();
        await using var host = new ControllerTestHost(serializer);
        using var http = host.CreateClient();
        var loads = Enumerable.Range(1, 40).ToArray();
        var home = await AddTestHomeAsync(http, "192.168.42.15", loads);
        using var socket = await ConnectAsync(host, "alice", token);
        await SubscribeAsync(socket, "slow", home, token);
        try {
            await serializer.Blocked.Task.WaitAsync(token);
            Assert.Single(host.Manager.Controller.Writes);
        } finally {
            serializer.Release.TrySetResult();
        }

        var received = new HashSet<int>();
        while (received.Count < loads.Length) {
            var message = await ReceiveAsync(socket, token);
            Assert.Equal("slow", message.GetProperty("id").GetString());
            var update = LoadUpdate(message);
            Assert.False(update.GetProperty("resubscribeRequired").GetBoolean());
            Assert.True(update.GetProperty("controllerAvailable").GetBoolean());
            Assert.True(received.Add(int.Parse(update.GetProperty("loadId").GetString()!, CultureInfo.InvariantCulture)));
            Assert.Equal(37.5f, update.GetProperty("level").GetSingle());
        }
        Assert.Equal(loads, received.Order());
        Assert.Equal(loads.Length, host.Manager.Controller.Writes.Count);
        await SendSocketAsync(socket, new { id = "slow", type = "complete" }, token);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
    }

    [Fact]
    public async Task LiveUpdateQueuedDuringInitialDeliveryFollowsSnapshotLevelAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        var serializer = new SlowSocketSerializer();
        await using var host = new ControllerTestHost(serializer);
        using var http = host.CreateClient();
        var home = await AddTestHomeAsync(http);
        using var socket = await ConnectAsync(host, "alice", token);
        await SubscribeAsync(socket, "slow", home, token);
        try {
            await serializer.Blocked.Task.WaitAsync(token);
            host.Manager.Controller.Publish("S:LOAD 42 91.5");
        } finally {
            serializer.Release.TrySetResult();
        }

        var initial = LoadUpdate(await ReceiveAsync(socket, token));
        var changed = LoadUpdate(await ReceiveAsync(socket, token));
        Assert.Equal(37.5f, initial.GetProperty("level").GetSingle());
        Assert.Equal(91.5f, changed.GetProperty("level").GetSingle());
        await SendSocketAsync(socket, new { id = "slow", type = "complete" }, token);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
    }

    private static JsonElement LoadUpdate(JsonElement message)
    {
        Assert.Equal("next", message.GetProperty("type").GetString());
        return message.GetProperty("payload").GetProperty("data").GetProperty("loadUpdates");
    }

    private static async Task<WebSocket> ConnectAsync(ControllerTestHost host, string subject, CancellationToken cancellationToken)
    {
        var client = host.Server.CreateWebSocketClient();
        client.SubProtocols.Add("graphql-transport-ws");
        client.ConfigureRequest = request => request.Headers["Test-Subject"] = subject;
        var socket = await client.ConnectAsync(new Uri("ws://localhost/graphql"), cancellationToken);
        try {
            await SendSocketAsync(socket, new { type = "connection_init" }, cancellationToken);
            var acknowledgment = await ReceiveAsync(socket, cancellationToken);
            Assert.Equal("connection_ack", acknowledgment.GetProperty("type").GetString());
            return socket;
        } catch {
            socket.Dispose();
            throw;
        }
    }

    private static ValueTask SubscribeAsync(WebSocket socket, string id, string homeId, CancellationToken cancellationToken)
        => SendSocketAsync(socket, new {
            id,
            type = "subscribe",
            payload = new { query = $$"""
                subscription { loadUpdates(homeId: "{{homeId}}") { homeId loadId level resubscribeRequired controllerAvailable } }
                """ },
        }, cancellationToken);

    private static ValueTask SendSocketAsync(WebSocket socket, object message, CancellationToken cancellationToken)
        => socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message).AsMemory(), WebSocketMessageType.Text, true, cancellationToken);

    private static async Task<JsonElement> ReceiveAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var message = new MemoryStream();
        while (true) {
            var frame = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
            Assert.Equal(WebSocketMessageType.Text, frame.MessageType);
            message.Write(buffer, 0, frame.Count);
            if (frame.EndOfMessage) {
                message.Position = 0;
                using var document = await JsonDocument.ParseAsync(message, cancellationToken: cancellationToken);
                return document.RootElement.Clone();
            }
        }
    }

    private static async Task PublishUntilCancelledAsync(Action publish, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(25));
        try {
            while (await timer.WaitForNextTickAsync(cancellationToken))
                publish();
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
        }
    }

    private static async Task WaitForIdleCloseAsync(TestConnectionManager manager, RecordingController controller, CancellationToken cancellationToken)
    {
        while (controller.Connected) {
            await manager.ExpireIdleAsync();
            await Task.Delay(25, cancellationToken);
        }
    }

    private sealed class SlowSocketSerializer : GraphQLSerializer, GraphQL.IGraphQLTextSerializer
    {
        public TaskCompletionSource Blocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task GraphQL.IGraphQLSerializer.WriteAsync<T>(Stream stream, T? value, CancellationToken cancellationToken)
            where T : default
        {
            if (value is OperationMessage { Id: "slow", Type: "next" }) {
                Blocked.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            await base.WriteAsync(stream, value, cancellationToken);
        }
    }
}
