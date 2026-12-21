using System.Diagnostics;

namespace VantageInterface;

public class VControl : IAsyncDisposable
{
    private static readonly TimeSpan _defaultCommandTimeout = TimeSpan.FromSeconds(10);
    //private variables
    private readonly IVConnection _connection;
    private readonly VCommandReplies _commandReplies;
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private readonly CancellationToken _lifetime;
    private readonly object _lifetimeLock = new();
    private readonly Task _eventsTask;
    private readonly TimeSpan _commandTimeout;
    private bool _lifetimeDisposed;
    private bool _connected => !_lifetime.IsCancellationRequested;

    //properties
    public VControlExecute Execute { get; }
    public VControlGet Get { get; }
    public VControlSet Set { get; }

    //events
    public event EventHandler<VLoadEventArgs>? OnLoadUpdate;
    public event EventHandler<VLedEventArgs>? OnLedUpdate;
    public event EventHandler<VTaskEventArgs>? OnTaskUpdate;
    public event EventHandler<VButtonEventArgs>? OnButtonUpdate;
    public event EventHandler<VTemperatureSensorEventArgs>? OnTemperatureSensorUpdate;
    public event EventHandler<EventArgs>? OnDisconnected;

    /// <summary>
    /// Initializes a new instance.
    /// </summary>
    public VControl(IVConnection connection) : this(connection, _defaultCommandTimeout)
    {
    }

    internal VControl(IVConnection connection, TimeSpan commandTimeout)
    {
        if (!connection.Connected)
            throw new ArgumentException("Connection must be connected.", nameof(connection));
        Execute = new VControlExecute(this);
        Get = new VControlGet(this);
        Set = new VControlSet(this);
        _connection = connection;
        _commandTimeout = commandTimeout;
        _commandReplies = VCommandReplies.ForConnection(VConnectionManager.GetPhysicalConnection(connection));
        _lifetime = _cancellationTokenSource.Token;
        _eventsTask = ListenForEventsAsync();
    }

    private async Task ListenForEventsAsync()
    {
        try {
            // Preserve dispatch on the caller's context for typed events.
            await foreach (var text in _connection.AsyncNotifications.WithCancellation(_lifetime).ConfigureAwait(true))
                OnNext(text);
        } catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) {
        } catch (Exception exception) {
            Debug.WriteLine(exception);
        } finally {
            StopListening();
            try {
                OnDisconnected?.Invoke(this, EventArgs.Empty);
            } catch (Exception exception) {
                Debug.WriteLine(exception);
            }
        }
    }

    private void StopListening()
    {
        lock (_lifetimeLock) {
            if (_connected) {
                try {
                    _cancellationTokenSource.Cancel();
                } catch (AggregateException exception) {
                    Debug.WriteLine(exception);
                }
            }
        }
    }

    internal async Task WriteLineAsync(string str, CancellationToken cancellationToken = default)
    {
        if (!_connected)
            throw new ObjectDisposedException(nameof(VControl));

        if (!cancellationToken.CanBeCanceled) {
            await _connection.WriteLineAsync(str, _lifetime).ConfigureAwait(false);
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime);
        try {
            linked.Token.ThrowIfCancellationRequested();
            await _connection.WriteLineAsync(str, linked.Token).ConfigureAwait(false);
        } catch (OperationCanceledException exception) when (exception.CancellationToken == linked.Token && cancellationToken.IsCancellationRequested) {
            throw new OperationCanceledException(exception.Message, exception, cancellationToken);
        }
    }

    private void OnNext(string ret)
    {
        try {
            Debug.WriteLine($"Got some text: {ret}");
            VEventArgs? eventArgs = null;
            if (StartsWith("S:LOAD ") || StartsWith("R:GETLOAD ")) { //LOAD 123 55.0
                var (vid, percent) = ret.ParseLoad();
                var ev = new VLoadEventArgs(vid, percent);
                OnLoadUpdate?.Invoke(this, ev);
                eventArgs = ev;
            } else if (StartsWith("S:TASK ") || StartsWith("R:GETTASK ")) {
                var (vid, state) = ret.ParseTask();
                var ev = new VTaskEventArgs(vid, state);
                OnTaskUpdate?.Invoke(this, ev);
                eventArgs = ev;
            } else if (StartsWith("S:BTN ")) {
                var (vid, mode) = ret.ParseButton();
                var ev = new VButtonEventArgs(vid, mode);
                OnButtonUpdate?.Invoke(this, ev);
                eventArgs = ev;
            } else if (StartsWith("S:LED ") || StartsWith("R:GETLED ")) {
                var (vid, state) = ret.ParseLed();
                var ev = new VLedEventArgs(vid, state);
                OnLedUpdate?.Invoke(this, ev);
                eventArgs = ev;
            } else if (StartsWith("R:GETTHERMTEMP ")) {
                var (vid, sensor, temp) = ret.ParseThermTemp();
                var ev = new VTemperatureSensorEventArgs(vid, sensor, temp);
                OnTemperatureSensorUpdate?.Invoke(this, ev);
                eventArgs = ev;
            }
        } catch { }

        bool StartsWith(string value) => ret.StartsWith(value, StringComparison.Ordinal);
    }

    public async ValueTask DisposeAsync()
    {
        StopListening();
        await _eventsTask.ConfigureAwait(false);
        lock (_lifetimeLock) {
            if (!_lifetimeDisposed) {
                _lifetimeDisposed = true;
                _cancellationTokenSource.Dispose();
            }
        }
        GC.SuppressFinalize(this);
    }

    internal async Task<string> WaitForAsync(string commandToSend, string commandToWaitFor, CancellationToken cancellationToken = default)
    {
        if (!commandToWaitFor.EndsWith(" ", StringComparison.Ordinal))
            commandToWaitFor += " ";
        if (!_connected)
            throw new ObjectDisposedException(nameof(VControl));

        if (!cancellationToken.CanBeCanceled)
            return await _commandReplies.SendAsync(_connection, commandToSend, commandToWaitFor, _commandTimeout, _lifetime).ConfigureAwait(false);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime);
        try {
            return await _commandReplies.SendAsync(_connection, commandToSend, commandToWaitFor, _commandTimeout, linked.Token).ConfigureAwait(false);
        } catch (OperationCanceledException exception) when (exception.CancellationToken == linked.Token && cancellationToken.IsCancellationRequested) {
            throw new OperationCanceledException(exception.Message, exception, cancellationToken);
        }
    }
}
