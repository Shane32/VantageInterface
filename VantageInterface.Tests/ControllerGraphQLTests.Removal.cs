using Microsoft.Extensions.DependencyInjection;
using VantageApi;
using Xunit;

namespace VantageInterface.Tests;

public sealed partial class ControllerGraphQLTests
{
    [Fact]
    public async Task RemoveHomeDrainsAnActiveCommandAndClosesTheIdleControllerAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var host = new ControllerTestHost();
        using var client = host.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(10);
        var homeId = await AddTestHomeAsync(client);
        var controller = host.Manager.Controller;
        controller.HoldLoadReply = true;

        var activity = host.Services.GetRequiredService<HomeActivity>();
        await using var observer = activity.Enter(Guid.Parse(homeId), subscription: true);
        var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = observer.RemovalToken.Register(() => committed.TrySetResult());

        var readQuery = $$"""{ load(homeId: "{{homeId}}", loadId: 42) { level } }""";
        var reading = SendAsync(client, "alice", readQuery);
        await controller.LoadRequested.Task.WaitAsync(timeout.Token);

        var removing = SendAsync(client, "alice", $$"""
            mutation { removeHome(homeId: "{{homeId}}") { id } }
            """);
        try {
            await committed.Task.WaitAsync(timeout.Token);
            await observer.DisposeAsync();
            Assert.False(removing.IsCompleted);
            Assert.True(controller.Connected);
            AssertError(await SendAsync(client, "alice", readQuery), "HOME_NOT_FOUND");
        } finally {
            controller.ReplyToLoad();
            await observer.DisposeAsync();
        }

        var read = await reading.WaitAsync(timeout.Token);
        Assert.False(read.TryGetProperty("errors", out _), read.ToString());
        Assert.Equal(37.5f, read.GetProperty("data").GetProperty("load").GetProperty("level").GetSingle());

        var removed = await removing.WaitAsync(timeout.Token);
        Assert.False(removed.TryGetProperty("errors", out _), removed.ToString());
        Assert.Equal(homeId, removed.GetProperty("data").GetProperty("removeHome").GetProperty("id").GetString());
        Assert.False(controller.Connected);
        Assert.Equal("GETLOAD 42", Assert.Single(controller.Writes));
    }
}
