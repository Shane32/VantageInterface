using System.Runtime.CompilerServices;
using Xunit;

namespace VantageInterface.Tests;

public sealed class IdleConnectionCloseTests
{
    [Fact]
    public async Task IdleCloseDoesNotOpenMissingConnectionsOrCloseActiveSharedLeasesAsync()
    {
        var physical = new FakeConnection();
        await using var manager = new FakeManager(physical);
        await manager.CloseIdleAsync("controller");
        Assert.Equal(0, manager.ConnectCount);

        await using var firstLease = await manager.AcquireAsync("controller", default);
        await using var secondLease = await manager.AcquireAsync("controller", default);
        await firstLease.DisposeAsync();
        await manager.CloseIdleAsync("controller");
        Assert.True(secondLease.Connected);
        Assert.Equal(1, manager.ConnectCount);

        await secondLease.DisposeAsync();
        await manager.CloseIdleAsync("controller");
        Assert.False(physical.Connected);
        Assert.Equal(1, manager.ConnectCount);
    }

    [Fact]
    public async Task AnIdleRetirementDoesNotCloseAReplacementGenerationAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var releaseClosing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new FakeConnection(releaseClosing.Task);
        var replacement = new FakeConnection();
        await using var manager = new FakeManager(first, replacement);
        await using (await manager.AcquireAsync("controller", timeout.Token)) {
        }

        var closing = manager.CloseIdleAsync("controller").AsTask();
        try {
            await first.Closing.Task.WaitAsync(timeout.Token);
            await using var current = await manager.AcquireAsync("controller", timeout.Token);
            releaseClosing.SetResult();
            await closing.WaitAsync(timeout.Token);
            Assert.False(first.Connected);
            Assert.True(current.Connected);
            Assert.Equal(2, manager.ConnectCount);
        } finally {
            releaseClosing.TrySetResult();
            await closing.WaitAsync(timeout.Token);
        }
    }

    private sealed class FakeManager(params FakeConnection[] connections) : VConnectionManager
    {
        private int _connectCount;
        public int ConnectCount => Volatile.Read(ref _connectCount);

        protected override Task<IVConnection> CreateNewConnectionAsync(string host, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var index = Interlocked.Increment(ref _connectCount) - 1;
            return Task.FromResult<IVConnection>(connections[index]);
        }
    }

    private sealed class FakeConnection(Task? releaseClosing = null) : IVConnection
    {
        private bool _connected = true;

        public bool Connected => Volatile.Read(ref _connected);
        public TaskCompletionSource Closing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IAsyncEnumerable<string> AsyncNotifications => ListenAsync();

        public Task WriteLineAsync(string text, CancellationToken cancellationToken) => Task.CompletedTask;

        public async ValueTask DisposeAsync()
        {
            Closing.TrySetResult();
            if (releaseClosing != null)
                await releaseClosing;
            Volatile.Write(ref _connected, false);
        }

        private static async IAsyncEnumerable<string> ListenAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            yield break;
        }
    }
}
