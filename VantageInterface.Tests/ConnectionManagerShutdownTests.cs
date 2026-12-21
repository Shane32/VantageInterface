using Xunit;

namespace VantageInterface.Tests;

public class ConnectionManagerShutdownTests
{
    private static readonly TimeSpan _testTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task ShutdownCancelsPendingConnect()
    {
        var connectStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new TestConnectionManager(async cancellationToken => {
            connectStarted.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException();
        });
        var acquisition = manager.AcquireAsync("controller", default).AsTask();
        await connectStarted.Task.WaitAsync(_testTimeout);

        await manager.DisposeAsync().AsTask().WaitAsync(_testTimeout);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acquisition);
        Assert.Throws<ObjectDisposedException>(() => { _ = manager.AcquireAsync("controller", default); });
    }

    [Fact]
    public async Task ShutdownAwaitsLateConnectAndDisposesItOnce()
    {
        var connect = new TaskCompletionSource<IVConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishDisposal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connection = new TestConnection(finishDisposal.Task);
        var manager = new TestConnectionManager(_ => connect.Task);
        var acquisition = manager.AcquireAsync("controller", default).AsTask();

        manager.Dispose();
        var shutdown = manager.DisposeAsync().AsTask();
        Assert.Same(shutdown, manager.DisposeAsync().AsTask());
        Assert.False(shutdown.IsCompleted);

        try {
            connect.SetResult(connection);
            await connection.Closing.Task.WaitAsync(_testTimeout);
            Assert.False(shutdown.IsCompleted);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => acquisition.WaitAsync(_testTimeout));
        } finally {
            finishDisposal.SetResult();
        }

        await shutdown.WaitAsync(_testTimeout);
        Assert.Equal(1, connection.DisposeCount);
    }

    [Fact]
    public async Task IdleSweepKeepsSocketOpenUntilGracePeriodAfterLastLease()
    {
        var utcNow = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var connection = new TestConnection();
        await using var manager = new TestConnectionManager(_ => Task.FromResult<IVConnection>(connection), () => utcNow);
        using var firstLease = await manager.AcquireAsync("controller", default);
        using var secondLease = await manager.AcquireAsync("controller", default);

        firstLease.Dispose();
        utcNow += TimeSpan.FromMinutes(1);
        await manager.SweepIdleConnectionsAsync();
        Assert.Equal(0, connection.DisposeCount);

        secondLease.Dispose();
        utcNow += TimeSpan.FromSeconds(29);
        await manager.SweepIdleConnectionsAsync();
        Assert.Equal(0, connection.DisposeCount);

        utcNow += TimeSpan.FromSeconds(2);
        await manager.SweepIdleConnectionsAsync();
        Assert.Equal(1, connection.DisposeCount);
    }

    [Fact]
    public async Task IdleCloseFailureDoesNotStopLaterSweeps()
    {
        var utcNow = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var firstConnection = new TestConnection(Task.FromException(new InvalidOperationException("Close failed.")));
        var secondConnection = new TestConnection();
        var connections = new Queue<IVConnection>(new[] { firstConnection, secondConnection });
        await using var manager = new TestConnectionManager(_ => Task.FromResult(connections.Dequeue()), () => utcNow);
        using var firstLease = await manager.AcquireAsync("first", default);
        using var secondLease = await manager.AcquireAsync("second", default);

        firstLease.Dispose();
        utcNow += TimeSpan.FromMinutes(1);
        await manager.SweepIdleConnectionsAsync();
        Assert.Equal(1, firstConnection.DisposeCount);
        Assert.Equal(0, secondConnection.DisposeCount);

        secondLease.Dispose();
        utcNow += TimeSpan.FromMinutes(1);
        await manager.SweepIdleConnectionsAsync();
        Assert.Equal(1, firstConnection.DisposeCount);
        Assert.Equal(1, secondConnection.DisposeCount);
    }

    [Fact]
    public async Task AwaitedShutdownReportsCloseFailureAfterClosingOtherConnections()
    {
        var expected = new InvalidOperationException("Close failed.");
        var firstConnection = new TestConnection(Task.FromException(expected));
        var secondConnection = new TestConnection();
        var connections = new Queue<IVConnection>(new[] { firstConnection, secondConnection });
        var manager = new TestConnectionManager(_ => Task.FromResult(connections.Dequeue()));
        using var firstLease = await manager.AcquireAsync("first", default);
        using var secondLease = await manager.AcquireAsync("second", default);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.DisposeAsync().AsTask());

        Assert.Same(expected, error);
        Assert.Equal(1, firstConnection.DisposeCount);
        Assert.Equal(1, secondConnection.DisposeCount);
    }

    private sealed class TestConnectionManager : VConnectionManager
    {
        private readonly Func<CancellationToken, Task<IVConnection>> _connect;

        public TestConnectionManager(Func<CancellationToken, Task<IVConnection>> connect, Func<DateTime>? utcNow = null)
            : base(utcNow ?? (() => DateTime.UtcNow))
        {
            _connect = connect;
        }

        protected override Task<IVConnection> CreateNewConnectionAsync(string host, CancellationToken cancellationToken)
            => _connect(cancellationToken);
    }

    private sealed class TestConnection : IVConnection, IAsyncDisposable
    {
        private readonly Task _finishDisposal;
        private int _disposeCount;

        public TestConnection(Task? finishDisposal = null)
        {
            _finishDisposal = finishDisposal ?? Task.CompletedTask;
        }

        public TaskCompletionSource Closing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int DisposeCount => Volatile.Read(ref _disposeCount);
        public bool Connected => DisposeCount == 0;
        public IObservable<string> Notifications => throw new NotSupportedException();
        public IAsyncEnumerable<string> AsyncNotifications => throw new NotSupportedException();
        public Task WriteLineAsync(string text, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Dispose()
        {
            Interlocked.Increment(ref _disposeCount);
            Closing.TrySetResult();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return new ValueTask(_finishDisposal);
        }
    }
}
