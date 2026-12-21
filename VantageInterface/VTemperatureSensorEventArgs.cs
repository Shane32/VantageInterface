namespace VantageInterface;

/// <summary>Provides a thermostat temperature or setpoint from a controller reply.</summary>
public class VTemperatureSensorEventArgs : VEventArgs
{
    /// <summary>Gets the type of temperature or setpoint in the reply.</summary>
    public TemperatureSensors Sensor { get; }
    /// <summary>Gets the reported temperature or setpoint.</summary>
    public float Value { get; }

    /// <summary>Creates event arguments for a thermostat temperature or setpoint reply.</summary>
    /// <param name="vid">The Vantage ID of the thermostat.</param>
    /// <param name="sensor">The type of temperature or setpoint in the reply.</param>
    /// <param name="value">The reported temperature or setpoint.</param>
    public VTemperatureSensorEventArgs(int vid, TemperatureSensors sensor, float value)
        : base(vid, VEventType.TemperatureSensorUpdate)
    {
        Sensor = sensor;
        Value = value;
    }
}
