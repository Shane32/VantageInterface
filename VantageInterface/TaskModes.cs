namespace VantageInterface;

/// <summary>The trigger modes that can be sent with a Vantage task command.</summary>
public enum TaskModes
{
    /// <summary>A controller boot.</summary>
    Boot,
    /// <summary>A cancellation.</summary>
    Cancel,
    /// <summary>A connection event.</summary>
    Connect,
    /// <summary>A day mode change.</summary>
    DayMode,
    /// <summary>A disconnection event.</summary>
    Disconnect,
    /// <summary>A fan mode change.</summary>
    FanMode,
    /// <summary>A held button.</summary>
    Hold,
    /// <summary>A value entering its configured range.</summary>
    InRange,
    /// <summary>A learn event.</summary>
    Learn,
    /// <summary>No trigger mode.</summary>
    None,
    /// <summary>An operating mode change.</summary>
    OperationMode,
    /// <summary>A value leaving its configured range.</summary>
    OutOfRange,
    /// <summary>A position change.</summary>
    Position,
    /// <summary>A button press.</summary>
    Press,
    /// <summary>A button release.</summary>
    Release,
    /// <summary>A temperature event.</summary>
    Temperature,
    /// <summary>A timer event.</summary>
    Timer,
}
