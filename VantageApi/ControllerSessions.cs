using VantageInterface;

namespace VantageApi;

public sealed partial class ControllerSessions(VConnectionManager connections, ILogger<ControllerSessions> logger) : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _sessions = new(StringComparer.Ordinal);
    private readonly HashSet<Entry> _generations = [];
    private Task? _shutdown;

    public async ValueTask<Lease> AcquireAsync(string endpoint, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(endpoint);

        while (true) {
            cancellationToken.ThrowIfCancellationRequested();
            Entry entry;
            bool startOpening = false;
            bool closing;
            lock (_gate) {
                ObjectDisposedException.ThrowIf(_shutdown != null, this);
                if (!_sessions.TryGetValue(endpoint, out entry!) || (!entry.Closing && entry.IsUnavailable)) {
                    entry = new Entry(endpoint);
                    _sessions[endpoint] = entry;
                    _generations.Add(entry);
                    startOpening = true;
                }

                closing = entry.Closing;
                if (!closing)
                    entry.Demand++;
            }

            if (closing) {
                // A reusable socket may still have the previous VControl's listeners attached.
                await entry.Closed.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (startOpening)
                _ = OpenAsync(entry);

            try {
                var session = await entry.Opened.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                lock (_gate)
                    ObjectDisposedException.ThrowIf(_shutdown != null, this);

                if (!session.Connection.Connected)
                    throw new IOException("The controller disconnected while opening its session.");

                return new Lease(session.Control, session.Connection, () => ReleaseAsync(entry));
            } catch {
                // Cancellation only releases this caller's demand. Cleanup is tracked by the service.
                _ = ReleaseAsync(entry).AsTask();
                throw;
            }
        }
    }

    private async Task OpenAsync(Entry entry)
    {
        try {
            var connection = await connections.AcquireAsync(entry.Endpoint, entry.OpenCancellation.Token).ConfigureAwait(false);
            try {
                entry.Opened.SetResult(new Session(connection, new VControl(connection)));
            } catch {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        } catch (OperationCanceledException exception) {
            entry.Opened.SetCanceled(exception.CancellationToken);
        } catch (Exception exception) {
            entry.Opened.SetException(exception);
        }
    }

    private ValueTask ReleaseAsync(Entry entry)
    {
        bool startClosing;
        lock (_gate) {
            entry.Demand--;
            if (entry.Demand != 0)
                return default;

            startClosing = !entry.Closing;
            entry.Closing = true;
        }

        if (startClosing)
            _ = CloseAsync(entry);

        return new ValueTask(entry.Closed.Task);
    }

    private async Task CloseAsync(Entry entry)
    {
        try {
            try {
                await entry.OpenCancellation.CancelAsync().ConfigureAwait(false);
            } catch (Exception exception) {
                LogPendingCancellationFailure(logger, entry.Endpoint, exception);
            }

            var session = await entry.Opened.Task.ConfigureAwait(false);
            await using var connection = session.Connection;
            await session.Control.DisposeAsync().ConfigureAwait(false);
        } catch (Exception exception) when (entry.Opened.Task.IsCompletedSuccessfully) {
            LogReleaseFailure(logger, entry.Endpoint, exception);
        } catch (Exception) {
            // The failed acquisition was reported to its waiting callers.
        } finally {
            entry.OpenCancellation.Dispose();
            lock (_gate) {
                if (_sessions.TryGetValue(entry.Endpoint, out var current) && ReferenceEquals(current, entry))
                    _sessions.Remove(entry.Endpoint);
                _generations.Remove(entry);
            }
            entry.Closed.SetResult();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to cancel a pending controller session for {Endpoint}.")]
    private static partial void LogPendingCancellationFailure(ILogger logger, string endpoint, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to release a controller session for {Endpoint}.")]
    private static partial void LogReleaseFailure(ILogger logger, string endpoint, Exception exception);

    public ValueTask DisposeAsync()
    {
        Entry[] toClose;
        Task shutdown;
        lock (_gate) {
            if (_shutdown != null)
                return new ValueTask(_shutdown);

            toClose = _generations.Where(entry => !entry.Closing).ToArray();
            foreach (var entry in toClose)
                entry.Closing = true;

            shutdown = Task.WhenAll(_generations.Select(entry => entry.Closed.Task));
            _shutdown = shutdown;
        }

        foreach (var entry in toClose)
            _ = CloseAsync(entry);

        return new ValueTask(shutdown);
    }

    public sealed class Lease : IAsyncDisposable
    {
        private Func<ValueTask>? _release;

        internal Lease(VControl control, IVConnection connection, Func<ValueTask> release)
        {
            Control = control;
            Connection = connection;
            _release = release;
        }

        public VControl Control { get; }
        private IVConnection Connection { get; }
        internal bool Connected => Connection.Connected;

        public ValueTask DisposeAsync() => Interlocked.Exchange(ref _release, null)?.Invoke() ?? default;
    }

    private sealed class Entry(string endpoint)
    {
        public string Endpoint { get; } = endpoint;
        public CancellationTokenSource OpenCancellation { get; } = new();
        public TaskCompletionSource<Session> Opened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Demand { get; set; }
        public bool Closing { get; set; }
        public bool IsUnavailable => Opened.Task.IsCompleted && (!Opened.Task.IsCompletedSuccessfully || !Opened.Task.Result.Connection.Connected);
    }

    private sealed record Session(IVConnection Connection, VControl Control);
}
