namespace VantageInterface;

/// <summary>Identifies the thermostat temperature or setpoint reported by the controller.</summary>
public enum TemperatureSensors
{
    /// <summary>The cooling setpoint.</summary>
    Cool,
    /// <summary>The heating setpoint.</summary>
    Heat,
    /// <summary>The indoor temperature.</summary>
    Indoor,
    /// <summary>The outdoor temperature.</summary>
    Outdoor,
}
