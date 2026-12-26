using System.Net;
using System.Net.Sockets;
using System.Text;

namespace WaveBridge;

/// <summary>
/// Lightweight UDP LAN discovery responder (port 38652).
/// Replies immediately to Android discovery probes ("WAVEBRIDGE_DISCOVER/2")
/// with "WAVEBRIDGE_HERE/2|&lt;lanIp&gt;|&lt;tcpPort&gt;|&lt;machineName&gt;".
/// Also emits an occasional subnet beacon while idle so an already-open phone app finds the PC automatically.
/// </summary>
public sealed class LanDiscoveryService : IDisposable
{
    public const int DiscoveryPort = 38652;
    private const string ProbePrefix = "WAVEBRIDGE_DISCOVER/2";
    private const string ResponsePrefix = "WAVEBRIDGE_HERE/2";

    private readonly Func<string?> _getAdvertisedIp;
    private readonly Func<bool> _isConnected;
    private readonly CancellationTokenSource _cts = new();
    private UdpClient? _udp;
    private Task? _listenTask;
    private Task? _beaconTask;
    private bool _disposed;

    public LanDiscoveryService(Func<string?> getAdvertisedIp, Func<bool> isConnected)
    {
        _getAdvertisedIp = getAdvertisedIp;
        _isConnected = isConnected;
    }

    public void Start()
    {
        if (_listenTask != null) return;
        try
        {
            var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.EnableBroadcast = true;
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            _udp = udp;

            _listenTask = Task.Run(() => ListenLoopAsync(udp, _cts.Token));
            _beaconTask = Task.Run(() => BeaconLoopAsync(udp, _cts.Token));
        }
        catch
        {
            // Non-fatal: manual IP entry still works if UDP 38652 is unavailable.
        }
    }

    private async Task ListenLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await udp.ReceiveAsync(ct).ConfigureAwait(false);
                string text = Encoding.UTF8.GetString(result.Buffer).Trim();
                if (!text.StartsWith(ProbePrefix, StringComparison.Ordinal)) continue;

                string? replyIp = NetworkHelper.FindBestIpForRemote(result.RemoteEndPoint.Address, _getAdvertisedIp());
                byte[] payload = BuildAnnouncementPayload(replyIp);
                if (payload.Length == 0) continue;

                // Reply directly via unicast to the requesting phone's source port.
                // Routers/NATs forward this unicast reply back across subnets.
                await udp.SendAsync(payload, payload.Length, result.RemoteEndPoint).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                // Ignore transient socket errors.
            }
        }
    }

    private async Task BeaconLoopAsync(UdpClient udp, CancellationToken ct)
    {
        var broadcastEp = new IPEndPoint(IPAddress.Broadcast, DiscoveryPort);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_isConnected())
                {
                    byte[] primaryPayload = BuildAnnouncementPayload(_getAdvertisedIp());
                    if (primaryPayload.Length > 0)
                    {
                        try { await udp.SendAsync(primaryPayload, primaryPayload.Length, broadcastEp).ConfigureAwait(false); }
                        catch { }
                    }

                    // Also emit directed subnet broadcasts on each active physical interface so
                    // multi-NIC / hotspot setups advertise the right IP per subnet.
                    foreach (var (localIp, subnetBcast) in NetworkHelper.GetBroadcastTargets())
                    {
                        byte[] payload = BuildAnnouncementPayload(localIp);
                        if (payload.Length == 0) continue;
                        try
                        {
                            await udp.SendAsync(payload, payload.Length, new IPEndPoint(subnetBcast, DiscoveryPort)).ConfigureAwait(false);
                        }
                        catch { }
                    }
                }
                await Task.Delay(2500, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(3000, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    private static byte[] BuildAnnouncementPayload(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return [];

        string host = Environment.MachineName;
        if (string.IsNullOrWhiteSpace(host)) host = "Windows PC";
        host = host.Replace('|', ' ').Trim();

        string msg = $"{ResponsePrefix}|{ip}|{AudioEngine.ListenPort}|{host}";
        return Encoding.UTF8.GetBytes(msg);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _cts.Cancel(); } catch { }
        try { _udp?.Close(); } catch { }
        try { _udp?.Dispose(); } catch { }
        _cts.Dispose();
    }
}
