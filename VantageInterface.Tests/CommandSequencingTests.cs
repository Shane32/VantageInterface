using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Xunit;

namespace VantageInterface.Tests;

public class CommandSequencingTests
{
    [Fact]
    public async Task IdenticalReadsThroughSeparateLeasesUseSeparateRepliesAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var manager = new FakeConnectionManager();
        await using var firstLease = await manager.AcquireAsync("controller", timeout.Token);
        await using var secondLease = await manager.AcquireAsync("controller", timeout.Token);
        await using var firstControl = new VControl(firstLease);
        await using var secondControl = new VControl(secondLease);
        Assert.NotSame(firstLease, secondLease);
        Assert.Equal(1, manager.ConnectCount);

        var firstRead = firstControl.Get.LoadAsync(42);
        Assert.Equal("GETLOAD 42", await manager.Connection.Writes.ReadAsync(timeout.Token));

        var secondRead = secondControl.Get.LoadAsync(42);
        Assert.False(manager.Connection.Writes.TryPeek(out _));

        manager.Connection.Reply("R:GETLOAD 42 20");
        Assert.Equal(20f, await firstRead.WaitAsync(timeout.Token));
        Assert.Equal("GETLOAD 42", await manager.Connection.Writes.ReadAsync(timeout.Token));
        Assert.False(secondRead.IsCompleted);

        manager.Connection.Reply("R:GETLOAD 42 80");
        Assert.Equal(80f, await secondRead.WaitAsync(timeout.Token));
        Assert.False(manager.Connection.Writes.TryPeek(out _));
    }

    private sealed class FakeConnectionManager : VConnectionManager
    {
        public BroadcastConnection Connection { get; } = new();
        public int ConnectCount { get; private set; }

        protected override Task<IVConnection> CreateNewConnectionAsync(string host, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConnectCount++;
            return Task.FromResult<IVConnection>(Connection);
        }
    }

    private sealed class BroadcastConnection : IVConnection
    {
        private readonly Channel<string> _writes = Channel.CreateUnbounded<string>();
        private readonly List<ChannelWriter<string>> _listeners = new();
        private bool _connected = true;

        public bool Connected => Volatile.Read(ref _connected);
        public IAsyncEnumerable<string> AsyncNotifications => ReadAsync();
        public ChannelReader<string> Writes => _writes.Reader;

        public Task WriteLineAsync(string text, CancellationToken cancellationToken)
            => _writes.Writer.WriteAsync(text, cancellationToken).AsTask();

        public void Reply(string response)
        {
            lock (_listeners) {
                foreach (var listener in _listeners)
                    listener.TryWrite(response);
            }
        }

        public ValueTask DisposeAsync()
        {
            lock (_listeners) {
                Volatile.Write(ref _connected, false);
                foreach (var listener in _listeners)
                    listener.TryComplete();
                _listeners.Clear();
            }

            _writes.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }

        private async IAsyncEnumerable<string> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var notifications = Channel.CreateUnbounded<string>();
            lock (_listeners) {
                if (!Connected)
                    yield break;
                _listeners.Add(notifications.Writer);
            }

            try {
                await foreach (var response in notifications.Reader.ReadAllAsync(cancellationToken))
                    yield return response;
            } finally {
                lock (_listeners)
                    _listeners.Remove(notifications.Writer);
            }
        }
    }
}
