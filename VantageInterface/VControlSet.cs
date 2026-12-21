namespace VantageInterface;

public class VControlSet
{
    private readonly VControl _control;

    internal VControlSet(VControl control)
    {
        _control = control;
    }

    public Task LoadAsync(int vid, float percent, float seconds = 0)
    {
        if (seconds == 0)
        {
            return _control.WriteLineAsync($"LOAD {vid} {percent:0}");
        }
        else
        {
            return _control.WriteLineAsync($"RAMPLOAD {vid} {percent:0} {seconds:0.0}");
        }
    }

    public Task LedAsync(int vid, byte red, byte green, byte blue, byte redBlink, byte greenBlink, byte blueBlink, BlinkRates blinkRate)
    {
        return _control.WriteLineAsync($"LED {vid} {red} {green} {blue} {redBlink} {greenBlink} {blueBlink} {blinkRate.ToString().ToLower(CultureInfo.InvariantCulture)}");
    }

    public Task ThermostatCoolSetpointAsync(int vid, float value)
    {
        return _control.WriteLineAsync($"THERMTEMP {vid} COOL {value:0.0}");
    }

    public Task ThermostatHeatSetpointAsync(int vid, float value)
    {
        return _control.WriteLineAsync($"THERMTEMP {vid} HEAT {value:0.0}");
    }

    public Task ThermostatFanModeAsync(int vid, bool on)
    {
        return _control.WriteLineAsync($"THERMFAN {vid} {(on ? "ON" : "AUTO")}");
    }

    public Task ThermostatModeAsync(int vid, ThermostatModes mode)
    {
        return _control.WriteLineAsync($"THERMOP {vid} {mode.ToString().ToUpper(CultureInfo.InvariantCulture)}");
    }

    public Task ThermostatNightModeAsync(int vid, bool value)
    {
        return _control.WriteLineAsync($"THERMDAY {vid} {(value ? "NIGHT" : "DAY")}");
    }

    public Task VariableAsync(int vid, int value)
    {
        return _control.WriteLineAsync($"VARIABLE {vid} {value}");
    }

    public Task VariableAsync(int vid, string value)
    {
        return _control.WriteLineAsync($"VARIABLE {vid} \"{value.Replace("\"", "\"\"")}\"");
    }

    public Task BlindPositionAsync(int vid, int value)
    {
        return _control.WriteLineAsync($"BLIND {vid} POS {value}");
    }
}
