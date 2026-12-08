using System.Net.NetworkInformation;
using ClipDropper.App.Platform;
using ClipDropper.Core.Sync;

namespace ClipDropper.App.Net;

internal static class NetworkEndpoints
{
    public static IReadOnlyList<string> CurrentHosts()
    {
        try
        {
            return EndpointSelector.SelectHosts(NetworkInterface.GetAllNetworkInterfaces().Select(ToCandidate));
        }
        catch (NetworkInformationException exception)
        {
            AppLog.Instance.Warn("Could not enumerate network interfaces", exception);
            return [];
        }
    }

    private static NetworkCandidate ToCandidate(NetworkInterface nic)
    {
        var properties = nic.GetIPProperties();
        var isPhysical = nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet;
        return new NetworkCandidate(
            nic.Description + " " + nic.Name,
            nic.OperationalStatus == OperationalStatus.Up,
            nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel,
            properties.GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any)),
            isPhysical,
            [.. properties.UnicastAddresses.Select(u => u.Address)]);
    }
}
