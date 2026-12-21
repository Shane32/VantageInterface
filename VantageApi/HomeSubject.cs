using GraphQL;

namespace VantageApi;

internal static class HomeSubject
{
    public static string Require(IResolveFieldContext context)
    {
        var subject = context.User?.FindFirst("sub")?.Value;
        if (context.User?.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(subject))
            return subject;

        throw new ExecutionError("An authenticated subject is required to manage homes.") {
            Code = "AUTHENTICATION_REQUIRED",
        };
    }
}
