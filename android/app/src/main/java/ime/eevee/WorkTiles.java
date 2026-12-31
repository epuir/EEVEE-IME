package ime.eevee;

import android.app.StatusBarManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.drawable.Icon;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.widget.Toast;

import org.json.JSONException;
import org.json.JSONObject;

import java.util.List;
import java.util.Objects;
import java.util.function.Consumer;

/** Quick Settings bindings contain a work key and user-confirmed behaviour, never commands. */
final class WorkTiles {
    private static final int COUNT = WorkTileService.SERVICES.size();
    private static final String CODE = "code:";

    enum Mode {
        OPEN("open", "打开作品"), TRIGGER("trigger", "触发自动化"), FILTER("filter", "切换全局滤镜");
        final String key, title;
        Mode(String key, String title) { this.key = key; this.title = title; }
        static Mode read(String key) {
            for (Mode mode : values()) if (mode.key.equals(key)) return mode;
            return OPEN;
        }
    }

    record Binding(int slot, String id, String label, Mode mode, String revision) {
        Binding(int slot, String id, String label) { this(slot, id, label, Mode.OPEN, ""); }
        boolean empty() { return id.isEmpty(); }
        String codeId() { return id.startsWith(CODE) ? id.substring(CODE.length()) : null; }
        Binding opening() { return new Binding(slot, id, label); }
        Binding direct(Context c) {
            if (codeId() != null && AutomationSpec.hasTile(CodeBook.load(c, codeId())))
                return new Binding(slot, id, label, Mode.TRIGGER, "");
            String key = TileFilter.revision(c, id);
            return key == null ? null : new Binding(slot, id, label, Mode.FILTER, key);
        }
    }

    // These are passive tiles. Refresh live listeners only, and always reread on panel open.
    static void refresh(Context c) {
        if (Looper.myLooper() == Looper.getMainLooper()) WorkTileService.refresh();
        else new Handler(c.getMainLooper()).post(WorkTileService::refresh);
    }

    private static Binding vacant(int slot) { return new Binding(slot, "", "伊布作品 " + slot); }

    static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("work_tiles", Context.MODE_PRIVATE);
    }

    static Binding read(Context c, int slot) {
        SharedPreferences p = prefs(c);
        String id = p.getString("id" + slot, "");
        return id.isEmpty() ? vacant(slot) : new Binding(slot, id, p.getString("label" + slot, vacant(slot).label),
                Mode.read(p.getString("mode" + slot, "")), p.getString("revision" + slot, ""));
    }

    private static Binding find(Context c, String id) {
        for (int n = 1; n <= COUNT; n++) {
            Binding b = read(c, n);
            if (id.equals(b.id)) return b;
        }
        return null;
    }

    private static void clear(SharedPreferences.Editor edit, int slot) {
        edit.remove("id" + slot).remove("label" + slot).remove("mode" + slot).remove("revision" + slot);
    }

    static void delete(Context c, String workId) {
        if (workId == null || workId.isEmpty()) return;
        Binding b = find(c, workId.contains(":") ? workId : CODE + workId);
        if (b == null) return;
        SharedPreferences.Editor edit = prefs(c).edit();
        clear(edit, b.slot);
        edit.apply();
    }

    // Match TerminalWorks when a task still has a recent or a favorited version.
    private static TaskBook.Entry task(Context c, String key) {
        TaskBook.Entry recent = TaskBook.lookup(c, false, key), saved = TaskBook.lookup(c, true, key);
        return saved != null && (recent == null || saved.when >= recent.when) ? saved : recent;
    }

    static void pruneTasks(Context c) {
        for (int n = 1; n <= COUNT; n++) {
            String id = read(c, n).id;
            if (id.startsWith("task:") && task(c, id.substring(5)) == null) delete(c, id);
        }
    }

    // Resolve just the selected key at click time. Never deserialize an Intent from a work.
    static Intent open(Context c, String id) {
        int colon = id.indexOf(':');
        if (colon < 1) return null;
        String key = id.substring(colon + 1);
        return switch (id.substring(0, colon)) {
            case "code" -> CodeBook.load(c, key) == null ? null : CodeRunActivity.intent(c, key);
            case "mini" -> MiniStore.load(c, key) == null ? null : MiniRunActivity.intent(c, key);
            case "task" -> {
                TaskBook.Entry entry = task(c, key);
                yield entry == null ? null : TaskDetailActivity.preview(c, entry.encode());
            }
            case "filter" -> {
                for (FilterDesign filter : FilterBook.items(c)) if (key.equals(filter.title))
                    yield new Intent(c, FilterCenterActivity.class).putExtra("savedFilter", key);
                yield null;
            }
            default -> null;
        };
    }

    static JSONObject status(Context c, String workId) {
        Binding b = CodeBook.load(c, workId) == null ? null : find(c, CODE + workId);
        try {
            return new JSONObject().put("bound", b != null).put("slots", COUNT).put("mode", b == null ? "" : b.mode.key)
                    .put("slot", b == null ? 0 : b.slot).put("label", b == null ? "" : b.label);
        } catch (JSONException impossible) { throw new AssertionError(impossible); }
    }

    private static String label(String text) { return display(text, 12); }

    static String display(String text, int maxChars) {
        String name = text.replaceAll("[\\p{Cc}\\p{Cf}\\p{Zl}\\p{Zp}\\p{Cs}]", "").trim();
        return name.substring(0, name.offsetByCodePoints(0, Math.min(maxChars, name.codePointCount(0, name.length()))));
    }

    // Revalidate the two visible choices before applying a confirmed move/replacement.
    record Change(Binding before, Binding after, Binding previous) {
        boolean apply(Context c) {
            if (!before.equals(read(c, before.slot))) return false;
            SharedPreferences.Editor edit = prefs(c).edit();
            if (after.empty()) {
                clear(edit, before.slot);
            } else {
                if (!Objects.equals(previous, find(c, after.id)) || open(c, after.id) == null) return false;
                if (after.mode != Mode.OPEN && !after.equals(after.direct(c))) return false;
                if (previous != null && previous.slot != after.slot) clear(edit, previous.slot);
                edit.putString("id" + after.slot, after.id).putString("label" + after.slot, after.label)
                        .putString("mode" + after.slot, after.mode.key).putString("revision" + after.slot, after.revision);
            }
            edit.apply();
            return true;
        }
    }

    static Change plan(Context c, String workId, JSONObject args) {
        String source = CodeBook.load(c, workId);
        if (source == null) throw new IllegalArgumentException("请先保存作品");
        String id = CODE + workId;
        String action = args.optString("action", "bind");
        if (!action.equals("bind") && !action.equals("unbind")) throw new IllegalArgumentException("磁贴操作无效");
        Binding own = find(c, id);
        Binding target = own;
        if (args.has("slot")) {
            if (!(args.opt("slot") instanceof Number n) || n.doubleValue() != n.intValue()
                    || n.intValue() < 1 || n.intValue() > COUNT)
                throw new IllegalArgumentException("磁贴编号应为 1 到 " + COUNT + " 的整数");
            target = read(c, n.intValue());
        }
        if (action.equals("unbind")) {
            if (own == null || !own.equals(target)) throw new IllegalArgumentException("这份作品未绑定该磁贴");
            return new Change(own, vacant(own.slot), null);
        }
        if (target == null) target = find(c, "");
        if (target == null || !target.empty() && !target.equals(own))
            throw new IllegalArgumentException("没有可用的磁贴位置，请在伊布终端更换作品");
        if (args.has("label") && !(args.opt("label") instanceof String))
            throw new IllegalArgumentException("磁贴名称应为文字");
        String name = label(args.optString("label", ""));
        if (name.isEmpty()) name = own == null ? label(CodeBook.title(source)) : own.label;
        if (name.isEmpty()) name = vacant(target.slot).label;
        Binding next = new Binding(target.slot, id, name);
        Object mode = args.has("mode") ? args.opt("mode") : "open";
        if (Mode.TRIGGER.key.equals(mode)) {
            next = next.direct(c);
            if (next == null) throw new IllegalArgumentException("请先在作品的自动化代码中声明 tile 事件");
        } else if (!Mode.OPEN.key.equals(mode)) throw new IllegalArgumentException("磁贴模式应为 open 或 trigger");
        return new Change(target, next, own);
    }

    static Prompt request(CodeRunActivity page, String workId, JSONObject args, DeviceChannel.Result reply) {
        try {
            Change change = plan(page, workId, args);
            return confirm(page, change, CodeBook.title(CodeBook.load(page, workId)), result -> {
                if (result == null) { reply.finish(null, "已取消磁贴操作"); return; }
                try { reply.finish(status(page, workId).put("add", result), null); }
                catch (JSONException impossible) { throw new AssertionError(impossible); }
            });
        } catch (IllegalArgumentException invalid) {
            reply.finish(null, invalid.getMessage());
            return null;
        }
    }

    // A work may suggest a different label. Keep its real title visible in the terminal.
    private static String description(Context c, Binding b) {
        if (!b.id.startsWith(CODE)) return b.label;
        String source = CodeBook.load(c, b.id.substring(CODE.length()));
        if (source == null) return b.label;
        String title = CodeBook.title(source);
        return title.equals(b.label) ? title : b.label + " · " + title;
    }

    static void show(Page page) { slots(page, null); }

    /** Native work controls can offer a direct trigger without exposing other bindings to JS. */
    static void chooseTrigger(Page page, String id) {
        String source = CodeBook.load(page, id);
        if (!AutomationSpec.hasTile(source)) { toast(page, "请先保存包含磁贴事件的自动化作品"); return; }
        slots(page, id);
    }

    private static void slots(Page page, String trigger) {
        String[] labels = new String[COUNT];
        Binding[] shown = new Binding[COUNT];
        for (int n = 1; n <= COUNT; n++) {
            Binding b = read(page, n);
            if (!b.empty() && open(page, b.id) == null) {
                delete(page, b.id);
                b = vacant(n);
            }
            shown[n - 1] = b;
            labels[n - 1] = n + "　" + (b.empty() ? "未绑定 · 选择作品" : description(page, b) + " · " + b.mode.title);
        }
        new Prompt.Builder(page).setTitle(trigger == null ? "控制中心磁贴" : "选择磁贴位置")
                .setMessage(trigger == null ? "点按磁贴可打开作品、触发自动化或切换已保存的普通滤镜。脚本会先进入预览。"
                        : "绑定后，点按磁贴会向已开启的自动化发送一次事件。")
                .setItems(labels, (d, i) -> {
                    Binding b = shown[i];
                    if (!b.equals(read(page, b.slot))) { slots(page, trigger); return; }
                    if (trigger != null) {
                        String source = CodeBook.load(page, trigger);
                        if (!AutomationSpec.hasTile(source)) { toast(page, "作品已变化，请重新选择"); return; }
                        String id = CODE + trigger;
                        Binding previous = find(page, id);
                        String name = previous == null ? label(CodeBook.title(source)) : previous.label;
                        Binding next = new Binding(b.slot, id, name, Mode.TRIGGER, "");
                        confirm(page, new Change(b, next, previous), CodeBook.title(source), ignored -> {});
                    } else if (b.empty()) choose(page, b);
                    else manage(page, b);
                }).setNegativeButton("关闭", null).show();
    }

    private static void manage(Page page, Binding b) {
        Binding alternative = b.mode == Mode.OPEN ? b.direct(page) : b.opening();
        String[] options = alternative == null ? new String[]{"添加到控制中心", "更换作品", "解除绑定"}
                : new String[]{"添加到控制中心", "更换作品", "解除绑定", "改为「" + alternative.mode.title + "」"};
        new Prompt.Builder(page).setTitle("磁贴 " + b.slot + " · " + b.label)
                .setItems(options, (dialog, index) -> {
                    if (!b.equals(read(page, b.slot))) { show(page); return; }
                    if (index == 0) add(page, b, ignored -> {});
                    if (index == 1) choose(page, b);
                    if (index == 2) confirm(page, new Change(b, vacant(b.slot), null), "", ignored -> {});
                    if (index == 3) confirm(page, new Change(b, alternative, b), description(page, b), ignored -> {});
                }).setNegativeButton("返回", (dialog, index) -> show(page)).show();
    }

    private static void choose(Page page, Binding target) {
        List<TerminalWorks.Item> items = TerminalWorks.list(page, TerminalWorks.ALL);
        if (items.isEmpty()) { toast(page, "请先在终端保存一份作品"); return; }
        String[] names = new String[items.size()];
        for (int i = 0; i < items.size(); i++) {
            TerminalWorks.Item item = items.get(i);
            names[i] = item.title + "  ·  " + item.type;
        }
        new Prompt.Builder(page).setTitle("为磁贴 " + target.slot + " 选择作品")
                .setItems(names, (d, i) -> {
                    TerminalWorks.Item item = items.get(i);
                    String title = label(item.title);
                    Binding next = new Binding(target.slot, item.id, title.isEmpty() ? vacant(target.slot).label : title);
                    Binding previous = find(page, item.id);
                    Binding direct = next.direct(page);
                    if (direct == null) confirm(page, new Change(target, next, previous), item.title, ignored -> {});
                    else new Prompt.Builder(page).setTitle("点按「" + next.label + "」时")
                            .setItems(new String[]{Mode.OPEN.title, direct.mode.title}, (dialog, action) ->
                                    confirm(page, new Change(target, action == 0 ? next : direct, previous), item.title, ignored -> {}))
                            .setNegativeButton("返回", (dialog, w) -> choose(page, target)).show();
                }).setNegativeButton("返回", (d, i) -> show(page)).show();
    }

    private static String actions(Context c, Binding b) {
        try { return "动作 · " + AutomationSpec.parse(CodeBook.load(c, b.codeId())).names(false); }
        catch (java.io.IOException unavailable) { return "作品已变化，请重新选择"; }
    }

    private static Prompt confirm(Page page, Change change, String title, Consumer<String> done) {
        Binding old = change.before, next = change.after, previous = change.previous;
        boolean remove = next.empty();
        String slot = vacant(old.slot).label;
        String message;
        if (remove) {
            message = "「" + slot + "」将不再关联「" + description(page, old) + "」。如要移除磁贴，请在系统快捷设置中编辑。";
        } else {
            message = "点按「" + next.label + "」" + switch (next.mode) {
                case OPEN -> "会打开作品「" + title + "」。";
                case TRIGGER -> "会直接触发「" + title + "」已授权的自动化。未运行时将打开作品，需手动开启。\n"
                        + actions(page, next);
                case FILTER -> "可直接开关「" + title + "」的全局悬浮图层。" + TileFilter.describe(page, next.id)
                        + "可在终端或通知栏关闭。";
            };
            message += "\n名称" + (next.mode == Mode.TRIGGER ? "和状态" : "") + "可能在锁屏时显示。";
            if (!old.empty() && !old.id.equals(next.id)) message += "\n将替换「" + description(page, old) + "」。";
            if (previous != null && previous.slot != next.slot) message += "\n原磁贴 " + previous.slot + " 将解除绑定。";
            message += Build.VERSION.SDK_INT >= 33 ? "\n绑定后可在系统中确认添加。跳过添加仍会保留绑定。"
                    : "\n绑定后请在系统快捷设置中手动添加。";
        }
        // Also cancel requests dismissed by SystemPorts when the work leaves the foreground.
        boolean[] confirmed = {false};
        Prompt prompt = new Prompt.Builder(page).setTitle((remove ? "解除绑定" : "绑定") + "「" + slot + "」？")
                .setMessage(message).setNegativeButton("取消", null)
                .setOnDismissListener(d -> { if (!confirmed[0]) done.accept(null); })
                .setPositiveButton(remove ? "解除绑定" : Build.VERSION.SDK_INT >= 33 ? "绑定并添加" : "绑定", (d, i) -> {
                    confirmed[0] = true;
                    if (page.isFinishing() || page.isDestroyed() || !change.apply(page)) {
                        toast(page, "作品或磁贴已变化，请重新选择");
                        done.accept(null);
                    } else if (remove) {
                        toast(page, "已解除绑定");
                        done.accept("unbound");
                    } else add(page, next, done);
                }).show();
        MiniService.protect(prompt);
        prompt.getWindow().getDecorView().setFilterTouchesWhenObscured(true);
        prompt.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
        return prompt;
    }

    private static void add(Page page, Binding b, Consumer<String> done) {
        Context app = page.getApplicationContext();
        String manual = "下拉打开快捷设置，点「编辑」添加「" + vacant(b.slot).label + "」";
        if (Build.VERSION.SDK_INT >= 33) {
            try {
                StatusBarManager bar = page.getSystemService(StatusBarManager.class);
                if (bar != null) {
                    ComponentName component = new ComponentName(page, WorkTileService.SERVICES.get(b.slot - 1));
                    bar.requestAddTileService(component, b.label, Icon.createWithResource(page, R.drawable.work_tile),
                            page.getMainExecutor(), result -> {
                                switch (result) {
                                    case StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ADDED -> {
                                        toast(app, "已添加「" + b.label + "」");
                                        done.accept("added");
                                    }
                                    case StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ALREADY_ADDED -> {
                                        toast(app, "控制中心已有此磁贴");
                                        done.accept("alreadyAdded");
                                    }
                                    case StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_NOT_ADDED -> {
                                        toast(app, "未添加磁贴，绑定已保留");
                                        done.accept("declined");
                                    }
                                    default -> { toast(app, manual); done.accept("manual"); }
                                }
                            });
                    return;
                }
            } catch (RuntimeException unsupported) { /* Some devices only allow manual setup. */ }
        }
        toast(app, manual);
        done.accept("manual");
    }

    private static void toast(Context c, String message) { Toast.makeText(c, message, Toast.LENGTH_LONG).show(); }

    private WorkTiles() {}
}
