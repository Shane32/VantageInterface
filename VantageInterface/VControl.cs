using System.Diagnostics;

namespace VantageInterface;

/// <summary>Sends commands and dispatches typed events for a Vantage controller.</summary>
/// <remarks>The caller owns the supplied connection. Keep the control and its connection alive while listening for events, then dispose the control before releasing the connection.</remarks>
public class VControl : IAsyncDisposable
{
    private static readonly TimeSpan _defaultCommandTimeout = TimeSpan.FromSeconds(10);
    private readonly IVConnection _connection;
    private readonly VCommandReplies _commandReplies;
    private readonly VThermostatSubscriptions _thermostatSubscriptions;
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private readonly CancellationToken _lifetime;
    private readonly object _lifetimeLock = new();
    private readonly Task _eventsTask;
    private readonly TimeSpan _commandTimeout;
    private ConcurrentSet<int>? _thermostatVids;
    private bool _lifetimeDisposed;
    private bool _connected => !_lifetime.IsCancellationRequested;

    /// <summary>Gets the commands for running tasks, simulating button actions, and sending raw commands.</summary>
    public VControlExecute Execute { get; }

    /// <summary>Gets the commands for reading or requesting controller and device state.</summary>
    public VControlGet Get { get; }

    /// <summary>Gets the commands for setting device state and variables.</summary>
    public VControlSet Set { get; }

    /// <summary>Occurs when the controller reports a load level or replies to a load read.</summary>
    public event EventHandler<VLoadEventArgs>? OnLoadUpdate;

    /// <summary>Occurs when the controller reports an LED state or replies to an LED read.</summary>
    public event EventHandler<VLedEventArgs>? OnLedUpdate;

    /// <summary>Occurs when the controller reports a task state or replies to a task read.</summary>
    public event EventHandler<VTaskEventArgs>? OnTaskUpdate;

    /// <summary>Occurs when the controller reports a button press or release.</summary>
    public event EventHandler<VButtonEventArgs>? OnButtonUpdate;

    /// <summary>Occurs when the controller reports a temperature or a thermostat setpoint.</summary>
    /// <remarks>Includes live status and command replies. Subscribe to a thermostat VID to receive live updates for that thermostat.</remarks>
    public event EventHandler<VTemperatureSensorEventArgs>? OnTemperatureSensorUpdate;

    /// <summary>Occurs when the control stops receiving events from the controller.</summary>
    public event EventHandler<EventArgs>? OnDisconnected;

    /// <summary>Enables live temperature and setpoint reports for a thermostat on this control.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="cancellationToken">A token to cancel while waiting to start the subscription.</param>
    /// <returns>A task that completes after any required subscription command is sent.</returns>
    /// <remarks>Repeated calls for the same thermostat on this control have no effect. The first control on the TCP connection sends the controller command.</remarks>
    public Task SubscribeToThermostatTemperatureAsync(int vid, CancellationToken cancellationToken = default)
        => SetThermostatTemperatureSubscriptionAsync(vid, subscribe: true, cancellationToken);

    /// <summary>Disables live temperature and setpoint reports for a thermostat on this control.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="cancellationToken">A token to cancel while waiting to start the unsubscription.</param>
    /// <returns>A task that completes after any required unsubscription command is sent.</returns>
    /// <remarks>The TCP connection stays subscribed until the last control unsubscribes or is disposed.</remarks>
    public Task UnsubscribeFromThermostatTemperatureAsync(int vid, CancellationToken cancellationToken = default)
        => SetThermostatTemperatureSubscriptionAsync(vid, subscribe: false, cancellationToken);

    /// <summary>Creates a control and begins listening for events.</summary>
    /// <param name="connection">The connected controller transport owned by the caller.</param>
    /// <exception cref="ArgumentException">The connection is closed.</exception>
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
        var physicalConnection = VConnectionManager.GetPhysicalConnection(connection);
        _commandReplies = VCommandReplies.ForConnection(physicalConnection);
        _thermostatSubscriptions = VThermostatSubscriptions.ForConnection(physicalConnection);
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
            if (Volatile.Read(ref _thermostatVids) is { } thermostatVids)
                await _thermostatSubscriptions.ReleaseAllAsync(thermostatVids).ConfigureAwait(true);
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

    private async Task SetThermostatTemperatureSubscriptionAsync(int vid, bool subscribe, CancellationToken cancellationToken)
    {
        // Publish the owner before checking the lifetime so cleanup can see every admitted operation.
        var thermostatVids = LazyInitializer.EnsureInitialized(ref _thermostatVids, static () => new ConcurrentSet<int>())!;
        if (!_connected)
            throw new ObjectDisposedException(nameof(VControl));

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime);
        try {
            await _thermostatSubscriptions.SetAsync(thermostatVids, vid, subscribe, linked.Token).ConfigureAwait(false);
        } catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested) {
            throw new OperationCanceledException(exception.Message, exception, cancellationToken);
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
            } else if (StartsWith("R:THERMTEMP ") || StartsWith("R:GETTHERMTEMP ")) {
                var (vid, sensor, temp) = ret.ParseThermTemp();
                OnTemperatureSensorUpdate?.Invoke(this, new VTemperatureSensorEventArgs(vid, sensor, temp));
            } else if (StartsWith("S:TEMP ") || StartsWith("R:GETTEMP ")) {
                var (vid, temp) = ret.ParseTemperature();
                OnTemperatureSensorUpdate?.Invoke(this, new VTemperatureSensorEventArgs(vid, TemperatureSensors.Standalone, temp));
            } else if (StartsWith("S:STATUS ") && ret.ParseThermostatTemperatureStatus() is { } update &&
                Volatile.Read(ref _thermostatVids)?.Contains(update.Vid) == true) {
                OnTemperatureSensorUpdate?.Invoke(this, update);
            }
        } catch { }

        bool StartsWith(string value) => ret.StartsWith(value, StringComparison.Ordinal);
    }

    /// <summary>Stops listening for controller events and releases the control's thermostat subscriptions and resources.</summary>
    /// <returns>A task that completes when event listening has stopped and subscriptions have been released.</returns>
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
#pragma warning disable CA1865 // The char overload of EndsWith is unavailable on .NET Standard 2.0.
        if (!commandToWaitFor.EndsWith(" ", StringComparison.Ordinal))
            commandToWaitFor += " ";
#pragma warning restore CA1865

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
