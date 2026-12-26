using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace WaveBridge;

public sealed record NetworkEndpointInfo(
    string IpAddress,
    string AdapterName,
    string KindLabel,
    int Score,
    string? SubnetMask = null,
    string? BroadcastAddress = null,
    bool IsVirtual = false)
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

                    string? maskStr = null;
                    string? bcastStr = null;
                    if (ua.IPv4Mask != null && ua.IPv4Mask.AddressFamily == AddressFamily.InterNetwork)
                    {
                        byte[] m = ua.IPv4Mask.GetAddressBytes();
                        if (m.Length == 4 && (m[0] | m[1] | m[2] | m[3]) != 0)
                        {
                            maskStr = ua.IPv4Mask.ToString();
                            byte[] bc =
                            [
                                (byte)(b[0] | ~m[0]),
                                (byte)(b[1] | ~m[1]),
                                (byte)(b[2] | ~m[2]),
                                (byte)(b[3] | ~m[3])
                            ];
                            bcastStr = new IPAddress(bc).ToString();
                        }
                    }

                    list.Add(new NetworkEndpointInfo(ip.ToString(), ni.Name, kind, score, maskStr, bcastStr, isVirtual));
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

    /// <summary>
    /// Picks the best local IPv4 address to advertise to a probing remote endpoint:
    /// prefers an interface in the same IPv4 subnet as the remote peer, otherwise falls back
    /// to the user's preferred advertised IP or highest-scoring physical adapter.
    /// </summary>
    public static string? FindBestIpForRemote(IPAddress? remoteAddress, string? preferredIp)
    {
        var all = GetCandidateEndpoints();
        if (remoteAddress != null && remoteAddress.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] remoteBytes = remoteAddress.GetAddressBytes();
            foreach (var ep in all)
            {
                if (string.IsNullOrWhiteSpace(ep.SubnetMask)) continue;
                if (IPAddress.TryParse(ep.IpAddress, out var localIp) &&
                    IPAddress.TryParse(ep.SubnetMask, out var mask))
                {
                    byte[] lb = localIp.GetAddressBytes();
                    byte[] mb = mask.GetAddressBytes();
                    if ((lb[0] & mb[0]) == (remoteBytes[0] & mb[0]) &&
                        (lb[1] & mb[1]) == (remoteBytes[1] & mb[1]) &&
                        (lb[2] & mb[2]) == (remoteBytes[2] & mb[2]) &&
                        (lb[3] & mb[3]) == (remoteBytes[3] & mb[3]))
                    {
                        return ep.IpAddress;
                    }
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(preferredIp)) return preferredIp;
        return all.Count > 0 ? all[0].IpAddress : null;
    }

    /// <summary>
    /// Returns (localIp, subnetBroadcastIp) pairs across all active non-virtual IPv4 interfaces
    /// so discovery beacons reach devices connected to any local subnet/hotspot.
    /// </summary>
    public static List<(string LocalIp, IPAddress Broadcast)> GetBroadcastTargets()
    {
        var targets = new List<(string LocalIp, IPAddress Broadcast)>();
        var seenBroadcasts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ep in GetCandidateEndpoints())
        {
            if (ep.IsVirtual || string.IsNullOrWhiteSpace(ep.BroadcastAddress)) continue;
            if (IPAddress.TryParse(ep.BroadcastAddress, out var bc) &&
                seenBroadcasts.Add($"{ep.IpAddress}->{ep.BroadcastAddress}"))
            {
                targets.Add((ep.IpAddress, bc));
            }
        }
        return targets;
    }

    private static bool IsPrivateLan(byte[] b) =>
        b[0] == 10 ||
        (b[0] == 192 && b[1] == 168) ||
        (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
}
