package com.wavebridge.mobile;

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
import java.util.Enumeration;
import java.util.HashSet;
import java.util.Set;

/**
 * Automatic LAN discovery for WaveBridge Desktop instances on UDP port 38652.
 * Sends active broadcast probes and receives unicast replies (works across routers without multicast lock).
 */
public final class LanDiscoverer {
    public static final int DISCOVERY_PORT = 38652;
    private static final String PROBE_MSG = "WAVEBRIDGE_DISCOVER/2";
    private static final String RESPONSE_PREFIX = "WAVEBRIDGE_HERE/2|";

    public interface Callback {
        void onDeviceFound(String ip, String hostName);
    }

    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private volatile boolean active;
    private DatagramSocket probeSocket;
    private Thread workerThread;

    public void start(Callback callback) {
        if (active) return;
        active = true;
        workerThread = new Thread(() -> runLoop(callback), "WaveBridge-discover");
        workerThread.setDaemon(true);
        workerThread.start();
    }

    public void stop() {
        active = false;
        DatagramSocket s = probeSocket;
        probeSocket = null;
        if (s != null) {
            try { s.close(); } catch (Exception ignored) {}
        }
        Thread t = workerThread;
        workerThread = null;
        if (t != null) t.interrupt();
    }

    private void runLoop(Callback callback) {
        try {
            DatagramSocket sock = new DatagramSocket(null);
            sock.setReuseAddress(true);
            sock.setBroadcast(true);
            // Bind to discovery port if free so we also catch passive Desktop beacons; fallback to ephemeral port.
            try {
                sock.bind(new InetSocketAddress(DISCOVERY_PORT));
            } catch (Exception e) {
                sock.bind(new InetSocketAddress(0));
            }
            sock.setSoTimeout(1200);
            probeSocket = sock;

            byte[] probeBytes = PROBE_MSG.getBytes(StandardCharsets.UTF_8);
            byte[] rxBuf = new byte[512];
            DatagramPacket rx = new DatagramPacket(rxBuf, rxBuf.length);
            long lastProbeMs = 0L;

            while (active) {
                long now = System.currentTimeMillis();
                if (now - lastProbeMs >= 1400L) {
                    sendProbes(sock, probeBytes);
                    lastProbeMs = now;
                }

                try {
                    rx.setLength(rxBuf.length);
                    sock.receive(rx);
                    String msg = new String(rx.getData(), rx.getOffset(), rx.getLength(), StandardCharsets.UTF_8).trim();
                    if (msg.startsWith(RESPONSE_PREFIX)) {
                        String[] parts = msg.split("\\|");
                        if (parts.length >= 2) {
                            String ip = parts[1].trim();
                            String name = parts.length >= 4 ? parts[3].trim() : "";
                            if (ip.isEmpty() && rx.getAddress() != null) {
                                ip = rx.getAddress().getHostAddress();
                            }
                            if (ip != null && !ip.isEmpty()) {
                                final String foundIp = ip;
                                final String foundName = name;
                                mainHandler.post(() -> {
                                    if (active) callback.onDeviceFound(foundIp, foundName);
                                });
                            }
                        }
                    }
                } catch (SocketTimeoutException ignored) {
                    // Timeout triggers next probe cycle.
                }
            }
        } catch (Exception ignored) {
        } finally {
            DatagramSocket s = probeSocket;
            probeSocket = null;
            if (s != null) {
                try { s.close(); } catch (Exception ignored) {}
            }
        }
    }

    private static void sendProbes(DatagramSocket sock, byte[] payload) {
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
}
