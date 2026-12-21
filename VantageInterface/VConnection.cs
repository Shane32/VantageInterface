using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using Shane32.AsyncResetEvents;

namespace VantageInterface;

/// <summary>
/// Represents a connection to a Vantage processor, capable of sending and receiving lines of text.
/// </summary>
public sealed class VConnection : IVConnection
{
    private readonly TcpClient _client;
    private readonly NetworkStream _networkStream;
    private CancellationTokenSource? _cts = new();
    private readonly CancellationToken _ctsToken;
    private readonly AsyncDelegatePump _delegatePump = new();
    private readonly Task _listenerTask;
    private readonly object _listenersLock = new();
    private ConcurrentSet<IObserver<string>>? _listeners;
    private Exception? _listenerError;

    private VConnection(TcpClient tcpClient, NetworkStream networkStream)
    {
        _ctsToken = _cts.Token;
        _client = tcpClient;
        _networkStream = networkStream;
        _listeners = new();
        _listenerTask = ListenAsync(_listeners);
    }

    /// <summary>
    /// Listens to responses over the TCP connection, and broadcasts each line of text received.
    /// </summary>
    private async Task ListenAsync(ConcurrentSet<IObserver<string>> listeners)
    {
        Exception? error = null;
        try {
            using var reader = new StreamReader(_networkStream, Encoding.UTF8, false, 8192, true);
            while (Connected) {
#if NET7_0_OR_GREATER
                string? line = await reader.ReadLineAsync(_ctsToken).ConfigureAwait(false);
#else
                string? line = await reader.ReadLineAsync().ConfigureAwait(false);
#endif
                if (line == null || !Connected)
                    break;

                foreach (var listener in listeners) {
                    try {
                        listener.OnNext(line);
                    } catch (Exception exception) {
                        Debug.WriteLine(exception);
                    }
                }
            }
        } catch (Exception exception) {
            if (Connected)
                error = exception;
        } finally {
            try {
                Close();
            } finally {
                lock (_listenersLock) {
                    _listenerError = error;
                    _listeners = null;
                }

                foreach (var listener in listeners)
                    NotifyTerminal(listener, error);
            }
        }
    }

    private static void NotifyTerminal(IObserver<string> listener, Exception? error)
    {
        try {
            if (error == null)
                listener.OnCompleted();
            else
                listener.OnError(error);
        } catch (Exception exception) {
            Debug.WriteLine(exception);
        }
    }

    /// <inheritdoc/>
    public bool Connected => Volatile.Read(ref _cts) != null;

    /// <summary>
    /// Opens a TCP connection to a Vantage controller on port 3001 and enables status notifications.
    /// </summary>
    /// <param name="host">The hostname or IP address of the controller.</param>
    /// <param name="cancellationToken">A token that cancels the connection attempt.</param>
    /// <returns>The open connection.</returns>
    public static Task<VConnection> ConnectAsync(string host, CancellationToken cancellationToken)
        => ConnectAsync(host, 3001, cancellationToken);

    internal static async Task<VConnection> ConnectAsync(string host, int port, CancellationToken cancellationToken)
    {
        var client = new TcpClient();
        try {
#if NET5_0_OR_GREATER
            await client.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
#else
            await client.ConnectAsync(host, port).WaitAsync(cancellationToken).ConfigureAwait(false);
#endif
            var bytes = Encoding.ASCII.GetBytes("STATUS ALL\r\nECHO 0 INFUSION\r\n");
            var stream = client.GetStream();
#pragma warning disable CA1835 // The array-based WriteAsync overload supports .NET Standard 2.0.
            await stream.WriteAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false);
#pragma warning restore CA1835

            return new VConnection(client, stream);
        } catch {
            client.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public Task WriteLineAsync(string text, CancellationToken cancellationToken)
    {
        if (!Connected)
            throw new ObjectDisposedException(nameof(VConnection));
        cancellationToken.ThrowIfCancellationRequested();

        var bytes = Encoding.ASCII.GetBytes(text + "\r\n");
        var sendTask = _delegatePump.SendAsync(async () => {
            if (!Connected)
                throw new ObjectDisposedException(nameof(VConnection));
            cancellationToken.ThrowIfCancellationRequested();
#pragma warning disable CA1835 // The array-based WriteAsync overload supports .NET Standard 2.0.
            await _networkStream!.WriteAsync(bytes, 0, bytes.Length, _ctsToken).ConfigureAwait(false);
#pragma warning restore CA1835
            await _networkStream!.FlushAsync(_ctsToken).ConfigureAwait(false);
        }, cancellationToken);

        return sendTask.WaitAsync(cancellationToken);
    }

    private void Close()
    {
        using var cts = Interlocked.Exchange(ref _cts, null);
        if (cts == null)
            return;

        try {
            cts.Cancel();
        } finally {
            _client.Dispose();
        }
    }

    /// <summary>
    /// Disposes of the connection and waits for the receive loop to finish notifying listeners.
    /// </summary>
    /// <returns>A task that completes when the connection has shut down.</returns>
    public ValueTask DisposeAsync()
    {
        Close();
        GC.SuppressFinalize(this);
        return new ValueTask(_listenerTask);
    }

    /// <inheritdoc/>
    public IAsyncEnumerable<string> AsyncNotifications => new NotificationSource(this).ToAsyncEnumerable();

    private Disposer Subscribe(IObserver<string> observer)
    {
        if (observer == null)
            throw new ArgumentNullException(nameof(observer));

        Exception? error;
        lock (_listenersLock) {
            if (_listeners != null) {
                _listeners.Add(observer);
                return new Disposer(this, observer);
            }

            error = _listenerError;
        }

        NotifyTerminal(observer, error);
        return new Disposer(null, observer);
    }

    private sealed class NotificationSource : IObservable<string>
    {
        private readonly VConnection _connection;

        public NotificationSource(VConnection connection) => _connection = connection;

        public IDisposable Subscribe(IObserver<string> observer) => _connection.Subscribe(observer);
    }

    private class Disposer : IDisposable
    {
        private VConnection? _connection;
        private readonly IObserver<string> _observer;

        public Disposer(VConnection? connection, IObserver<string> observer)
        {
            _connection = connection;
            _observer = observer;
        }

        public void Dispose()
        {
            var connection = Interlocked.Exchange(ref _connection, null);
            if (connection == null)
                return;

            lock (connection._listenersLock) {
                connection._listeners?.Remove(_observer);
            }
        }
    }
}
