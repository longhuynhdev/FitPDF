using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ImageMerger.Services.PhoneReceive;

public static class LanAddress
{
    /// <summary>
    /// Finds an active LAN IPv4 address with a gateway (excludes virtual adapters like Hyper-V/WSL),
    /// preferring Wi-Fi over Ethernet.
    /// </summary>
    public static IPAddress? Find()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet)
            .Select(n => (Interface: n, Properties: n.GetIPProperties()))
            .Where(x => x.Properties.GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
            .OrderBy(x => x.Interface.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1)
            .SelectMany(x => x.Properties.UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IsLinkLocal(a));
    }

    // APIPA link-local addresses (169.254.x.x) indicate no DHCP lease from router.
    private static bool IsLinkLocal(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        return bytes[0] == 169 && bytes[1] == 254;
    }
}
