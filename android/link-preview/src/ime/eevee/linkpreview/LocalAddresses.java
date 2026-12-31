package ime.eevee.linkpreview;

import android.content.Context;
import android.net.ConnectivityManager;
import android.net.LinkAddress;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;

import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.NetworkInterface;
import java.net.SocketException;
import java.util.Collections;
import java.util.Enumeration;
import java.util.HashSet;
import java.util.LinkedHashSet;
import java.util.Locale;
import java.util.Set;

final class LocalAddresses {
    private LocalAddresses() {}

    /** Wi-Fi and Ethernet first, then unreported interfaces such as a local hotspot. */
    @SuppressWarnings("deprecation") // One snapshot per panel, including non-default networks.
    static String read(Context context) {
        Set<String> addresses = new LinkedHashSet<>(), excluded = new HashSet<>();
        ConnectivityManager cm = context.getSystemService(ConnectivityManager.class);
        try {
            if (cm != null) for (Network network : cm.getAllNetworks()) {
                LinkProperties properties = cm.getLinkProperties(network);
                NetworkCapabilities caps = cm.getNetworkCapabilities(network);
                if (properties == null || caps == null) continue;
                if (caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
                        || !(caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)
                        || caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET))) {
                    excluded.add(properties.getInterfaceName());
                    continue;
                }
                for (LinkAddress address : properties.getLinkAddresses()) add(addresses, address.getAddress());
            }
        } catch (SecurityException ignored) {
            // ROMs may restrict access to ConnectivityManager data.
        }
        try {
            Enumeration<NetworkInterface> interfaces = NetworkInterface.getNetworkInterfaces();
            while (interfaces != null && interfaces.hasMoreElements()) {
                NetworkInterface nic = interfaces.nextElement();
                String name = nic.getName().toLowerCase(Locale.ROOT);
                if (excluded.contains(nic.getName()) || name.matches("(?:rmnet|ccmni|pdp|tun|ppp|wg|v4-).*")
                        || !nic.isUp() || nic.isLoopback() || nic.isPointToPoint()) continue;
                for (InetAddress address : Collections.list(nic.getInetAddresses())) add(addresses, address);
            }
        } catch (SocketException | SecurityException ignored) {
            // The panel remains available on loopback when disconnected.
        }
        return String.join(" ", addresses);
    }

    private static void add(Set<String> ips, InetAddress address) {
        if (address instanceof Inet4Address && (address.isSiteLocalAddress() || address.isLinkLocalAddress()))
            ips.add(address.getHostAddress());
    }
}
