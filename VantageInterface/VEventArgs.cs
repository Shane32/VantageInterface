namespace VantageInterface;

/// <summary>Identifies the Vantage object and type of a controller update.</summary>
public abstract class VEventArgs : EventArgs
{
    /// <summary>Gets the Vantage ID of the object associated with this update.</summary>
    public int Vid { get; }
    /// <summary>Gets the type of controller update.</summary>
    public VEventType Type { get; }

    /// <summary>Creates event arguments for a controller update.</summary>
    /// <param name="vid">The Vantage ID of the object associated with this update.</param>
    /// <param name="type">The type of controller update.</param>
    protected VEventArgs(int vid, VEventType type)
    {
        Vid = vid;
        Type = type;
    }
}
