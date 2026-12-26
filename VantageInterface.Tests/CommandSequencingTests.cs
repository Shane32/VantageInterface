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

    [Fact]
    public async Task ThermostatSubscriptionIsSharedByControlsOnTheSameConnectionAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var manager = new FakeConnectionManager();
        await using var firstLease = await manager.AcquireAsync("controller", timeout.Token);
        await using var secondLease = await manager.AcquireAsync("controller", timeout.Token);
        await using var firstControl = new VControl(firstLease);
        await using var secondControl = new VControl(secondLease);

        var firstUpdates = new List<VTemperatureSensorEventArgs>();
        var firstCaughtUp = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondUpdate = new TaskCompletionSource<VTemperatureSensorEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        firstControl.OnTemperatureSensorUpdate += (_, update) => firstUpdates.Add(update);
        firstControl.OnLoadUpdate += (_, _) => firstCaughtUp.TrySetResult();
        secondControl.OnTemperatureSensorUpdate += (_, update) => secondUpdate.TrySetResult(update);

        await firstControl.SubscribeToThermostatTemperatureAsync(747, timeout.Token);
        Assert.Equal("ADDSTATUS 747", await manager.Connection.Writes.ReadAsync(timeout.Token));

        await firstControl.SubscribeToThermostatTemperatureAsync(747, timeout.Token);
        await secondControl.SubscribeToThermostatTemperatureAsync(747, timeout.Token);
        Assert.False(manager.Connection.Writes.TryPeek(out _));

        await firstControl.UnsubscribeFromThermostatTemperatureAsync(747, timeout.Token);
        await firstControl.UnsubscribeFromThermostatTemperatureAsync(747, timeout.Token);
        Assert.False(manager.Connection.Writes.TryPeek(out _));

        manager.Connection.Reply("S:STATUS 747 Thermostat.GetCoolSetPoint 26000");
        manager.Connection.Reply("R:THERMTEMP 747 COOL 26.500");
        manager.Connection.Reply("S:LOAD 42 50");
        await firstCaughtUp.Task.WaitAsync(timeout.Token);
        Assert.Equal(26.5f, Assert.Single(firstUpdates).Value);
        var update = await secondUpdate.Task.WaitAsync(timeout.Token);
        Assert.Equal(747, update.Vid);
        Assert.Equal(TemperatureSensors.Cool, update.Sensor);
        Assert.Equal(26f, update.Value);

        await secondControl.UnsubscribeFromThermostatTemperatureAsync(747, timeout.Token);
        Assert.Equal("DELSTATUS 747", await manager.Connection.Writes.ReadAsync(timeout.Token));

        await secondControl.UnsubscribeFromThermostatTemperatureAsync(747, timeout.Token);
        Assert.False(manager.Connection.Writes.TryPeek(out _));
        Assert.Equal(1, manager.ConnectCount);
    }

    [Fact]
    public async Task DisposingControlsReleasesTheirThermostatSubscriptionsAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var manager = new FakeConnectionManager();
        await using var firstLease = await manager.AcquireAsync("controller", timeout.Token);
        await using var secondLease = await manager.AcquireAsync("controller", timeout.Token);
        await using var firstControl = new VControl(firstLease);
        await using var secondControl = new VControl(secondLease);

        await firstControl.SubscribeToThermostatTemperatureAsync(747, timeout.Token);
        Assert.Equal("ADDSTATUS 747", await manager.Connection.Writes.ReadAsync(timeout.Token));
        await secondControl.SubscribeToThermostatTemperatureAsync(747, timeout.Token);

        await firstControl.DisposeAsync();
        Assert.False(manager.Connection.Writes.TryPeek(out _));

        await secondControl.DisposeAsync();
        Assert.Equal("DELSTATUS 747", await manager.Connection.Writes.ReadAsync(timeout.Token));
        Assert.False(manager.Connection.Writes.TryPeek(out _));
        Assert.True(manager.Connection.Connected);
    }

    [Fact]
    public async Task FailedFinalThermostatUnsubscribeCanBeRetriedAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var failWrite = false;
        var physical = new BroadcastConnection(finishWrite: _ => failWrite
            ? Task.FromException(new IOException("The write failed."))
            : Task.CompletedTask);
        await using var manager = new FakeConnectionManager(physical);
        await using var lease = await manager.AcquireAsync("controller", timeout.Token);
        await using var control = new VControl(lease);

        await control.SubscribeToThermostatTemperatureAsync(747, timeout.Token);
        Assert.Equal("ADDSTATUS 747", await physical.Writes.ReadAsync(timeout.Token));

        failWrite = true;
        await Assert.ThrowsAsync<IOException>(() => control.UnsubscribeFromThermostatTemperatureAsync(747, timeout.Token));
        Assert.Equal("DELSTATUS 747", await physical.Writes.ReadAsync(timeout.Token));

        failWrite = false;
        await control.UnsubscribeFromThermostatTemperatureAsync(747, timeout.Token);
        Assert.Equal("DELSTATUS 747", await physical.Writes.ReadAsync(timeout.Token));
        Assert.False(physical.Writes.TryPeek(out _));
    }

    [Fact]
    public async Task CancellingWhileQueuedDoesNotWriteOrRetireConnectionAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var callerCancellation = new CancellationTokenSource();
        await using var manager = new FakeConnectionManager();
        await using var lease = await manager.AcquireAsync("controller", timeout.Token);
        await using var control = new VControl(lease);
        var physical = manager.Connection;
        var firstRead = control.Get.LoadAsync(42);
        Assert.Equal("GETLOAD 42", await physical.Writes.ReadAsync(timeout.Token));

        var cancelledRead = control.Get.LoadAsync(99, callerCancellation.Token);
        callerCancellation.Cancel();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledRead.WaitAsync(timeout.Token));
        Assert.Equal(callerCancellation.Token, error.CancellationToken);
        Assert.True(physical.Connected);
        Assert.False(physical.Writes.TryPeek(out _));

        physical.Reply("R:GETLOAD 42 20");
        Assert.Equal(20f, await firstRead.WaitAsync(timeout.Token));
        var nextRead = control.Get.LoadAsync(42);
        Assert.Equal("GETLOAD 42", await physical.Writes.ReadAsync(timeout.Token));
        physical.Reply("R:GETLOAD 42 80");
        Assert.Equal(80f, await nextRead.WaitAsync(timeout.Token));
        Assert.Equal(1, manager.ConnectCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandDeadlineRetiresConnectionWhileWaitingDuringSendOrReplyAsync(bool blockWrite)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var finishWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var physical = new BroadcastConnection(finishWrite: blockWrite ? _ => finishWrite.Task : null);
        await using var manager = new FakeConnectionManager(physical);
        await using var lease = await manager.AcquireAsync("controller", timeout.Token);
        await using var control = new VControl(lease, TimeSpan.FromMilliseconds(200));

        try {
            var read = control.Get.LoadAsync(42);
            Assert.Equal("GETLOAD 42", await physical.Writes.ReadAsync(timeout.Token));
            await Assert.ThrowsAsync<TimeoutException>(() => read.WaitAsync(timeout.Token));
            Assert.False(physical.Connected);
        } finally {
            finishWrite.TrySetResult();
        }

        await using var replacementLease = await manager.AcquireAsync("controller", timeout.Token);
        await using var replacement = new VControl(replacementLease);
        var next = replacement.Get.LoadAsync(42);
        Assert.Equal("GETLOAD 42", await manager.Connection.Writes.ReadAsync(timeout.Token));
        physical.Reply("R:GETLOAD 42 10");
        Assert.False(next.IsCompleted);
        manager.Connection.Reply("R:GETLOAD 42 75");
        Assert.Equal(75f, await next.WaitAsync(timeout.Token));
        Assert.Equal(2, manager.ConnectCount);
    }

    [Fact]
    public async Task PostWriteCancellationEvictsOnlyOldGenerationBeforeItsCloseFinishesAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var callerCancellation = new CancellationTokenSource();
        var finishClose = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var physical = new BroadcastConnection(finishClose: finishClose.Task);
        await using var manager = new FakeConnectionManager(physical);
        await using var lease = await manager.AcquireAsync("controller", timeout.Token);
        await using var control = new VControl(lease);
        var interrupted = control.Get.LoadAsync(42, callerCancellation.Token);

        try {
            Assert.Equal("GETLOAD 42", await physical.Writes.ReadAsync(timeout.Token));
            callerCancellation.Cancel();
            await physical.Closing.Task.WaitAsync(timeout.Token);
            Assert.True(physical.Connected);

            await using var replacementLease = await manager.AcquireAsync("controller", timeout.Token);
            await using var replacement = new VControl(replacementLease);
            var nextRead = replacement.Get.LoadAsync(42);
            Assert.Equal("GETLOAD 42", await manager.Connection.Writes.ReadAsync(timeout.Token));

            physical.Reply("R:GETLOAD 42 10");
            Assert.False(nextRead.IsCompleted);
            manager.Connection.Reply("R:GETLOAD 42 95");
            Assert.Equal(95f, await nextRead.WaitAsync(timeout.Token));
        } finally {
            finishClose.TrySetResult();
        }

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => interrupted.WaitAsync(timeout.Token));
        Assert.Equal(callerCancellation.Token, error.CancellationToken);
        Assert.False(physical.Connected);
        Assert.True(manager.Connection.Connected);
        Assert.Equal(2, manager.ConnectCount);
    }

    [Fact]
    public async Task TransportCancellationKeepsItsOwnCancellationTokenAsync()
    {
        using var transportCancellation = new CancellationTokenSource();
        transportCancellation.Cancel();
        var physical = new BroadcastConnection(finishWrite: _ => Task.FromCanceled(transportCancellation.Token));
        await using var control = new VControl(physical);

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => control.Get.LoadAsync(42));

        Assert.Equal(transportCancellation.Token, error.CancellationToken);
        Assert.False(physical.Connected);
    }

    private sealed class FakeConnectionManager : VConnectionManager
    {
        public FakeConnectionManager(BroadcastConnection? connection = null) => Connection = connection ?? new();

        public BroadcastConnection Connection { get; private set; }
        public int ConnectCount { get; private set; }

        protected override Task<IVConnection> CreateNewConnectionAsync(string host, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++ConnectCount > 1)
                Connection = new();
            return Task.FromResult<IVConnection>(Connection);
        }
    }

    private sealed class BroadcastConnection : IVConnection
    {
        private readonly Channel<string> _writes = Channel.CreateUnbounded<string>();
        private readonly List<ChannelWriter<string>> _listeners = new();
        private readonly Func<CancellationToken, Task>? _finishWrite;
        private readonly Task? _finishClose;
        private bool _connected = true;

        public BroadcastConnection(Func<CancellationToken, Task>? finishWrite = null, Task? finishClose = null)
        {
            _finishWrite = finishWrite;
            _finishClose = finishClose;
        }

        public bool Connected => Volatile.Read(ref _connected);
        public IAsyncEnumerable<string> AsyncNotifications => ReadAsync();
        public ChannelReader<string> Writes => _writes.Reader;
        public TaskCompletionSource Closing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task WriteLineAsync(string text, CancellationToken cancellationToken)
        {
            await _writes.Writer.WriteAsync(text, cancellationToken);
            if (_finishWrite != null)
                await _finishWrite(cancellationToken);
        }

        public void Reply(string response)
        {
            lock (_listeners) {
                foreach (var listener in _listeners)
                    listener.TryWrite(response);
            }
        }

        public async ValueTask DisposeAsync()
        {
            Closing.TrySetResult();
            if (_finishClose != null)
                await _finishClose;

            lock (_listeners) {
                Volatile.Write(ref _connected, false);
                foreach (var listener in _listeners)
                    listener.TryComplete();
                _listeners.Clear();
            }

            _writes.Writer.TryComplete();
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
