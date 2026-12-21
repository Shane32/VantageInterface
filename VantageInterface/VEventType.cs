namespace VantageInterface;

/// <summary>The types of controller updates represented by Vantage event arguments.</summary>
public enum VEventType
{
    /// <summary>A load level update.</summary>
    LoadUpdate,
    /// <summary>A keypad LED state update.</summary>
    LedUpdate,
    /// <summary>A task state update.</summary>
    TaskUpdate,
    /// <summary>A keypad button action.</summary>
    ButtonUpdate,
    /// <summary>A temperature or thermostat setpoint report.</summary>
    TemperatureSensorUpdate,
}
