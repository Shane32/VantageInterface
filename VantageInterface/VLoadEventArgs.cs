namespace VantageInterface;

/// <summary>Provides the load level reported by the controller.</summary>
public class VLoadEventArgs : VEventArgs
{
    /// <summary>Gets the reported level as a percentage.</summary>
    public float Percent { get; }

    /// <summary>Creates event arguments for a reported load level.</summary>
    /// <param name="vid">The Vantage ID of the load.</param>
    /// <param name="value">The reported level as a percentage.</param>
    public VLoadEventArgs(int vid, float value)
        : base(vid, VEventType.LoadUpdate)
    {
        Percent = value;
    }
}
