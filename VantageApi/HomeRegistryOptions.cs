namespace VantageApi;

public sealed class HomeRegistryOptions
{
    public string FilePath { get; init; } = "artifacts/homes.json";
    public ControllerNetworkRule[] ControllerNetworks { get; init; } = [];
}

public sealed class ControllerNetworkRule
{
    public string Subject { get; init; } = "";
    public string Cidr { get; init; } = "";
}
