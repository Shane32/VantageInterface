using System.Runtime.CompilerServices;
using Xunit;

namespace VantageInterface.Tests;

public class LoadCommandTests
{
    [Fact]
    public async Task SetLoadAsyncSendsRequestedLevel()
    {
        using var connection = new RecordingConnection();
        using var control = new VControl(connection);

        await control.Set.LoadAsync(42, 35);

        Assert.Equal("LOAD 42 35", Assert.Single(connection.Writes));
    }

    private sealed class RecordingConnection : IVConnection
    {
        public List<string> Writes { get; } = new();
        public bool Connected => true;
        public IObservable<string> Notifications => throw new NotSupportedException();
        public IAsyncEnumerable<string> AsyncNotifications => ReadAsync();

        public Task WriteLineAsync(string text, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Writes.Add(text);
            return Task.CompletedTask;
        }

        public void Dispose()
        {
        }

        private static async IAsyncEnumerable<string> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            yield break;
        }
    }
}
