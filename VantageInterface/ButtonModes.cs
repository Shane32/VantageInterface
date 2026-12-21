namespace VantageInterface;

/// <summary>The actions associated with a keypad button.</summary>
public enum ButtonModes
{
    /// <summary>A button press.</summary>
    Press = 0,
    /// <summary>A button release.</summary>
    Release = 1,
    /// <summary>A simulated press followed by a release.</summary>
    PressRelease = 2,
}
