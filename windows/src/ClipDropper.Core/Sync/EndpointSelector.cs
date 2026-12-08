using System.Net;
using System.Net.Sockets;

namespace ClipDropper.Core.Sync;

public sealed record NetworkCandidate(
    string Description,
    bool IsUp,
    bool IsLoopback,
    bool HasGateway,
    bool IsPhysical,
    IReadOnlyList<IPAddress> Addresses);

public static class EndpointSelector
{
    private static readonly string[] VirtualMarkers =
    [
        "Hyper-V", "vEthernet", "VirtualBox", "VMware", "WSL", "Docker", "Virtual Adapter", "Virtual Ethernet", "Npcap", "Loopback",
    ];

    public static IReadOnlyList<string> SelectHosts(IEnumerable<NetworkCandidate> candidates) =>
        candidates
            .Where(c => c.IsUp && !c.IsLoopback && !IsVirtual(c.Description))
            .OrderByDescending(c => c.HasGateway)
            .ThenByDescending(c => c.IsPhysical)
            .SelectMany(c => c.Addresses)
            .Where(IsUsableIPv4)
            .Select(a => a.ToString())
            .Distinct(StringComparer.Ordinal)
            .ToList();

    public static bool IsVirtual(string description) =>
        VirtualMarkers.Any(marker => description.Contains(marker, StringComparison.OrdinalIgnoreCase));

    public static bool IsUsableIPv4(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
        {
            return false;
        }
        var bytes = address.GetAddressBytes();
        return !(bytes[0] == 169 && bytes[1] == 254) && bytes[0] != 0 && bytes[0] < 224;
    }
}
