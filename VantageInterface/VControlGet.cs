namespace VantageInterface;

/// <summary>Reads or requests controller and device state.</summary>
public class VControlGet
{
    private readonly VControl _control;

    internal VControlGet(VControl control)
    {
        _control = control;
    }

    /// <summary>Reads the current level of a load.</summary>
    /// <param name="vid">The Vantage ID of the load.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The level as a percentage.</returns>
    public async Task<float> LoadAsync(int vid, CancellationToken cancellationToken = default)
    {
        //retrieve the current level of a specified load
        var ret = await _control.WaitForAsync($"GETLOAD {vid}", $"R:GETLOAD {vid}", cancellationToken).ConfigureAwait(false);
        var (_, percent) = ret.ParseLoad();
        return percent;
    }

    /// <summary>Reads the state of a keypad LED.</summary>
    /// <param name="vid">The Vantage ID of the LED.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The current LED state.</returns>
    public async Task<LedState> LedAsync(int vid, CancellationToken cancellationToken = default)
    {
        var retStr = await _control.WaitForAsync($"GETLED {vid}", $"R:GETLED {vid}", cancellationToken).ConfigureAwait(false);
        var ret = retStr.ParseLed();
        return ret.State;
    }

    /// <summary>Reads the state of a task.</summary>
    /// <param name="vid">The Vantage ID of the task.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The controller-reported task state.</returns>
    public async Task<int> TaskAsync(int vid, CancellationToken cancellationToken = default)
    {
        var retStr = await _control.WaitForAsync($"GETTASK {vid}", $"R:GETTASK {vid}", cancellationToken).ConfigureAwait(false);
        var ret = retStr.ParseTask();
        return ret.newState;
    }

    /// <summary>Reads the controller's version.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The version string reported by the controller.</returns>
    public async Task<string> VersionAsync(CancellationToken cancellationToken = default)
    {
        var retStr = await _control.WaitForAsync("VERSION", "R:VERSION", cancellationToken).ConfigureAwait(false);
        return retStr.Split(' ')[1];
    }

    /// <summary>Requests the thermostat's cooling setpoint and waits for its reply.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The cooling setpoint from the matching reply.</returns>
    public async Task<float> ThermostatCoolSetpointAsync(int vid, CancellationToken cancellationToken = default)
    {
        var retStr = await _control.WaitForAsync($"GETTHERMTEMP {vid} COOL", "GETTHERMTEMP", cancellationToken).ConfigureAwait(false);
        var parsed = retStr.ParseThermTemp();
        return parsed.Temperature;
    }

    /// <summary>Requests the thermostat's heating setpoint and waits for its reply.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The heating setpoint from the matching reply.</returns>
    public async Task<float> ThermostatHeatSetpointAsync(int vid, CancellationToken cancellationToken = default)
    {
        var retStr = await _control.WaitForAsync($"GETTHERMTEMP {vid} HEAT", "GETTHERMTEMP", cancellationToken).ConfigureAwait(false);
        var parsed = retStr.ParseThermTemp();
        return parsed.Temperature;
    }

    //=======todo (add parsing, return values, add to monitoring) ===========
    /// <summary>Requests the current reading of a temperature sensor.</summary>
    /// <param name="vid">The Vantage ID of the sensor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the request is sent.</returns>
    /// <remarks>Read the incoming protocol lines with <see cref="IVConnection.AsyncNotifications"/> to process the reply.</remarks>
    public Task TemperatureAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTEMP {vid}", cancellationToken);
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
