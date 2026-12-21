namespace VantageInterface;

/// <summary>Sets the state of loads, LEDs, thermostats, variables, and blinds.</summary>
public class VControlSet
{
    private readonly VControl _control;

    internal VControlSet(VControl control)
    {
        _control = control;
    }

    /// <summary>Sets a load level immediately or ramps to it over a specified duration.</summary>
    /// <param name="vid">The Vantage ID of the load.</param>
    /// <param name="percent">The target level as a percentage.</param>
    /// <param name="seconds">The ramp duration in seconds. Use zero for an immediate change.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public Task LoadAsync(int vid, float percent, float seconds = 0, CancellationToken cancellationToken = default)
    {
        if (seconds == 0) {
            return _control.WriteLineAsync(FormattableString.Invariant($"LOAD {vid} {percent:0}"), cancellationToken);
        } else {
            return _control.WriteLineAsync(FormattableString.Invariant($"RAMPLOAD {vid} {percent:0} {seconds:0.0}"), cancellationToken);
        }
    }

    /// <summary>Sets a keypad LED's steady color, blinking color, and blink rate.</summary>
    /// <param name="vid">The Vantage ID of the LED.</param>
    /// <param name="red">The red component of the steady color.</param>
    /// <param name="green">The green component of the steady color.</param>
    /// <param name="blue">The blue component of the steady color.</param>
    /// <param name="redBlink">The red component of the blinking color.</param>
    /// <param name="greenBlink">The green component of the blinking color.</param>
    /// <param name="blueBlink">The blue component of the blinking color.</param>
    /// <param name="blinkRate">The requested blink rate.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public Task LedAsync(int vid, byte red, byte green, byte blue, byte redBlink, byte greenBlink, byte blueBlink, BlinkRates blinkRate, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"LED {vid} {red} {green} {blue} {redBlink} {greenBlink} {blueBlink} {blinkRate.ToString().ToLower(CultureInfo.InvariantCulture)}", cancellationToken);
    }

    /// <summary>Sets a thermostat's cooling setpoint.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="value">The target cooling setpoint.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public Task ThermostatCoolSetpointAsync(int vid, float value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"THERMTEMP {vid} COOL {value:0.0}", cancellationToken);
    }

    /// <summary>Sets a thermostat's heating setpoint.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="value">The target heating setpoint.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public Task ThermostatHeatSetpointAsync(int vid, float value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"THERMTEMP {vid} HEAT {value:0.0}", cancellationToken);
    }

    /// <summary>Sets a thermostat's fan mode.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="on">Use <see langword="true"/> to turn the fan on or <see langword="false"/> to use automatic mode.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public Task ThermostatFanModeAsync(int vid, bool on, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"THERMFAN {vid} {(on ? "ON" : "AUTO")}", cancellationToken);
    }

    /// <summary>Sets a thermostat's operating mode.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="mode">The requested operating mode.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public Task ThermostatModeAsync(int vid, ThermostatModes mode, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"THERMOP {vid} {mode.ToString().ToUpper(CultureInfo.InvariantCulture)}", cancellationToken);
    }

    /// <summary>Selects a thermostat's day or night mode.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="value">Use <see langword="true"/> for night mode or <see langword="false"/> for day mode.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public Task ThermostatNightModeAsync(int vid, bool value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"THERMDAY {vid} {(value ? "NIGHT" : "DAY")}", cancellationToken);
    }

    /// <summary>Sets the integer value of a variable.</summary>
    /// <param name="vid">The Vantage ID of the variable.</param>
    /// <param name="value">The integer value to send.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public Task VariableAsync(int vid, int value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"VARIABLE {vid} {value}", cancellationToken);
    }

    /// <summary>Sets the string value of a variable.</summary>
    /// <param name="vid">The Vantage ID of the variable.</param>
    /// <param name="value">The string value to send.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public Task VariableAsync(int vid, string value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"VARIABLE {vid} \"{value.Replace("\"", "\"\"")}\"", cancellationToken);
    }

    /// <summary>Sets a blind's position.</summary>
    /// <param name="vid">The Vantage ID of the blind.</param>
    /// <param name="value">The target position.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public Task BlindPositionAsync(int vid, int value, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"BLIND {vid} POS {value}", cancellationToken);
    }
}
