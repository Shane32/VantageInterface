namespace VantageInterface;

/// <summary>Provides the task state reported by the controller.</summary>
public class VTaskEventArgs : VEventArgs
{
    /// <summary>Gets the numeric task state reported by the controller.</summary>
    public int State { get; }

    /// <summary>Creates event arguments for a reported task state.</summary>
    /// <param name="vid">The Vantage ID of the task.</param>
    /// <param name="state">The controller's numeric task state.</param>
    public VTaskEventArgs(int vid, int state)
        : base(vid, VEventType.TaskUpdate)
    {
        State = state;
    }
}
