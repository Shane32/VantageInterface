namespace VantageInterface;

public class VControlGet
{
    private readonly VControl _control;

    internal VControlGet(VControl control)
    {
        _control = control;
    }

    public async Task<float> LoadAsync(int vid, CancellationToken cancellationToken = default)
    {
        //retrieve the current level of a specified load
        var ret = await _control.WaitForAsync($"GETLOAD {vid}", $"R:GETLOAD {vid}", cancellationToken).ConfigureAwait(false);
        var (_, percent) = ret.ParseLoad();
        return percent;
    }

    public async Task<LedState> LedAsync(int vid, CancellationToken cancellationToken = default)
    {
        var retStr = await _control.WaitForAsync($"GETLED {vid}", $"R:GETLED {vid}", cancellationToken).ConfigureAwait(false);
        var ret = retStr.ParseLed();
        return ret.State;
    }

    public async Task<int> TaskAsync(int vid, CancellationToken cancellationToken = default)
    {
        var retStr = await _control.WaitForAsync($"GETTASK {vid}", $"R:GETTASK {vid}", cancellationToken).ConfigureAwait(false);
        var ret = retStr.ParseTask();
        return ret.newState;
    }

    public async Task<string> VersionAsync(CancellationToken cancellationToken = default)
    {
        var retStr = await _control.WaitForAsync("VERSION", "R:VERSION", cancellationToken).ConfigureAwait(false);
        return retStr.Split(' ')[1];
    }

    public async Task<float> ThermostatCoolSetpointAsync(int vid, CancellationToken cancellationToken = default)
    {
        var retStr = await _control.WaitForAsync($"GETTHERMTEMP {vid} COOL", "GETTHERMTEMP", cancellationToken).ConfigureAwait(false);
        var parsed = retStr.ParseThermTemp();
        return parsed.Temperature;
    }

    public async Task<float> ThermostatHeatSetpointAsync(int vid, CancellationToken cancellationToken = default)
    {
        var retStr = await _control.WaitForAsync($"GETTHERMTEMP {vid} HEAT", "GETTHERMTEMP", cancellationToken).ConfigureAwait(false);
        var parsed = retStr.ParseThermTemp();
        return parsed.Temperature;
    }

    //=======todo (add parsing, return values, add to monitoring) ===========
    public Task TemperatureAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTEMP {vid}", cancellationToken);
    }

    public Task ThermostatIndoorTemperatureAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} INDOOR", cancellationToken);
    }
    public Task ThermostatOutdoorTemperatureAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} OUTDOOR", cancellationToken);
    }
    public Task ThermostatFanModeAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMFAN {vid}", cancellationToken);
    }

    public Task ThermostatModeAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMOP {vid}", cancellationToken);
    }

    public Task ThermostatNightModeAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMDAY {vid}", cancellationToken);
    }
}
