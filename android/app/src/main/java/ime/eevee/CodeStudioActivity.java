package ime.eevee;

import android.app.AlertDialog;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.graphics.Color;
import android.os.Bundle;
import android.text.InputFilter;
import android.view.Gravity;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

public final class CodeStudioActivity extends Page {
    private static final int PREVIEW = 101;
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private String source = "", previous = "", instruction = "", note = "";
    private String editId;
    private LinearLayout body;
    private EditText editing;
    private TextView status;
    private int ticket;
    private Future<?> pending;
    private ProjectInfo projectInfo;
    private boolean previewOnFocus;
    // Only cache properties of the source. Installation, grants and active
    // layers are still read from the device whenever the project is presented.
    private static final class ProjectInfo {
        final String code, title, description;
        final boolean runtime, desktop, desktopOnly, window, layer;

        ProjectInfo(Context app, String code) {
            this.code = code;
            title = CodeBook.title(code);
            runtime = EeveeRuntime.uses(code);
            desktop = DesktopTask.uses(code);
            desktopOnly = desktop && !runtime;
            window = !runtime && !desktop && ProgramWindows.uses(code);
            layer = desktopOnly && DesktopTask.defaultLayer(app, code);
            description = desktopOnly ? DesktopAccess.summary(code) : "";
        }
    }

    private ProjectInfo project() {
        if (projectInfo == null || !projectInfo.code.equals(source))
            projectInfo = new ProjectInfo(getApplicationContext(), source);
        return projectInfo;
    }
    static final String[] TITLES = {"相机像素工坊", "重力弹珠", "掌心星轨", "随手账本", "声波花园", "音乐律动侧边栏", "节拍舞台", "指尖合成器", "星环引力", "浮力实验室", "星轨罗盘", "潮汐实验室", "字频工坊", "节拍弹跳", "风中花瓣", "长按光环"};
    static final String[] TAGS = {"实时滤镜 · 前后镜头", "倾斜手机改变重力", "手势与人脸追踪", "输入、图表与本地存储", "跟随声音和手指变化", "左滑收起，随音乐跳动", "桌面图标跟随音乐跳舞", "多指滑奏，倾斜改变声像", "滑动旋转 3D 星球桌面", "抛出图标，碰撞回弹", "长按菜单 · 双击换色", "拨动海浪 · 三处同步", "听写或导入 · Python 分析", "桌面叠加 · 图标律动", "桌面叠加 · 指尖起风", "桌面叠加 · 环形菜单"};
    private static final String[] MARKS = {"RGB", "X Y", "◎", "¥", "∿", "♫", "♬", "♩", "⊚", "◌", "✧", "≈", "Aa", "♪", "✿", "◎"};
    private static final int[] COLORS = {0xff14615e, 0xff3653a1, 0xff644396, 0xff99531b, 0xff9e385f, 0xff164d59, 0xff18345d, 0xff136456, 0xff363979, 0xff14627b, 0xff075b68, 0xff0d5668, 0xff165950, 0xff3757a3, 0xff9e4065, 0xff0d6662};

    static void open(Page ui, String input) {
        if (!CodeBook.html(input) && DeviceAction.pairingInput(input)) {
            Toast.makeText(ui, "请勿在这里输入调试配对信息", Toast.LENGTH_LONG).show();
            return;
        }
        ui.startActivity(new Intent(ui, CodeStudioActivity.class).putExtra("input", input));
    }

    static void compose(Page ui, String command, int example) {
        ui.startActivity(new Intent(ui, CodeStudioActivity.class).putExtra("input", command)
                .putExtra("example", example).putExtra("review", true));
    }

    static Intent edit(Context c, String id, String issue) {
        return new Intent(c, CodeStudioActivity.class).putExtra("id", id).putExtra("error", issue);
    }

    static Intent desktop(Context c, boolean base) {
        return TerminalCompose.open(c, base ? "重新设计整个伊布桌面，" : "伊布桌面，");
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        LinearLayout top = header("程序与源码");
        top.addView(button("我的作品", CLAY, WASH, v ->
                startActivity(new Intent(this, TerminalLibraryActivity.class))));
        body = column();
        add(page, body, 12);
        if (state != null) {
            editId = state.getString("editId");
            previous = state.getString("previous", "");
            source = state.getString("source", "");
            instruction = state.getString("instruction", "");
            note = state.getString("note", "");
        } else {
            String id = getIntent().getStringExtra("id");
            String start = getIntent().getStringExtra("input");
            if (id != null) {
                editId = id;
                String code = CodeBook.load(this, id);
                if (code == null) { finish(); return; }
                source = code;
                debug(getIntent().getStringExtra("error"));
            } else if (start != null && !start.isEmpty() && (CodeBook.html(start)
                    || getIntent().getBooleanExtra("revise", false) || getIntent().getBooleanExtra("editor", false))) {
                try {
                    source = CodeBook.parse(start, false);
                    debug(getIntent().getStringExtra("error"));
                } catch (IOException e) { note = e.getMessage(); }
            } else if (start != null && !start.isEmpty()
                    && !start.matches("(?i)(?:进入|打开)?(?:(?:AI )?自由编程|(?:EEVEE\\s*)?Runtime|伊布运行时)")) {
                startActivity(TerminalCompose.open(this, start));
                finish();
                return;
            }
        }
        // A direct example launch never shows the gallery. Avoid constructing
        // and laying out all the cards just to discard them on the next frame.
        if (state == null && getIntent().getBooleanExtra("review", false)
                && !getIntent().getBooleanExtra("editor", false)) {
            int index = getIntent().getIntExtra("example", -1);
            if (index >= 0 && index < CodeBook.EXAMPLES.length) {
                prepare(index);
                return;
            }
        }
        if (state == null && !source.isEmpty() && !getIntent().getBooleanExtra("editor", false)
                && (editId != null || getIntent().getBooleanExtra("revise", false))) {
            render();
            page.post(this::revise);
        } else if (state == null && !source.isEmpty() && getIntent().getBooleanExtra("review", false)) {
            prepare(-1);
        } else {
            render();
            if (state != null && state.containsKey("editor")) page.post(() -> editorDialog(state.getString("editor")));
            else if (state == null && getIntent().getBooleanExtra("editor", false)) page.post(() -> editorDialog(source));
        }
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        out.putString("source", source);
        out.putString("editId", editId);
        out.putString("previous", previous);
        out.putString("note", note);
        out.putString("instruction", instruction);
        if (editing != null) out.putString("editor", editing.getText().toString());
    }

    private void render() {
        status = null;
        body.removeAllViews();
        page.requestFocus();
        scroll.scrollTo(0, 0);
        if (!source.isEmpty()) {
            ProjectInfo info = project();
            DesktopTask installed = DesktopTask.find(this, editId);
            boolean desktop = info.desktopOnly;
            boolean layer = desktop && (installed != null ? installed.layer : info.layer);
            LinearLayout project = column();
            project.setBackground(round(0xff15283c, 16));
            project.setPadding(dp(14),dp(12),dp(14),dp(12));
            String type = info.runtime ? "EEVEE Runtime · 应用 / 悬浮" + (info.desktop ? " / 桌面" : "")
                    : desktop ? layer ? "桌面功能 · 可叠加" : "桌面 · 基础场景" : info.window ? "悬浮窗口" : "独立应用";
            add(project, text(type, 13, 0xff94e0d3, true), 0);
            add(project, text(info.title, 20, android.graphics.Color.WHITE, true), 4);
            if (desktop) add(project, text(info.description, 13, 0xffd1e6f0, false), 9);
            LinearLayout controls = row();
            flex(controls, button("预览", android.graphics.Color.WHITE, 0xff2d435b, v -> preview()), 0);
            flex(controls, button(desktop ? installed != null ? "更新到桌面" : layer ? "添加到桌面" : "设为基础场景" : "保存运行", 0xff102b2b, 0xff98ead5, v -> {
                if (desktop) {
                    cancel();
                    startActivity(desktopDraft().putExtra("confirmApply", true));
                } else save();
            }), 8);
            add(project, controls, 12);
            if (!desktop && installed != null && info.desktop)
                add(project, button("预览并更新桌面功能", android.graphics.Color.WHITE, 0xff2d435b, v -> {
                    cancel();
                    startActivity(desktopDraft());
                }), 8);
            add(body, project, 0);
            LinearLayout row = row();
            flex(row, button("高级设置", CLAY, WASH, v -> advanced()), 0);
            if (desktop) flex(row, button("作品权限", CLAY, WASH, v -> {
                boolean tilt = false;
                for (DesktopTask active : DesktopTask.all(this)) if (source.equals(active.source)) tilt |= active.tilt;
                DesktopAccess.show(this, source, tilt, () -> {});
            }), 8);
            if (!previous.isEmpty()) flex(row, undo(), 8);
            add(body, row, 8);
            add(body, button(instruction.isEmpty() ? "在终端修改" : "带错误到终端修复",
                    CLAY, WASH, v -> revise()), 10);
        } else {
            LinearLayout actions = row();
            flex(actions, button("写 / 粘贴源码", ON_ACCENT, CLAY, v -> editorDialog("")), 0);
            flex(actions, button("查看编程接口", CLAY, WASH, v -> help()), 8);
            add(body, actions, 0);
            add(body, button("去终端新建", CLAY, WASH, v -> startActivity(TerminalCompose.open(this, ""))), 8);
        }
        String hint = source.isEmpty() ? "可离线预览和编辑示例。" : "可在「高级设置」检查源码。预览数据不会写入正式作品。";
        status = text(note.isEmpty() ? hint : note, 13, MUTED, false);
        add(body, status, 10);
        if (source.isEmpty()) {
            LinearLayout line = row();
            flex(line, text("离线程序", 18, INK, true), 0);
            line.addView(text("点开试用 · 可改源码", 12, MUTED, false));
            add(body, line, 18);
            example(EeveeRuntime.EXAMPLE);
            example(EeveeRuntime.FREQUENCY);
            for (int i=0; i<TITLES.length; i++)
                if (i != EeveeRuntime.EXAMPLE && i != EeveeRuntime.FREQUENCY) example(i);
        }
    }

    private void advanced() {
        String[] actions = {"查看或编辑源码", "查看编程接口", "去终端新建", "保存副本"};
        new AlertDialog.Builder(this).setTitle("高级设置").setItems(actions, (d, i) -> {
            switch (i) {
                case 0 -> editorDialog(source);
                case 1 -> help();
                case 2 -> startActivity(TerminalCompose.open(this, ""));
                case 3 -> {
                    cancel();
                    try {
                        CodeBook.create(this, source);
                        message("已保存到「我的作品」");
                    } catch (IOException error) { message(error.getMessage()); }
                }
            }
        }).setNegativeButton("取消", null).show();
    }

    private void example(int index) {
        int color = COLORS[index];
        LinearLayout row = row();
        row.setPadding(dp(10), dp(10), dp(14), dp(10));
        surface(row, skin.blend(color, 9), 15);
        TextView icon = text(MARKS[index], index < 2 ? 13 : 23, Color.WHITE, true);
        icon.setGravity(Gravity.CENTER);
        icon.setBackground(round(color, 12));
        row.addView(icon, dp(44), dp(44));
        LinearLayout copy = column();
        add(copy, text(TITLES[index], 16, INK, true), 0);
        add(copy, text(TAGS[index], 12, MUTED, false), 2);
        flex(row, copy, 12);
        row.addView(text("试用  ›", 14, skin.dark ? Skin.tint(color, 40) : color, true));
        row.setOnClickListener(v -> prepare(index));
        add(body, row, 9);
    }

    // A negative index prepares an imported/generated draft. Only explicitly
    // selected offline samples jump directly to a live preview.
    private void prepare(int index) {
        cancel();
        boolean example = index >= 0;
        previewOnFocus = example;
        String waiting = example ? "正在准备示例…" : "正在准备作品…";
        if (status == null || !example) {
            body.removeAllViews();
            status = text(waiting, 14, MUTED, false);
            add(body, status, 8);
        } else status.setText(waiting);
        int key = ++ticket;
        Context app = getApplicationContext();
        String code = source;
        pending = worker.submit(() -> {
            try {
                ProjectInfo info = new ProjectInfo(app,
                        example ? CodeBook.example(app, CodeBook.EXAMPLES[index]) : code);
                runOnUiThread(() -> {
                    if (ticket != key || isFinishing()) return;
                    pending = null;
                    if (example) {
                        editId = null;
                        instruction = note = "";
                    }
                    projectInfo = info;
                    source = info.code;
                    render();
                    if (hasWindowFocus() && previewOnFocus) preview();
                });
            } catch (IOException | RuntimeException error) {
                runOnUiThread(() -> {
                    if (ticket != key || isFinishing()) return;
                    previewOnFocus = false;
                    pending = null;
                    if (example) {
                        note = "示例加载失败";
                        render();
                    } else message("暂时无法准备作品，请返回终端重试。");
                });
            }
        });
    }

    private Button undo() {
        return button("切换到上一版", CLAY, WASH, v -> {
            cancel();
            String tmp = source;
            source = previous;
            previous = tmp;
            instruction = note = "";
            render();
        });
    }

    private void help() {
        StringBuilder devices = new StringBuilder();
        for (Signal signal : Signal.values()) {
            if (signal == Signal.CAMERA || !signal.supported(this)) continue;
            devices.append("\n\n").append(signal.title).append(" · ").append(signal.available).append('\n')
                .append(String.join("、",signal.fields));
        }
        TextView content = text("""
                写一份 HTML，把 CSS 放进 <style>，JavaScript 放进 <script>。用 <title> 命名，最多 48000 字。支持页面控件、SVG、Canvas 和设备可用的 WebGL。

                页面离线运行，不能直接联网、打开其他应用或访问手机文件。请在运行页上方点「设备」开放所需数据。相机与传感器默认关闭。

                """ + EeveeRuntime.API + "\n" + SynthBus.api("ee.sound") + "\n" + DesktopTask.API + DesktopSensors.api(this) + "\n" + CodeBook.WINDOW_API + """

                用手机倾斜控制圆点

                <div id="ball">🟢</div>
                <script>
                ee.onSensors(s => {
                  const x = s.tiltAvailable ? s.tiltX : 0;
                  document.querySelector('#ball').style.marginLeft = (45 + x * 40) + '%';
                });
                </script>

                显示摄像头画面

                <canvas id="cam"></canvas>
                <script>
                const c = document.querySelector('#cam');
                ee.onCamera(f => {
                  if (!f) { c.width = 0; return; }
                  c.width = f.width;
                  c.height = f.height;
                  c.getContext('2d').drawImage(f.image, 0, 0);
                });
                </script>

                帧提供 front 和 brightness。勾选视觉识别可获得 f.hands 和 f.faces。手部有 21 个 points 和 gesture，食指尖为 points[8]。人脸包含位置、双眼、鼻尖和嘴部位置。x、y 从画面左上角起算，范围 0 至 1。没检测到时数组为空。

                保存进度

                ee.set('n', ee.get('n', 0) + 1)

                每个已保存的程序有 16 KiB 的独立 JSON 存储。请勿存放照片、密码等隐私。预览数据不会进入保存版。

                本机支持的传感器
                先检查对应的 Available 字段，再读取同一组数值。关闭设备后请恢复触摸操作。
                """ + devices, 14, INK, false);
        content.setTextIsSelectable(true);
        content.setPadding(dp(18),dp(14),dp(18),dp(14));
        ScrollView wrap = new ScrollView(this);
        wrap.setBackgroundColor(PAPER);
        wrap.addView(content);
        new AlertDialog.Builder(this).setTitle("本机编程接口").setView(wrap).setPositiveButton("知道了", null).show();
    }

    private void editorDialog(String code) {
        cancel();
        EditText field = editor("<!doctype html> …", 10, 22, true);
        field.setFilters(new InputFilter[]{new InputFilter.LengthFilter(CodeBook.LIMIT + 100)});
        editing = field;
        field.setTextSize(13);
        field.setText(code);
        LinearLayout box = column();
        box.setPadding(dp(14), dp(8), dp(14), 0);
        box.addView(field, new LinearLayout.LayoutParams(-1,0,1));
        LinearLayout buttons = row();
        flex(buttons, button("复制代码", CLAY, WASH, v -> {
            getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("HTML", field.getText()));
            Toast.makeText(this, "已复制源码", Toast.LENGTH_SHORT).show();
        }), 0);
        flex(buttons, button("清空", CLAY, WASH, v -> field.setText("")), 6);
        add(box, buttons, 6);
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle("HTML 源码").setView(box)
                .setNegativeButton("取消", null).setPositiveButton("应用修改", null).show();
        dialog.setOnDismissListener(d -> editing = null);
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
            try {
                String next = CodeBook.parse(field.getText().toString(), false);
                if (!source.isEmpty() && !source.equals(next)) previous = source;
                source = next;
                instruction = "";
                note = "修改已应用，点「预览」检查效果";
                dialog.dismiss();
                render();
            } catch (IOException invalid) { field.setError(invalid.getMessage()); }
        });
    }

    private void message(String msg) {
        note = msg == null ? "请检查程序后再试" : msg;
        if (status != null) status.setText(note);
    }

    private void cancel() {
        previewOnFocus = false;
        ticket++;
        if (pending != null) pending.cancel(true);
        pending = null;
    }

    private void revise() {
        if (!isFinishing() && !isDestroyed() && !source.isEmpty()) {
            cancel();
            TerminalCompose.editCode(this, source, instruction);
        }
    }

    private Intent desktopDraft() {
        Intent draft = DesktopPreviewActivity.preview(this,source);
        if (DesktopTask.find(this,editId) != null) draft.putExtra("replaceId",editId);
        return draft;
    }

    @SuppressWarnings("deprecation")
    private void preview() {
        cancel();
        startActivityForResult(project().desktopOnly ? desktopDraft()
                : new Intent(this, CodeRunActivity.class).putExtra("preview", source), PREVIEW);
    }

    private void save() {
        cancel();
        try {
            String id = CodeBook.create(this, source);
            note = "已保存到「我的作品」，再次保存会创建副本。";
            render();
            startActivity(CodeRunActivity.intent(this, id));
        } catch (IOException error) { message(error.getMessage()); }
    }

    private void debug(String issue) {
        if (issue != null && !issue.isEmpty()) {
            instruction = "帮我修复运行错误，保留已有功能。\n" + issue;
            note = "错误描述可能包含运行内容，发送前请检查。";
        }
    }

    @Override protected void onActivityResult(int code, int result, Intent data) {
        super.onActivityResult(code, result, data);
        if (result != RESULT_OK || data == null) return;
        if (code == TerminalCompose.EDIT_CODE) {
            String raw = TerminalCompose.output(data);
            if (raw == null || source.isEmpty()) return;
            try {
                String next = CodeBook.parse(raw, true);
                if (!source.equals(next)) previous = source;
                source = next;
                instruction = "";
                note = "已收到修改，点「预览」检查效果。";
                prepare(-1);
            } catch (IOException invalid) { message(invalid.getMessage()); }
        } else if (code == PREVIEW) {
            if (data.getBooleanExtra("save", false)) { save(); return; }
            debug(data.getStringExtra("error"));
            render();
            if (data.getBooleanExtra("editor", false)) editorDialog(source);
            else if (data.hasExtra("error")) revise();
        }
    }

    @Override public void onWindowFocusChanged(boolean focus) {
        super.onWindowFocusChanged(focus);
        if (focus && previewOnFocus && pending == null && !isFinishing()) preview();
    }

    @Override protected void onPause() {
        previewOnFocus = false;
        super.onPause();
    }

    @Override protected void onDestroy() {
        ticket++;
        if (pending != null) pending.cancel(true);
        worker.shutdownNow();
        super.onDestroy();
    }
}
