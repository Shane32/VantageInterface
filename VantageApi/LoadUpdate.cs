using GraphQL;

namespace VantageApi;

public sealed record LoadUpdate([property: Id] Guid HomeId, [property: Id] int? LoadId, float? Level, bool ResubscribeRequired,
    bool ControllerAvailable = true)
{
    internal Action? OnSent { get; init; }
}
