namespace VantageInterface;

public class VControlExecute
{
    private readonly VControl _control;

    internal VControlExecute(VControl control)
    {
        _control = control;
    }

    public Task TaskAsync(int vid, TaskModes mode, CancellationToken cancellationToken = default)
    {
        return _control.WriteLineAsync($"TASK {vid} {mode.ToString().ToUpper(CultureInfo.InvariantCulture)}", cancellationToken);
    }

    public Task ButtonAsync(int vid, ButtonModes mode, CancellationToken cancellationToken = default)
    {
        switch (mode)
        {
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

    public Task<string> CommandAsync(string commandName, params string[] parameters)
        => CommandAsync(commandName, CancellationToken.None, parameters);

    public Task<string> CommandAsync(string commandName, CancellationToken cancellationToken, params string[] parameters)
    {
        var str = commandName;
        if (parameters != null && parameters.Length > 0)
        {
            str += string.Join(" ", parameters);
        }
        return _control.WaitForAsync(str, "R:" + commandName, cancellationToken);
    }
}
