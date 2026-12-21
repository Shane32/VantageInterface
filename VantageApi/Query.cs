using GraphQL;

namespace VantageApi;

public sealed class Query
{
    public static string Status() => "ok";

    public static Task<Home[]> Homes(
        [FromServices] HomeRegistry registry, IResolveFieldContext context, CancellationToken cancellationToken)
        => registry.ListAsync(HomeSubject.Require(context), cancellationToken);

    [Name("load")]
    public static async Task<LoadStatus> LoadAsync(
        [Id] Guid homeId, [Id] int loadId,
        [FromServices] HomeRegistry registry, [FromServices] ControllerEndpointPolicy endpoints,
        [FromServices] ControllerSessions sessions, [FromServices] HomeActivity activity,
        IResolveFieldContext context, CancellationToken cancellationToken)
    {
        var subject = HomeSubject.Require(context);
        await using var operation = activity.Enter(homeId);
        var endpoint = await HomeLoadAccess.RequireControllerAsync(subject, homeId, loadId, registry, endpoints, cancellationToken);
        try {
            await using var lease = await sessions.AcquireAsync(endpoint, cancellationToken);
            var level = await lease.Control.Get.LoadAsync(loadId, cancellationToken);
            return new LoadStatus(loadId, level);
        } catch (TimeoutException exception) {
            throw new ExecutionError("The controller did not respond in time.", exception) { Code = "CONTROLLER_TIMEOUT" };
        }
    }
}
