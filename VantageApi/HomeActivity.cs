using GraphQL;

namespace VantageApi;

public sealed partial class HomeActivity(ILogger<HomeActivity> logger)
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, Entry> _homes = [];

    public Operation Enter(Guid homeId, bool subscription = false)
    {
        lock (_gate) {
            var entry = GetOrCreateEntry(homeId);
            if (entry.Drain != null)
                throw HomeNotFound();

            var removalToken = subscription ? (entry.Subscriptions ??= new()).Token : default;
            entry.Count++;
            return new Operation(() => Leave(homeId, entry), removalToken);
        }
    }

    public Removal BeginRemoval(Guid homeId)
    {
        lock (_gate) {
            var entry = GetOrCreateEntry(homeId);
            if (entry.Drain != null)
                throw HomeNotFound();

            var drain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            entry.Drain = drain;
            if (entry.Count == 0)
                drain.SetResult();

            var subscriptions = entry.Subscriptions;
            return new Removal(() => CancelAndDrainAsync(subscriptions, drain.Task), () => EndRemoval(homeId, entry));
        }
    }

    private Entry GetOrCreateEntry(Guid homeId)
    {
        if (!_homes.TryGetValue(homeId, out var entry)) {
            entry = new Entry();
            _homes.Add(homeId, entry);
        }
        return entry;
    }

    private static ExecutionError HomeNotFound() => new("Home was not found.") { Code = "HOME_NOT_FOUND" };

    private async Task CancelAndDrainAsync(CancellationTokenSource? subscriptions, Task drained)
    {
        if (subscriptions != null) {
            try {
                await subscriptions.CancelAsync().ConfigureAwait(false);
            } catch (AggregateException exception) {
                LogSubscriptionCancellationFailure(logger, exception);
            }
        }
        await drained.ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A home subscription cancellation callback failed.")]
    private static partial void LogSubscriptionCancellationFailure(ILogger logger, Exception exception);

    private void Leave(Guid homeId, Entry entry)
    {
        CancellationTokenSource? subscriptions = null;
        lock (_gate) {
            if (--entry.Count == 0) {
                if (entry.Drain != null) {
                    entry.Drain.SetResult();
                } else {
                    _homes.Remove(homeId);
                    subscriptions = entry.Subscriptions;
                }
            }
        }
        subscriptions?.Dispose();
    }

    private void EndRemoval(Guid homeId, Entry entry)
    {
        CancellationTokenSource? subscriptions = null;
        lock (_gate) {
            entry.Drain = null;
            if (entry.Count == 0) {
                _homes.Remove(homeId);
                subscriptions = entry.Subscriptions;
            }
        }
        subscriptions?.Dispose();
    }

    private sealed class Entry
    {
        public int Count { get; set; }
        public CancellationTokenSource? Subscriptions { get; set; }
        public TaskCompletionSource? Drain { get; set; }
    }

    public sealed class Operation : IAsyncDisposable
    {
        private Action? _leave;

        internal Operation(Action leave, CancellationToken removalToken)
        {
            RemovalToken = removalToken;
            _leave = leave;
        }

        public CancellationToken RemovalToken { get; }

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref _leave, null)?.Invoke();
            return ValueTask.CompletedTask;
        }
    }

    public sealed class Removal : IAsyncDisposable
    {
        private readonly object _gate = new();
        private readonly Func<Task> _cancelAndDrain;
        private Action? _end;
        private Task? _completion;

        internal Removal(Func<Task> cancelAndDrain, Action end)
        {
            _cancelAndDrain = cancelAndDrain;
            _end = end;
        }

        public Task CancelSubscriptionsAndDrainAsync()
        {
            TaskCompletionSource completion;
            lock (_gate) {
                ObjectDisposedException.ThrowIf(_end == null, this);
                if (_completion != null)
                    return _completion;

                completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _completion = completion.Task;
            }

            _ = CompleteAsync(completion);
            return completion.Task;
        }

        private async Task CompleteAsync(TaskCompletionSource completion)
        {
            try {
                await _cancelAndDrain().ConfigureAwait(false);
                completion.SetResult();
            } catch (Exception exception) {
                completion.SetException(exception);
            }
        }

        public async ValueTask DisposeAsync()
        {
            Action? endRemoval;
            Task? completion;
            lock (_gate) {
                endRemoval = _end;
                _end = null;
                completion = _completion;
            }

            if (endRemoval == null)
                return;

            try {
                if (completion != null)
                    await completion.ConfigureAwait(false);
            } finally {
                endRemoval();
            }
        }
    }
}
