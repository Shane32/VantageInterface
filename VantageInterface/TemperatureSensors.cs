namespace VantageInterface;

/// <summary>Identifies the temperature reading or thermostat setpoint reported by the controller.</summary>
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
    /// <summary>A reading reported for a temperature sensor's own Vantage ID.</summary>
    Standalone,
}
