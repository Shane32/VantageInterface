using System.Text.Json;
using Microsoft.Extensions.Options;

namespace VantageApi;

public sealed partial class HomeRegistry(
    IOptions<HomeRegistryOptions> options,
    IWebHostEnvironment environment,
    ILogger<HomeRegistry> logger) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _filePath = Path.GetFullPath(options.Value.FilePath, environment.ContentRootPath);
    private readonly SemaphoreSlim _mutationGate = new(1);

    internal async Task<Home[]> ListAsync(string subject, CancellationToken cancellationToken)
    {
        var homes = await ReadAsync(cancellationToken);
        return homes.Where(entry => string.Equals(entry.Subject, subject, StringComparison.Ordinal))
            .Select(entry => entry.Home)
            .ToArray();
    }

    internal async Task<Home?> FindAsync(string subject, Guid homeId, CancellationToken cancellationToken)
    {
        var homes = await ReadAsync(cancellationToken);
        return homes.FirstOrDefault(entry => entry.Home.Id == homeId
            && string.Equals(entry.Subject, subject, StringComparison.Ordinal))?.Home;
    }

    internal async Task<Home> AddAsync(string subject, string label, string controllerAddress, int[] loadIds, CancellationToken cancellationToken)
    {
        var home = new Home(Guid.NewGuid(), label, controllerAddress, loadIds);
        await _mutationGate.WaitAsync(cancellationToken);
        try {
            var homes = await ReadAsync(cancellationToken);
            homes.Add(new OwnedHome(subject, home));
            await SaveAsync(homes, cancellationToken);
            return home;
        } finally {
            _mutationGate.Release();
        }
    }

    internal async Task<Home?> RemoveAsync(string subject, Guid homeId, CancellationToken cancellationToken)
    {
        await _mutationGate.WaitAsync(cancellationToken);
        try {
            var homes = await ReadAsync(cancellationToken);
            var index = homes.FindIndex(entry => entry.Home.Id == homeId
                && string.Equals(entry.Subject, subject, StringComparison.Ordinal));
            if (index < 0)
                return null;

            var removed = homes[index].Home;
            homes.RemoveAt(index);
            await SaveAsync(homes, cancellationToken);
            return removed;
        } finally {
            _mutationGate.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        _mutationGate.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<List<OwnedHome>> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try {
            await using var file = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await JsonSerializer.DeserializeAsync<List<OwnedHome>>(file, _jsonOptions, cancellationToken)
                ?? throw new InvalidDataException("The home registry file does not contain a home list.");
        } catch (FileNotFoundException) {
            return [];
        } catch (DirectoryNotFoundException) {
            return [];
        }
    }

    private async Task SaveAsync(List<OwnedHome> homes, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        // Keeping the temporary file beside the destination allows a same-filesystem rename.
        var temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
        try {
            await using (var file = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous)) {
                await JsonSerializer.SerializeAsync(file, homes, _jsonOptions, cancellationToken);
                await file.FlushAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, _filePath, overwrite: true);
        } catch {
            try {
                File.Delete(temporaryPath);
            } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
                LogTemporaryFileCleanupFailure(logger, exception);
            }
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to clean up a temporary Vantage home registry file.")]
    private static partial void LogTemporaryFileCleanupFailure(ILogger logger, Exception exception);

    private sealed record OwnedHome(string Subject, Home Home);
}
