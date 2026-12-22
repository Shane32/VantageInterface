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

### Temperature updates

`VConnection.ConnectAsync` sends `STATUS ALL`, which includes `S:TEMP` reports for temperature sensor VIDs. `OnTemperatureSensorUpdate` delivers these reports with `Sensor` set to `TemperatureSensors.Standalone`. A thermostat's temperature sensors and setpoints can also have their own sensor VIDs.

To receive live updates identified by the thermostat VID, subscribe on the control that handles them. Attach the handler before subscribing or requesting initial values.

```csharp
const int thermostatVid = 123; // Use the thermostat VID from your project.
control.OnTemperatureSensorUpdate += (_, update) =>
{
    if (update.Vid == thermostatVid && update.Sensor != TemperatureSensors.Standalone)
        Console.WriteLine($"Thermostat {update.Vid} {update.Sensor}: {update.Value} °C");
};

await control.SubscribeToThermostatTemperatureAsync(thermostatVid, cancellationToken);
await control.Get.ThermostatIndoorTemperatureAsync(thermostatVid, cancellationToken);
```

The event reports indoor and outdoor temperatures, heating and cooling setpoints, and temperature command replies in degrees Celsius. Command replies can repeat a value. Use `Get` to request an initial reading.

Each `VControl` owns its thermostat subscriptions. The first control that subscribes to a VID on a shared TCP connection sends `ADDSTATUS <vid>`. `UnsubscribeFromThermostatTemperatureAsync` or disposal stops live thermostat reports for that control, and `DELSTATUS <vid>` is sent when the last control releases that VID. Standalone sensor reports and command replies remain available to controls on the connection. Raw status commands bypass this subscription tracking. Resubscribe when you open a new connection. [VControl.cs](VantageInterface/VControl.cs)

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

## Read, control, and monitor

| Vantage object | Read or request | Set or execute | Live feedback |
| --- | --- | --- | --- |
| Lighting loads | Current level | Set or ramp the level | `OnLoadUpdate` |
| Keypad LEDs | LED state | Set steady and blinking RGB colors and blink rate | `OnLedUpdate` |
| Keypad buttons | — | Simulate a press, release, or both | `OnButtonUpdate` |
| Tasks | Task state | Execute a task command | `OnTaskUpdate` |
| Thermostats | Request heat and cool setpoints, indoor and outdoor temperatures, and fan, operating, and day/night modes | Set heat and cool setpoints and fan, operating, and day/night modes | `OnTemperatureSensorUpdate` with `SubscribeToThermostatTemperatureAsync` |
| Temperature sensors | Request the current temperature | — | `OnTemperatureSensorUpdate` |
| Variables | — | Set an integer or string value | — |
| Blinds | — | Set the position | — |
| Controller | Controller version | — | — |

Load, LED, task, and temperature events also fire on read replies. Browse the typed API by entry point. [`Get`](VantageInterface/VControlGet.cs) · [`Set`](VantageInterface/VControlSet.cs) · [`Execute`](VantageInterface/VControlExecute.cs) · [Events](VantageInterface/VControl.cs)

For raw protocol access, read incoming lines with `AsyncNotifications` and send commands with `WriteLineAsync`. [IVConnection.cs](VantageInterface/IVConnection.cs)

## Samples

The repository includes two GraphQL samples. `VantageApi` demonstrates authenticated commands and live WebSocket subscriptions. `VantageServer` demonstrates load queries for controllers listed in configuration. [VantageApi](VantageApi/) · [VantageServer](VantageServer/)
