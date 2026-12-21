using GraphQL;
using Microsoft.Extensions.Logging.Abstractions;
using VantageApi;
using Xunit;

namespace VantageInterface.Tests;

public sealed class HomeActivityTests
{
    [Fact]
    public async Task RemovalCancelsOnlyTargetSubscriptionsAndDrainsActiveCommandsAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var activity = new HomeActivity(NullLogger<HomeActivity>.Instance);
        var homeId = Guid.NewGuid();
        var otherHomeId = Guid.NewGuid();
        await using var command = activity.Enter(homeId);
        await using var subscription = activity.Enter(homeId, subscription: true);
        await using var otherSubscription = activity.Enter(otherHomeId, subscription: true);

        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = subscription.RemovalToken.Register(() => {
            // A cancellation callback can interact with the activity tracker.
            _ = activity.Enter(otherHomeId).DisposeAsync();
            cancelled.SetResult();
        });

        await using var removal = activity.BeginRemoval(homeId);
        try {
            Assert.Equal("HOME_NOT_FOUND", Assert.Throws<ExecutionError>(() => activity.Enter(homeId)).Code);
            Assert.False(subscription.RemovalToken.IsCancellationRequested);

            var drained = removal.CancelSubscriptionsAndDrainAsync();
            Assert.Same(drained, removal.CancelSubscriptionsAndDrainAsync());
            await cancelled.Task.WaitAsync(timeout.Token);
            Assert.False(command.RemovalToken.CanBeCanceled);
            Assert.False(otherSubscription.RemovalToken.IsCancellationRequested);
            await subscription.DisposeAsync();
            await subscription.DisposeAsync();
            Assert.False(drained.IsCompleted);

            await command.DisposeAsync();
            await drained.WaitAsync(timeout.Token);
            Assert.Throws<ExecutionError>(() => activity.Enter(homeId));
        } finally {
            await command.DisposeAsync();
            await subscription.DisposeAsync();
        }
        await removal.DisposeAsync();
        await removal.DisposeAsync();

        await using var fresh = activity.Enter(homeId, subscription: true);
        Assert.False(fresh.RemovalToken.IsCancellationRequested);
    }

    [Fact]
    public async Task DisposingAnUncommittedRemovalReopensWithoutCancellingAsync()
    {
        var activity = new HomeActivity(NullLogger<HomeActivity>.Instance);
        var homeId = Guid.NewGuid();
        await using var before = activity.Enter(homeId, subscription: true);

        await using (var removal = activity.BeginRemoval(homeId)) {
            Assert.Throws<ExecutionError>(() => activity.Enter(homeId));
            Assert.Throws<ExecutionError>(() => activity.BeginRemoval(homeId));
        }

        await using var after = activity.Enter(homeId, subscription: true);
        Assert.False(before.RemovalToken.IsCancellationRequested);
        Assert.Equal(before.RemovalToken, after.RemovalToken);
    }
}
