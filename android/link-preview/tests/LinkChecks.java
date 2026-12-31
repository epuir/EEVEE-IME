package ime.eevee.linkpreview;

import com.sun.net.httpserver.HttpServer;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.net.InetSocketAddress;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.concurrent.atomic.AtomicInteger;

/** Runs on the build machine. No device, LAN listener or user files are needed. */
public final class LinkChecks {
    private static final String TICKET = "abcd_0123456789-ABcd_0123456789-";

    public static void main(String[] args) throws Exception {
        links();
        receive();
        System.out.println("Link checks passed: navigation, filenames, single GET, redirects, truncation");
    }

    private static void check(boolean condition) {
        if (!condition) throw new AssertionError();
    }

    private static void links() {
        String root = "http://127.0.0.1:54123/";
        PanelLinks links = new PanelLinks(root + "#owner=local");
        check(links.isLocal(root + "app.js"));
        check(links.isReturnPath(root + "return"));
        check(!links.isReturnPath(root + "return?target=other"));
        check(!links.isLocal("http://127.0.0.1:54123@example.org/"));
        check(!links.isLocal("http://127.0.0.1:5412/"));
        check(!links.isLocal("file:///sdcard/panel.html"));
        check(PanelLinks.isRoom("http://192.168.1.8:51234/"));
        check(PanelLinks.isRoom("http://172.31.20.4:65535/#join=" + TICKET));
        check(PanelLinks.isRoom("http://10.0.2.2:1024/"));
        for (String bad : new String[]{"172.32.0.1:5167/", "8.8.8.8:5167/", "127.0.0.1:5167/",
                "10.0.0.300:5167/", "10.01.0.1:5167/", "10.0.0.1:65536/", "10.0.0.1:80/",
                "10.0.0.1:5167/#owner=key", "10.0.0.1:5167/receive/" + TICKET,
                "10.0.0.1:5167/?leak", "10.0.0.1@evil.test:5167/"}) {
            check(!PanelLinks.isRoom("http://" + bad));
        }

        String path = root + "receive/" + TICKET;
        check(links.download(path + "?name=%E4%BC%8A%E5%B8%83%20%2B.png").name.equals("伊布 +.png"));
        check(links.download(path + "?name=..%2Fx%5Cy%0D%0A%E2%80%AE.txt").name.equals("_x_y___.txt"));
        check(links.download(path + "?name=..").name.equals("伊布互联-文件"));
        check(links.download(path + "?name=bad%").name.equals("伊布互联-文件"));
        String longName = String.join("", java.util.Collections.nCopies(100, "🚀")) + ".png";
        String limited = links.download(path + "?name=" + longName).name;
        check(limited.endsWith(".png") && limited.getBytes(StandardCharsets.UTF_8).length < 255);
        for (String bad : new String[]{root + "receive/a", path + "/", path + "#admin", path + "?url=x",
                path + "?name=a&x=y", path + "%2f", path.replace("127.0.0.1", "10.0.2.2")}) {
            check(links.download(bad) == null);
        }
    }

    private static void receive() throws IOException {
        AtomicInteger requests = new AtomicInteger();
        byte[] body = new byte[200001];
        for (int i = 0; i < body.length; i++) body[i] = (byte) i;
        HttpServer server = HttpServer.create(new InetSocketAddress("127.0.0.1", 0), 0);
        String root = "http://127.0.0.1:" + server.getAddress().getPort() + "/";
        String path = "receive/" + TICKET;
        server.createContext("/", exchange -> {
            int attempt = requests.incrementAndGet();
            exchange.getResponseHeaders().set("Connection", "close");
            exchange.getResponseHeaders().set("Content-Type", "application/octet-stream");
            try {
                if (!exchange.getRequestMethod().equals("GET")
                        || !exchange.getRequestURI().toString().equals("/" + path)) {
                    exchange.sendResponseHeaders(400, -1);
                } else if (attempt == 2) {
                    exchange.getResponseHeaders().set("Location", root + "probe");
                    exchange.sendResponseHeaders(302, -1);
                } else {
                    exchange.sendResponseHeaders(200, body.length);
                    exchange.getResponseBody().write(body, 0, attempt == 1 ? body.length : 100);
                }
            } finally {
                exchange.close();
            }
        });
        server.start();
        try {
            PanelLinks.Download file = new PanelLinks(root).download(root + path + "?name=demo.txt");
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            check(requests.get() == 0);
            Transfers.receive(file, out);
            check(requests.get() == 1 && Arrays.equals(body, out.toByteArray()));
            for (int i = 2; i <= 3; i++) {
                try {
                    Transfers.receive(file, new ByteArrayOutputStream());
                    throw new AssertionError("Redirect or incomplete file was accepted");
                } catch (IOException expected) {
                    check(requests.get() == i);
                }
            }
        } finally {
            server.stop(0);
        }
    }
}
