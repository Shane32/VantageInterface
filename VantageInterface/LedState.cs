namespace VantageInterface;

/// <summary>The state and color settings of a keypad LED.</summary>
public struct LedState
{
    /// <summary>Gets or sets the controller's numeric LED state.</summary>
    public int State { get; set; }
    /// <summary>Gets or sets the red component of the steady color.</summary>
    public byte Red { get; set; }
    /// <summary>Gets or sets the green component of the steady color.</summary>
    public byte Green { get; set; }
    /// <summary>Gets or sets the blue component of the steady color.</summary>
    public byte Blue { get; set; }
    /// <summary>Gets or sets the red component of the blinking color.</summary>
    public byte RedBlink { get; set; }
    /// <summary>Gets or sets the green component of the blinking color.</summary>
    public byte GreenBlink { get; set; }
    /// <summary>Gets or sets the blue component of the blinking color.</summary>
    public byte BlueBlink { get; set; }
    /// <summary>Gets or sets the LED blink mode.</summary>
    public BlinkRates BlinkMode { get; set; }

    /// <summary>Creates a keypad LED state.</summary>
    /// <param name="state">The controller's numeric LED state.</param>
    /// <param name="red">The red component of the steady color.</param>
    /// <param name="green">The green component of the steady color.</param>
    /// <param name="blue">The blue component of the steady color.</param>
    /// <param name="redBlink">The red component of the blinking color.</param>
    /// <param name="greenBlink">The green component of the blinking color.</param>
    /// <param name="blueBlink">The blue component of the blinking color.</param>
    /// <param name="blinkMode">The LED blink mode.</param>
    public LedState(int state, byte red, byte green, byte blue, byte redBlink, byte greenBlink, byte blueBlink, BlinkRates blinkMode)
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
