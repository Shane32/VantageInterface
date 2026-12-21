using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using GraphQL;
using Microsoft.Extensions.Options;

namespace VantageApi;

public sealed class ControllerEndpointPolicy(IOptions<HomeRegistryOptions> options)
{
    private static readonly IPNetwork[] _privateNetworks = [
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("fc00::/7"),
    ];

    private readonly (string Subject, IPNetwork Network)[] _rules = options.Value.ControllerNetworks
        .Select(rule => (rule.Subject, IPNetwork.Parse(rule.Cidr)))
        .ToArray();

    internal static bool IsValidRule(ControllerNetworkRule rule)
        => !string.IsNullOrWhiteSpace(rule.Subject)
            && IPNetwork.TryParse(rule.Cidr, out var network)
            && _privateNetworks.Any(block => block.BaseAddress.AddressFamily == network.BaseAddress.AddressFamily
                && network.PrefixLength >= block.PrefixLength && block.Contains(network.BaseAddress));

    internal string RequireAllowedAddress(string subject, string input)
    {
        if (IPAddress.TryParse(input, out var address) && IsUnscopedLiteral(input, address)
            && _rules.Any(rule => string.Equals(rule.Subject, subject, StringComparison.Ordinal)
                && rule.Network.Contains(address) && IsUnicastHost(rule.Network, address))) {
            return address.ToString();
        }

        throw new ExecutionError("The controller address must be a unicast IP address in a controller network assigned to you.") {
            Code = "INVALID_CONTROLLER_ADDRESS",
        };
    }

    private static bool IsUnscopedLiteral(string input, IPAddress address)
        => address.AddressFamily == AddressFamily.InterNetwork
            ? string.Equals(input, address.ToString(), StringComparison.Ordinal)
            : address.ScopeId == 0 && !address.IsIPv4MappedToIPv6 && !input.Contains('%');

    private static bool IsUnicastHost(IPNetwork network, IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork || network.PrefixLength >= 31)
            return true;

        var hostMask = uint.MaxValue >> network.PrefixLength;
        var host = BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes()) & hostMask;
        return host != 0 && host != hostMask;
    }
}
