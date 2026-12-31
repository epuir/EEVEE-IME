package ime.eevee;

import android.content.Context;
import android.util.AtomicFile;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.function.Consumer;

/** A non-executable journal. No API key, raw response, runtime data, device list or chat history. */
final class GenerationDraft {
    private static final ThreadLocal<Channel> WORKER = new ThreadLocal<>();
    final AiProfile.Purpose kind;
    final String request, source, scope;
    String prefix = "", problem = "", failed = "", focus = "";
    boolean complete;
    int segments;
    private long savedAt;
    private int savedLength;
    private final Parts parts=new Parts();

    /** Reuse previously escaped source and output. Each disk write is still an entire atomic
     * JSON document compatible with the original reader. No delta chain to lose on a crash. */
    private static final class Parts {
        private byte[] header;
        private String problem,failed,focus,previous="";
        private ByteArrayOutputStream body;

        void write(GenerationDraft d,String tail,FileOutputStream out) throws JSONException,IOException {
            if (header==null || !d.problem.equals(problem) || !d.failed.equals(failed) || !d.focus.equals(focus)) {
                String json=new JSONObject().put("kind",d.kind.name()).put("scope",d.scope)
                        .put("request",d.request).put("source",d.source).put("problem",d.problem)
                        .put("failed",d.failed).put("focus",d.focus).toString();
                header=(json.substring(0,json.length()-1)+",\"prefix\":\"").getBytes(StandardCharsets.UTF_8);
                problem=d.problem;
                failed=d.failed;
                focus=d.focus;
            }
            // A stream may split an emoji across two callbacks. Wait for the second half instead of
            // persisting a replacement byte in an otherwise resumable program.
            if (!d.complete && !tail.isEmpty() && Character.isHighSurrogate(tail.charAt(tail.length()-1)))
                tail=tail.substring(0,tail.length()-1);
            if (body==null || !tail.startsWith(previous)) {
                previous="";
                body=new ByteArrayOutputStream(Math.max(256,tail.length()));
            }
            if (tail.length()>previous.length()) {
                byte[] delta=JSONObject.quote(tail.substring(previous.length())).getBytes(StandardCharsets.UTF_8);
                body.write(delta,1,delta.length-2);
                previous=tail;
            }
            out.write(header);
            body.writeTo(out);
            out.write(("\",\"complete\":"+d.complete+",\"segments\":"+d.segments+"}").getBytes(StandardCharsets.UTF_8));
            if (d.complete) {
                // Release the potentially large buffers before compiling and trialling the result.
                body=null;
                previous="";
                header=null;
            }
        }
    }

    private static final class Channel {
        final AtomicFile file;
        final Consumer<String> phase, report;
        final Consumer<Integer> count;
        String before;
        Channel(Context c,String id,Consumer<String> phase,Consumer<Integer> count,Consumer<String> report) {
            this.file = file(c,id);
            this.phase = phase;
            this.count = count;
            this.report = report;
        }
    }

    static void attach(Context c,String id,Consumer<String> phase,Consumer<Integer> count) {
        attach(c,id,phase,count,null);
    }
    static void attach(Context c,String id,Consumer<String> phase,Consumer<Integer> count,Consumer<String> report) {
        WORKER.set(new Channel(c,id,phase,count,report));
    }
    static boolean managed() {
        Channel channel=WORKER.get();
        return channel!=null && channel.report!=null;
    }
    static void report(String text) {
        Channel channel=WORKER.get();
        if (channel!=null && channel.report!=null) channel.report.accept(text);
    }
    static void detach() { WORKER.remove(); }

    static void rememberOriginal(AiProfile.Purpose kind,String source) {
        Channel channel=WORKER.get();
        if (channel!=null && channel.report!=null && !source.isEmpty()) channel.before=kind.name()+"\n"+source;
    }
    static String original() {
        Channel channel=WORKER.get();
        return channel==null ? null : channel.before;
    }

    GenerationDraft(AiProfile.Purpose kind,String request,String source,AiProfile profile) {
        this.kind = kind;
        this.request = request;
        this.source = source;
        this.scope = signature(profile);
    }
    private static String signature(AiProfile profile) {
        try {
            byte[] digest = MessageDigest.getInstance("SHA-256").digest(
                    TaskRevision.scope(profile).getBytes(StandardCharsets.UTF_8));
            return android.util.Base64.encodeToString(digest,android.util.Base64.NO_WRAP);
        } catch (NoSuchAlgorithmException impossible) { throw new AssertionError(impossible); }
    }
    void verify(AiProfile profile) throws IOException {
        if (!scope.equals(signature(profile))) throw new IOException("服务、模型或凭据已更换，请切回原配置再续写。");
    }
    private static AtomicFile file(Context c,String id) {
        if (!id.matches("[a-f0-9-]{36}")) throw new IllegalArgumentException("invalid job");
        return new AtomicFile(new File(new File(c.getNoBackupFilesDir(),"generation-parts"),id + ".json"));
    }
    static boolean exists(Context c,String id) {
        if (!id.matches("[a-f0-9-]{36}")) return false;
        File f = file(c,id).getBaseFile();
        return f.isFile() || new File(f.getPath()+".bak").isFile();
    }
    static void clear(Context c,String id) {
        if (id.matches("[a-f0-9-]{36}")) file(c,id).delete();
    }
    static GenerationDraft read(Context c,String id,AiProfile profile) throws IOException {
        try {
            AtomicFile f = file(c,id);
            if (f.getBaseFile().length() > 12L*1024*1024) throw new IOException("草稿过大");
            JSONObject json = new JSONObject(new String(f.readFully(),StandardCharsets.UTF_8));
            GenerationDraft d = new GenerationDraft(AiProfile.Purpose.valueOf(json.getString("kind")),
                    json.getString("request"),json.getString("source"),profile);
            if (!d.scope.equals(json.getString("scope"))) throw new IOException("请切回上次的 AI 服务、模型和密钥后再续写。");
            d.prefix = json.getString("prefix");
            d.complete = json.getBoolean("complete");
            d.failed = json.getString("failed");
            d.problem = json.getString("problem");
            d.focus = json.getString("focus");
            d.segments = json.getInt("segments");
            return d;
        } catch (JSONException | IllegalArgumentException | java.io.FileNotFoundException e) {
            throw new IOException("续写草稿已失效，请从原需求重新生成。");
        }
    }
    static void phase(String name) {
        Channel channel = WORKER.get();
        if (channel != null) channel.phase.accept(name);
    }
    static Consumer<Integer> counter() {
        Channel channel = WORKER.get();
        return channel == null ? null : channel.count;
    }
    void checkpoint(StringBuilder pending,boolean force) throws IOException {
        Channel channel = WORKER.get();
        if (channel == null) return;
        long now = android.os.SystemClock.elapsedRealtime();
        int size = prefix.length() + (pending == null ? 0 : pending.length());
        if (size == 0 && failed.isEmpty() && focus.isEmpty()) return;
        if (!force && savedAt != 0 && now - savedAt < 1400 && size - savedLength < 16384) return;
        boolean interrupted = Thread.interrupted();
        FileOutputStream out = null;
        try {
            String tail = pending == null ? prefix : ProjectProtocol.pending(prefix,pending.toString());
            if (tail.isEmpty() && failed.isEmpty() && focus.isEmpty()) return;
            File dir = channel.file.getBaseFile().getParentFile();
            if (dir == null || !dir.isDirectory() && !dir.mkdirs() && !dir.isDirectory()) throw new IOException("no directory");
            out = channel.file.startWrite();
            parts.write(this,tail,out);
            channel.file.finishWrite(out);
            savedAt = now;
            savedLength = size;
        } catch (JSONException | IOException | RuntimeException e) {
            if (out != null) channel.file.failWrite(out);
            throw new IOException("无法保存续写进度，请检查本机存储空间。");
        } finally {
            if (interrupted) Thread.currentThread().interrupt();
        }
    }
}
