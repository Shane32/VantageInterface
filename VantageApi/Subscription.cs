using GraphQL;

namespace VantageApi;

public sealed class Subscription
{
    [Name("loadUpdates")]
    public static async Task<IObservable<LoadUpdate>> LoadUpdatesAsync(
        [Id] Guid homeId, [FromServices] HomeRegistry registry, [FromServices] ControllerEndpointPolicy endpoints,
        [FromServices] ControllerSessions sessions, [FromServices] HomeActivity activity,
        IResolveFieldContext context, CancellationToken cancellationToken)
    {
        var subject = HomeSubject.Require(context);
        var home = await registry.FindAsync(subject, homeId, cancellationToken)
            ?? throw new ExecutionError("Home was not found.") { Code = "HOME_NOT_FOUND" };
        var endpoint = endpoints.RequireAllowedAddress(subject, home.ControllerAddress);
        if (home.LoadIds.Count == 0)
            throw new ExecutionError("No lighting loads are configured for this home.") { Code = "LOAD_NOT_FOUND" };

        return new LoadUpdateStream(sessions, activity, registry, subject, homeId, endpoint, home.LoadIds.ToHashSet(), cancellationToken);
    }
}
