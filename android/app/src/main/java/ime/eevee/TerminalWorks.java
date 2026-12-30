package ime.eevee;

import android.app.AlertDialog;
import android.content.Context;
import android.content.Intent;
import android.widget.Toast;

import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.Date;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/** A read-through view over the existing stores. No second copy of a program or its state. */
final class TerminalWorks {
    static final int ALL = 0, RECENT = 1, FAVORITES = 2;
    private enum Kind { TASK, CODE, MINI, FILTER }

    static List<Item> list(Context c, int section) {
        List<Item> items = new ArrayList<>();
        Map<String, TaskBook.Entry> tasks = new LinkedHashMap<>();
        Map<String, TaskBook.Entry> saved = new LinkedHashMap<>();
        for (TaskBook.Entry task : TaskBook.items(c, true)) saved.put(task.id, task);
        if (section != FAVORITES) {
            for (TaskBook.Entry task : TaskBook.items(c, false)) tasks.put(task.id, task);
        }
        if (section != RECENT) {
            for (TaskBook.Entry task : saved.values()) {
                TaskBook.Entry recent = tasks.get(task.id);
                if (recent == null || task.when >= recent.when) tasks.put(task.id, task);
            }
        }
        SimpleDateFormat clock = new SimpleDateFormat("MM/dd HH:mm", Locale.CHINA);
        for (TaskBook.Entry task : tasks.values()) {
            String detail = task.when == 0 ? "" : clock.format(new Date(task.when)) + " · ";
            detail += task.visual() ? task.hint() : task.status;
            items.add(new Item(Kind.TASK, task.id, task.title, task.kind, detail, task.when,
                    saved.containsKey(task.id), task, section));
        }
        if (section != RECENT) {
            for (String id : CodeBook.ids(c)) {
                boolean favorite = CodeBook.favorite(c, id);
                if (section == FAVORITES && !favorite) continue;
                String code = CodeBook.load(c, id);
                boolean desktop = DesktopTask.uses(code);
                boolean runtime = EeveeRuntime.uses(code);
                items.add(new Item(Kind.CODE, id, CodeBook.title(code), runtime ? "Runtime" : desktop ? "伊布桌面" : ProgramWindows.uses(code) ? "自由窗口" : "自由程序",
                        runtime ? "独立应用 · 悬浮窗口" + (desktop ? " · 伊布桌面" : "") :
                                desktop ? "预览与组合" : ProgramWindows.uses(code) ? "可在其他应用上层运行" : "HTML · " + code.length() + " 字符",
                        CodeBook.created(c, id), favorite, null, section));
            }
            for (String id : MiniStore.ids(c)) {
                boolean favorite = MiniStore.favorite(c, id);
                if (section == FAVORITES && !favorite) continue;
                MiniSpec spec = MiniStore.load(c, id);
                String detail = spec.subtitle.isEmpty() ? spec.blocks.size() + " 个组件" : spec.subtitle;
                items.add(new Item(Kind.MINI, id, spec.title, MiniSpec.kindName(spec.kind), detail,
                        MiniStore.created(c, id), favorite, null, section));
            }
            for (FilterDesign design : FilterBook.items(c)) {
                String detail = design.layers.size() + " 层 · 强度 " + design.strength + "%"
                        + (design.tone == null ? "" : " · ADB");
                items.add(new Item(Kind.FILTER, design.title, design.title, "滤镜", detail,
                        FilterBook.modified(c, design.title), true, null, section));
            }
        }
        // Stable sort keeps each legacy index in its original order when timestamps are absent.
        items.sort(Comparator.comparingLong((Item item) -> item.when).reversed());
        return items;
    }

    static final class Item {
        final String id, title, type, detail;
        final boolean favorite;
        final TaskBook.Entry task;
        final long when;
        private final Kind kind;
        private final String key;
        private final int section;

        private Item(Kind kind, String key, String title, String type, String detail, long when,
                     boolean favorite, TaskBook.Entry task, int section) {
            this.id = kind.name().toLowerCase(Locale.ROOT) + ":" + key;
            this.key = key;
            this.kind = kind;
            this.title = title;
            this.type = type;
            this.detail = detail;
            this.when = when;
            this.favorite = favorite;
            this.task = task;
            this.section = section;
        }

        void open(Page page) {
            Intent intent = switch (kind) {
                case TASK -> new Intent(page, TaskDetailActivity.class).putExtra("task", task.encode());
                case MINI -> MiniRunActivity.intent(page, key);
                case CODE -> CodeRunActivity.intent(page, key);
                case FILTER -> new Intent(page, FilterCenterActivity.class).putExtra("savedFilter", key);
            };
            page.startActivity(intent);
        }

        private String shareLabel() {
            if (task != null && TaskBook.EFFECT.equals(task.kind)) return "分享内置特效参数";
            if (kind == Kind.FILTER || kind == Kind.MINI || task != null && task.program != null) return "分享设计";
            return "分享源码";
        }

        String shareText(Context c) {
            switch (kind) {
                case CODE: return CodeBook.load(c, key);
                case MINI:
                    MiniSpec spec = MiniStore.load(c, key);
                    return spec == null ? null : spec.source;
                case FILTER:
                    for (FilterDesign recipe : FilterBook.items(c)) if (key.equals(recipe.title)) return recipe.encode();
                    return null;
                case TASK:
                    if (task.creative != null) return task.creative.format();
                    if (task.program != null) return task.program.source;
                    if (!task.visual()) return task.script;
                    return "伊布内置特效「" + TaskBook.NAMES[task.sample] + "」 · 速度 " + task.speed
                            + (task.sample == 1 ? " · 亮度 " : " · 密度 ") + task.intensity
                            + (task.hasWind() ? " · 风力 " + task.wind : "");
                default: throw new AssertionError();
            }
        }

        void menu(Page page, Runnable refresh) {
            Map<String, Runnable> actions = new LinkedHashMap<>();
            actions.put(kind == Kind.TASK || kind == Kind.FILTER ? "查看与修改" : "打开", () -> open(page));
            if (kind == Kind.MINI) actions.put("修改设计", () -> MiniStudioActivity.edit(page, key));
            if (kind == Kind.CODE) {
                if (DesktopTask.find(page, key) != null)
                    actions.put("管理桌面组合", () -> DesktopManager.show(page));
                else if (DesktopTask.uses(CodeBook.load(page, key)) && EeveeRuntime.uses(CodeBook.load(page, key)))
                    actions.put("预览并添加到桌面", () -> page.startActivity(DesktopPreviewActivity.saved(page, key)));
                actions.put("修改程序", () -> page.startActivity(CodeStudioActivity.edit(page, key, "")));
            }
            actions.put(favorite ? "取消收藏" : "收藏", () -> {
                if (favorite && (kind == Kind.FILTER || kind == Kind.TASK)) {
                    String message = kind == Kind.FILTER ? "滤镜中心也会移除这份配方。"
                            : TaskBook.lookup(page, false, key) == null ? "最近没有这项任务，取消收藏后作品将从本机移除。"
                            : "最近的任务记录仍会保留。";
                    confirm(page, "取消收藏", message, () -> { toggleFavorite(page); refresh.run(); });
                } else if (toggleFavorite(page)) refresh.run();
                else Toast.makeText(page, "已收藏 24 个任务，请先移除一个", Toast.LENGTH_LONG).show();
            });
            if (kind == Kind.CODE || kind == Kind.MINI)
                actions.put("导出独立 APK", () -> ApkExportActivity.open(page, key, kind == Kind.MINI));
            if (task != null && task.visual())
                actions.put("导出独立 APK", () -> ApkExportActivity.openEffect(page, task));
            actions.put(shareLabel(), () -> {
                String source = shareText(page);
                if (source != null) TerminalShare.preview(page, shareLabel(), source);
                else Toast.makeText(page, "找不到这份作品", Toast.LENGTH_SHORT).show();
            });
            if (kind != Kind.FILTER && (kind != Kind.TASK || section == RECENT || !favorite)) {
                boolean recent = kind == Kind.TASK;
                String label = recent ? "移除最近记录" : "删除作品";
                String message = recent ? "仅移除这条运行记录，已收藏的版本仍会保留。"
                        : "删除作品和全部本机数据，并停止关联任务。此操作无法撤销。";
                actions.put(label, () -> confirm(page, label, message, () -> { remove(page); refresh.run(); }));
            }
            String[] names = actions.keySet().toArray(new String[0]);
            new AlertDialog.Builder(page).setTitle(title).setItems(names, (dialog, which) -> actions.get(names[which]).run())
                    .setNegativeButton("取消", null).show();
        }

        private void confirm(Page page, String action, String message, Runnable confirmed) {
            new AlertDialog.Builder(page).setTitle(action + "「" + title + "」？").setMessage(message)
                    .setNegativeButton("取消", null).setPositiveButton(action, (dialog, which) -> confirmed.run()).show();
        }

        boolean toggleFavorite(Context c) {
            switch (kind) {
                case CODE -> CodeBook.favorite(c, key, !favorite);
                case MINI -> MiniStore.favorite(c, key, !favorite);
                case FILTER -> FilterBook.remove(c, key);
                case TASK -> {
                    if (!favorite) return TaskBook.save(c, true, task.stamp("已收藏"));
                    TaskBook.remove(c, true, key);
                }
            }
            return true;
        }

        private void remove(Context c) {
            switch (kind) {
                case CODE -> CodeBook.delete(c, key);
                case MINI -> MiniStore.delete(c, key);
                case TASK -> {
                    TaskBook.remove(c, false, key);
                    if (TaskSession.same(TaskSession.finished, task)) TaskSession.clearResult();
                }
                case FILTER -> FilterBook.remove(c, key);
            }
        }
    }

    private TerminalWorks() {}
}
