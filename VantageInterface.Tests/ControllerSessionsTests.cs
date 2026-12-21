using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using VantageApi;
using Xunit;

namespace VantageInterface.Tests;

public sealed class ControllerSessionsTests
{
    [Fact]
    public async Task DemandSharesAControlAndReleasesTheLastLeaseForIdleEvictionAsync()
    {
        var now = DateTime.UtcNow;
        var config = new ConcurrentDictionary<string, FakeConnection>();
        await using var manager = new FakeManager(() => now, (endpoint, _) => {
            var connection = new FakeConnection();
            Assert.True(config.TryAdd(endpoint, connection));
            return Task.FromResult<IVConnection>(connection);
        });
        await using var sessions = CreateSessions(manager);

        await using var first = await sessions.AcquireAsync("192.168.1.2");
        await using var shared = await sessions.AcquireAsync("192.168.1.2");
        await using var other = await sessions.AcquireAsync("192.168.1.3");
        Assert.Same(first.Control, shared.Control);
        Assert.NotSame(first.Control, other.Control);
        Assert.Equal(2, manager.DialCount);

        await first.DisposeAsync();
        now += TimeSpan.FromMinutes(2);
        await manager.SweepIdleConnectionsAsync();
        Assert.True(config["192.168.1.2"].Connected);

        await shared.DisposeAsync();
        Assert.True(config["192.168.1.2"].Connected);
        now += TimeSpan.FromMinutes(2);
        await manager.SweepIdleConnectionsAsync();
        Assert.False(config["192.168.1.2"].Connected);
        Assert.True(config["192.168.1.3"].Connected);
    }

    [Fact]
    public async Task ACancelledWaiterDoesNotCancelAnotherDemandOnThePendingSessionAsync()
    {
        var pending = new TaskCompletionSource<IVConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var manager = new FakeManager(() => DateTime.UtcNow, (_, cancellationToken) => pending.Task.WaitAsync(cancellationToken));
        await using var sessions = CreateSessions(manager);
        using var cancellation = new CancellationTokenSource();

        var cancelled = sessions.AcquireAsync("192.168.1.2", cancellation.Token).AsTask();
        var active = sessions.AcquireAsync("192.168.1.2").AsTask();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        var connection = new FakeConnection();
        pending.SetResult(connection);
        await using var remaining = await active.WaitAsync(TimeSpan.FromSeconds(5));
        await using var shared = await sessions.AcquireAsync("192.168.1.2");
        Assert.Same(remaining.Control, shared.Control);
        Assert.Equal(1, manager.DialCount);
    }

    [Fact]
    public async Task ReleasingTheDisconnectedGenerationKeepsItsReplacementActiveAsync()
    {
        var opened = new ConcurrentQueue<FakeConnection>();
        await using var manager = new FakeManager(() => DateTime.UtcNow, (_, _) => {
            var connection = new FakeConnection();
            opened.Enqueue(connection);
            return Task.FromResult<IVConnection>(connection);
        });
        await using var sessions = CreateSessions(manager);

        await using var old = await sessions.AcquireAsync("192.168.1.2");
        Assert.True(opened.TryDequeue(out var disconnected));
        await disconnected.DisposeAsync();

        await using var replacement = await sessions.AcquireAsync("192.168.1.2");
        Assert.NotSame(old.Control, replacement.Control);
        await old.DisposeAsync();

        await using var another = await sessions.AcquireAsync("192.168.1.2");
        Assert.Same(replacement.Control, another.Control);
        Assert.Equal(2, manager.DialCount);
    }

    [Fact]
    public async Task ShutdownReleasesOutstandingDemandAndRejectsNewAcquisitionsAsync()
    {
        var now = DateTime.UtcNow;
        var connection = new FakeConnection();
        await using var manager = new FakeManager(() => now, (_, _) => Task.FromResult<IVConnection>(connection));
        await using var sessions = CreateSessions(manager);
        await using var lease = await sessions.AcquireAsync("192.168.1.2");

        await sessions.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => sessions.AcquireAsync("192.168.1.2").AsTask());

        now += TimeSpan.FromMinutes(2);
        await manager.SweepIdleConnectionsAsync();
        Assert.False(connection.Connected);
    }

    private static ControllerSessions CreateSessions(VConnectionManager manager) => new(manager, NullLogger<ControllerSessions>.Instance);

    private sealed class FakeManager(Func<DateTime> clock, Func<string, CancellationToken, Task<IVConnection>> open) : VConnectionManager(clock)
    {
        private int _dialCount;

        public int DialCount => Volatile.Read(ref _dialCount);

        protected override Task<IVConnection> CreateNewConnectionAsync(string host, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _dialCount);
            return open(host, cancellationToken);
        }
    }

    private sealed class FakeConnection : IVConnection
    {
        private readonly TaskCompletionSource _disconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Connected => !_disconnected.Task.IsCompleted;
        public IAsyncEnumerable<string> AsyncNotifications => ReadAsync();

        public Task WriteLineAsync(string text, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask DisposeAsync()
        {
            _disconnected.TrySetResult();
            return default;
        }

        private async IAsyncEnumerable<string> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await _disconnected.Task.WaitAsync(cancellationToken);
            yield break;
        }
    }
}
