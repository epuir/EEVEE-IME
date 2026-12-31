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
    static final int EXAMPLE = 7, STUDIO = 21;
    private static final Pattern STUDIO_SOURCE = Pattern.compile("\\.\\s*(?:score|onStudio|studio|pcm)\\s*\\(");
    private static final Pattern MUSIC = Pattern.compile("(?i)(?:音频|音乐)工作站|编曲|作曲|写歌|配乐|多轨|混音|采样器|钢琴卷帘|鼓点|节拍器|编一首|"
            + "(?:做|合成|生成|创作|编|写|播放).{0,18}(?:曲子|乐曲|音乐|歌曲|一首歌|旋律|伴奏|舞曲|一首曲|首.{0,6}歌)|"
            + "录音.{0,6}(?:器|采样|导出|轨道)|(?:导出|导入).{0,8}(?:wav|音轨|采样|音频)|\\b(?:daw|sequencer|sampler)\\b");

    static boolean workstation(String source) { return uses(source) && STUDIO_SOURCE.matcher(source).find(); }
    static boolean arrangement(String request) { return MUSIC.matcher(request).find(); }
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
    private final boolean widget;
    private boolean widgetAllowed;
    final String key, title;
    private boolean paused, closed, enabled;
    private long last;
    private final long[] history = new long[60];
    private int position;
    private float credits = 16;
    private Consumer<Boolean> status;
    private StudioSession studio;

    StudioSession studio(Consumer<String> changed) {
        if (closed) throw new IllegalStateException("Sound bus closed");
        if (studio == null) {
            studio = new StudioSession(changed);
            studio.sync(enabled, level(app));
        }
        return studio;
    }
    void studioReady() { if (studio != null) studio.report(); }
    private volatile int generation;

    SynthBus(Context context, String source, String title) {
        this(context,source,title,false);
    }

    // Pinning an already audible program must not grant its copies sound.
    static SynthBus widget(Context context,String source,String title) {
        return new SynthBus(context,source,title,true);
    }

    private SynthBus(Context context,String source,String title,boolean widget) {
        this.widget=widget;
        app = context.getApplicationContext();
        key = key(source);
        this.title = title;
        sessions.add(this);
        sync();
    }

    static boolean uses(String source) { return source != null && (USE.matcher(source).find() || SpeechSpec.foreground(source)); }
    static boolean requested(String text) { return REQUEST.matcher(text).find() || arrangement(text); }

    static String title(String source) {
        String id = key(source);
        for (SynthBus bus : sessions) if (bus.key.equals(id)) return bus.title;
        return CodeBook.html(source) ? CodeBook.title(source) : "自由特效";
    }

    static String api(String name) {
        return """
                如需合成声音，只调用 %1$s，用户在原生「声音」面板为当前作品开启。无须麦克风或音频文件，不能调用 Web Audio、Audio 或浏览器语音。
                %1$s.play({id:'bell',wave:'sine',freq:510,endFreq:330,duration:.23,gain:.22,pan:0,attack:.008,decay:.06,sustain:.5,release:.14,lowpass:9000,highpass:30,delay:.18,echo:.15,reverb:.1})
                均为可选参数。时间单位秒，wave 可为 sine/triangle/square/saw/noise/custom。custom 必须附 table 为 2..512 个 -1..1 的单周期采样，建议保留三位小数，指令总长不超过 4096 字符。
                freq/endFreq 20..20000 Hz，最高为输出采样率的 45%，duration 0.01 到 8，attack/decay 0..2，release 0..1，delay 0.01 到 0.8，pan -1左..1右，滤波单位 Hz，其他值 0..1。
                id 为 1..64 字符的字符串。同 id 重触发，省略则叠加。%1$s.set('bell',{freq:380,gain:.2,pan:.3}) 可更新声音，加 duration 可续音。
                %1$s.stop('bell') 松开该声音，%1$s.stop() 全停。每个画面最多16个并发音，所有指令合计每秒不超过60条，拖动要节流。
                只在需要的事件发生时发声，勿逐帧触发。用短音、低音量，避免用播放频谱触发自身回授。关闭声音时仍要有视觉反馈。
                %1$s.enabled 为当前是否允许发声的布尔值。开启后可按手势或传感器实时控制声音，set 的 duration 从更新时起重新计时。
                """.replace("%1$s", name) + studioApi(name);
    }

    static String studioApi(String name) {
        return """
                原创编曲、长曲与节拍交给原生音频时钟。用代码生成完整段落和音符，不用逐帧播放或定时器排音。s=%1$s。
                s.score({bpm:112,beats:64,loop:false,tracks:[{id:'t1',gain:.6,pan:0,mute:false,solo:false,instrument:{wave:'triangle',attack:.01,decay:.08,sustain:.7,release:.15,highpass:0,lowpass:0,delay:.2,echo:0,reverb:0,detune:0},notes:[{at:0,note:60,len:.5,vel:.7}]}]}) 整体换谱，随后 s.start(0)。s.pause()，s.seek(拍)，s.stop()。start 参数是起始拍。
                beats、at、len 单位拍，note 是 MIDI 音高 0..127，vel 0..1。20..400 BPM，最多24轨、8192音符、30分钟、1.5MiB。ADSR时间秒，gain 0..2，detune 音分。s.control('t1',{gain:.6,pan:0,mute:false}) 实时推子须同时给三个值，可联动传感器。
                波表 wave:'custom',table 为 2..4096 点。自编采样和 DSP 用 {wave:'sample',root:60,rate:24000,pcm:s.pcm((t,i)=>振幅函数(t,i),时长秒,24000)}，t 秒，i 索引，-1..1，全曲最多96000点。PCM 仅生成一次，别写入存档。
                """.replace("%1$s", name) + (name.equals("f.sound") ?
                "特效在 draw(f) 用 f.sound.state 读取 playing,beat,bpm,peak 联动画面。开启声音后只初始化一次，避免逐帧换谱。\n" :
                "s.onStudio(v=>{}) 返回取消函数，v 含 enabled、playing、beat、beats、bpm、peak、busy、message、samples 数组。桌面、特效可根据拍位和峰值做同步。\n");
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
        SpeechEngine.updateLevel(c);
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

    void widgetSound(boolean allowed) {
        if (!widget || closed) return;
        widgetAllowed=allowed;
        sync();
    }

    private void sync() {
        boolean next = !closed && !paused && (widget ? widgetAllowed : prefs(app).contains(key)) && level(app) > 0;
        if (next == enabled) {
            if (studio != null) studio.sync(next, level(app));
            return;
        }
        enabled = next;
        if (!next) {
            generation++;
            SynthOutput.cancel(this);
        } else {
            credits = 16;
            SynthOutput.level(level(app));
        }
        if (status != null) status.accept(enabled);
        if (studio != null) studio.sync(next, level(app));
    }

    void pause(boolean value) {
        paused = value;
        sync();
    }

    void send(String json) {
        if (closed || paused || json == null || json.length() > 4096 || json.isEmpty()) return;
        if (studio != null && json.equals("{\"op\":\"stop\"}")) studio.stop();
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
        if (studio != null) { studio.close(); studio = null; }
        sessions.remove(this);
        sync();
    }
}
