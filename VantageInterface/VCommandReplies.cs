using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Shane32.AsyncResetEvents;

namespace VantageInterface;

internal sealed class VCommandReplies
{
    private static readonly ConditionalWeakTable<IVConnection, VCommandReplies> _sessions = new();
    private readonly IVConnection _connection;
    private readonly AsyncDelegatePump _commands = new();
    private readonly object _gate = new();
    private Task? _readerTask;
    private PendingReply? _pending;
    private Exception? _disconnected;

    private VCommandReplies(IVConnection connection) => _connection = connection;

    internal static VCommandReplies ForConnection(IVConnection connection)
        => _sessions.GetValue(connection, static physical => new VCommandReplies(physical));

    internal async Task<string> SendAsync(IVConnection lease, string command, string prefix, TimeSpan timeout, CancellationToken cancellationToken)
    {
        OperationCanceledException? activeCancellation = null;
        try {
            return await _commands.SendAsync(async () => {
                try {
                    return await SendCoreAsync(lease, command, prefix, timeout, cancellationToken).ConfigureAwait(false);
                } catch (OperationCanceledException exception) {
                    activeCancellation = exception;
                    throw;
                }
            }, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            // The pump's cancelled task does not carry the delegate or queue cancellation token.
            if (activeCancellation != null)
                ExceptionDispatchInfo.Capture(activeCancellation).Throw();
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
    }

    private async Task<string> SendCoreAsync(IVConnection lease, string command, string prefix, TimeSpan timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = new CancellationTokenSource(timeout);
        using var operation = new CancellationTokenSource();
        var cancellationCause = (int)CancellationCause.None;
        using var callerRegistration = cancellationToken.Register(() => Cancel(CancellationCause.Caller));
        using var deadlineRegistration = deadline.Token.Register(() => Cancel(CancellationCause.Deadline));
        var pending = new PendingReply(prefix);
        lock (_gate) {
            _readerTask ??= ReadRepliesAsync();
            if (_disconnected != null)
                throw _disconnected;

            _pending = pending;
        }

        var writeStarted = false;
        Task? write = null;
        try {
            operation.Token.ThrowIfCancellationRequested();
            writeStarted = true;
            write = _connection.WriteLineAsync(command, operation.Token);
            await write.WaitAsync(operation.Token).ConfigureAwait(false);
            return await pending.Response.Task.WaitAsync(operation.Token).ConfigureAwait(false);
        } catch (Exception exception) {
            var operationCancelled = exception is OperationCanceledException cancelled && cancelled.CancellationToken == operation.Token;
            var cause = operationCancelled ? (CancellationCause)Volatile.Read(ref cancellationCause) : CancellationCause.None;

            if (writeStarted) {
                lock (_gate) {
                    _disconnected ??= new ObjectDisposedException(nameof(IVConnection), "A command may still receive a reply on this connection.");
                    _pending = null;
                }
                if (write != null && write.Status != TaskStatus.RanToCompletion)
                    _ = ObserveWriteAsync(write);
                try {
                    await VConnectionManager.InvalidateConnectionAsync(lease).ConfigureAwait(false);
                } catch (Exception closeException) {
                    Debug.WriteLine(closeException);
                }
            }

            if (cause == CancellationCause.Deadline)
                throw new TimeoutException("Timed out waiting for the Vantage controller command to complete.", exception);
            if (cause == CancellationCause.Caller)
                throw new OperationCanceledException(exception.Message, exception, cancellationToken);
            throw;
        } finally {
            lock (_gate) {
                _pending = null;
                _ = pending.Response.Task.Exception;
            }
        }

        void Cancel(CancellationCause cause)
        {
            if (Interlocked.CompareExchange(ref cancellationCause, (int)cause, (int)CancellationCause.None) == (int)CancellationCause.None)
                operation.Cancel();
        }
    }

    private static async Task ObserveWriteAsync(Task write)
    {
        try {
            await write.ConfigureAwait(false);
        } catch (Exception exception) {
            Debug.WriteLine(exception);
        }
    }

    private async Task ReadRepliesAsync()
    {
        Exception? failure = null;
        try {
            await foreach (var line in _connection.AsyncNotifications.ConfigureAwait(false)) {
                lock (_gate) {
                    if (_pending != null && line.StartsWith(_pending.Prefix, StringComparison.Ordinal))
                        _pending.Response.TrySetResult(line);
                }
            }
        } catch (Exception exception) {
            failure = exception;
        } finally {
            lock (_gate) {
                _disconnected ??= failure ?? new ObjectDisposedException(nameof(IVConnection));
                _pending?.Response.TrySetException(_disconnected);
            }
        }
    }

    private sealed class PendingReply
    {
        public PendingReply(string prefix) => Prefix = prefix;

        public string Prefix { get; }
        public TaskCompletionSource<string> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private enum CancellationCause
    {
        None,
        Caller,
        Deadline,
    }
}
