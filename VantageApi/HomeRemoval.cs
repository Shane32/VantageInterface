using GraphQL;
using VantageInterface;

namespace VantageApi;

public sealed class HomeRemoval(HomeRegistry registry, HomeActivity activity, VConnectionManager connections)
{
    internal async Task<RemovedHome> RemoveAsync(string subject, Guid homeId, CancellationToken cancellationToken)
    {
        if (await registry.FindAsync(subject, homeId, cancellationToken) == null)
            throw HomeNotFound();

        await using var removal = activity.BeginRemoval(homeId);
        var removed = await registry.RemoveAsync(subject, homeId, cancellationToken)
            ?? throw HomeNotFound();

        // Cleanup must finish even if the request disconnects after the registry change commits.
        await removal.CancelSubscriptionsAndDrainAsync();
        await connections.CloseIdleAsync(removed.ControllerAddress);
        return new RemovedHome(removed.Id);
    }

    private static ExecutionError HomeNotFound() => new("Home was not found.") { Code = "HOME_NOT_FOUND" };
}
