namespace VantageInterface;

/// <summary>Provides a temperature reading or thermostat setpoint reported by the controller.</summary>
public class VTemperatureSensorEventArgs : VEventArgs
{
    /// <summary>Gets the type of temperature or setpoint in the report.</summary>
    public TemperatureSensors Sensor { get; }
    /// <summary>Gets the reported temperature or setpoint in degrees Celsius.</summary>
    public float Value { get; }

    /// <summary>Creates event arguments for a temperature or thermostat setpoint report.</summary>
    /// <param name="vid">The Vantage ID of the thermostat or temperature sensor.</param>
    /// <param name="sensor">The type of temperature or setpoint in the report.</param>
    /// <param name="value">The reported temperature or setpoint in degrees Celsius.</param>
    public VTemperatureSensorEventArgs(int vid, TemperatureSensors sensor, float value)
        : base(vid, VEventType.TemperatureSensorUpdate)
    {
        Sensor = sensor;
        Value = value;
    }
}
