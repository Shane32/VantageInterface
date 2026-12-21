using GraphQL;

namespace VantageApi;

public sealed record Home([property: Id] Guid Id, string Label, string ControllerAddress, IReadOnlyList<int> LoadIds);
