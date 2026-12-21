namespace VantageInterface;

public partial class VConnectionManager
{
    private sealed class VConnectionInfo
    {
        private readonly object _gate = new();
        private readonly TaskCompletionSource<IVConnection> _connection = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _connectFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly VConnectionManager _manager;
        private readonly Func<DateTime> _utcNow;
        private bool _retired;
        private int _connectionCount;
        private DateTime _lastReleasedUtc;

        public VConnectionInfo(VConnectionManager manager, string host, Func<DateTime> utcNow)
        {
            _manager = manager;
            Host = host;
            _utcNow = utcNow;
            _lastReleasedUtc = utcNow();
        }

        public string Host { get; }

        public Task InvalidateAsync() => _manager.RetireConnectionAsync(this);

        private bool ConnectFailed => _connection.Task.IsFaulted || _connection.Task.IsCanceled;

        public bool IsUnavailable => ConnectFailed || (_connection.Task.Status == TaskStatus.RanToCompletion && !_connection.Task.Result.Connected);

        public async Task ConnectAsync(Func<string, CancellationToken, Task<IVConnection>> createConnectionAsync, TimeSpan timeout, CancellationToken shutdownToken)
        {
            try {
                using var deadline = new CancellationTokenSource(timeout);
                using var connectionCancellation = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken, deadline.Token);
                Task<IVConnection>? attempt = null;
                try {
                    connectionCancellation.Token.ThrowIfCancellationRequested();
                    attempt = createConnectionAsync(Host, connectionCancellation.Token);
                    var connection = await attempt.WaitAsync(deadline.Token).ConfigureAwait(false);
                    deadline.Token.ThrowIfCancellationRequested();
                    _connection.SetResult(connection);
                } catch (OperationCanceledException ex) when (deadline.IsCancellationRequested) {
                    if (shutdownToken.IsCancellationRequested)
                        _connection.TrySetCanceled(shutdownToken);
                    else
                        _connection.SetException(new TimeoutException("Timed out connecting to the Vantage controller.", ex));

                    // The visible attempt has ended, but an override can return a socket after cancellation.
                    if (attempt != null)
                        await CloseConnectionAsync(attempt).ConfigureAwait(false);
                }
            } catch (OperationCanceledException ex) {
                if (!_connection.TrySetCanceled(ex.CancellationToken))
                    _connectFinished.TrySetException(ex);
            } catch (Exception ex) {
                if (!_connection.TrySetException(ex))
                    _connectFinished.TrySetException(ex);
            } finally {
                _connectFinished.TrySetResult(true);
            }
        }

        public ValueTask<IVConnection> AcquireAsync(CancellationToken cancellationToken)
            => AcquireIfNotDisposedAsync(cancellationToken) ?? throw new ObjectDisposedException(nameof(VConnectionManager));

        public ValueTask<IVConnection>? AcquireIfNotDisposedAsync(CancellationToken cancellationToken)
        {
            lock (_gate) {
                if (_retired || ConnectFailed)
                    return null;
                _connectionCount++;
            }

            return new(WaitForConnectionAsync(cancellationToken));
        }

        private async Task<IVConnection> WaitForConnectionAsync(CancellationToken cancellationToken)
        {
            try {
                var connection = await _connection.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                lock (_gate) {
                    if (_retired)
                        throw new ObjectDisposedException(nameof(VConnectionManager));
                    return new VConnectionMapper(connection, this, Release);
                }
            } catch {
                Release();
                throw;
            }
        }

        private void Release()
        {
            lock (_gate) {
                _connectionCount--;
                _lastReleasedUtc = _utcNow();
            }
        }

        public bool TryRetireIfIdle(DateTime idleSince)
        {
            lock (_gate) {
                if (!_retired && !ConnectFailed && (_connectionCount != 0 || _lastReleasedUtc >= idleSince))
                    return false;

                _retired = true;
                return true;
            }
        }

        public bool TryRetireIfUnused()
        {
            lock (_gate) {
                if (_retired || _connectionCount != 0)
                    return false;

                _retired = true;
                return true;
            }
        }

        public void Retire()
        {
            lock (_gate)
                _retired = true;
        }

        public async Task CloseAsync()
        {
            try {
                await _connectFinished.Task.ConfigureAwait(false);
            } finally {
                await CloseConnectionAsync(_connection.Task).ConfigureAwait(false);
            }
        }

        private static async Task CloseConnectionAsync(Task<IVConnection> connectionTask)
        {
            IVConnection connection;
            try {
                connection = await connectionTask.ConfigureAwait(false);
            } catch {
                // Acquisition reports a failed connect to the caller. There is no socket to close.
                return;
            }

            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
