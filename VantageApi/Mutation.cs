using GraphQL;

namespace VantageApi;

public sealed class Mutation
{
    public static Task<Home> AddHome(
        string label, string controllerAddress, int[] loadIds,
        [FromServices] HomeRegistry registry, [FromServices] ControllerEndpointPolicy endpoints,
        IResolveFieldContext context, CancellationToken cancellationToken)
    {
        var subject = HomeSubject.Require(context);
        label = label.Trim();
        if (label.Length == 0)
            throw new ExecutionError("A home label is required.") { Code = "INVALID_HOME_LABEL" };
        if (loadIds.Any(id => id <= 0))
            throw new ExecutionError("Load IDs must be positive integers.") { Code = "INVALID_LOAD_ID" };

        var address = endpoints.RequireAllowedAddress(subject, controllerAddress);
        return registry.AddAsync(subject, label, address, loadIds.Distinct().ToArray(), cancellationToken);
    }

    public static Task<RemovedHome> RemoveHome(
        [Id] Guid homeId, [FromServices] HomeRemoval removal, IResolveFieldContext context, CancellationToken cancellationToken)
        => removal.RemoveAsync(HomeSubject.Require(context), homeId, cancellationToken);

    [Name("setLoadLevel")]
    public static async Task<LoadCommandAcknowledgment> SetLoadLevelAsync(
        [Id] Guid homeId, [Id] int loadId, float level,
        [FromServices] HomeRegistry registry, [FromServices] ControllerEndpointPolicy endpoints,
        [FromServices] ControllerSessions sessions, [FromServices] HomeActivity activity,
        IResolveFieldContext context, CancellationToken cancellationToken,
        float rampSeconds = 0)
    {
        var subject = HomeSubject.Require(context);
        if (!float.IsFinite(level) || level < 0 || level > 100)
            throw new ExecutionError("Load level must be between 0 and 100 percent.") { Code = "INVALID_LOAD_LEVEL" };
        if (!float.IsFinite(rampSeconds) || rampSeconds < 0)
            throw new ExecutionError("Ramp time must be a finite, nonnegative number of seconds.") { Code = "INVALID_RAMP_TIME" };

        await using var operation = activity.Enter(homeId);
        var endpoint = await HomeLoadAccess.RequireControllerAsync(subject, homeId, loadId, registry, endpoints, cancellationToken);
        await using var lease = await sessions.AcquireAsync(endpoint, cancellationToken);
        await lease.Control.Set.LoadAsync(loadId, level, rampSeconds, cancellationToken);
        return new LoadCommandAcknowledgment(true);
    }
}
