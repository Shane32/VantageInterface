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

    [Fact]
    public async Task ConcurrentAcquisitionsReplaceDeadSocketOnceAndReuseReplacement()
    {
        var firstConnection = new TestConnection();
        var replacement = new TestConnection();
        var connectReplacement = new TaskCompletionSource<IVConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connectCount = 0;
        await using var manager = new TestConnectionManager(cancellationToken => Interlocked.Increment(ref connectCount) == 1
            ? Task.FromResult<IVConnection>(firstConnection)
            : connectReplacement.Task.WaitAsync(cancellationToken));
        using var staleLease = await manager.AcquireAsync("controller", default);
        firstConnection.Disconnect();

        var firstAcquisition = manager.AcquireAsync("controller", default).AsTask();
        var secondAcquisition = manager.AcquireAsync("controller", default).AsTask();
        connectReplacement.SetResult(replacement);
        using var firstNewLease = await firstAcquisition.WaitAsync(_testTimeout);
        using var secondNewLease = await secondAcquisition.WaitAsync(_testTimeout);
        using var laterLease = await manager.AcquireAsync("controller", default);

        Assert.Equal(2, connectCount);
        Assert.Equal(1, firstConnection.DisposeCount);
        Assert.True(firstNewLease.Connected);
        Assert.True(secondNewLease.Connected);
        Assert.True(laterLease.Connected);
        Assert.False(staleLease.Connected);
    }

    [Fact]
    public async Task InvalidatingStaleLeaseLeavesReplacementAndUnrelatedHostOpen()
    {
        var firstConnection = new TestConnection();
        var otherConnection = new TestConnection();
        var replacement = new TestConnection();
        var connections = new Queue<IVConnection>(new[] { firstConnection, otherConnection, replacement });
        await using var manager = new TestConnectionManager(_ => Task.FromResult(connections.Dequeue()));
        using var staleLease = await manager.AcquireAsync("controller", default);
        using var otherLease = await manager.AcquireAsync("other", default);

        await manager.InvalidateAsync(staleLease);
        using var replacementLease = await manager.AcquireAsync("controller", default);
        await manager.InvalidateAsync(staleLease);
        using var reusedReplacement = await manager.AcquireAsync("controller", default);
        using var reusedOther = await manager.AcquireAsync("other", default);

        Assert.False(staleLease.Connected);
        Assert.Equal(1, firstConnection.DisposeCount);
        Assert.True(replacementLease.Connected);
        Assert.True(reusedReplacement.Connected);
        Assert.True(otherLease.Connected);
        Assert.True(reusedOther.Connected);
        Assert.Empty(connections);
    }

    [Fact]
    public async Task ManagerIgnoresLeaseFromAnotherManager()
    {
        var connection = new TestConnection();
        var otherConnection = new TestConnection();
        await using var manager = new TestConnectionManager(_ => Task.FromResult<IVConnection>(connection));
        await using var otherManager = new TestConnectionManager(_ => Task.FromResult<IVConnection>(otherConnection));
        using var lease = await manager.AcquireAsync("controller", default);
        using var otherLease = await otherManager.AcquireAsync("controller", default);

        await manager.InvalidateAsync(otherLease);

        Assert.True(lease.Connected);
        Assert.True(otherLease.Connected);
        Assert.Equal(0, connection.DisposeCount);
        Assert.Equal(0, otherConnection.DisposeCount);
    }

    [Fact]
    public async Task ShutdownAwaitsAnInvalidatedConnectionClosingOutsideManagerLock()
    {
        var finishDisposal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstConnection = new TestConnection(finishDisposal.Task);
        var replacement = new TestConnection();
        var connections = new Queue<IVConnection>(new[] { firstConnection, replacement });
        await using var manager = new TestConnectionManager(_ => Task.FromResult(connections.Dequeue()));
        using var oldLease = await manager.AcquireAsync("controller", default);
        var retirement = manager.InvalidateAsync(oldLease).AsTask();
        Task shutdown;

        try {
            await firstConnection.Closing.Task.WaitAsync(_testTimeout);
            var duplicateRetirement = manager.InvalidateAsync(oldLease).AsTask();
            Assert.Same(retirement, duplicateRetirement);
            using var replacementLease = await manager.AcquireAsync("controller", default).AsTask().WaitAsync(_testTimeout);
            Assert.True(replacementLease.Connected);
            shutdown = manager.DisposeAsync().AsTask();
            Assert.False(shutdown.IsCompleted);
        } finally {
            finishDisposal.SetResult();
        }

        await Task.WhenAll(retirement, shutdown).WaitAsync(_testTimeout);
        Assert.Equal(1, firstConnection.DisposeCount);
        Assert.Equal(1, replacement.DisposeCount);
    }

    [Fact]
    public async Task PreCancelledAcquisitionDoesNotStartConnection()
    {
        using var callerCancellation = new CancellationTokenSource();
        callerCancellation.Cancel();
        var connection = new TestConnection();
        var connectCount = 0;
        await using var manager = new TestConnectionManager(_ => {
            connectCount++;
            return Task.FromResult<IVConnection>(connection);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.AcquireAsync("controller", callerCancellation.Token).AsTask());

        Assert.Equal(0, connectCount);
        using var lease = await manager.AcquireAsync("controller", default);
        Assert.True(lease.Connected);
        Assert.Equal(1, connectCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellingEitherWaiterKeepsSharedConnectionAndReleasesItsReservation(bool cancelFirst)
    {
        using var callerCancellation = new CancellationTokenSource();
        var pendingConnection = new TaskCompletionSource<IVConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connection = new TestConnection();
        var utcNow = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var connectCount = 0;
        CancellationToken attemptToken = default;
        await using var manager = new TestConnectionManager(cancellationToken => {
            connectCount++;
            attemptToken = cancellationToken;
            return pendingConnection.Task.WaitAsync(cancellationToken);
        }, () => utcNow);

        var firstWait = manager.AcquireAsync("controller", cancelFirst ? callerCancellation.Token : default).AsTask();
        var secondWait = manager.AcquireAsync("controller", cancelFirst ? default : callerCancellation.Token).AsTask();
        var cancelledWait = cancelFirst ? firstWait : secondWait;
        var remainingWait = cancelFirst ? secondWait : firstWait;
        callerCancellation.Cancel();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledWait.WaitAsync(_testTimeout));
        Assert.Equal(callerCancellation.Token, error.CancellationToken);
        Assert.False(attemptToken.IsCancellationRequested);
        Assert.False(remainingWait.IsCompleted);
        pendingConnection.SetResult(connection);
        using var lease = await remainingWait.WaitAsync(_testTimeout);
        Assert.True(lease.Connected);
        Assert.Equal(1, connectCount);

        lease.Dispose();
        utcNow += TimeSpan.FromMinutes(1);
        await manager.SweepIdleConnectionsAsync();
        Assert.Equal(1, connection.DisposeCount);
    }

    [Fact]
    public async Task ConnectDeadlineAllowsRetryAndDisposesLateSocket()
    {
        var firstAttempt = new TaskCompletionSource<IVConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lateConnection = new TestConnection();
        var replacement = new TestConnection();
        var connectCount = 0;
        await using var manager = new TestConnectionManager(_ => Interlocked.Increment(ref connectCount) == 1
            ? firstAttempt.Task
            : Task.FromResult<IVConnection>(replacement), connectTimeout: TimeSpan.FromMilliseconds(100));

        try {
            var acquisition = manager.AcquireAsync("controller", default).AsTask();
            var error = await Assert.ThrowsAsync<TimeoutException>(() => acquisition.WaitAsync(_testTimeout));
            Assert.Same(error, acquisition.Exception?.InnerException);

            using var replacementLease = await manager.AcquireAsync("controller", default).AsTask().WaitAsync(_testTimeout);
            Assert.True(replacementLease.Connected);
            Assert.Equal(2, connectCount);
        } finally {
            firstAttempt.SetResult(lateConnection);
        }

        await lateConnection.Closing.Task.WaitAsync(_testTimeout);
        Assert.Equal(1, lateConnection.DisposeCount);
        Assert.True(replacement.Connected);
    }

    private sealed class TestConnectionManager : VConnectionManager
    {
        private readonly Func<CancellationToken, Task<IVConnection>> _connect;

        public TestConnectionManager(Func<CancellationToken, Task<IVConnection>> connect, Func<DateTime>? utcNow = null, TimeSpan? connectTimeout = null)
            : base(utcNow ?? (() => DateTime.UtcNow), connectTimeout)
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
        private int _disconnected;

        public TestConnection(Task? finishDisposal = null)
        {
            _finishDisposal = finishDisposal ?? Task.CompletedTask;
        }

        public TaskCompletionSource Closing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int DisposeCount => Volatile.Read(ref _disposeCount);
        public bool Connected => Volatile.Read(ref _disconnected) == 0;
        public IObservable<string> Notifications => throw new NotSupportedException();
        public IAsyncEnumerable<string> AsyncNotifications => throw new NotSupportedException();
        public Task WriteLineAsync(string text, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Disconnect() => Interlocked.Exchange(ref _disconnected, 1);

        public void Dispose()
        {
            Interlocked.Increment(ref _disposeCount);
            Disconnect();
            Closing.TrySetResult();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return new ValueTask(_finishDisposal);
        }
    }
}
