using System.Threading.Channels;
using VantageInterface;

namespace VantageApi;

internal sealed class LoadUpdateStream(
    ControllerSessions sessions, Guid homeId, string endpoint, IReadOnlySet<int> loads, CancellationToken socketCancellation)
    : IObservable<LoadUpdate>
{
    public IDisposable Subscribe(IObserver<LoadUpdate> observer)
    {
        var operation = new Operation(homeId, loads, socketCancellation);
        operation.Start(sessions, endpoint, observer);
        return operation;
    }

    private sealed class Operation(Guid homeId, IReadOnlySet<int> loads, CancellationToken socketCancellation) : IDisposable
    {
        private const int Capacity = 32;
        private readonly Channel<LoadUpdate> _updates = Channel.CreateBounded<LoadUpdate>(Capacity);
        private CancellationTokenSource? _cancellation = CancellationTokenSource.CreateLinkedTokenSource(socketCancellation);
        private int _awaitingSend;
        private bool _overflowed;

        public void Start(ControllerSessions sessions, string endpoint, IObserver<LoadUpdate> observer)
            => _ = RunAsync(sessions, endpoint, observer, _cancellation!.Token);

        private async Task RunAsync(ControllerSessions sessions, string endpoint, IObserver<LoadUpdate> observer, CancellationToken cancellationToken)
        {
            try {
                await using (var lease = await sessions.AcquireAsync(endpoint, cancellationToken).ConfigureAwait(false)) {
                    lease.Control.OnLoadUpdate += Receive;
                    lease.Control.OnDisconnected += Disconnected;
                    if (!lease.Connected)
                        _updates.Writer.TryComplete();

                    try {
                        await foreach (var update in _updates.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false)) {
                            cancellationToken.ThrowIfCancellationRequested();
                            observer.OnNext(update);
                        }
                    } finally {
                        lease.Control.OnLoadUpdate -= Receive;
                        lease.Control.OnDisconnected -= Disconnected;
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (Volatile.Read(ref _overflowed))
                    observer.OnNext(new LoadUpdate(homeId, null, null, ResubscribeRequired: true));
                observer.OnCompleted();
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            } catch (Exception exception) {
                observer.OnError(exception);
            } finally {
                Interlocked.Exchange(ref _cancellation, null)?.Dispose();
            }
        }

        private void Receive(object? sender, VLoadEventArgs args)
        {
            if (Volatile.Read(ref _overflowed) || !loads.Contains(args.Vid))
                return;

            if (Interlocked.Increment(ref _awaitingSend) > Capacity) {
                Sent();
                Volatile.Write(ref _overflowed, true);
                _updates.Writer.TryComplete();
                return;
            }

            if (!_updates.Writer.TryWrite(new LoadUpdate(homeId, args.Vid, args.Percent, ResubscribeRequired: false) { OnSent = Sent }))
                Sent();
        }

        private void Disconnected(object? sender, EventArgs args) => _updates.Writer.TryComplete();

        private void Sent() => Interlocked.Decrement(ref _awaitingSend);

        public void Dispose()
        {
            var cancellation = Interlocked.Exchange(ref _cancellation, null);
            if (cancellation != null) {
                using (cancellation)
                    cancellation.Cancel();
            }
        }
    }
}
