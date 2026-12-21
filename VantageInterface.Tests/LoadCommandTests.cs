using System.Globalization;
using System.Runtime.CompilerServices;
using Xunit;

namespace VantageInterface.Tests;

public class LoadCommandTests
{
    [Fact]
    public async Task SetLoadAsyncSendsRequestedLevelAsync()
    {
        await using var connection = new RecordingConnection();
        await using var control = new VControl(connection);

        await control.Set.LoadAsync(42, 35);

        Assert.Equal("LOAD 42 35", Assert.Single(connection.Writes));
    }

    [Fact]
    public async Task RampLoadUsesTheProtocolDecimalSeparatorAsync()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            await using var connection = new RecordingConnection();
            await using var control = new VControl(connection);

            await control.Set.LoadAsync(42, 35, 1.5f);

            Assert.Equal("RAMPLOAD 42 35 1.5", Assert.Single(connection.Writes));
        } finally {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    private sealed class RecordingConnection : IVConnection
    {
        public List<string> Writes { get; } = new();
        public bool Connected => true;
        public IAsyncEnumerable<string> AsyncNotifications => ReadAsync();

        public Task WriteLineAsync(string text, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Writes.Add(text);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private static async IAsyncEnumerable<string> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            yield break;
        }
    }
}
