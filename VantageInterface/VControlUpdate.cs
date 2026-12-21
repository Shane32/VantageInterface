namespace VantageInterface;

public class VControlUpdate
{
    private readonly VControl _control;

    internal VControlUpdate(VControl control)
    {
        _control = control;
    }

    public async Task LoadAsync(int vid)
    {
        //request that the current level of a specified load be updated
        await _control.WriteLineAsync($"GETLOAD {vid}").ConfigureAwait(false);
    }

    public Task LedAsync(int vid)
    {
        return _control.WriteLineAsync($"GETLED {vid}");
    }

    public Task TaskAsync(int vid)
    {
        return _control.WriteLineAsync($"GETTASK {vid}");
    }

    public Task TemperatureAsync(int vid)
    {
        return _control.WriteLineAsync($"GETTEMP {vid}");
    }

    public Task ThermostatCoolSetpointAsync(int vid)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} COOL");
    }

    public Task ThermostatHeatSetpointAsync(int vid)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} HEAT");
    }
    public Task ThermostatIndoorTemperatureAsync(int vid)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} INDOOR");
    }
    public Task ThermostatOutdoorTemperatureAsync(int vid)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} OUTDOOR");
    }
    public Task ThermostatFanModeAsync(int vid)
    {
        return _control.WriteLineAsync($"GETTHERMFAN {vid}");
    }

    public Task ThermostatModeAsync(int vid)
    {
        return _control.WriteLineAsync($"GETTHERMOP {vid}");
    }

    public Task ThermostatNightModeAsync(int vid)
    {
        return _control.WriteLineAsync($"GETTHERMDAY {vid}");
    }
}
