namespace VantageInterface;

/// <summary>
/// Represents a direct connection or a shared connection lease for a Vantage controller.
/// </summary>
public interface IVConnection : IAsyncDisposable
{
    /// <summary>
    /// Gets whether the connection to the controller is open.
    /// </summary>
    public bool Connected { get; }

    /// <summary>
    /// Gets an asynchronous stream of incoming protocol lines, including replies and status notifications.
    /// </summary>
    public IAsyncEnumerable<string> AsyncNotifications { get; }

    /// <summary>
    /// Sends a protocol line to the controller.
    /// </summary>
    /// <param name="text">The line to send, without its line terminator.</param>
    /// <param name="cancellationToken">A token that cancels the caller's wait for the send.</param>
    /// <returns>A task that completes once the line has been sent.</returns>
    public Task WriteLineAsync(string text, CancellationToken cancellationToken);
}
