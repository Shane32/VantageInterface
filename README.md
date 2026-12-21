# VantageInterface

VantageInterface is an async C# library for communicating with Vantage InFusion controllers over TCP. Use it to read and control loads and receive live status from a .NET application.

## Quick start

Add a project reference to the library. You’ll need a controller that is reachable on TCP port `3001` and a load VID from your Vantage project. [VantageInterface.csproj](VantageInterface/VantageInterface.csproj)

```csharp
using VantageInterface;

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var cancellationToken = timeout.Token;
await using var connection = await VConnection.ConnectAsync("192.168.1.15", cancellationToken);
await using var control = new VControl(connection);

const int loadVid = 219;
var level = await control.Get.LoadAsync(loadVid, cancellationToken);
Console.WriteLine($"Load {loadVid}: {level}%");

await control.Set.LoadAsync(loadVid, 50, seconds: 1.5f, cancellationToken: cancellationToken);
```

Load levels are percentages. `Set.LoadAsync` completes once the command is sent. Use a later read or status update to observe the controller’s reported level.

## Live status

Attach a handler before reading the initial level. `OnLoadUpdate` receives both controller updates and replies to `Get.LoadAsync`.

```csharp
control.OnLoadUpdate += (_, update) =>
{
    if (update.Vid == loadVid)
        Console.WriteLine($"Load {update.Vid}: {update.Percent}%");
};
```

Keep the control and connection alive while listening. Use `OnDisconnected` to detect when the event stream ends.

## Connection manager

Keep one `VConnectionManager` for the lifetime of your application. Each operation acquires its own lease. Leases for the same host string share a TCP connection.

```csharp
using VantageInterface;

await using var manager = new VConnectionManager();
const string host = "192.168.1.15";
Console.WriteLine(await ReadLoadAsync(manager, host, 219, CancellationToken.None));
Console.WriteLine(await ReadLoadAsync(manager, host, 220, CancellationToken.None));

static async Task<float> ReadLoadAsync(
    VConnectionManager manager, string host, int loadVid, CancellationToken cancellationToken)
{
    await using var lease = await manager.AcquireAsync(host, cancellationToken);
    await using var control = new VControl(lease);
    return await control.Get.LoadAsync(loadVid, cancellationToken);
}
```

Keep the lease and `VControl` alive for the duration of a status subscription. The manager checks for idle connections once per minute and closes sockets that have been idle for over 30 seconds with all leases released. Dispose the manager asynchronously at shutdown. [VConnectionManager.cs](VantageInterface/VConnectionManager.cs)

## Explore the API

| Area | Examples | Source |
| --- | --- | --- |
| `control.Get` | Read controller version, keypad LED state, and task state | [VControlGet.cs](VantageInterface/VControlGet.cs) |
| `control.Set` | Set LEDs, variables, blind positions, and thermostat settings | [VControlSet.cs](VantageInterface/VControlSet.cs) |
| `control.Execute` | Run Vantage tasks and simulate keypad button presses | [VControlExecute.cs](VantageInterface/VControlExecute.cs) |
| Typed events | Follow button, LED, task, and temperature updates | [VControl.cs](VantageInterface/VControl.cs) |
| Raw connection | Read protocol lines with `AsyncNotifications` and send commands with `WriteLineAsync` | [IVConnection.cs](VantageInterface/IVConnection.cs) |

## Samples

The repository includes two GraphQL samples. `VantageApi` demonstrates authenticated commands and live WebSocket subscriptions. `VantageServer` demonstrates load queries for controllers listed in configuration. [VantageApi](VantageApi/) · [VantageServer](VantageServer/)
