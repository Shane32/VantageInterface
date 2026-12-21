using System.Runtime.CompilerServices;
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

    internal Task<string> SendAsync(string command, string prefix, CancellationToken cancellationToken)
        => _commands.SendAsync(() => SendCoreAsync(command, prefix, cancellationToken), cancellationToken);

    private async Task<string> SendCoreAsync(string command, string prefix, CancellationToken cancellationToken)
    {
        try {
            var pending = new PendingReply(prefix);
            lock (_gate) {
                _readerTask ??= ReadRepliesAsync();
                if (_disconnected != null)
                    throw _disconnected;

                _pending = pending;
            }

            await _connection.WriteLineAsync(command, cancellationToken).ConfigureAwait(false);
            return await pending.Response.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        } finally {
            lock (_gate)
                _pending = null;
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
                _disconnected = failure ?? new ObjectDisposedException(nameof(IVConnection));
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
}
