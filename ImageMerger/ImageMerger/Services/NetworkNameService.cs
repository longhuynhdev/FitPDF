using Windows.Networking;
using Windows.Networking.Connectivity;

namespace ImageMerger.Services;

/// <summary>
/// Lấy tên mạng (với Wi-Fi là tên Wi-Fi) mà máy đang dùng, để người dùng kiểm tra điện thoại có cùng mạng không.
///
/// Dùng <see cref="ConnectionProfile.ProfileName"/> của WinRT (chỉ có trên Windows nên nằm ở project app).
/// Không dùng <c>netsh wlan</c> hay API WLAN: từ Windows 11 24H2 chúng cần quyền Vị trí mới đọc được tên Wi-Fi.
/// </summary>
public static class NetworkNameService
{
    /// <summary>
    /// Tên mạng của card mạng đang giữ địa chỉ <paramref name="ipAddress"/> (IP mà server lắng nghe),
    /// hoặc <c>null</c> nếu không tìm được.
    /// </summary>
    public static async Task<string?> GetNetworkNameAsync(string ipAddress)
    {
        // HostName: một địa chỉ của máy, kèm thông tin card mạng giữ địa chỉ đó.
        HostName? host = NetworkInformation.GetHostNames()
            .FirstOrDefault(h => h.Type == HostNameType.Ipv4 && h.CanonicalName == ipAddress);
        if (host?.IPInformation?.NetworkAdapter is not { } adapter) return null;

        ConnectionProfile? profile = await adapter.GetConnectedProfileAsync();
        return string.IsNullOrWhiteSpace(profile?.ProfileName) ? null : profile.ProfileName;
    }
}
