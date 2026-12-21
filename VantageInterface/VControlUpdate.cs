namespace VantageInterface;

/// <summary>Requests a controller state update and returns once the request is sent.</summary>
public class VControlUpdate
{
    private readonly VControl _control;

    internal VControlUpdate(VControl control)
    {
        _control = control;
    }

    /// <summary>Requests the current level of a load.</summary>
    /// <param name="vid">The Vantage ID of the load.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Handle <see cref="VControl.OnLoadUpdate"/> to receive the level.</remarks>
    public async Task LoadAsync(int vid, CancellationToken cancellationToken = default)
    {
        //request that the current level of a specified load be updated
        await _control.WriteLineAsync($"GETLOAD {vid}", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Requests the state of a keypad LED.</summary>
    /// <param name="vid">The Vantage ID of the LED.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Handle <see cref="VControl.OnLedUpdate"/> to receive the state.</remarks>
    public Task LedAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETLED {vid}", cancellationToken);
    }

    /// <summary>Requests the state of a task.</summary>
    /// <param name="vid">The Vantage ID of the task.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Handle <see cref="VControl.OnTaskUpdate"/> to receive the state.</remarks>
    public Task TaskAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTASK {vid}", cancellationToken);
    }

    /// <summary>Requests the current reading of a temperature sensor.</summary>
    /// <param name="vid">The Vantage ID of the sensor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Read the incoming protocol lines with <see cref="IVConnection.AsyncNotifications"/> to process the reply.</remarks>
    public Task TemperatureAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTEMP {vid}", cancellationToken);
    }

    /// <summary>Requests the thermostat's cooling setpoint.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Handle <see cref="VControl.OnTemperatureSensorUpdate"/> to receive the reading.</remarks>
    public Task ThermostatCoolSetpointAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} COOL", cancellationToken);
    }

    /// <summary>Requests the thermostat's heating setpoint.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Handle <see cref="VControl.OnTemperatureSensorUpdate"/> to receive the reading.</remarks>
    public Task ThermostatHeatSetpointAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} HEAT", cancellationToken);
    }
    /// <summary>Requests the thermostat's indoor temperature.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Handle <see cref="VControl.OnTemperatureSensorUpdate"/> to receive the reading.</remarks>
    public Task ThermostatIndoorTemperatureAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} INDOOR", cancellationToken);
    }
    /// <summary>Requests the thermostat's outdoor temperature.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Handle <see cref="VControl.OnTemperatureSensorUpdate"/> to receive the reading.</remarks>
    public Task ThermostatOutdoorTemperatureAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} OUTDOOR", cancellationToken);
    }
    /// <summary>Requests the thermostat's fan mode.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Read the incoming protocol lines with <see cref="IVConnection.AsyncNotifications"/> to process the reply.</remarks>
    public Task ThermostatFanModeAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMFAN {vid}", cancellationToken);
    }

    /// <summary>Requests the thermostat's operating mode.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Read the incoming protocol lines with <see cref="IVConnection.AsyncNotifications"/> to process the reply.</remarks>
    public Task ThermostatModeAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMOP {vid}", cancellationToken);
    }

    /// <summary>Requests the thermostat's day or night mode.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Read the incoming protocol lines with <see cref="IVConnection.AsyncNotifications"/> to process the reply.</remarks>
    public Task ThermostatNightModeAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMDAY {vid}", cancellationToken);
    }
}
