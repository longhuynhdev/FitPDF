using Windows.Networking;
using Windows.Networking.Connectivity;

namespace ImageMerger.Services;

/// <summary>
/// Resolves the connected network/Wi-Fi profile name via WinRT <see cref="ConnectionProfile.ProfileName"/>
/// (avoids <c>netsh</c>/WLAN APIs, which require Location permission on Windows 11 24H2+).
/// </summary>
public static class NetworkNameService
{
    public static async Task<string?> GetNetworkNameAsync(string ipAddress)
    {
        HostName? host = NetworkInformation.GetHostNames()
            .FirstOrDefault(h => h.Type == HostNameType.Ipv4 && h.CanonicalName == ipAddress);
        if (host?.IPInformation?.NetworkAdapter is not { } adapter) return null;

        ConnectionProfile? profile = await adapter.GetConnectedProfileAsync();
        return string.IsNullOrWhiteSpace(profile?.ProfileName) ? null : profile.ProfileName;
    }
}
