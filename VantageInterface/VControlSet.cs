namespace VantageInterface;

public class VControlSet
{
    private readonly VControl _control;

    internal VControlSet(VControl control)
    {
        _control = control;
    }

    public Task LoadAsync(int vid, float percent, float seconds = 0, CancellationToken cancellationToken = default)
    {
        if (seconds == 0)
        {
            return _control.WriteLineAsync(FormattableString.Invariant($"LOAD {vid} {percent:0}"), cancellationToken);
        }
        else
        {
            return _control.WriteLineAsync(FormattableString.Invariant($"RAMPLOAD {vid} {percent:0} {seconds:0.0}"), cancellationToken);
        }
    }

    public Task LedAsync(int vid, byte red, byte green, byte blue, byte redBlink, byte greenBlink, byte blueBlink, BlinkRates blinkRate, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"LED {vid} {red} {green} {blue} {redBlink} {greenBlink} {blueBlink} {blinkRate.ToString().ToLower(CultureInfo.InvariantCulture)}", cancellationToken);
    }

    public Task ThermostatCoolSetpointAsync(int vid, float value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"THERMTEMP {vid} COOL {value:0.0}", cancellationToken);
    }

    public Task ThermostatHeatSetpointAsync(int vid, float value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"THERMTEMP {vid} HEAT {value:0.0}", cancellationToken);
    }

    public Task ThermostatFanModeAsync(int vid, bool on, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"THERMFAN {vid} {(on ? "ON" : "AUTO")}", cancellationToken);
    }

    public Task ThermostatModeAsync(int vid, ThermostatModes mode, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"THERMOP {vid} {mode.ToString().ToUpper(CultureInfo.InvariantCulture)}", cancellationToken);
    }

    public Task ThermostatNightModeAsync(int vid, bool value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"THERMDAY {vid} {(value ? "NIGHT" : "DAY")}", cancellationToken);
    }

    public Task VariableAsync(int vid, int value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"VARIABLE {vid} {value}", cancellationToken);
    }

    public Task VariableAsync(int vid, string value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"VARIABLE {vid} \"{value.Replace("\"", "\"\"")}\"", cancellationToken);
    }

    public Task BlindPositionAsync(int vid, int value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"BLIND {vid} POS {value}", cancellationToken);
    }
}
