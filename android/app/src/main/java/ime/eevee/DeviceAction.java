package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;

import java.io.IOException;
import java.util.Locale;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Closed set of local device actions. Neither a prompt nor a shell response becomes a command. */
enum DeviceAction {
    BATTERY("电池温度与电量", "查看当前电量和电池温度。也可在传感器中心免配对查看。"),
    MEMORY("运行内存", "查看可用内存和系统总内存。"),
    STORAGE("内部存储", "查看手机数据分区的剩余容量和总容量。"),
    DISPLAY("屏幕分辨率与密度", "查看当前生效的屏幕尺寸和显示密度。"),
    TIMEOUT_30S(30000, "30 秒"),
    TIMEOUT_2M(120000, "2 分钟"),
    TIMEOUT_10M(600000, "10 分钟"),
    RESTORE_TIMEOUT("恢复自动息屏", "恢复首次修改前的息屏时长。如果之后在系统中改过，将保留当前设置。", -1);

    interface Shell { String run(String command) throws IOException; }

    final String title, description;
    final boolean writes;
    private final int duration;

    DeviceAction(String title, String description) {
        this(title, description, 0);
    }

    DeviceAction(int millis, String label) {
        this("自动息屏设为 " + label, "手机闲置 " + label + " 后自动息屏。会记住原时长，可点「恢复自动息屏」还原。", millis);
    }

    DeviceAction(String title, String description, int duration) {
        this.title = title;
        this.description = description;
        this.duration = duration;
        writes = duration != 0;
    }

    private static final String SLEEP = "(?:屏幕)?(?:自动)?(?:息屏|熄屏|休眠|关闭屏幕)(?:等待)?(?:时间|时长|超时)?";
    private static final String PERIOD = "(30秒|三十秒|半分钟|2分钟|两分钟|二分钟|10分钟|十分钟)";
    private static final Pattern SET = Pattern.compile(
            "(?:把|将)?(?:手机的?)?" + SLEEP + "(?:设为|设成|设置为|设置成|改为|改成|调为|调成|调整为|调到)" + PERIOD);
    private static final Pattern SET_FIRST = Pattern.compile(
            "设置(?:手机的?)?" + PERIOD + "(?:后)?" + SLEEP);

    static boolean opensBridge(String command) {
        return command != null && command.length() <= 96 &&
                command.replace(" ", "").matches("(?i)(?:请)?(?:帮我)?(?:打开|管理|连接|进入)?(?:本机)?(?:adb|无线调试|增强权限)");
    }

    static boolean pairingInput(String command) {
        return command.contains("配对码") || command.matches("(?is).*\\b(?:adb\\s+pair|adb\\s+connect)\\b.*");
    }

    static DeviceAction match(String command) {
        if (command == null || command.length() > 96) return null;
        String text = command.replace(" ", "").replace("　", "");
        if ((text.startsWith("<") && text.endsWith(">")) || (text.startsWith("＜") && text.endsWith("＞"))) {
            text = text.substring(1, text.length() - 1);
        }
        text = text.replaceFirst("^(?:请|麻烦你?|我想要?|我要|可以)?(?:帮我|给我|替我|帮忙)?", "")
                .replaceFirst("(?:吧|吗|呢)?[。！？!?]*$", "");
        if (text.matches("(?:恢复|还原)(?:手机的?)?(?:原来|之前|原先)?的?" + SLEEP)) return RESTORE_TIMEOUT;
        Matcher set = SET.matcher(text);
        if (!set.matches()) {
            set = SET_FIRST.matcher(text);
        }
        if (set.matches()) {
            return switch (set.group(1)) {
                case "30秒", "三十秒", "半分钟" -> TIMEOUT_30S;
                case "2分钟", "两分钟", "二分钟" -> TIMEOUT_2M;
                case "10分钟", "十分钟" -> TIMEOUT_10M;
                default -> null;
            };
        }
        text = text.replaceFirst("^(?:(?:查看|看看|看|查查|查询|查|显示|检测)(?:一下|下)?)?(?:我的)?(?:(?:手机|本机|设备)的?)?", "");
        if (text.matches("(?:电池温度(?:与电量|和电量)?|(?:剩余|电池)?电量(?:和温度)?|电池状态|还剩多少电)(?:是多少|多少)?")) return BATTERY;
        if (text.matches("(?:(?:可用|剩余|运行)?内存(?:使用情况|占用|还剩多少)?|还剩多少(?:运行)?内存)")) return MEMORY;
        if (text.matches("(?:(?:剩余|可用|内部)?(?:存储|储存)(?:空间|容量)?(?:还剩多少)?|还剩多少(?:存储)?空间)")) return STORAGE;
        if (text.matches("(?i)(?:屏幕)?(?:分辨率(?:与密度|和密度)?|显示密度|密度|dpi)(?:是多少|多少)?")) return DISPLAY;
        return null;
    }

    String perform(Context context, Shell shell) throws IOException {
        return switch (this) {
            case BATTERY -> battery(shell.run("dumpsys battery"));
            case MEMORY -> {
                String data = shell.run("cat /proc/meminfo");
                yield capacity(number(data, "MemAvailable", " kB"), number(data, "MemTotal", " kB"));
            }
            case STORAGE -> {
                String data = shell.run("df -k /data");
                Matcher line = Pattern.compile("(?m)^\\S+\\h+(\\d{1,12})\\h+\\d+\\h+(\\d{1,12})\\h+\\d+%\\h+/data(?:/user(?:_de)?/[0-9]+)?\\h*$")
                        .matcher(data);
                if (!line.find()) throw unavailable();
                yield capacity(Long.parseLong(line.group(2)), Long.parseLong(line.group(1)));
            }
            case DISPLAY -> {
                String size = field(shell.run("wm size"), "size", "[1-9][0-9]{1,4}x[1-9][0-9]{1,4}");
                String density = field(shell.run("wm density"), "density", "[1-9][0-9]{1,3}");
                yield "屏幕分辨率  " + size.replace("x", " × ") + " 像素\n显示密度  " + density + " dpi";
            }
            case TIMEOUT_30S, TIMEOUT_2M, TIMEOUT_10M, RESTORE_TIMEOUT -> changeTimeout(context, shell, duration);
        };
    }

    private static IOException unavailable() {
        return new IOException("未能读取完整数据，请检查本机无线调试连接和系统限制。");
    }

    private static int number(String data, String key, String unit) throws IOException {
        Matcher line = Pattern.compile("(?m)^\\h*" + key + ":\\h*(-?[0-9]{1,9})" + unit + "\\h*$").matcher(data);
        if (!line.find()) throw unavailable();
        return Integer.parseInt(line.group(1));
    }

    private static String battery(String data) throws IOException {
        int level = number(data, "level", "");
        int scale = number(data, "scale", "");
        int temperature = number(data, "temperature", "");
        if (level < 0 || scale < 1 || level > scale || temperature < -1000 || temperature > 1500) throw unavailable();
        return String.format(Locale.ROOT, "当前电量  %.0f%%\n电池温度  %.1f ℃", level * 100d / scale, temperature / 10d);
    }

    private static String capacity(long available, long total) throws IOException {
        if (available < 0 || available > total || total <= 0) throw unavailable();
        return String.format(Locale.ROOT, "可用  %.2f GiB\n总计  %.2f GiB", available / 1048576d, total / 1048576d);
    }

    private static String field(String data, String key, String format) throws IOException {
        Matcher line = Pattern.compile("(?m)^(Physical|Override) " + key + ":\\h*(" + format + ")\\h*$").matcher(data);
        String physical = null;
        while (line.find()) {
            if ("Override".equals(line.group(1))) return line.group(2);
            physical = line.group(2);
        }
        if (physical == null) throw unavailable();
        return physical;
    }

    private static final String READ = "settings --user current get system screen_off_timeout";
    private static final String PUT = "settings --user current put system screen_off_timeout ";
    private static final String STORE = "device_action_timeout";

    // Refuse to overwrite an unusual value we cannot restore with a fixed command.
    private static String writeCommand(int millis) throws IOException {
        return switch (millis) {
            case 10000 -> PUT + "10000";
            case 15000 -> PUT + "15000";
            case 30000 -> PUT + "30000";
            case 60000 -> PUT + "60000";
            case 90000 -> PUT + "90000";
            case 120000 -> PUT + "120000";
            case 180000 -> PUT + "180000";
            case 300000 -> PUT + "300000";
            case 600000 -> PUT + "600000";
            case 900000 -> PUT + "900000";
            case 1800000 -> PUT + "1800000";
            default -> throw new IOException("原时长不支持自动还原，未修改。请在系统设置中调整自动息屏。");
        };
    }

    private static int readTimeout(Shell shell) throws IOException {
        String value = shell.run(READ).trim();
        if (value.equals("2147483647") || value.equals("-1") || value.equals("0")) {
            throw new IOException("当前为特殊息屏时长，未修改。请先在系统设置中选择常规时长。");
        }
        if (!value.matches("[1-9][0-9]{0,8}")) throw unavailable();
        return Integer.parseInt(value);
    }

    private static void persist(SharedPreferences.Editor edit) throws IOException {
        if (!edit.commit()) throw new IOException("保存原时长失败，请到系统设置确认息屏时长。");
    }

    private static synchronized String changeTimeout(Context context, Shell shell, int requested) throws IOException {
        SharedPreferences state = context.getSharedPreferences(STORE, Context.MODE_PRIVATE);
        int original = state.getInt("original", 0);
        if (requested < 0 && original == 0) throw new IOException("还没有可恢复的自动息屏记录。");
        int current = readTimeout(shell);
        int target = requested < 0 ? original : requested;
        if (current == target) {
            if (current == original) persist(state.edit().clear());
            return "当前已经是 " + target / 1000 + " 秒，无需修改。";
        }
        if (current != state.getInt("applied", 0) && current != state.getInt("pending", 0)) {
            if (requested < 0) {
                persist(state.edit().clear());
                throw new IOException("息屏时长已在其他地方修改，保留当前设置。");
            }
            original = current;
        }
        writeCommand(original);
        String command = writeCommand(target);
        // Keep the previous and intended values recoverable if the connection drops during the write.
        persist(state.edit().putInt("original", original).putInt("applied", current).putInt("pending", target));
        shell.run(command);
        int actual = readTimeout(shell);
        if (actual != target) {
            persist(state.edit().remove("pending"));
            throw new IOException("系统未应用指定的时长，请在系统设置中查看自动息屏。");
        }
        persist(target == original ? state.edit().clear() : state.edit().remove("pending").putInt("applied", target));
        return "自动息屏已" + (requested < 0 ? "恢复" : "设为") + " " + target / 1000 + " 秒。实际时长受系统策略影响。";
    }
}
