using System.Diagnostics;

namespace VantageInterface;

/// <summary>
/// Multiplexes connections to the same Vantage host.
/// </summary>
public partial class VConnectionManager : IDisposable, IAsyncDisposable
{
    private static readonly TimeSpan _idleTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _sweepInterval = TimeSpan.FromMinutes(1);
    private readonly Dictionary<string, VConnectionInfo> _connections = new();
    private readonly Dictionary<VConnectionInfo, Task> _retiringConnections = new();
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private readonly Func<DateTime> _utcNow;
    private readonly Task _periodicCheckTask;
    private Task? _shutdownTask;

    /// <summary>
    /// Initializes a new instance.
    /// </summary>
    public VConnectionManager() : this(() => DateTime.UtcNow)
    {
    }

    internal VConnectionManager(Func<DateTime> utcNow)
    {
        _utcNow = utcNow;
        _periodicCheckTask = PeriodicCheckAsync(_cancellationTokenSource.Token);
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
    /// Acquires a connection to the specified host.
    /// Dispose the returned connection when finished to release.
    /// </summary>
    public ValueTask<IVConnection> AcquireAsync(string host, CancellationToken cancellationToken)
    {
        while (true) {
            TaskCompletionSource<IVConnection>? pendingConnection = null;
            ValueTask<IVConnection> lease = default;
            VConnectionInfo info;
            lock (_connections) {
                if (_shutdownTask != null)
                    throw new ObjectDisposedException(nameof(VConnectionManager));

                if (!_connections.TryGetValue(host, out info!)) {
                    // Publish the pending connection before calling the connection factory.
                    pendingConnection = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    info = new VConnectionInfo(host, pendingConnection.Task, _utcNow);
                    lease = info.AcquireAsync();
                    _connections.Add(host, info);
                }
            }

            if (pendingConnection != null) {
                _ = CompleteConnectionAsync(host, pendingConnection, cancellationToken);
                return lease;
            }

            if (!info.IsDisconnected) {
                var existingLease = info.AcquireIfNotDisposedAsync();
                if (existingLease.HasValue)
                    return existingLease.Value;
            }

            _ = RetireConnectionAsync(info);
        }
    }

    private async Task CompleteConnectionAsync(string host, TaskCompletionSource<IVConnection> pendingConnection, CancellationToken cancellationToken)
    {
        try {
            IVConnection connection;
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cancellationTokenSource.Token)) {
                linked.Token.ThrowIfCancellationRequested();
                connection = await CreateNewConnectionAsync(host, linked.Token).ConfigureAwait(false);
            }
            pendingConnection.SetResult(connection);
        } catch (OperationCanceledException ex) {
            pendingConnection.TrySetCanceled(ex.CancellationToken);
        } catch (Exception ex) {
            pendingConnection.SetException(ex);
        }
    }

    /// <summary>
    /// Closes the physical connection used by the lease and lets the next acquisition open a replacement.
    /// A lease from a different manager or an already closed connection has no effect.
    /// </summary>
    public ValueTask InvalidateAsync(IVConnection lease)
    {
        if (lease == null)
            throw new ArgumentNullException(nameof(lease));

        return lease is VConnectionMapper mapper
            ? new ValueTask(RetireConnectionAsync(mapper.Entry))
            : default;
    }

    private Task RetireConnectionAsync(VConnectionInfo entry)
    {
        TaskCompletionSource<bool> completion;
        lock (_connections) {
            if (_retiringConnections.TryGetValue(entry, out var retirement))
                return retirement;

            if (!_connections.TryGetValue(entry.Host, out var current) || current != entry)
                return Task.CompletedTask;

            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            entry.Retire();
            _connections.Remove(entry.Host);
            _retiringConnections.Add(entry, completion.Task);
        }

        _ = CloseRetiredConnectionAsync(entry, completion);
        return completion.Task;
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
    protected virtual async Task<IVConnection> CreateNewConnectionAsync(string host, CancellationToken cancellationToken)
        => await VConnection.ConnectAsync(host, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Maps a virtual connection to a real connection.
    /// Disposing of the virtual connection releases the acquired connection without disposing it.
    /// </summary>
    private class VConnectionMapper : IVConnection
    {
        private readonly IVConnection _vConnection;
        private Action? _disposeAction;

        public VConnectionMapper(IVConnection vConnection, VConnectionInfo entry, Action disposeAction)
        {
            _vConnection = vConnection;
            Entry = entry;
            _disposeAction = disposeAction;
        }

        public VConnectionInfo Entry { get; }

        public bool Connected => _vConnection.Connected;

        public IObservable<string> Notifications => _vConnection.Notifications;

        public IAsyncEnumerable<string> AsyncNotifications => _vConnection.AsyncNotifications;

        public Task WriteLineAsync(string text, CancellationToken cancellationToken) => _vConnection.WriteLineAsync(text, cancellationToken);

        public void Dispose() => Interlocked.Exchange(ref _disposeAction, null)?.Invoke();
    }

    /// <summary>
    /// Releases the unmanaged resources used by the class and optionally releases the managed resources.
    /// </summary>
    /// <param name="disposing">true to release both managed and unmanaged resources; false to release only unmanaged resources.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
            _ = BeginShutdown();
    }

    private Task BeginShutdown()
    {
        TaskCompletionSource<bool> completion;
        VConnectionInfo[] entries;
        Task[] retirements;
        lock (_connections) {
            if (_shutdownTask != null)
                return _shutdownTask;

            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _shutdownTask = completion.Task;
            entries = _connections.Values.ToArray();
            foreach (var entry in entries)
                entry.Retire();
            _connections.Clear();
            retirements = _retiringConnections.Values.ToArray();
        }

        _ = ShutdownAsync(entries, retirements, completion);
        return completion.Task;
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

    /// <inheritdoc cref="IDisposable.Dispose"/>
    public void Dispose()
    {
        // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Cancels pending connections and waits for them and the idle sweep to finish shutting down.
    /// </summary>
    public ValueTask DisposeAsync()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
        return new ValueTask(BeginShutdown());
    }
}
