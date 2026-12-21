using System.Diagnostics;

namespace VantageInterface;

public class VControl : IAsyncDisposable
{
    //private variables
    private readonly IVConnection _connection;
    private event Action<string?>? _gotText;
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private readonly CancellationToken _lifetime;
    private readonly object _lifetimeLock = new();
    private readonly Task _eventsTask;
    private readonly Task _responsesTask;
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
    public VControl(IVConnection connection)
    {
        if (!connection.Connected)
            throw new ArgumentException("Connection must be connected.", nameof(connection));
        Execute = new VControlExecute(this);
        Get = new VControlGet(this);
        Set = new VControlSet(this);
        _connection = connection;
        _lifetime = _cancellationTokenSource.Token;
        _eventsTask = ListenForEventsAsync();
        _responsesTask = ListenForResponsesAsync();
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

    private async Task ListenForResponsesAsync()
    {
        try {
            await foreach (var text in _connection.AsyncNotifications.WithCancellation(_lifetime).ConfigureAwait(false))
                _gotText?.Invoke(text);
        } catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) {
        } catch (Exception exception) {
            Debug.WriteLine(exception);
        } finally {
            StopListening();
            _gotText?.Invoke(null);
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

    internal Task WriteLineAsync(string str, CancellationToken cancellationToken = default)
    {
        return _connection.WriteLineAsync(str, cancellationToken);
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
        await Task.WhenAll(_eventsTask, _responsesTask).ConfigureAwait(false);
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
        var taskCompletionSource = new TaskCompletionSource<string>();

        void task(string? command)
        {
            if (command == null) {
                _gotText -= task;
                //run the callback on a separate thread
                Task.Run(() => {
                    //assuming that another thread has awaited taskCompletionSource.Task,
                    //  this will run the completion function synchronously
                    taskCompletionSource.SetException(new ObjectDisposedException(nameof(VControl)));
                }, default);
            } else {
                if (command.StartsWith(commandToWaitFor, StringComparison.Ordinal)) {
                    _gotText -= task;
                    //run the callback on a separate thread
                    Task.Run(() => {
                        //assuming that another thread has awaited taskCompletionSource.Task,
                        //  this will run that function synchronously
                        taskCompletionSource.SetResult(command);
                    }, default);
                }
            }
        }

        _gotText += task;
        if (!_connected) {
            _gotText -= task;
            throw new ObjectDisposedException(nameof(VControl));
        }
        await WriteLineAsync(commandToSend, cancellationToken).ConfigureAwait(false);
        return await taskCompletionSource.Task.ConfigureAwait(false);
    }
}
