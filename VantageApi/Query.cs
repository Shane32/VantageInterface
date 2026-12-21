using GraphQL;

namespace VantageApi;

public sealed class Query
{
    public static string Status() => "ok";

    public static Task<Home[]> Homes(
        [FromServices] HomeRegistry registry, IResolveFieldContext context, CancellationToken cancellationToken)
        => registry.ListAsync(HomeSubject.Require(context), cancellationToken);
}
