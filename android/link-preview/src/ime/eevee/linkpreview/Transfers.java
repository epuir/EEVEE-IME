package ime.eevee.linkpreview;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.Proxy;

/** Only called after the user chooses a destination with ACTION_CREATE_DOCUMENT. */
final class Transfers {
    private Transfers() {}

    static void receive(PanelLinks.Download file, OutputStream out) throws IOException {
        if (out == null) throw new IOException("No output stream");
        HttpURLConnection connection =
                (HttpURLConnection) file.uri.toURL().openConnection(Proxy.NO_PROXY);
        try {
            connection.setInstanceFollowRedirects(false);
            connection.setUseCaches(false);
            connection.setConnectTimeout(8000);
            connection.setReadTimeout(90000);
            connection.setRequestProperty("Accept-Encoding", "identity");
            if (connection.getResponseCode() != HttpURLConnection.HTTP_OK)
                throw new IOException("Transfer unavailable");
            long length = connection.getContentLengthLong();
            if (length < 1 || length > 512L * 1024 * 1024
                    || !"application/octet-stream".equalsIgnoreCase(connection.getContentType()))
                throw new IOException("Invalid transfer headers");
            try (InputStream in = connection.getInputStream()) {
                byte[] chunk = new byte[64 * 1024];
                long copied = 0;
                int read;
                while ((read = in.read(chunk)) != -1) {
                    if (Thread.currentThread().isInterrupted() || read > length - copied)
                        throw new IOException("Transfer interrupted");
                    out.write(chunk, 0, read);
                    copied += read;
                }
                if (copied != length) throw new IOException("Incomplete transfer");
            }
        } finally {
            connection.disconnect();
        }
    }
}
