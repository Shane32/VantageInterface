namespace VantageInterface;

public class VControlUpdate
{
    private readonly VControl _control;

    internal VControlUpdate(VControl control)
    {
        _control = control;
    }

    public async Task LoadAsync(int vid, CancellationToken cancellationToken = default)
    {
        //request that the current level of a specified load be updated
        await _control.WriteLineAsync($"GETLOAD {vid}", cancellationToken).ConfigureAwait(false);
    }

    public Task LedAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETLED {vid}", cancellationToken);
    }

    public Task TaskAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTASK {vid}", cancellationToken);
    }

    public Task TemperatureAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTEMP {vid}", cancellationToken);
    }

    public Task ThermostatCoolSetpointAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} COOL", cancellationToken);
    }

    public Task ThermostatHeatSetpointAsync(int vid, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"GETTHERMTEMP {vid} HEAT", cancellationToken);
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
