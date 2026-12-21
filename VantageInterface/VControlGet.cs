namespace VantageInterface;

public class VControlGet
{
    private readonly VControl _control;

    internal VControlGet(VControl control)
    {
        _control = control;
    }

    public async Task<float> LoadAsync(int vid)
    {
        //retrieve the current level of a specified load
        var ret = await _control.WaitForAsync($"GETLOAD {vid}", $"R:GETLOAD {vid}").ConfigureAwait(false);
        var (_, percent) = ret.ParseLoad();
        return percent;
    }

    public async Task<LedState> LedAsync(int vid)
    {
        var retStr = await _control.WaitForAsync($"GETLED {vid}", $"R:GETLED {vid}").ConfigureAwait(false);
        var ret = retStr.ParseLed();
        return ret.State;
    }

    public async Task<int> TaskAsync(int vid)
    {
        var retStr = await _control.WaitForAsync($"GETTASK {vid}", $"R:GETTASK {vid}").ConfigureAwait(false);
        var ret = retStr.ParseTask();
        return ret.newState;
    }

    public async Task<string> VersionAsync()
    {
        var retStr = await _control.WaitForAsync("VERSION", "R:VERSION").ConfigureAwait(false);
        return retStr.Split(' ')[1];
    }

    public async Task<float> ThermostatCoolSetpointAsync(int vid)
    {
        var retStr = await _control.WaitForAsync($"GETTHERMTEMP {vid} COOL", "GETTHERMTEMP").ConfigureAwait(false);
        var parsed = retStr.ParseThermTemp();
        return parsed.Temperature;
    }

    public async Task<float> ThermostatHeatSetpointAsync(int vid)
    {
        var retStr = await _control.WaitForAsync($"GETTHERMTEMP {vid} HEAT", "GETTHERMTEMP").ConfigureAwait(false);
        var parsed = retStr.ParseThermTemp();
        return parsed.Temperature;
    }

    //=======todo (add parsing, return values, add to monitoring) ===========
    public Task TemperatureAsync(int vid)
    {
        return _control.WriteLineAsync($"GETTEMP {vid}");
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
