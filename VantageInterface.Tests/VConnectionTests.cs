using System.Net;
using System.Net.Sockets;
using System.Text;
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

    [Fact]
    public async Task TemperatureReportsAndRepliesRaiseTypedEventsAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var (client, server) = await ConnectLoopbackAsync(timeout.Token);
        await using var connection = client;
        using var peer = server;
        await using var control = new VControl(connection);
        var stream = peer.GetStream();
        using var commands = new StreamReader(stream);
        Assert.Equal("STATUS ALL", await commands.ReadLineAsync(timeout.Token));
        Assert.Equal("ECHO 0 INFUSION", await commands.ReadLineAsync(timeout.Token));

        var updates = new List<(int Vid, TemperatureSensors Sensor, float Value)>();
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        control.OnTemperatureSensorUpdate += (_, args) => updates.Add((args.Vid, args.Sensor, args.Value));
        control.OnDisconnected += (_, _) => disconnected.TrySetResult();

        await control.SubscribeToThermostatTemperatureAsync(747, timeout.Token);
        Assert.Equal("ADDSTATUS 747", await commands.ReadLineAsync(timeout.Token));

        var reports = string.Join("\r\n",
            "S:TEMP 753 26.000",
            "S:STATUS 747 Thermostat.GetCoolSetPoint 26000",
            "S:STATUS 747 Thermostat.GetHeatSetPoint 21500",
            "S:STATUS 747 Thermostat.GetIndoorTemperature 25875",
            "S:STATUS 747 Thermostat.GetOutdoorTemperature -7250",
            "S:STATUS 747 Thermostat.GetFanMode 1",
            "R:THERMTEMP 747 COOL 27.000",
            "R:GETTHERMTEMP 747 HEAT 22.000",
            "R:GETTEMP 753 26.125",
            "");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(reports), timeout.Token);

        await control.UnsubscribeFromThermostatTemperatureAsync(747, timeout.Token);
        Assert.Equal("DELSTATUS 747", await commands.ReadLineAsync(timeout.Token));

        peer.Client.Shutdown(SocketShutdown.Send);
        await disconnected.Task.WaitAsync(timeout.Token);

        (int Vid, TemperatureSensors Sensor, float Value)[] expected = [
            (753, TemperatureSensors.Standalone, 26f),
            (747, TemperatureSensors.Cool, 26f),
            (747, TemperatureSensors.Heat, 21.5f),
            (747, TemperatureSensors.Indoor, 25.875f),
            (747, TemperatureSensors.Outdoor, -7.25f),
            (747, TemperatureSensors.Cool, 27f),
            (747, TemperatureSensors.Heat, 22f),
            (753, TemperatureSensors.Standalone, 26.125f),
        ];
        Assert.Equal(expected, updates);
    }

    [Theory]
    [InlineData(true, "COOL", "HEAT")]
    [InlineData(false, "HEAT", "COOL")]
    public async Task SetpointReadMatchesTheThermostatAndSetpointAsync(bool cooling, string sensor, string otherSensor)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var (client, server) = await ConnectLoopbackAsync(timeout.Token);
        await using var connection = client;
        using var peer = server;
        await using var control = new VControl(connection);
        var stream = peer.GetStream();
        using var commands = new StreamReader(stream);
        Assert.Equal("STATUS ALL", await commands.ReadLineAsync(timeout.Token));
        Assert.Equal("ECHO 0 INFUSION", await commands.ReadLineAsync(timeout.Token));

        var read = cooling
            ? control.Get.ThermostatCoolSetpointAsync(747, timeout.Token)
            : control.Get.ThermostatHeatSetpointAsync(747, timeout.Token);
        Assert.Equal($"GETTHERMTEMP 747 {sensor}", await commands.ReadLineAsync(timeout.Token));

        var replies = $"R:THERMTEMP 99 {sensor} 19.250\r\nR:THERMTEMP 747 {otherSensor} 19.500\r\nR:THERMTEMP 747 {sensor} 24.500\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(replies), timeout.Token);
        Assert.Equal(24.5f, await read.WaitAsync(timeout.Token));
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
