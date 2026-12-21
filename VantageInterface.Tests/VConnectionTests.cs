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
        await using var current = connection.AsyncNotifications.GetAsyncEnumerator(timeout.Token);
        var pending = current.MoveNextAsync().AsTask();

        await peer.GetStream().WriteAsync("S:LOAD 42 50\r\n"u8.ToArray(), timeout.Token);
        Assert.True(await pending.WaitAsync(timeout.Token));
        Assert.Equal("S:LOAD 42 50", current.Current);
        peer.Client.Shutdown(SocketShutdown.Send);

        Assert.False(await current.MoveNextAsync());
        Assert.False(connection.Connected);

        await using var late = connection.AsyncNotifications.GetAsyncEnumerator(timeout.Token);
        Assert.False(await late.MoveNextAsync());
    }

    [Fact]
    public async Task PeerResetReportsFailureToCurrentAndLateSubscribersAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var (client, server) = await ConnectLoopbackAsync(timeout.Token);
        await using var connection = client;
        using var peer = server;
        await using var current = connection.AsyncNotifications.GetAsyncEnumerator(timeout.Token);
        var pending = current.MoveNextAsync().AsTask();

        peer.Client.Close(0);

        var error = await Assert.ThrowsAsync<IOException>(() => pending.WaitAsync(timeout.Token));
        Assert.False(connection.Connected);

        await using var late = connection.AsyncNotifications.GetAsyncEnumerator(timeout.Token);
        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => late.MoveNextAsync().AsTask()));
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

        await connection.DisposeAsync();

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
}
