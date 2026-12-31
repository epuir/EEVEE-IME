package ime.eevee;

import android.content.Context;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.AtomicFile;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.File;
import java.io.FileNotFoundException;
import java.io.FileOutputStream;
import java.io.IOException;
import java.security.KeyStore;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

/** Only explicit preferences and bounded counters persist. No prompts, replies, pages or images. */
final class OwnerMemory {
    private static final String STORE = "AndroidKeyStore";
    private static final int LIMIT = 1_000_000;
    private static final String[] TONES = {"自动", "温柔", "活泼", "沉稳"};
    private static final String[] LENGTHS = {"随内容调整", "简短", "详细"};
    private static final String[] TASKS = {"", "聊天和代写", "编程和命令", "学习和查资料", "日常规划"};
    private static final Pattern NAME = Pattern.compile("[A-Za-z0-9\u3400-\u4dbf\u4e00-\u9fff]{1,6}");
    private static final Pattern QUERY = Pattern.compile(
            "(?:伊布[，, ]*)?(?:查看主人记忆|看看主人记忆|主人记忆|你记得我什么|你都记得我什么|你对我了解多少|你记得我的哪些偏好)[？?。！!]*");
    private static final Pattern PRIVATE = Pattern.compile(
            "密码|密钥|验证码|身份证|银行卡|私钥|助记词|登录码|支付码|授权码|动态口令|sk-[a-z0-9_-]{8}|bearer\\s+\\S+"
            + "|(?:password|token|secret|api[ _-]?key|passcode)\\s*[:：= ]|\\d{11}|[\\w.+-]@[\\w.-]+\\.\\w+|https?://|www\\.",
            Pattern.CASE_INSENSITIVE);
    private static final Pattern EXACT = Pattern.compile("翻译|照抄|原样|一字不改|原封不动|只输出|只返回|JSON", Pattern.CASE_INSENSITIVE);
    private static final Pattern[] CATEGORY = {
            Pattern.compile("回复|回一下|回消息|代写|写一?[封句段]|文案|润色|安利|群里|朋友圈|发给|聊天"),
            Pattern.compile("代码|编程|函数|脚本|终端|命令行|编译|调试|正则表达式|PowerShell|Python|JavaScript", Pattern.CASE_INSENSITIVE),
            Pattern.compile("学习|资料|解释|教程|查一?下|怎么|为什么|讲讲|科普|总结|原理|介绍"),
            Pattern.compile("行程|攻略|旅行|旅游|规划|计划|安排|日程|清单|预算")
    };
    private static final Pattern[] VOICE = {
            Pattern.compile("温柔|温和|暖心|亲切|体贴|柔和|贴心"),
            Pattern.compile("活泼|俏皮|可爱|幽默|风趣|逗趣|调皮|轻松点|搞笑"),
            Pattern.compile("正式|沉稳|严谨|严肃|稳重|商务|专业一点")
    };
    private static final Pattern[] LENGTH = {
            Pattern.compile("简短|简洁|精简|简练|简明|短一?些|短一?点|说短|简单一?点|直接一?点|长话短说|言简意赅|一句话|两句话|只说重点|只给结论|直奔主题|直接说重点|不要太长|别太长|别啰嗦"),
            Pattern.compile("详细|细致|详尽|多写一?点|展开说|展开讲|讲细|说细|具体一?点|解释清楚|一步一步|分步讲")
    };
    private static final Pattern NEGATED = Pattern.compile("(?:不|别|无需|避免|勿|禁止|不要|不用|拒绝)(?:再|太|那么|这么|过于|写得|说得|用|很|更|太过){0,3}$");
    private static final Pattern TONE_START = Pattern.compile("(?:语气|口吻|风格|写得|说得|说话|回复|回答|表达|措辞|文案)(?:再|稍微|更|要|请|保持|尽量|偏)?$");
    private static final Pattern TONE_END = Pattern.compile("^(?:一?[点些]|的?(?:语气|口吻|风格|写法|方式|文案|表达|回复|回答|地写|地说)|[，。！？!?]|$)");
    private static final Pattern QUOTES = Pattern.compile("[“「『\"‘][^”」』\"’]*[”」』\"’]|[\u0060][^\u0060]*[\u0060]");

    private static OwnerMemory instance;
    static synchronized OwnerMemory store(Context context) {
        if (instance == null) instance = new OwnerMemory(new File(context.getNoBackupFilesDir(), "owner-v1.dat"),
                context.getPackageName() + ".owner.v1");
        return instance;
    }

    static Snapshot view(Context context) { return store(context).view(); }
    static Turn begin(Context context, String prompt) { return store(context).begin(prompt); }
    static boolean isQuery(String prompt) {
        if (prompt == null) return false;
        String query = prompt.trim();
        if (query.startsWith("<") && query.endsWith(">")) query = query.substring(1, query.length() - 1).trim();
        return QUERY.matcher(query).matches();
    }

    static String describe(Context context) {
        Snapshot data = view(context);
        if (!data.problem.isEmpty()) return data.problem;
        if (!data.enabled) return "主人记忆已关闭。可在「主人记忆」中设置称呼、语气和篇幅。";
        return data.greeting + "\n" + data.summary + "\n" + (data.learn
                ? "我会留意你反复提出的表达要求。" : "自动学习已暂停。") + "可在「主人记忆」中修改或清空。";
    }

    private static final class State {
        boolean enabled, learn;
        String nickname = "主人";
        int tone, detail, count;
        int[] tones = new int[3], lengths = new int[2], tasks = new int[4];

        State copy(boolean keepLearning) {
            State next = new State();
            next.nickname = nickname;
            next.enabled = enabled;
            next.learn = learn;
            next.tone = tone;
            next.detail = detail;
            if (keepLearning) {
                next.count = count;
                next.tones = tones.clone();
                next.lengths = lengths.clone();
                next.tasks = tasks.clone();
            }
            return next;
        }

        int voice() { return tone != 0 ? tone : Math.max(1, lead(tones, 2)); }
        int length() { return detail != 0 ? detail : lead(lengths, 2); }
    }

    static final class Snapshot {
        final boolean enabled, learn;
        final String nickname, greeting, summary, problem;
        final int tone, detail, count, effectiveTone, effectiveDetail, favorite, level;

        private Snapshot(State s, String problem) {
            this.problem = problem;
            enabled = s.enabled;
            learn = s.learn;
            nickname = s.nickname;
            tone = s.tone;
            detail = s.detail;
            count = s.count;
            effectiveTone = s.voice();
            effectiveDetail = s.length();
            favorite = lead(s.tasks, 3);
            level = count >= 20 ? 2 : count >= 5 ? 1 : 0;
            greeting = nickname + switch (effectiveTone) {
                case 3 -> "，我在。";
                case 2 -> level == 0 ? "，来啦！" : "，又见面啦！";
                default -> level == 0 ? "，我在听。" : level == 1 ? "，回来啦。" : "，我陪你呀。";
            };
            String stage = level == 0 ? "初识" : level == 1 ? "渐渐熟悉" : "很有默契";
            summary = stage + " · " + (count == 0 ? "还在慢慢了解你" : "已一起完成 " + count + " 次指令")
                    + (favorite == 0 ? "" : " · 最常用的是" + TASKS[favorite])
                    + "\n" + (tone != 0 ? "固定语气" : lead(s.tones, 2) != 0 ? "学到的语气" : "初始语气")
                    + "「" + TONES[effectiveTone] + "」，" + (effectiveDetail == 0 ? LENGTHS[0]
                    : (detail != 0 ? "固定篇幅" : "偏好篇幅") + "「" + LENGTHS[effectiveDetail] + "」") + "。";
        }
    }

    private static int lead(int[] scores, int minimum) {
        int top = minimum - 1, result = 0;
        for (int i = 0; i < scores.length; i++) {
            if (scores[i] > top) {
                result = i + 1;
                top = scores[i];
            } else if (scores[i] == top) result = 0;
        }
        return result;
    }

    // Negative or conflicting cues suppress the learned hint without voting for any style.
    private static int cue(Pattern[] cues, String own) {
        int found = 0;
        for (int i = 0; i < cues.length; i++) {
            Matcher match = cues[i].matcher(own);
            if (!match.find()) continue;
            String before = own.substring(0, match.start());
            if (found != 0 || NEGATED.matcher(before).find()) return -1;
            if (cues == VOICE && !TONE_START.matcher(before).find()
                    && !TONE_END.matcher(own.substring(match.end())).find()) continue;
            found = i + 1;
        }
        return found;
    }

    private static int category(String own) {
        if (CATEGORY[1].matcher(own).find()) return 2;
        if (CATEGORY[0].matcher(own).find()) return 1;
        if (CATEGORY[3].matcher(own).find()) return 4;
        return CATEGORY[2].matcher(own).find() ? 3 : 0;
    }

    private static String style(int tone, int detail) {
        if (tone == 0 && detail == 0) return "";
        return "\n仅在用户没有指定、且符合场合时参考以下表达偏好。"
                + (tone == 1 ? "语气温柔自然。" : tone == 2 ? "语气轻松活泼。" : tone == 3 ? "语气沉稳得体。" : "")
                + (detail == 1 ? "尽量简短，先讲重点。" : detail == 2 ? "需要时分步讲清细节。" : "")
                + "本次指令和既定格式优先。不给代写内容加私人称呼，不谈偏好或记忆，不影响代码、原文翻译和精确值。";
    }

    synchronized Turn begin(String prompt) {
        return begin(prompt, false);
    }

    synchronized Turn begin(String prompt, boolean persona) {
        if (!state.enabled || prompt == null || prompt.length() > 8000 || prompt.trim().isEmpty()
                || isQuery(prompt) || PRIVATE.matcher(prompt).find()) return null;
        String own = QUOTES.matcher(prompt).replaceAll(" ").split("[\\r\\n:：]", 2)[0];
        int task = category(own);
        boolean exact = task == 2 || EXACT.matcher(own).find();
        int tone = exact ? 0 : cue(VOICE, own);
        int detail = exact ? 0 : cue(LENGTH, own);
        String hint = exact ? "" : style(!persona && tone == 0 ? state.voice() : 0, detail == 0 ? state.length() : 0);
        return new Turn(hint, task, tone, detail);
    }

    // A pending turn contains only numeric signals and a fixed style hint.
    final class Turn {
        final String hint;
        private final int epoch, task, tone, detail;
        private boolean done;

        private Turn(String hint, int task, int tone, int detail) {
            epoch = revision;
            this.hint = hint;
            this.task = task;
            this.tone = tone;
            this.detail = detail;
        }

        boolean current() { return revision == epoch; }

        void complete() {
            synchronized (OwnerMemory.this) {
                if (done || !current() || !state.enabled || !state.learn) return;
                done = true;
                State next = state.copy(true);
                next.count = Math.min(LIMIT, next.count + 1);
                if (task != 0) next.tasks[task - 1] = Math.min(LIMIT, next.tasks[task - 1] + 1);
                if (next.tone == 0) vote(next.tones, tone);
                if (next.detail == 0) vote(next.lengths, detail);
                try {
                    save(next, false);
                } catch (IOException ignored) {
                    // A failed preference update must not discard a successful answer.
                }
            }
        }
    }

    private static void vote(int[] scores, int signal) {
        if (signal <= 0) return;
        for (int i = 0; i < scores.length; i++) {
            scores[i] = i == signal - 1 ? Math.min(4, scores[i] + 1) : Math.max(0, scores[i] - 1);
        }
    }

    private final AtomicFile file;
    private final String alias;
    private State state = new State();
    private volatile int revision;
    private String problem = "";

    OwnerMemory(File path, String alias) {
        this.alias = alias;
        file = new AtomicFile(path);
        try (DataInputStream input = new DataInputStream(file.openRead())) {
            if (path.length() < 28 || path.length() > 512) throw new IOException();
            byte[] iv = new byte[12], payload = new byte[(int) path.length() - iv.length];
            input.readFully(iv);
            input.readFully(payload);
            State loaded = new State();
            try (DataInputStream data = new DataInputStream(new ByteArrayInputStream(cipher(iv).doFinal(payload)))) {
                if (data.readUnsignedByte() != 1) throw new IOException();
                loaded.enabled = data.readBoolean();
                loaded.learn = data.readBoolean();
                loaded.nickname = data.readUTF();
                loaded.tone = data.readUnsignedByte();
                loaded.detail = data.readUnsignedByte();
                loaded.count = data.readInt();
                if (!NAME.matcher(loaded.nickname).matches() || loaded.tone > 3 || loaded.detail > 2
                        || loaded.count < 0 || loaded.count > LIMIT) throw new IOException();
                for (int[] scores : new int[][]{loaded.tones, loaded.lengths, loaded.tasks}) {
                    for (int i = 0; i < scores.length; i++) {
                        scores[i] = data.readInt();
                        if (scores[i] < 0 || scores[i] > LIMIT) throw new IOException();
                    }
                }
                if (data.read() != -1) throw new IOException();
            }
            state = loaded;
        } catch (Exception unreadable) {
            if (!(unreadable instanceof FileNotFoundException && !path.exists())) {
                problem = "主人记忆无法读取，已暂停。原有资料已保留，可清空后重新设置。";
            }
        }
    }

    synchronized Snapshot view() { return new Snapshot(state, problem); }

    private Cipher cipher(byte[] iv) throws Exception {
        KeyStore keys = KeyStore.getInstance(STORE);
        keys.load(null);
        SecretKey key = (SecretKey) keys.getKey(alias, null);
        if (key == null && iv == null) {
            KeyGenerator generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, STORE);
            generator.init(new KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                    .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                    .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build());
            key = generator.generateKey();
        }
        Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
        if (iv == null) cipher.init(Cipher.ENCRYPT_MODE, key);
        else cipher.init(Cipher.DECRYPT_MODE, key, new GCMParameterSpec(128, iv));
        return cipher;
    }

    private void save(State next, boolean edited) throws IOException {
        if (!problem.isEmpty()) throw new IOException(problem);
        FileOutputStream raw = null;
        try {
            ByteArrayOutputStream bytes = new ByteArrayOutputStream();
            try (DataOutputStream data = new DataOutputStream(bytes)) {
                data.writeByte(1);
                data.writeBoolean(next.enabled);
                data.writeBoolean(next.learn);
                data.writeUTF(next.nickname);
                data.writeByte(next.tone);
                data.writeByte(next.detail);
                data.writeInt(next.count);
                for (int[] scores : new int[][]{next.tones, next.lengths, next.tasks}) {
                    for (int value : scores) data.writeInt(value);
                }
            }
            Cipher cipher = cipher(null);
            byte[] encrypted = cipher.doFinal(bytes.toByteArray());
            raw = file.startWrite();
            raw.write(cipher.getIV());
            raw.write(encrypted);
            file.finishWrite(raw);
        } catch (Exception error) {
            if (raw != null) file.failWrite(raw);
            throw new IOException("主人记忆保存失败，请稍后再试。");
        }
        state = next;
        if (edited) revision++;
    }

    synchronized void configure(boolean enabled, boolean learn, String nickname, int tone, int detail) throws IOException {
        String name = nickname == null || nickname.trim().isEmpty() ? "主人" : nickname.trim();
        if (!NAME.matcher(name).matches()) throw new IllegalArgumentException("请用 1 到 6 个汉字、英文字母或数字作为称呼");
        if (tone < 0 || tone > 3 || detail < 0 || detail > 2) throw new IllegalArgumentException("请选择语气和篇幅");
        State next = state.copy(true);
        next.enabled = enabled;
        next.learn = learn;
        next.nickname = name;
        next.tone = tone;
        next.detail = detail;
        save(next, true);
    }

    synchronized void forgetLearned() throws IOException { save(state.copy(false), true); }

    synchronized void clear() throws IOException {
        revision++;
        state = new State();
        file.delete();
        try {
            KeyStore keys = KeyStore.getInstance(STORE);
            keys.load(null);
            if (keys.containsAlias(alias)) keys.deleteEntry(alias);
            if (file.getBaseFile().exists()) throw new IOException();
        } catch (Exception failure) {
            problem = "未能完整清空主人记忆，请稍后重试。";
            throw new IOException(problem);
        }
        problem = "";
    }
}
