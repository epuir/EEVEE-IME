package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.SystemClock;
import android.util.Base64;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.function.Consumer;
import java.util.regex.Pattern;

/** One foreground sound channel per sandbox. Native controls own all grants and gain. */
final class SynthBus implements AutoCloseable {
    static final int EXAMPLE = 7;
    static final int DEFAULT_LEVEL = 35;
    static final String PREFIX = "voice_";
    private static final Pattern USE = Pattern.compile("\\.\\s*sound\\b|\\[\\s*['\"]sound['\"]\\s*\\]|\\{\\s*sound\\s*[,}]");
    private static final Pattern REQUEST = Pattern.compile("(?i)合成器|声音合成|合成声音|声音引擎|音频引擎|音效|发出.{0,8}声|发声|"
            + "带(?:上|有)?声音|有声特效|拨弦|敲击声|打击乐|风铃|鼓机|白噪|(?:声音|声响)随|"
            + "雨声|雷声|水滴声|风声|鸟鸣|白噪音|白噪声|钢琴|琴键|架子鼓|打击垫|乐器|弹奏|演奏|"
            + "音调|音高|音色|振荡器|混响|合成.{0,12}(?:声|音)|(?:点击|摇晃|倾斜|滑动|碰撞).{0,8}(?:响|声音)|synthesizer");
    private static final LinkedHashSet<SynthBus> sessions = new LinkedHashSet<>();
    private static Consumer<String> probe;
    private final Context app;
    final String key, title;
    private boolean paused, closed, enabled;
    private long last;
    private final long[] history = new long[60];
    private int position;
    private float credits = 16;
    private Consumer<Boolean> status;
    private volatile int generation;

    SynthBus(Context context, String source, String title) {
        app = context.getApplicationContext();
        key = key(source);
        this.title = title;
        sessions.add(this);
        sync();
    }

    static boolean uses(String source) { return source != null && USE.matcher(source).find(); }
    static boolean requested(String text) { return REQUEST.matcher(text).find(); }

    static String title(String source) {
        String id = key(source);
        for (SynthBus bus : sessions) if (bus.key.equals(id)) return bus.title;
        return CodeBook.html(source) ? CodeBook.title(source) : "自由特效";
    }

    static String api(String name) {
        return """
                如需合成声音，只调用 %1$s，用户在原生「声音」面板为当前作品开启。无须麦克风或音频文件，不能调用 Web Audio、Audio 或 TTS。
                %1$s.play({id:'bell',wave:'sine',freq:510,endFreq:330,duration:.23,gain:.22,pan:0,attack:.008,decay:.06,sustain:.5,release:.14,lowpass:9000,highpass:30,delay:.18,echo:.15,reverb:.1})
                均为可选参数。时间单位秒，wave 可为 sine/triangle/square/saw/noise/custom。custom 必须附 table 为 2..128 个 -1..1 的单周期采样。
                freq/endFreq 20..12000 Hz，duration 0.01 到 8，attack/decay 0..2，release 0..1，delay 0.01 到 0.8，pan -1左..1右，滤波单位 Hz，其他值 0..1。
                id 为 1..64 字符的字符串。同 id 重触发，省略则叠加。%1$s.set('bell',{freq:380,gain:.2,pan:.3}) 可更新声音，加 duration 可续音。
                %1$s.stop('bell') 松开该声音，%1$s.stop() 全停。每个画面最多12个并发音，所有指令合计每秒不超过60条，拖动要节流。
                只在需要的事件发生时发声，勿逐帧触发。用短音、低音量，避免用播放频谱触发自身回授。关闭声音时仍要有视觉反馈。
                %1$s.enabled 为当前是否允许发声的布尔值。开启后可按手势或传感器实时控制声音，set 的 duration 从更新时起重新计时。
                """.replace("%1$s", name);
    }

    static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("synth_controls_v1", Context.MODE_PRIVATE);
    }

    // Identical source keeps its consent when saved. AI edits always get a different key.
    static String key(String source) {
        try {
            byte[] digest = MessageDigest.getInstance("SHA-256").digest(source.getBytes(StandardCharsets.UTF_8));
            return PREFIX + Base64.encodeToString(digest, Base64.NO_WRAP | Base64.URL_SAFE);
        } catch (NoSuchAlgorithmException impossible) { throw new AssertionError(impossible); }
    }

    static int level(Context c) {
        return prefs(c).getBoolean("muted", false) ? 0 : prefs(c).getInt("level", DEFAULT_LEVEL);
    }

    static void update(Context c) {
        SynthOutput.level(level(c));
        for (SynthBus bus : new ArrayList<>(sessions)) bus.sync();
    }

    static void allow(Context c, String key, String title, boolean value) {
        SharedPreferences.Editor edit = prefs(c).edit();
        if (value) edit.putString(key, title);
        else edit.remove(key);
        edit.apply();
        update(c);
    }

    void listen(Consumer<Boolean> listener) { status = listener; }
    boolean enabled() { return enabled; }
    int generation() { return generation; }

    private void sync() {
        boolean next = !closed && !paused && prefs(app).contains(key) && level(app) > 0;
        if (next == enabled) return;
        enabled = next;
        if (!next) {
            generation++;
            SynthOutput.cancel(this);
        } else {
            credits = 16;
            SynthOutput.level(level(app));
        }
        if (status != null) status.accept(enabled);
    }

    void pause(boolean value) {
        paused = value;
        sync();
    }

    void send(String json) {
        if (closed || paused || json == null || json.length() > 4096 || json.isEmpty()) return;
        if (probe != null) probe.accept(json);
        if (!enabled || !shape(json)) return;
        long now = SystemClock.elapsedRealtime();
        credits = Math.min(16, credits + (now - last) * .06f);
        last = now;
        if (credits < 1 || history[position] != 0 && now - history[position] < 1000) return;
        history[position] = now;
        position = (position + 1) % history.length;
        credits--;
        SynthOutput.offer(this, json, now);
    }

    // Accept only a flat command with an optional numeric table before invoking a JSON parser.
    static boolean shape(String json) {
        if (!json.startsWith("{") || !json.endsWith("}")) return false;
        boolean string = false, array = false;
        for (int i = 1; i < json.length()-1; i++) {
            char ch = json.charAt(i);
            if (ch == '"') string = !string;
            else if (string) {
                if (ch == '\\') i++;
            } else if (ch == '[' && !array) array = true;
            else if (ch == ']' && array) array = false;
            else if (ch == '{' || ch == '}' || ch == '[' || ch == ']' || ch == '\'' || ch == '/' || ch == '#') return false;
        }
        return !string && !array;
    }

    static void observeForTests(Consumer<String> callback) { probe = callback; }

    static void reportFailure() {
        new android.os.Handler(android.os.Looper.getMainLooper()).post(() -> {
            for (SynthBus bus : sessions) if (bus.enabled) {
                android.widget.Toast.makeText(bus.app, "合成声音暂时无法播放，请稍后再试", android.widget.Toast.LENGTH_SHORT).show();
                break;
            }
        });
    }

    @Override public void close() {
        if (closed) return;
        closed = true;
        status = null;
        sessions.remove(this);
        sync();
    }
}
