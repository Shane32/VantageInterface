namespace VantageInterface;

/// <summary>Provides the keypad button action reported by the controller.</summary>
public class VButtonEventArgs : VEventArgs
{
    /// <summary>Gets the reported button action.</summary>
    public ButtonModes Mode { get; }

    /// <summary>Creates event arguments for a reported keypad button action.</summary>
    /// <param name="vid">The Vantage ID of the button.</param>
    /// <param name="action">The reported button action.</param>
    public VButtonEventArgs(int vid, ButtonModes action)
        : base(vid, VEventType.ButtonUpdate)
    {
        Mode = action;
    }
}
