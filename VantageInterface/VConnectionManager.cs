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
        TaskCompletionSource<IVConnection> pendingConnection;
        ValueTask<IVConnection> lease;
        lock (_connections) {
            if (_shutdownTask != null) {
                throw new ObjectDisposedException(nameof(VConnectionManager));
            }
            // look for an existing connection
            if (_connections.TryGetValue(host, out var info)) {
                var ret = info.AcquireIfNotDisposedAsync();
                if (ret.HasValue)
                    return ret.Value;
            }
            // Publish the pending connection before calling the connection factory.
            pendingConnection = new(TaskCreationOptions.RunContinuationsAsynchronously);
            info = new VConnectionInfo(pendingConnection.Task, _utcNow);
            _connections[host] = info;
            lease = info.AcquireAsync();
        }

        _ = CompleteConnectionAsync(host, pendingConnection, cancellationToken);
        return lease;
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

        public VConnectionMapper(IVConnection vConnection, Action disposeAction)
        {
            _vConnection = vConnection;
            _disposeAction = disposeAction;
        }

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
        lock (_connections) {
            if (_shutdownTask != null)
                return _shutdownTask;

            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _shutdownTask = completion.Task;
            entries = _connections.Values.ToArray();
            foreach (var entry in entries)
                entry.Retire();
            _connections.Clear();
        }

        _ = ShutdownAsync(entries, completion);
        return completion.Task;
    }

    private async Task ShutdownAsync(VConnectionInfo[] entries, TaskCompletionSource<bool> completion)
    {
        try {
            try {
                _cancellationTokenSource.Cancel();
            } finally {
                try {
                    await Task.WhenAll(entries.Select(entry => entry.CloseAsync()).Append(_periodicCheckTask)).ConfigureAwait(false);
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
