package com.wavebridge.mobile;

import android.content.Context;
import android.net.ConnectivityManager;
import android.net.LinkAddress;
import android.net.LinkProperties;
import android.net.Network;
import android.net.RouteInfo;
import android.os.Handler;
import android.os.Looper;

import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.InterfaceAddress;
import java.net.NetworkInterface;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collection;
import java.util.Collections;
import java.util.Enumeration;
import java.util.HashSet;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;
import java.util.concurrent.atomic.AtomicBoolean;

/**
 * Automatic LAN + multi-subnet discovery for WaveBridge Desktop instances on UDP port 38652.
 *
 * Phase 1: Standard subnet broadcasts (255.255.255.255 + interface broadcast) and direct unicast
 *          probes to known/recent PC IPs.
 * Phase 2: Paced cross-subnet unicast probing across candidate /24 subnets (recent-host subnets,
 *          upstream gateway/DNS subnets, adjacent /24 subnets, and common LAN/hotspot subnets).
 *          Unicast UDP probes cross double-NAT routers and VLANs where L2 broadcasts cannot pass,
 *          and the PC's unicast reply routes straight back to this socket.
 */
public final class LanDiscoverer {
    public static final int DISCOVERY_PORT = 38652;
    private static final String PROBE_MSG = "WAVEBRIDGE_DISCOVER/2";
    private static final String RESPONSE_PREFIX = "WAVEBRIDGE_HERE/2|";

    private static final String[] COMMON_LAN_PREFIXES = new String[]{
            "192.168.1", "192.168.0", "192.168.2", "192.168.3",
            "192.168.5", "192.168.10", "192.168.31", "192.168.50",
            "192.168.100", "192.168.124", "192.168.137",
            "10.0.0", "10.0.1"
    };

    public interface Callback {
        void onDeviceFound(String ip, String hostName);
        default void onStatusChanged(String statusLabel) {}
    }

    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private volatile boolean active;
    private DatagramSocket probeSocket;
    private Thread receiveThread;
    private Thread probeThread;
    private final AtomicBoolean foundAny = new AtomicBoolean(false);

    public void start(Context context, Collection<String> priorityHosts, Callback callback) {
        if (active) return;
        active = true;
        foundAny.set(false);
        final Context appCtx = context != null ? context.getApplicationContext() : null;
        final List<String> hints = priorityHosts != null
                ? new ArrayList<>(priorityHosts)
                : Collections.emptyList();

        receiveThread = new Thread(() -> runDiscovery(appCtx, hints, callback), "WaveBridge-discover-rx");
        receiveThread.setDaemon(true);
        receiveThread.start();
    }

    public void stop() {
        active = false;
        DatagramSocket s = probeSocket;
        probeSocket = null;
        if (s != null) {
            try { s.close(); } catch (Exception ignored) {}
        }
        Thread pt = probeThread;
        probeThread = null;
        if (pt != null) pt.interrupt();
        Thread rt = receiveThread;
        receiveThread = null;
        if (rt != null) rt.interrupt();
    }

    private void runDiscovery(Context appCtx, List<String> hints, Callback callback) {
        DatagramSocket sock = null;
        try {
            sock = new DatagramSocket(null);
            sock.setReuseAddress(true);
            sock.setBroadcast(true);
            // Bind to discovery port if free so we also catch passive Desktop beacons; fallback to ephemeral port.
            try {
                sock.bind(new InetSocketAddress(DISCOVERY_PORT));
            } catch (Exception e) {
                sock.bind(new InetSocketAddress(0));
            }
            sock.setSoTimeout(800);
            probeSocket = sock;

            final DatagramSocket sharedSock = sock;
            Thread prober = new Thread(
                    () -> runProbeLoop(sharedSock, appCtx, hints, callback),
                    "WaveBridge-discover-tx");
            prober.setDaemon(true);
            probeThread = prober;
            prober.start();

            byte[] rxBuf = new byte[512];
            DatagramPacket rx = new DatagramPacket(rxBuf, rxBuf.length);

            while (active) {
                try {
                    rx.setLength(rxBuf.length);
                    sock.receive(rx);
                    String msg = new String(rx.getData(), rx.getOffset(), rx.getLength(), StandardCharsets.UTF_8).trim();
                    if (!msg.startsWith(RESPONSE_PREFIX)) continue;

                    String[] parts = msg.split("\\|");
                    if (parts.length < 2) continue;

                    String advertisedIp = parts[1].trim();
                    String name = parts.length >= 4 ? parts[3].trim() : "";
                    String sourceIp = (rx.getAddress() instanceof Inet4Address
                            && !rx.getAddress().isLoopbackAddress()
                            && !rx.getAddress().isAnyLocalAddress())
                            ? rx.getAddress().getHostAddress()
                            : "";

                    // Prefer the actual responding IPv4 source when available and routable;
                    // in double-NAT or multi-NIC setups, sourceIp is guaranteed reachable from this phone.
                    String chosenIp = !sourceIp.isEmpty() ? sourceIp : advertisedIp;
                    if (chosenIp == null || chosenIp.isEmpty()) continue;

                    foundAny.set(true);
                    final String foundIp = chosenIp;
                    final String foundName = name;
                    mainHandler.post(() -> {
                        if (active) callback.onDeviceFound(foundIp, foundName);
                    });
                } catch (SocketTimeoutException ignored) {
                    // Continue waiting while active.
                }
            }
        } catch (Exception ignored) {
        } finally {
            Thread pt = probeThread;
            probeThread = null;
            if (pt != null) pt.interrupt();
            DatagramSocket s = probeSocket;
            probeSocket = null;
            if (s != null) {
                try { s.close(); } catch (Exception ignored) {}
            } else if (sock != null) {
                try { sock.close(); } catch (Exception ignored) {}
            }
        }
    }

    private void runProbeLoop(DatagramSocket sock, Context appCtx, List<String> hints, Callback callback) {
        byte[] probeBytes = PROBE_MSG.getBytes(StandardCharsets.UTF_8);
        long lastCrossSubnetSweepMs = 0L;

        while (active && !Thread.currentThread().isInterrupted()) {
            // Phase 1: Instant local broadcasts + direct unicast to recent/known PCs.
            sendBroadcastProbes(sock, probeBytes);
            sendDirectHostProbes(sock, probeBytes, hints);

            // Give same-subnet / known hosts 300ms to respond before starting cross-subnet sweep.
            if (!sleepInterruptibly(300L)) break;

            long now = System.currentTimeMillis();
            boolean shouldSweepSubnets = !foundAny.get() && (now - lastCrossSubnetSweepMs >= 10000L);
            if (shouldSweepSubnets) {
                lastCrossSubnetSweepMs = now;
                Set<String> localIps = collectLocalIpv4Strings();
                List<String> prefixes = buildCandidateSubnetPrefixes(appCtx, hints, localIps);
                if (!prefixes.isEmpty()) {
                    notifyStatus(callback, "跨网段寻找中…");
                    sweepSubnets(sock, probeBytes, prefixes, localIps);
                    if (!foundAny.get()) {
                        notifyStatus(callback, "自动寻找中…");
                    }
                }
            }

            if (!sleepInterruptibly(foundAny.get() ? 2500L : 1500L)) break;
        }
    }

    private void notifyStatus(Callback callback, String label) {
        mainHandler.post(() -> {
            if (active && !foundAny.get()) {
                callback.onStatusChanged(label);
            }
        });
    }

    private void sweepSubnets(DatagramSocket sock, byte[] payload, List<String> prefixes, Set<String> localIps) {
        // First fire directed subnet broadcasts (<prefix>.255) across all candidate subnets
        for (String prefix : prefixes) {
            if (!active) return;
            sendSingleProbe(sock, payload, prefix + ".255");
        }
        if (!sleepInterruptibly(80L)) return;

        // Paced unicast sweep across each /24 subnet (16 hosts per 10ms batch ≈ 160ms/subnet).
        // Stops advancing to further subnets once a PC responds (after finishing the current subnet
        // so multiple PCs on that same subnet are still discovered).
        for (String prefix : prefixes) {
            if (!active) return;
            boolean alreadyFoundBeforeSubnet = foundAny.get();
            if (alreadyFoundBeforeSubnet) return;

            for (int host = 1; host <= 254; host++) {
                if (!active) return;
                String ip = prefix + "." + host;
                if (!localIps.contains(ip)) {
                    sendSingleProbe(sock, payload, ip);
                }
                if ((host & 15) == 0) {
                    if (!sleepInterruptibly(10L)) return;
                }
            }
            // Brief pause between subnets to let NAT replies arrive cleanly.
            if (!sleepInterruptibly(60L)) return;
            if (foundAny.get()) return;
        }
    }

    private static void sendBroadcastProbes(DatagramSocket sock, byte[] payload) {
        Set<InetAddress> targets = new HashSet<>();
        try {
            targets.add(InetAddress.getByName("255.255.255.255"));
        } catch (Exception ignored) {}

        try {
            Enumeration<NetworkInterface> ifaces = NetworkInterface.getNetworkInterfaces();
            while (ifaces != null && ifaces.hasMoreElements()) {
                NetworkInterface ni = ifaces.nextElement();
                if (!ni.isUp() || ni.isLoopback()) continue;
                for (InterfaceAddress ia : ni.getInterfaceAddresses()) {
                    InetAddress bcast = ia.getBroadcast();
                    if (bcast instanceof Inet4Address) {
                        targets.add(bcast);
                    }
                }
            }
        } catch (Exception ignored) {}

        for (InetAddress target : targets) {
            try {
                sock.send(new DatagramPacket(payload, payload.length, target, DISCOVERY_PORT));
            } catch (Exception ignored) {}
        }
    }

    private static void sendDirectHostProbes(DatagramSocket sock, byte[] payload, List<String> hints) {
        if (hints == null || hints.isEmpty()) return;
        for (String raw : hints) {
            if (raw == null) continue;
            String ip = raw.trim();
            if (isFullIpv4(ip)) {
                sendSingleProbe(sock, payload, ip);
            }
        }
    }

    private static void sendSingleProbe(DatagramSocket sock, byte[] payload, String ipv4) {
        try {
            byte[] addrBytes = parseIpv4Bytes(ipv4);
            if (addrBytes == null) return;
            InetAddress addr = InetAddress.getByAddress(addrBytes);
            sock.send(new DatagramPacket(payload, payload.length, addr, DISCOVERY_PORT));
        } catch (Exception ignored) {}
    }

    private static List<String> buildCandidateSubnetPrefixes(
            Context appCtx, List<String> hints, Set<String> localIps) {
        LinkedHashSet<String> prefixes = new LinkedHashSet<>();

        // 1. Subnets from recent / user-hinted hosts (highest priority — e.g. 192.168.1.4 -> 192.168.1)
        if (hints != null) {
            for (String h : hints) {
                addPrefixFromString(prefixes, h);
            }
        }

        // 2. Upstream gateway & DNS server subnets from Android LinkProperties
        //    (In double-router setups, DNS or gateway often exposes the upstream router's subnet!)
        if (appCtx != null) {
            try {
                ConnectivityManager cm = (ConnectivityManager) appCtx.getSystemService(Context.CONNECTIVITY_SERVICE);
                if (cm != null) {
                    Network[] networks = cm.getAllNetworks();
                    for (Network net : networks) {
                        LinkProperties lp = cm.getLinkProperties(net);
                        if (lp == null) continue;
                        for (RouteInfo r : lp.getRoutes()) {
                            InetAddress gw = r.getGateway();
                            if (gw instanceof Inet4Address && isPrivateIpv4(gw.getAddress())) {
                                addPrefixFromBytes(prefixes, gw.getAddress());
                            }
                        }
                        for (InetAddress dns : lp.getDnsServers()) {
                            if (dns instanceof Inet4Address && isPrivateIpv4(dns.getAddress())) {
                                addPrefixFromBytes(prefixes, dns.getAddress());
                            }
                        }
                        for (LinkAddress la : lp.getLinkAddresses()) {
                            InetAddress addr = la.getAddress();
                            if (addr instanceof Inet4Address && isPrivateIpv4(addr.getAddress())) {
                                addPrefixFromBytes(prefixes, addr.getAddress());
                            }
                        }
                    }
                }
            } catch (Exception ignored) {}
        }

        // 3. Local interface subnets + immediate adjacent /24 subnets (e.g. 192.168.0.x -> 192.168.1.x, 192.168.2.x)
        for (String localIp : localIps) {
            byte[] b = parseIpv4Bytes(localIp);
            if (b == null || !isPrivateIpv4(b)) continue;
            int a = b[0] & 0xFF;
            int bb = b[1] & 0xFF;
            int c = b[2] & 0xFF;
            prefixes.add(a + "." + bb + "." + c);
            if (c + 1 <= 254) prefixes.add(a + "." + bb + "." + (c + 1));
            if (c - 1 >= 0) prefixes.add(a + "." + bb + "." + (c - 1));
            if (c + 2 <= 254) prefixes.add(a + "." + bb + "." + (c + 2));
            if (c - 2 >= 0) prefixes.add(a + "." + bb + "." + (c - 2));
        }

        // 4. Common home/office/hotspot LAN subnets
        Collections.addAll(prefixes, COMMON_LAN_PREFIXES);

        return new ArrayList<>(prefixes);
    }

    private static Set<String> collectLocalIpv4Strings() {
        Set<String> ips = new LinkedHashSet<>();
        try {
            Enumeration<NetworkInterface> ifaces = NetworkInterface.getNetworkInterfaces();
            while (ifaces != null && ifaces.hasMoreElements()) {
                NetworkInterface ni = ifaces.nextElement();
                if (!ni.isUp() || ni.isLoopback()) continue;
                Enumeration<InetAddress> addrs = ni.getInetAddresses();
                while (addrs.hasMoreElements()) {
                    InetAddress addr = addrs.nextElement();
                    if (addr instanceof Inet4Address && !addr.isLoopbackAddress()) {
                        ips.add(addr.getHostAddress());
                    }
                }
            }
        } catch (Exception ignored) {}
        return ips;
    }

    private static void addPrefixFromString(Set<String> out, String raw) {
        if (raw == null) return;
        String s = raw.trim();
        if (s.isEmpty()) return;
        String[] parts = s.split("\\.", -1);
        if (parts.length < 3 || parts.length > 4) return;
        try {
            int a = Integer.parseInt(parts[0]);
            int b = Integer.parseInt(parts[1]);
            int c = Integer.parseInt(parts[2]);
            if (a < 0 || a > 255 || b < 0 || b > 255 || c < 0 || c > 255) return;
            byte[] probe = new byte[]{(byte) a, (byte) b, (byte) c, 1};
            if (isPrivateIpv4(probe)) {
                out.add(a + "." + b + "." + c);
            }
        } catch (NumberFormatException ignored) {}
    }

    private static void addPrefixFromBytes(Set<String> out, byte[] b) {
        if (b == null || b.length != 4) return;
        out.add((b[0] & 0xFF) + "." + (b[1] & 0xFF) + "." + (b[2] & 0xFF));
    }

    private static boolean isPrivateIpv4(byte[] b) {
        if (b == null || b.length != 4) return false;
        int a = b[0] & 0xFF;
        int bb = b[1] & 0xFF;
        if (a == 10) return true;
        if (a == 192 && bb == 168) return true;
        if (a == 172 && bb >= 16 && bb <= 31) return true;
        return a == 100 && bb >= 64 && bb <= 127; // CGNAT / Tailscale
    }

    private static boolean isFullIpv4(String ip) {
        return parseIpv4Bytes(ip) != null;
    }

    private static byte[] parseIpv4Bytes(String ip) {
        if (ip == null || ip.isEmpty()) return null;
        String[] parts = ip.split("\\.", -1);
        if (parts.length != 4) return null;
        byte[] out = new byte[4];
        for (int i = 0; i < 4; i++) {
            String p = parts[i];
            if (p.isEmpty() || p.length() > 3) return null;
            int v = 0;
            for (int j = 0; j < p.length(); j++) {
                char c = p.charAt(j);
                if (c < '0' || c > '9') return null;
                v = v * 10 + (c - '0');
            }
            if (v > 255) return null;
            out[i] = (byte) v;
        }
        return out;
    }

    private boolean sleepInterruptibly(long ms) {
        if (!active) return false;
        try {
            Thread.sleep(ms);
            return active;
        } catch (InterruptedException e) {
            return false;
        }
    }
}
