using GraphQL;

namespace VantageApi;

internal static class HomeLoadAccess
{
    public static async Task<string> RequireControllerAsync(
        string subject, Guid homeId, int loadId, HomeRegistry registry,
        ControllerEndpointPolicy endpoints, CancellationToken cancellationToken)
    {
        var home = await registry.FindAsync(subject, homeId, cancellationToken)
            ?? throw new ExecutionError("Home was not found.") { Code = "HOME_NOT_FOUND" };
        if (!home.LoadIds.Contains(loadId))
            throw new ExecutionError("The requested load is not configured for this home.") { Code = "LOAD_NOT_FOUND" };

        return endpoints.RequireAllowedAddress(subject, home.ControllerAddress);
    }
}
