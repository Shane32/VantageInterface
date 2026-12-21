using System.Net.Sockets;
using System.Threading.Channels;
using GraphQL;
using VantageInterface;

namespace VantageApi;

internal sealed class LoadUpdateStream(
    ControllerSessions sessions, HomeActivity activity, HomeRegistry registry, string subject,
    Guid homeId, string endpoint, IReadOnlySet<int> loads, CancellationToken socketCancellation)
    : IObservable<LoadUpdate>
{
    public IDisposable Subscribe(IObserver<LoadUpdate> observer)
    {
        var operation = new Operation(homeId, loads, socketCancellation);
        operation.Start(sessions, activity, registry, subject, endpoint, observer);
        return operation;
    }

    private sealed class Operation(Guid homeId, IReadOnlySet<int> loads, CancellationToken socketCancellation) : IDisposable
    {
        private const int Capacity = 32;
        private static readonly TimeSpan _retryFloor = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan _retryCeiling = TimeSpan.FromSeconds(5);
        private readonly Channel<LoadUpdate> _updates = Channel.CreateBounded<LoadUpdate>(Capacity);
        private CancellationTokenSource? _cancellation = CancellationTokenSource.CreateLinkedTokenSource(socketCancellation);
        private int _awaitingSend;
        private bool _overflowed;

        public void Start(ControllerSessions sessions, HomeActivity activity, HomeRegistry registry, string subject,
            string endpoint, IObserver<LoadUpdate> observer)
            => _ = RunAsync(sessions, activity, registry, subject, endpoint, observer, _cancellation!.Token);

        private async Task RunAsync(ControllerSessions sessions, HomeActivity activity, HomeRegistry registry, string subject,
            string endpoint, IObserver<LoadUpdate> observer, CancellationToken cancellationToken)
        {
            try {
                await using var homeOperation = activity.Enter(homeId, subscription: true);
                using var active = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, homeOperation.RemovalToken);
                try {
                    // GraphQL resolves the source before subscribing. Removal may have committed between those steps.
                    if (await registry.FindAsync(subject, homeId, active.Token).ConfigureAwait(false) == null)
                        throw new ExecutionError("Home was not found.") { Code = "HOME_NOT_FOUND" };

                    await DeliverAsync(sessions, endpoint, observer, active.Token).ConfigureAwait(false);
                } catch (OperationCanceledException) when (homeOperation.RemovalToken.IsCancellationRequested && !cancellationToken.IsCancellationRequested) {
                    observer.OnCompleted();
                }
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            } catch (Exception exception) {
                observer.OnError(exception);
            } finally {
                Interlocked.Exchange(ref _cancellation, null)?.Dispose();
            }
        }

        private async Task DeliverAsync(ControllerSessions sessions, string endpoint, IObserver<LoadUpdate> observer, CancellationToken cancellationToken)
        {
            using var producerCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var producer = ProduceAsync(sessions, endpoint, producerCancellation.Token);
            try {
                await foreach (var update in _updates.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false)) {
                    cancellationToken.ThrowIfCancellationRequested();
                    observer.OnNext(update);
                }
            } finally {
                await producerCancellation.CancelAsync().ConfigureAwait(false);
                await producer.ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _overflowed))
                observer.OnNext(new LoadUpdate(homeId, null, null, ResubscribeRequired: true));
            observer.OnCompleted();
        }

        private async Task ProduceAsync(ControllerSessions sessions, string endpoint, CancellationToken cancellationToken)
        {
            var retry = _retryFloor;
            var reportedUnavailable = false;
            try {
                while (true) {
                    cancellationToken.ThrowIfCancellationRequested();
                    Generation? generation = null;
                    try {
                        await using var lease = await sessions.AcquireAsync(endpoint, cancellationToken).ConfigureAwait(false);
                        generation = new Generation(this, lease);
                        await generation.ObserveAsync(cancellationToken).ConfigureAwait(false);
                    } catch (Exception exception) when (!cancellationToken.IsCancellationRequested && IsControllerUnavailable(exception)) {
                        // A connection failure is an event for an operation that still has demand.
                    }

                    if (generation?.ReceivedLevel == true) {
                        reportedUnavailable = false;
                        retry = _retryFloor;
                    }
                    if (!reportedUnavailable) {
                        reportedUnavailable = Enqueue(new LoadUpdate(homeId, null, null, ResubscribeRequired: false, ControllerAvailable: false));
                    }

                    await Task.Delay(retry, cancellationToken).ConfigureAwait(false);
                    retry = TimeSpan.FromTicks(Math.Min(retry.Ticks * 2, _retryCeiling.Ticks));
                }
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            } catch (Exception exception) {
                _updates.Writer.TryComplete(exception);
            } finally {
                _updates.Writer.TryComplete();
            }
        }

        private static bool IsControllerUnavailable(Exception exception) => exception is
            IOException or SocketException or TimeoutException or OperationCanceledException or ObjectDisposedException
            or ArgumentException { ParamName: "connection" };

        private bool Enqueue(LoadUpdate update, TaskCompletionSource? snapshotSent = null)
        {
            if (Volatile.Read(ref _overflowed))
                return false;

            if (Interlocked.Increment(ref _awaitingSend) > Capacity) {
                Sent();
                Volatile.Write(ref _overflowed, true);
                _updates.Writer.TryComplete();
                return false;
            }

            Action onSent = snapshotSent == null ? Sent : () => {
                Sent();
                snapshotSent.TrySetResult();
            };
            if (_updates.Writer.TryWrite(update with { OnSent = onSent }))
                return true;

            Sent();
            return false;
        }

        private void Sent() => Interlocked.Decrement(ref _awaitingSend);

        public void Dispose()
        {
            var cancellation = Interlocked.Exchange(ref _cancellation, null);
            if (cancellation != null) {
                using (cancellation)
                    cancellation.Cancel();
            }
        }

        private sealed class Generation(Operation operation, ControllerSessions.Lease lease)
        {
            private readonly object _gate = new();
            private readonly CancellationTokenSource _disconnected = new();
            private SnapshotRead? _snapshotRead;
            private bool _ended;

            public bool ReceivedLevel { get; private set; }

            public async Task ObserveAsync(CancellationToken cancellationToken)
            {
                using var active = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disconnected.Token);
                lease.Control.OnLoadUpdate += Receive;
                lease.Control.OnDisconnected += Disconnected;
                try {
                    if (!lease.Connected)
                        Disconnected(null, EventArgs.Empty);

                    foreach (var loadId in operation.LoadIds) {
                        active.Token.ThrowIfCancellationRequested();
                        var read = new SnapshotRead(loadId);
                        lock (_gate)
                            _snapshotRead = read;

                        // VControl publishes GETLOAD replies through the same callback as unsolicited changes.
                        // Keep the next snapshot read back until this load update has reached the socket.
                        // Drain a sent read so ending this operation cannot invalidate another home's shared connection.
                        await lease.Control.Get.LoadAsync(loadId, _disconnected.Token).ConfigureAwait(false);
                        active.Token.ThrowIfCancellationRequested();
                        await read.Sent.Task.WaitAsync(active.Token).ConfigureAwait(false);
                    }

                    await Task.Delay(Timeout.InfiniteTimeSpan, active.Token).ConfigureAwait(false);
                } catch (OperationCanceledException) when (_disconnected.IsCancellationRequested && !cancellationToken.IsCancellationRequested) {
                } finally {
                    lock (_gate) {
                        _ended = true;
                        _disconnected.Dispose();
                    }
                    lease.Control.OnLoadUpdate -= Receive;
                    lease.Control.OnDisconnected -= Disconnected;
                }
            }

            private void Receive(object? sender, VLoadEventArgs args)
            {
                lock (_gate) {
                    if (_ended || !operation.LoadIds.Contains(args.Vid))
                        return;

                    TaskCompletionSource? snapshotSent = null;
                    if (_snapshotRead is { } read && read.LoadId == args.Vid) {
                        snapshotSent = read.Sent;
                        _snapshotRead = null;
                    }

                    if (operation.Enqueue(new LoadUpdate(operation.HomeId, args.Vid, args.Percent, ResubscribeRequired: false), snapshotSent))
                        ReceivedLevel = true;
                }
            }

            private void Disconnected(object? sender, EventArgs args)
            {
                lock (_gate) {
                    if (_ended)
                        return;

                    _ended = true;
                    _disconnected.Cancel();
                }
            }

            private sealed record SnapshotRead(int LoadId)
            {
                public TaskCompletionSource Sent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        private Guid HomeId => homeId;
        private IReadOnlySet<int> LoadIds => loads;
    }
}
