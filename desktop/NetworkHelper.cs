using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace WaveBridge;

public sealed record NetworkEndpointInfo(string IpAddress, string AdapterName, string KindLabel, int Score)
{
    public string DisplayLabel => $"{AdapterName} · {IpAddress}";
}

public static class NetworkHelper
{
    private static readonly string[] VirtualKeywords =
    [
        "vethernet", "hyper-v", "wsl", "docker", "vmware", "virtualbox", "vbox",
        "tailscale", "wireguard", "zerotier", "tap-", "tun", "openvpn", "radmin",
        "clash", "mihomo", "sing-box", "sangfor", "vpn", "npcap", "bluetooth",
        "loopback", "pseudo", "teredo", "isatap", "hamachi", "nordlynx"
    ];

    public static List<NetworkEndpointInfo> GetCandidateEndpoints()
    {
        var list = new List<NetworkEndpointInfo>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var props = ni.GetIPProperties();
                bool hasGateway = props.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.Any.Equals(g.Address));

                string nameLower = (ni.Name + " " + ni.Description).ToLowerInvariant();
                bool isVirtual = VirtualKeywords.Any(k => nameLower.Contains(k, StringComparison.Ordinal));

                foreach (var ua in props.UnicastAddresses)
                {
                    var ip = ua.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (IPAddress.IsLoopback(ip)) continue;

                    byte[] b = ip.GetAddressBytes();
                    // Skip APIPA link-local 169.254.x.x
                    if (b[0] == 169 && b[1] == 254) continue;

                    int score = 0;
                    if (hasGateway) score += 100;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) score += 45;
                    else if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet) score += 40;
                    if (IsPrivateLan(b)) score += 25;
                    if (isVirtual) score -= 140;

                    string kind = isVirtual
                        ? "虚拟网卡"
                        : ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                            ? "Wi‑Fi"
                            : ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet
                                ? "以太网"
                                : "网络";

                    list.Add(new NetworkEndpointInfo(ip.ToString(), ni.Name, kind, score));
                }
            }
        }
        catch
        {
            // Ignore enumeration failure and return whatever was collected.
        }

        list.Sort((a, b) => b.Score.CompareTo(a.Score));
        return list;
    }

    public static NetworkEndpointInfo? GetBestEndpoint(string? preferredAdapter = null)
    {
        var all = GetCandidateEndpoints();
        if (all.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(preferredAdapter))
        {
            var match = all.FirstOrDefault(e =>
                string.Equals(e.AdapterName, preferredAdapter, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        return all[0];
    }

    private static bool IsPrivateLan(byte[] b) =>
        b[0] == 10 ||
        (b[0] == 192 && b[1] == 168) ||
        (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
}
