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
}
