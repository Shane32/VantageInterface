namespace VantageInterface;

/// <summary>Provides the keypad LED state reported by the controller.</summary>
public class VLedEventArgs : VEventArgs
{
    /// <summary>Gets the controller's numeric LED state.</summary>
    public int State { get; }
    /// <summary>Gets the red component of the steady color.</summary>
    public byte Red { get; }
    /// <summary>Gets the green component of the steady color.</summary>
    public byte Green { get; }
    /// <summary>Gets the blue component of the steady color.</summary>
    public byte Blue { get; }
    /// <summary>Gets the red component of the blinking color.</summary>
    public byte RedBlink { get; }
    /// <summary>Gets the green component of the blinking color.</summary>
    public byte GreenBlink { get; }
    /// <summary>Gets the blue component of the blinking color.</summary>
    public byte BlueBlink { get; }
    /// <summary>Gets the LED blink mode.</summary>
    public BlinkRates BlinkMode { get; }

    internal VLedEventArgs(int vid, LedState ledState)
        : this(vid, ledState.State, ledState.Red, ledState.Green, ledState.Blue,
              ledState.RedBlink, ledState.GreenBlink, ledState.BlueBlink, ledState.BlinkMode)
    {
    }

    /// <summary>Creates event arguments for a reported keypad LED state.</summary>
    /// <param name="vid">The Vantage ID of the LED.</param>
    /// <param name="state">The controller's numeric LED state.</param>
    /// <param name="red">The red component of the steady color.</param>
    /// <param name="green">The green component of the steady color.</param>
    /// <param name="blue">The blue component of the steady color.</param>
    /// <param name="redBlink">The red component of the blinking color.</param>
    /// <param name="greenBlink">The green component of the blinking color.</param>
    /// <param name="blueBlink">The blue component of the blinking color.</param>
    /// <param name="blinkMode">The LED blink mode.</param>
    public VLedEventArgs(int vid, int state, byte red, byte green, byte blue, byte redBlink, byte greenBlink, byte blueBlink, BlinkRates blinkMode)
        : base(vid, VEventType.LedUpdate)
    {
        State = state;
        Red = red;
        Green = green;
        Blue = blue;
        RedBlink = redBlink;
        GreenBlink = greenBlink;
        BlueBlink = blueBlink;
        BlinkMode = blinkMode;
    }
}
