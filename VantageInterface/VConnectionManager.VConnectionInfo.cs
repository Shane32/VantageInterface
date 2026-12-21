namespace VantageInterface;

public partial class VConnectionManager
{
    private sealed class VConnectionInfo
    {
        private readonly object _gate = new();
        private readonly Task<IVConnection> _connectionTask;
        private readonly Func<DateTime> _utcNow;
        private bool _retired;
        private int _connectionCount;
        private DateTime _lastReleasedUtc;

        public VConnectionInfo(string host, Task<IVConnection> connectionTask, Func<DateTime> utcNow)
        {
            Host = host;
            _connectionTask = connectionTask;
            _utcNow = utcNow;
            _lastReleasedUtc = utcNow();
        }

        public string Host { get; }

        public bool IsDisconnected => _connectionTask.Status == TaskStatus.RanToCompletion && !_connectionTask.Result.Connected;

        public ValueTask<IVConnection> AcquireAsync()
            => AcquireIfNotDisposedAsync() ?? throw new ObjectDisposedException(nameof(VConnectionManager));

        public ValueTask<IVConnection>? AcquireIfNotDisposedAsync()
        {
            lock (_gate) {
                if (_retired)
                    return null;
                _connectionCount++;
            }

            return new(WaitForConnectionAsync());
        }

        private async Task<IVConnection> WaitForConnectionAsync()
        {
            IVConnection connection;
            try {
                connection = await _connectionTask.ConfigureAwait(false);
            } catch {
                lock (_gate) {
                    _connectionCount--;
                    _retired = true;
                }
                throw;
            }

            lock (_gate) {
                if (_retired) {
                    _connectionCount--;
                    throw new ObjectDisposedException(nameof(VConnectionManager));
                }
                return new VConnectionMapper(connection, this, Release);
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
                if (!_retired && (_connectionCount != 0 || _lastReleasedUtc >= idleSince))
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
            IVConnection connection;
            try {
                connection = await _connectionTask.ConfigureAwait(false);
            } catch {
                // Acquisition reports a failed connect to the caller. There is no socket to close.
                return;
            }

            if (connection is IAsyncDisposable asyncDisposable)
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            else
                connection.Dispose();
        }
    }
}
