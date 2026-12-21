using System.Net;
using System.Net.Sockets;
using Xunit;

namespace VantageInterface.Tests;

public class VConnectionTests
{
    [Fact]
    public async Task PeerEofCompletesCurrentAndLateSubscribersAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var (client, server) = await ConnectLoopbackAsync(timeout.Token);
        await using var connection = client;
        using var peer = server;
        var current = new RecordingObserver();
        using var currentSubscription = connection.Notifications.Subscribe(current);

        await peer.GetStream().WriteAsync("S:LOAD 42 50\r\n"u8.ToArray(), timeout.Token);
        Assert.Equal("S:LOAD 42 50", await current.Line.Task.WaitAsync(timeout.Token));
        peer.Client.Shutdown(SocketShutdown.Send);

        Assert.Null(await current.Terminal.Task.WaitAsync(timeout.Token));
        Assert.False(connection.Connected);

        var late = new RecordingObserver();
        using var lateSubscription = connection.Notifications.Subscribe(late);
        Assert.Null(await late.Terminal.Task.WaitAsync(timeout.Token));
        await connection.DisposeAsync();
        Assert.Equal(1, current.TerminalCount);
        Assert.Equal(1, late.TerminalCount);
    }

    [Fact]
    public async Task PeerResetReportsFailureToCurrentAndLateSubscribersAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var (client, server) = await ConnectLoopbackAsync(timeout.Token);
        await using var connection = client;
        using var peer = server;
        var current = new RecordingObserver();
        using var currentSubscription = connection.Notifications.Subscribe(current);

        peer.Client.Close(0);

        var error = await current.Terminal.Task.WaitAsync(timeout.Token);
        Assert.NotNull(error);
        Assert.False(connection.Connected);

        var late = new RecordingObserver();
        using var lateSubscription = connection.Notifications.Subscribe(late);
        Assert.Same(error, await late.Terminal.Task.WaitAsync(timeout.Token));
        await connection.DisposeAsync();
        Assert.Equal(1, current.TerminalCount);
        Assert.Equal(1, late.TerminalCount);
    }

    [Fact]
    public async Task DisposalCompletesPendingAndLateAsyncEnumerationAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var (client, server) = await ConnectLoopbackAsync(timeout.Token);
        await using var connection = client;
        using var peer = server;
        await using var current = connection.AsyncNotifications.GetAsyncEnumerator(timeout.Token);
        var pending = current.MoveNextAsync().AsTask();

        connection.Dispose();

        Assert.False(await pending.WaitAsync(timeout.Token));
        Assert.False(connection.Connected);
        await using var late = connection.AsyncNotifications.GetAsyncEnumerator(timeout.Token);
        Assert.False(await late.MoveNextAsync());
    }

    private static async Task<(VConnection Client, TcpClient Server)> ConnectLoopbackAsync(CancellationToken cancellationToken)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        var connection = await VConnection.ConnectAsync(endpoint.Address.ToString(), endpoint.Port, cancellationToken);
        try {
            return (connection, await listener.AcceptTcpClientAsync(cancellationToken));
        } catch {
            await connection.DisposeAsync();
            throw;
        }
    }

    private sealed class RecordingObserver : IObserver<string>
    {
        public TaskCompletionSource<string> Line { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<Exception?> Terminal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int TerminalCount { get; private set; }

        public void OnNext(string value) => Line.TrySetResult(value);

        public void OnCompleted() => RecordTerminal(null);

        public void OnError(Exception error) => RecordTerminal(error);

        private void RecordTerminal(Exception? error)
        {
            TerminalCount++;
            Terminal.TrySetResult(error);
        }
    }
}
