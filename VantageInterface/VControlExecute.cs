namespace VantageInterface;

/// <summary>Runs tasks, simulates button actions, and exchanges raw commands with the controller.</summary>
public class VControlExecute
{
    private readonly VControl _control;

    internal VControlExecute(VControl control)
    {
        _control = control;
    }

    /// <summary>Sends a command to a task.</summary>
    /// <param name="vid">The Vantage ID of the task.</param>
    /// <param name="mode">The task command to send.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    public Task TaskAsync(int vid, TaskModes mode, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"TASK {vid} {mode.ToString().ToUpper(CultureInfo.InvariantCulture)}", cancellationToken);
    }

    /// <summary>Simulates a button press, release, or both.</summary>
    /// <param name="vid">The Vantage ID of the button.</param>
    /// <param name="mode">The button action to simulate.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the command is sent.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The button action is unsupported.</exception>
    public Task ButtonAsync(int vid, ButtonModes mode, CancellationToken cancellationToken = default)
    {
        switch (mode) {
            case ButtonModes.Press:
                return _control.WriteLineAsync($"BTNPRESS {vid}", cancellationToken);
            case ButtonModes.Release:
                return _control.WriteLineAsync($"BTNRELEASE {vid}", cancellationToken);
            case ButtonModes.PressRelease:
                return _control.WriteLineAsync($"BTN {vid}", cancellationToken);
            default:
                throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    /// <summary>Sends a raw command and waits for its reply.</summary>
    /// <param name="commandName">The name of the controller command.</param>
    /// <param name="parameters">Optional protocol parameters.</param>
    /// <returns>The raw reply from the controller.</returns>
    public Task<string> CommandAsync(string commandName, params string[] parameters)
        => CommandAsync(commandName, CancellationToken.None, parameters);

    /// <summary>Sends a raw command and waits for its reply.</summary>
    /// <param name="commandName">The name of the controller command.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <param name="parameters">Optional protocol parameters.</param>
    /// <returns>The raw reply from the controller.</returns>
    public Task<string> CommandAsync(string commandName, CancellationToken cancellationToken, params string[] parameters)
    {
        var str = commandName;
        if (parameters != null && parameters.Length > 0) {
            str += string.Join(" ", parameters);
        }
        return _control.WaitForAsync(str, "R:" + commandName, cancellationToken);
    }
}
