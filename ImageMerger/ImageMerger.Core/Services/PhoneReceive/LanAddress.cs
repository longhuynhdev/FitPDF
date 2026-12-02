using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ImageMerger.Services.PhoneReceive;

/// <summary>
/// Tìm địa chỉ IPv4 của máy trong mạng LAN (mạng mà điện thoại cũng đang dùng).
/// </summary>
public static class LanAddress
{
    /// <summary>
    /// Chọn card mạng đang chạy và có gateway (tức là nối vào router). Card ảo của Hyper-V/WSL
    /// thường không có gateway nên bị loại. Ưu tiên Wi-Fi, sau đó tới Ethernet.
    /// Trả về <c>null</c> nếu không tìm thấy.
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

    /// <summary>169.254.x.x: địa chỉ Windows tự đặt khi không xin được IP từ router.</summary>
    private static bool IsLinkLocal(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        return bytes[0] == 169 && bytes[1] == 254;
    }
}
