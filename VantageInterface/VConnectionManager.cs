using System.Diagnostics;

namespace VantageInterface;

/// <summary>
/// Shares connections by Vantage host and closes idle connections after their leases are released.
/// </summary>
public partial class VConnectionManager : IAsyncDisposable
{
    private static readonly TimeSpan _idleTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _sweepInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _defaultConnectTimeout = TimeSpan.FromSeconds(10);
    private readonly Dictionary<string, VConnectionInfo> _connections = new();
    private readonly Dictionary<VConnectionInfo, Task> _retiringConnections = new();
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private readonly CancellationToken _shutdownToken;
    private readonly TimeSpan _connectTimeout;
    private readonly Func<DateTime> _utcNow;
    private readonly Task _periodicCheckTask;
    private Task? _shutdownTask;

    /// <summary>
    /// Initializes a connection manager and starts its idle connection checks.
    /// </summary>
    public VConnectionManager() : this(() => DateTime.UtcNow)
    {
    }

    internal VConnectionManager(Func<DateTime> utcNow, TimeSpan? connectTimeout = null)
    {
        _utcNow = utcNow;
        _connectTimeout = connectTimeout ?? _defaultConnectTimeout;
        _shutdownToken = _cancellationTokenSource.Token;
        _periodicCheckTask = PeriodicCheckAsync(_shutdownToken);
    }

    private async Task PeriodicCheckAsync(CancellationToken cancellationToken)
    {
        while (true) {
            try {
                await Task.Delay(_sweepInterval, cancellationToken).ConfigureAwait(false);
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                return;
            }
            await SweepIdleConnectionsAsync().ConfigureAwait(false);
        }
    }

    internal Task SweepIdleConnectionsAsync()
    {
        List<KeyValuePair<string, VConnectionInfo>>? idleConnections = null;
        lock (_connections) {
            var idleSince = _utcNow() - _idleTimeout;
            foreach (var entry in _connections) {
                if (entry.Value.TryRetireIfIdle(idleSince)) {
                    idleConnections ??= new();
                    idleConnections.Add(entry);
                }
            }
            if (idleConnections != null) {
                foreach (var entry in idleConnections)
                    _connections.Remove(entry.Key);
            }
        }

        return idleConnections == null
            ? Task.CompletedTask
            : Task.WhenAll(idleConnections.Select(entry => CloseIdleConnectionAsync(entry.Value)));
    }

    private static async Task CloseIdleConnectionAsync(VConnectionInfo entry)
    {
        try {
            await entry.CloseAsync().ConfigureAwait(false);
        } catch (Exception ex) {
            Trace.TraceError("Failed to close an idle Vantage connection. {0}", ex);
        }
    }

    /// <summary>
    /// Acquires a lease on the shared connection to a controller.
    /// </summary>
    /// <param name="host">The hostname or IP address of the controller.</param>
    /// <param name="cancellationToken">A token that cancels this caller's wait for the lease.</param>
    /// <returns>A connection lease to release with <see cref="IAsyncDisposable.DisposeAsync"/>.</returns>
    /// <remarks>
    /// Cancellation stops only this caller's wait. The shared connection attempt has a ten-second deadline.
    /// </remarks>
    public ValueTask<IVConnection> AcquireAsync(string host, CancellationToken cancellationToken)
    {
        while (true) {
            var startConnection = false;
            ValueTask<IVConnection> lease = default;
            VConnectionInfo info;
            lock (_connections) {
                if (_shutdownTask != null)
                    throw new ObjectDisposedException(nameof(VConnectionManager));

                if (cancellationToken.IsCancellationRequested)
                    return new ValueTask<IVConnection>(Task.FromCanceled<IVConnection>(cancellationToken));

                if (!_connections.TryGetValue(host, out info!)) {
                    // Publish the pending connection before calling the connection factory.
                    info = new VConnectionInfo(this, host, _utcNow);
                    lease = info.AcquireAsync(cancellationToken);
                    _connections.Add(host, info);
                    startConnection = true;
                }
            }

            if (startConnection) {
                _ = info.ConnectAsync(CreateNewConnectionAsync, _connectTimeout, _shutdownToken);
                return lease;
            }

            if (!info.IsUnavailable) {
                var existingLease = info.AcquireIfNotDisposedAsync(cancellationToken);
                if (existingLease.HasValue)
                    return existingLease.Value;
            }

            _ = RetireConnectionAsync(info);
        }
    }

    /// <summary>
    /// Closes the physical connection used by the lease and lets the next acquisition open a replacement.
    /// A lease from a different manager or an already closed connection has no effect.
    /// </summary>
    /// <param name="lease">The lease that identifies the connection to close.</param>
    /// <returns>A task that completes when the connection has closed.</returns>
    public ValueTask InvalidateAsync(IVConnection lease)
    {
        if (lease == null)
            throw new ArgumentNullException(nameof(lease));

        return lease is VConnectionMapper mapper
            ? new ValueTask(RetireConnectionAsync(mapper.Entry))
            : default;
    }

    /// <summary>
    /// Closes the current connection for the endpoint when it has no active or pending leases.
    /// </summary>
    /// <param name="endpoint">The hostname or IP address used when acquiring the connection.</param>
    /// <returns>A task that completes when the endpoint's idle connection has closed, if present.</returns>
    public ValueTask CloseIdleAsync(string endpoint)
    {
        if (endpoint == null)
            throw new ArgumentNullException(nameof(endpoint));

        VConnectionInfo entry;
        TaskCompletionSource<bool> completion;
        lock (_connections) {
            if (!_connections.TryGetValue(endpoint, out entry!) || !entry.TryRetireIfUnused())
                return default;

            completion = ReserveRetirement(entry);
        }

        _ = CloseRetiredConnectionAsync(entry, completion);
        return new ValueTask(completion.Task);
    }

    private Task RetireConnectionAsync(VConnectionInfo entry)
    {
        TaskCompletionSource<bool> completion;
        lock (_connections) {
            if (_retiringConnections.TryGetValue(entry, out var retirement))
                return retirement;

            if (!_connections.TryGetValue(entry.Host, out var current) || current != entry)
                return Task.CompletedTask;

            entry.Retire();
            completion = ReserveRetirement(entry);
        }

        _ = CloseRetiredConnectionAsync(entry, completion);
        return completion.Task;
    }

    // The caller owns the connection table lock and has retired this entry.
    private TaskCompletionSource<bool> ReserveRetirement(VConnectionInfo entry)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _connections.Remove(entry.Host);
        _retiringConnections.Add(entry, completion.Task);
        return completion;
    }

    private async Task CloseRetiredConnectionAsync(VConnectionInfo entry, TaskCompletionSource<bool> completion)
    {
        try {
            await entry.CloseAsync().ConfigureAwait(false);
            completion.SetResult(true);
        } catch (Exception ex) {
            // Acquisition also initiates retirement without awaiting it. Report failures there too.
            completion.SetException(ex);
            _ = completion.Task.Exception;
            Trace.TraceError("Failed to close a retired Vantage connection. {0}", ex);
        } finally {
            lock (_connections)
                _retiringConnections.Remove(entry);
        }
    }

    /// <summary>
    /// Creates a new connection to the specified host.
    /// </summary>
    /// <param name="host">The hostname or IP address of the controller.</param>
    /// <param name="cancellationToken">A token that cancels the connection attempt.</param>
    /// <returns>The open connection.</returns>
    /// <remarks>The cancellation token covers the manager's deadline and shutdown.</remarks>
    protected virtual async Task<IVConnection> CreateNewConnectionAsync(string host, CancellationToken cancellationToken)
        => await VConnection.ConnectAsync(host, cancellationToken).ConfigureAwait(false);

    internal static IVConnection GetPhysicalConnection(IVConnection connection)
        => connection is VConnectionMapper mapper ? mapper.Connection : connection;

    internal static ValueTask InvalidateConnectionAsync(IVConnection connection)
        => connection is VConnectionMapper mapper ? new ValueTask(mapper.Entry.InvalidateAsync()) : connection.DisposeAsync();

    /// <summary>
    /// Maps a virtual connection to a real connection.
    /// Disposing of the virtual connection releases its lease.
    /// </summary>
    private class VConnectionMapper : IVConnection
    {
        private Action? _disposeAction;

        public VConnectionMapper(IVConnection vConnection, VConnectionInfo entry, Action disposeAction)
        {
            Connection = vConnection;
            Entry = entry;
            _disposeAction = disposeAction;
        }

        public VConnectionInfo Entry { get; }

        public bool Connected => Connection.Connected;

        public IVConnection Connection { get; }

        public IAsyncEnumerable<string> AsyncNotifications => Connection.AsyncNotifications;

        public Task WriteLineAsync(string text, CancellationToken cancellationToken) => Connection.WriteLineAsync(text, cancellationToken);

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref _disposeAction, null)?.Invoke();
            return default;
        }
    }

    /// <summary>
    /// Cancels pending connections and waits for them and the idle sweep to finish shutting down.
    /// </summary>
    /// <returns>A task that completes when the manager has shut down and closed its connections.</returns>
    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        TaskCompletionSource<bool> completion;
        VConnectionInfo[] entries;
        Task[] retirements;
        lock (_connections) {
            if (_shutdownTask != null)
                return new ValueTask(_shutdownTask);

            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _shutdownTask = completion.Task;
            entries = _connections.Values.ToArray();
            foreach (var entry in entries)
                entry.Retire();
            _connections.Clear();
            retirements = _retiringConnections.Values.ToArray();
        }

        _ = ShutdownAsync(entries, retirements, completion);
        return new ValueTask(completion.Task);
    }

    private async Task ShutdownAsync(VConnectionInfo[] entries, Task[] retirements, TaskCompletionSource<bool> completion)
    {
        try {
            try {
                _cancellationTokenSource.Cancel();
            } finally {
                try {
                    var closures = entries.Select(entry => entry.CloseAsync()).Concat(retirements).Append(_periodicCheckTask);
                    await Task.WhenAll(closures).ConfigureAwait(false);
                } finally {
                    _cancellationTokenSource.Dispose();
                }
            }
            completion.SetResult(true);
        } catch (Exception ex) {
            completion.SetException(ex);
        }
    }
}
