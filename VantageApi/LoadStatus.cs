using GraphQL;

namespace VantageApi;

public sealed record LoadStatus([property: Id] int Id, float Level);
