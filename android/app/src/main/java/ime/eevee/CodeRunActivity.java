package ime.eevee;

import android.app.ActivityManager;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ShortcutInfo;
import android.content.pm.ShortcutManager;
import android.graphics.drawable.Icon;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

public final class CodeRunActivity extends Page {
    private StudioMedia studio;
    private CameraAlbum album;
    private String id, code, title, previewState = "{}";
    private final WorkPerformance performance=new WorkPerformance();
    private CodeView program;
    private CodeDevices devices;
    private CodeDeviceMemory deviceMemory;
    private LinearLayout host, problem;
    private TextView status;
    private boolean resumed;
    private boolean windows, music, runtime, suspended;
    private Button musicButton, launch, shutter, automation;
    private TextView name;
    private BeatSpectrum analyzer;
    private ProgramApps apps;
    private final java.util.ArrayDeque<String> log = new java.util.ArrayDeque<>();
    private static final int MUSIC = 308;
    private static final int DICTATE = 309;
    private java.util.function.Consumer<Boolean> voiceRequest;

    static Intent preview(Context c, String source) {
        return ProgramTransfer.put(c, new Intent(c, CodeRunActivity.class), "preview", source);
    }

    static Intent intent(Context c, String id) {
        if (EeveeRuntime.desktopOnly(CodeBook.load(c, id))) return DesktopPreviewActivity.saved(c, id);
        return new Intent(c, CodeRunActivity.class).setAction(Intent.ACTION_VIEW)
                .setData(Uri.parse("eevee-code://run/" + id)).addFlags(Intent.FLAG_ACTIVITY_NEW_DOCUMENT);
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        Uri data = getIntent().getData();
        id = data == null ? null : data.getLastPathSegment();
        if (id == null && state != null) id = state.getString("savedProgram");
        code = id == null ? ProgramTransfer.get(this, getIntent(), "preview") : CodeBook.load(this, id);
        if (code == null || code.isEmpty() || code.length() > CodeBook.LIMIT) {
            toast("程序已删除或无法打开");
            finish();
            return;
        }
        title = CodeBook.title(code);
        windows = ProgramWindows.uses(code);
        runtime = EeveeRuntime.uses(code);
        suspended = runtime && state != null && state.getBoolean("suspended");
        if (runtime) RuntimeTasks.register(this, id);
        apps = new ProgramApps(this, id);
        if (id != null) describeTask();
        host = column();
        host.setBackgroundColor(PAPER);
        host.setFitsSystemWindows(true);
        setContentView(host);
        LinearLayout bar = row();
        bar.setPadding(dp(8),dp(5),dp(8),dp(5));
        Button back = button("返回", CLAY, WASH, v -> finish());
        bar.addView(back);
        name = text((id == null ? "预览 · " : "") + title, 15, INK, true);
        name.setMaxLines(1);
        name.setEllipsize(TextUtils.TruncateAt.END);
        flex(bar, name, 9);
        if (SynthBus.uses(code)) {
            Button sound = button("声音", CLAY, WASH, v -> SynthControls.show(this, code));
            sound.setFilterTouchesWhenObscured(true);
            bar.addView(sound);
            bar.addView(new View(this), dp(5), 1);
        }
        Button inputs = button("设备", ON_ACCENT, CLAY, v -> { if (devices != null) devices.choose(code); });
        inputs.setFilterTouchesWhenObscured(true);
        bar.addView(inputs);
        bar.addView(new View(this),dp(5),1);
        if (id == null && !windows) {
            bar.addView(button("存作品", CLAY, WASH, v -> new Prompt.Builder(this)
                    .setTitle("保存「" + title + "」？")
                    .setMessage("将保存代码并打开新程序。本次预览的数据和设备授权不会带入。")
                    .setNegativeButton("取消", null).setPositiveButton("保存运行", (a,w) -> {
                        setResult(RESULT_OK, new Intent().putExtra("save", true));
                        finish();
                    }).show()));
            bar.addView(new View(this),dp(5),1);
        }
        Button more = button("•••", CLAY, WASH, v -> more());
        more.setContentDescription("更多操作");
        bar.addView(more);
        host.addView(bar,-1,-2);
        if (windows) {
            LinearLayout tools = row();
            tools.setPadding(dp(8), 0, dp(8), dp(5));
            if (AutomationSpec.marked(code)) {
                automation=button("自动化",CLAY,WASH,v->{
                    if (suspended) toast("请在终端继续此作品");
                    else AutomationPanel.show(this,id);
                });
                automation.setFilterTouchesWhenObscured(true);
                automation.setVisibility(id==null?View.GONE:View.VISIBLE);
                tools.addView(automation);
            }
            Button chooseApps = button("应用", CLAY, WASH, v -> apps.choose(this, this::deliverApps));
            chooseApps.setFilterTouchesWhenObscured(true);
            flex(tools, chooseApps, automation==null?0:5);
            musicButton = button("音乐", CLAY, WASH, v -> toggleMusic());
            musicButton.setFilterTouchesWhenObscured(true);
            flex(tools, musicButton, 6);
            if (runtime && DesktopTask.uses(code)) {
                Button desktop = button("桌面", CLAY, WASH, v -> showDesktop());
                desktop.setFilterTouchesWhenObscured(true);
                flex(tools, desktop, 6);
            }
            launch = button(floatLabel(), ON_ACCENT, CLAY, v -> {
                if (id == null) savePreview();
                else if (runtime && MiniService.program(id) != null) terminal();
                else floatProgram();
            });
            launch.setFilterTouchesWhenObscured(true);
            tools.addView(new View(this), dp(6), 1);
            tools.addView(launch);
            host.addView(tools, -1, -2);
        }
        status = text("", 13, skin.dark ? 0xff96ead4 : 0xff145447, true);
        status.setBackgroundColor(skin.dark ? 0xff173a35 : 0xffd7f5e8);
        status.setGravity(Gravity.CENTER);
        status.setPadding(dp(8),dp(9),dp(8),dp(9));
        status.setVisibility(View.GONE);
        LinearLayout activeInputs=row();
        activeInputs.setGravity(Gravity.CENTER_VERTICAL);
        activeInputs.setBackgroundColor(skin.dark ? 0xff173a35 : 0xffd7f5e8);
        flex(activeInputs,status,0);
        shutter=button("高清拍照", ON_ACCENT, CLAY, v->{if(devices!=null)devices.shutter();});
        shutter.setFilterTouchesWhenObscured(true);
        shutter.setVisibility(View.GONE);
        activeInputs.addView(shutter);
        host.addView(activeInputs,-1,-2);
        problem = column();
        problem.setPadding(dp(22),dp(25),dp(22),dp(22));
        problem.setVisibility(View.GONE);
        host.addView(problem,-1,-2);
        album=new CameraAlbum(this,host);
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putBoolean("suspended", suspended);
        if (id != null) state.putString("savedProgram", id);
    }

    private String floatLabel() {
        if (!runtime) return id == null ? "保存后悬浮" : "悬浮运行";
        return id == null ? "保存" : MiniService.program(id) == null ? "悬浮" : "管理";
    }

    private void showDesktop() {
        if (suspended) { toast("请先继续作品"); return; }
        startActivity(id == null ? DesktopPreviewActivity.preview(this, code)
                .putExtra(TerminalCompose.PARENT,getIntent().getStringExtra(TerminalCompose.PARENT))
                : DesktopPreviewActivity.saved(this, id));
    }

    private void terminal() { startActivity(new Intent(this, TerminalActivity.class)); }

    boolean active(CodeView caller) {
        return program == caller && resumed && !suspended && !isFinishing() && !isDestroyed()
                && caller.ready() && caller.isShown() && caller.hasWindowFocus();
    }

    void runtimeControl(String op) {
        if ("devices".equals(op)) devices.choose(code);
        else if ("terminal".equals(op)) terminal();
        else if (id == null) throw new IllegalArgumentException("请先保存作品");
        else if ("previewDesktop".equals(op) && DesktopTask.uses(code)) showDesktop();
        else if ("float".equals(op)) floatProgram();
        else throw new IllegalArgumentException("当前作品未提供此功能");
    }

    private void savePreview() {
        Prompt.Builder builder = new Prompt.Builder(this).setTitle("保存「" + title + "」？")
                .setMessage((studioWork() ? "保存代码与当前编曲，重新启动作品。录音和导入的采样保存在本作品内。" :
                        "保存代码和你选中的应用入口，重新启动作品。预览数据与设备授权不会保存。")
                        + (runtime ? "同一作品的应用、悬浮窗和桌面模式可以共享存档和消息。" : "下一步确认悬浮运行。"))
                .setNegativeButton("取消", null)
                .setPositiveButton(runtime ? "保存运行" : "保存并继续", (a,w) -> saveWork(!runtime));
        if (runtime) builder.setNeutralButton("保存并悬浮", (a,w) -> saveWork(true));
        Prompt dialog = builder.show();
        MiniService.protect(dialog);
        dialog.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
        if (runtime) dialog.getButton(Prompt.BUTTON_NEUTRAL).setFilterTouchesWhenObscured(true);
    }

    private void saveWork(boolean floating) {
        try {
            id = CodeBook.create(this, code,getIntent().getStringExtra(TerminalCompose.PARENT));
            if (studioWork()) CodeBook.save(this, id, previewState);
            if (runtime) RuntimeTasks.register(this, id);
            ProgramApps saved = new ProgramApps(this, id);
            apps.copyPreviewTo(saved);
            apps.close();
            apps = saved;
            name.setText(title);
            launch.setText(floatLabel());
            if (automation!=null) automation.setVisibility(View.VISIBLE);
            run();
            if (floating) floatProgram();
        } catch (java.io.IOException failed) { toast(failed.getMessage()); }
    }

    private boolean studioWork() { return SynthBus.workstation(code); }

    void connectStudio(CodeView source, StudioSession session) {
        if (program != source || studio != null) return;
        studio = new StudioMedia(this, id, () -> {
            if (program == source && studio != null)
                session.media(studio.samples(), studio.metadata(), studio.message());
        });
    }

    void studioAction(String action, String slot, StudioScore score) {
        if (id == null && !"export".equals(action)) {
            savePreview();
            return;
        }
        if (studio != null) studio.action(action, slot, score);
    }

    private void deliverApps() {
        if (program != null && windows) program.event('A', apps.json());
    }

    private void toggleMusic() {
        if (music) { music = false; syncMusic(); return; }
        new Prompt.Builder(this).setTitle("跟随手机正在播放的音乐？")
                .setMessage("需要系统的录音权限。这里只分析系统播放频谱，将节拍、音量与低中高频强度交给当前程序。不会打开麦克风或保存音频。部分手机或播放器可能没有信号。")
                .setNegativeButton("取消", null).setPositiveButton("本次开启", (d,w) -> {
                    if (checkSelfPermission(android.Manifest.permission.RECORD_AUDIO)
                            != android.content.pm.PackageManager.PERMISSION_GRANTED)
                        requestPermissions(new String[]{android.Manifest.permission.RECORD_AUDIO}, MUSIC);
                    else { music = true; syncMusic(); }
                }).show().getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void stopMusic() {
        if (analyzer != null) analyzer.close();
        analyzer = null;
    }

    private void syncMusic() {
        if (!windows) return;
        musicButton.setText(music ? "音乐开" : "音乐");
        surface(musicButton, music ? SELECTED : WASH, 11);
        if (!resumed || !music || program == null || !program.ready()) {
            stopMusic();
            if (program != null) program.music("{\"status\":\"off\"}");
        } else if (analyzer == null) {
            analyzer = new BeatSpectrum(this, sample -> {
                if (program != null && resumed && music) program.music(sample);
            });
            analyzer.start();
        }
    }

    @SuppressWarnings("deprecation")
    private void describeTask() {
        setTaskDescription(Build.VERSION.SDK_INT >= 28
                ? new ActivityManager.TaskDescription(title, R.drawable.ic_eevee, CLAY)
                : new ActivityManager.TaskDescription(title));
    }

    private void run() {
        dispose();
        if (suspended) {
            problem.removeAllViews();
            add(problem, text("已从终端暂停", 19, INK, true), 0);
            add(problem, text("设备已关闭。继续时会从本机存档启动。", 14, MUTED, false), 8);
            add(problem, button("继续此页面", ON_ACCENT, CLAY, v -> suspendWork(false)), 12);
            problem.setVisibility(View.VISIBLE);
            return;
        }
        problem.setVisibility(View.GONE);
        program = new CodeView(this, this::failed, data -> {
            if (id == null) previewState = data;
            else CodeBook.save(this, id, data);
        });
        program.work(id);
        if (deviceMemory == null || !java.util.Objects.equals(id, deviceMemory.workId))
            deviceMemory = new CodeDeviceMemory(this, id, code, getIntent().getStringExtra("exampleName"));
        devices = new CodeDevices(this, program, status, shutter, deviceMemory);
        program.bind("", command -> {
            String op = command.optString("op");
            if ("camera".equals(op) && devices!=null) {
                org.json.JSONObject arg=command.optJSONObject("arg");
                if (arg!=null && "output".equals(arg.optString("action"))) {
                    album.offer(program);
                    devices.hasOutput();
                } else devices.operation(arg);
            }
            if ("launch".equals(op) && windows && program.takeTap()) apps.launch(program, command.optString("arg"));
            if ("log".equals(op)) {
                String line = command.optString("arg", "");
                if (log.size() == 32) log.removeFirst();
                log.addLast(line.substring(0, Math.min(line.length(), 160)));
            }
        }, () -> {
            deliverApps();
            syncMusic();
            if (devices != null) devices.activate();
        });
        host.addView(program, album.indexIn(host), new LinearLayout.LayoutParams(-1,0,1));
        if (resumed) devices.resume();
        program.load(code, id == null ? previewState : CodeBook.data(this, id));
    }

    void receiveCanvas(CodeView source,String response) {
        if (album!=null) album.receive(source,response);
    }

    private void failed(String message) {
        if (isFinishing() || isDestroyed()) return;
        album.clear();
        stopMusic();
        if (devices != null) devices.stop();
        problem.removeAllViews();
        add(problem, text("程序已停止", 19, INK, true), 0);
        TextView error = text(message,14,MUTED,false);
        error.setTextIsSelectable(true);
        error.setMaxLines(7);
        add(problem, error, 10);
        add(problem, button("带回错误，让 AI 修复", ON_ACCENT, CLAY, v -> edit(message, false)), 16);
        add(problem, button("查看源码", CLAY, WASH, v -> edit("", true)), 8);
        add(problem, button("重新运行", CLAY, WASH, v -> run()), 8);
        add(problem, text("错误描述可先编辑，确认后才会发给模型。", 12, MUTED, false), 8);
        problem.setVisibility(View.VISIBLE);
    }

    private void edit(String issue, boolean editor) {
        if (id == null) {
            if (getCallingActivity()!=null) {
                setResult(RESULT_OK, new Intent().putExtra("error", issue).putExtra("editor", editor));
                finish();
            } else startActivity(CodeStudioActivity.input(this, code)
                    .putExtra(TerminalCompose.PARENT,getIntent().getStringExtra(TerminalCompose.PARENT))
                    .putExtra("revise",!editor).putExtra("error",issue).putExtra("editor",editor));
        } else startActivity(CodeStudioActivity.edit(this, id, issue).putExtra("editor", editor));
    }

    private void optimize(String draft) {
        if (id==null && getCallingActivity()!=null) {
            setResult(RESULT_OK,new Intent().putExtra(WorkPerformance.OPTIMIZE,draft));
            finish();
            return;
        }
        Intent edit=id!=null ? CodeStudioActivity.edit(this,id,"") :
                CodeStudioActivity.input(this, code).putExtra("revise",true)
                        .putExtra(TerminalCompose.PARENT,getIntent().getStringExtra(TerminalCompose.PARENT));
        startActivity(edit.putExtra(WorkPerformance.OPTIMIZE,draft));
    }

    private void more() {
        String[] items = id == null ? new String[]{"让 AI 修改", "重新运行", "高级设置"}
                : new String[]{"让 AI 修改", "重新运行", "高级设置", runtime ? "终端管理" : "悬浮运行", "添加桌面快捷方式", "导出独立 APK", "添加为伊布桌面小组件"};
        int measureIndex=items.length;
        items=java.util.Arrays.copyOf(items,measureIndex+1);
        items[measureIndex]="性能实测";
        int photoIndex=items.length;
        if (code.contains("camera") || code.contains("onCamera")) {
            items=java.util.Arrays.copyOf(items,photoIndex+1);
            items[photoIndex]="伊布照片";
        }
        new Prompt.Builder(this).setTitle(title).setItems(items, (d,i) -> {
            if (i==measureIndex) { performance.start(this,this::optimize); return; }
            if (i==photoIndex) { album.show(); return; }
            switch (i) {
                case 0 -> edit("", false);
                case 1 -> run();
                case 2 -> advanced();
                case 3 -> { if (runtime) terminal(); else floatProgram(); }
                case 4 -> pin();
                case 5 -> ApkExportActivity.open(this, id, false);
                case 6 -> HomeWork.add(this,null,id,null);
            }
        }).show();
    }

    private void advanced() {
        String[] items = id == null ? new String[]{"查看或编辑源码", "运行日志"}
                : new String[]{"查看或编辑源码", "运行日志", "清空本机数据"};
        new Prompt.Builder(this).setTitle("高级设置").setItems(items, (d,i) -> {
            switch (i) {
                case 0 -> edit("", true);
                case 1 -> new Prompt.Builder(this).setTitle("运行日志")
                        .setMessage(log.isEmpty() ? "本次运行尚无日志。程序可用 ee.log() 输出。" : String.join("\n", log))
                        .setPositiveButton("关闭", null).show();
                case 2 -> new Prompt.Builder(this).setTitle("清空本程序的数据？")
                        .setMessage("已保存的代码和其他作品不会受影响。")
                        .setNegativeButton("取消", null).setPositiveButton("清空", (a,w) -> {
                            if (runtime && (MiniService.program(id) != null || DesktopTask.find(this, id) != null)) {
                                toast("请先在终端停止同一作品的桌面和悬浮窗");
                                return;
                            }
                            dispose();
                            CodeBook.save(this, id, "{}");
                            ProgramApps.clear(this, id);
                            StudioMedia.deleteWork(this, id);
                            run();
                        }).show();
            }
        }).show();
    }

    private void floatProgram() {
        if (devices == null) return;
        if (runtime && MiniService.program(id) != null) { terminal(); return; }
        if (!android.provider.Settings.canDrawOverlays(this)) {
            new Prompt.Builder(this).setTitle("允许显示悬浮程序")
                    .setMessage("请允许伊布显示在其他应用上层，回来后再次选择「悬浮运行」。")
                    .setNegativeButton("取消",null).setPositiveButton("去设置",(d,w) -> {
                        Intent i = new Intent(android.provider.Settings.ACTION_MANAGE_OVERLAY_PERMISSION);
                        if (Build.VERSION.SDK_INT < 30) i.setData(Uri.parse("package:" + getPackageName()));
                        try { startActivity(i); } catch (RuntimeException failed) { toast("请到系统设置开启悬浮窗权限"); }
                    }).show();
            return;
        }
        if (!getSystemService(android.app.NotificationManager.class).areNotificationsEnabled()) {
            new Prompt.Builder(this).setTitle("请允许通知")
                    .setMessage("方便从通知栏随时停止程序。允许后请再点「悬浮运行」。")
                    .setNegativeButton("取消", null).setPositiveButton("继续",(d,w) -> {
                        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS)
                                != android.content.pm.PackageManager.PERMISSION_GRANTED)
                            requestPermissions(new String[]{android.Manifest.permission.POST_NOTIFICATIONS}, 307);
                        else try { startActivity(new Intent(android.provider.Settings.ACTION_APP_NOTIFICATION_SETTINGS)
                                .putExtra(android.provider.Settings.EXTRA_APP_PACKAGE, getPackageName())); }
                        catch (RuntimeException failure) { toast("请在设置里打开通知"); }
                    }).show();
            return;
        }
        String other = MiniService.active(false);
        java.util.EnumSet<Signal> signals = devices.floatingSensors();
        String summary = signals.isEmpty() ? "不读取传感器。" : "继续使用" + Signal.names(signals) + "。";
        if (windows) {
            new Prompt.Builder(this).setTitle("启动「" + title + "」的窗口？")
                    .setMessage("程序能在其他应用上方创建和移动最多三个窗口。仅窗口范围内接收触摸，请勿在里面输入隐私信息。\n\n"
                            + summary + (music ? "继续分析系统音乐频谱。" : "音乐未开启。")
                            + "不使用麦克风、相机、计步或定位。仅可请求打开你选中的应用，启动前会确认。\n\n可从通知或伊布终端停止。")
                    .setNegativeButton("取消", null).setPositiveButton("确认运行", (d,w) -> {
                        stopMusic();
                        if (MiniService.startProgram(this, id, Signal.overlayMask(signals), music)) {
                            devices.stop();
                            if (runtime) {
                                music = false;
                                syncMusic();
                                launch.setText("管理");
                                toast("已请求悬浮运行，可从终端管理整个作品");
                            } else if (isTaskRoot()) finishAndRemoveTask(); else finish();
                        } else syncMusic();
                    }).show().getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
            return;
        }
        new Prompt.Builder(this).setTitle("悬浮运行「" + title + "」？")
                .setMessage("将从本机保存的数据重新打开程序。" + summary
                        + "不使用相机、麦克风、计步或定位。点标题返回完整页面输入文字。"
                        + (other.isEmpty() ? "" : "\n会替换正在运行的悬浮组件。"))
                .setNegativeButton("取消",null).setPositiveButton("确认运行",(d,w) -> {
                    if (!other.equals(MiniService.active(false))) { toast("运行状态已改变，请重新确认"); return; }
                    devices.stop();
                    MiniService.start(this,"code:" + id,false,Signal.overlayMask(signals));
                    finishAndRemoveTask();
                }).show().getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void pin() {
        try {
            ShortcutManager manager = getSystemService(ShortcutManager.class);
            if (manager != null && manager.isRequestPinShortcutSupported()) {
                ShortcutInfo shortcut = new ShortcutInfo.Builder(this,"code_" + id)
                        .setShortLabel(title).setIcon(Icon.createWithResource(this,R.drawable.ic_eevee))
                        .setIntent(intent(this,id)).build();
                if (manager.requestPinShortcut(shortcut,null)) return;
            }
        } catch (RuntimeException unsupported) { /* Some launchers don't allow pinning. */ }
        toast("当前桌面未允许添加，请从「我的作品」打开");
    }

    private void dispose() {
        if (album!=null) album.clear();
        if (studio != null) { studio.close(); studio = null; }
        voiceRequest = null;
        stopMusic();
        if (devices != null) devices.stop();
        devices = null;
        if (program != null) {
            program.close();
            host.removeView(program);
            program = null;
        }
    }

    private void toast(String value) { Toast.makeText(this, value, Toast.LENGTH_LONG).show(); }

    boolean suspended() { return suspended; }
    String appState() { return suspended ? "应用暂停" : resumed ? "应用" : "应用待返回"; }
    void suspendWork(boolean value) {
        suspended = value;
        music = false;
        if (resumed) run();
        else dispose();
    }
    void stopWork() {
        dispose();
        finish();
    }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (focused && devices != null) devices.activate();
        if (focused && resumed && program!=null) program.resumeLinks();
    }

    @Override protected void onResume() {
        super.onResume();
        if (host == null || isFinishing()) return;
        if (id != null && CodeBook.load(this,id) == null) { finishAndRemoveTask(); return; }
        if (runtime) launch.setText(floatLabel());
        if (!runtime && id != null && MiniService.program(id) != null) {
            if (!resumed && !isFinishing()) showRunning();
            return;
        }
        if (id != null && ("code:" + id).equals(MiniService.active(false))) MiniService.stop(this,false);
        resumed = true;
        if (program == null) run();
        else { program.pauseSound(false); program.resumeLinks(); devices.resume(); syncMusic(); }
        if (voiceRequest != null) deliverVoicePermission();
    }

    void voicePermission(java.util.function.Consumer<Boolean> result) {
        voiceRequest = result;
        if (Signal.MIC.granted(this)) deliverVoicePermission();
        else requestPermissions(new String[]{android.Manifest.permission.RECORD_AUDIO}, DICTATE);
    }

    private void deliverVoicePermission() {
        java.util.function.Consumer<Boolean> request = voiceRequest;
        voiceRequest = null;
        if (request != null) request.accept(Signal.MIC.granted(this) && !isFinishing());
    }

    private Prompt runningPrompt;
    private void showRunning() {
        if (runningPrompt != null && runningPrompt.isShowing()) return;
        runningPrompt = new Prompt.Builder(this).setTitle("已在终端运行")
                .setMessage("切换到完整页面会停止此程序的悬浮窗口。")
                .setNegativeButton("返回", (d,w) -> finish())
                .setNeutralButton("管理任务", (d,w) -> {
                    startActivity(new Intent(this, TerminalActivity.class));
                    finish();
                }).setPositiveButton("切换", (d,w) -> {
                    MiniService.stopProgram(id);
                    resumed = true;
                    run();
                }).setOnCancelListener(d -> finish()).show();
    }

    @Override protected void onPause() {
        performance.cancel();
        resumed = false;
        if (studio != null) studio.pause();
        if (program != null) program.pauseSound(true);
        stopMusic();
        if (devices != null) devices.pause();
        super.onPause();
    }

    private final Runnable refreshWindow = () -> {
        if (runtime && launch != null) launch.setText(floatLabel());
        if (automation!=null) automation.setText(AutomationService.running(id)?(AutomationService.paused(id)?"已暂停":"运行中"):"自动化");
    };

    @Override protected void onStart() {
        super.onStart();
        if (runtime) MiniService.watch(refreshWindow);
        if (automation!=null) { RuntimeTasks.watch(refreshWindow);refreshWindow.run(); }
    }

    @Override protected void onStop() {
        RuntimeTasks.unwatch(refreshWindow);
        MiniService.unwatch(refreshWindow);
        if ((studio == null || !studio.picking()) && (program == null || !program.picking())
                && (album==null || !album.picking())) dispose();
        super.onStop();
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (album!=null && album.result(request,result,data)) return;
        if (studio != null && studio.result(request, result, data)) return;
        if (program != null) program.toolResult(request, result, data);
    }

    @Override public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(requestCode, permissions, results);
        if (AutomationPanel.permission(this,requestCode)) return;
        if (program!=null && program.linkPermission(requestCode,permissions,results)) return;
        if (studio != null && studio.permission(requestCode, results)) return;
        if (requestCode == DICTATE && resumed) deliverVoicePermission();
        if (requestCode == MUSIC) {
            music = results.length > 0 && results[0] == android.content.pm.PackageManager.PERMISSION_GRANTED;
            if (!music) toast("未获录音权限，仍可使用演示节拍");
            syncMusic();
        }
        if (devices != null) devices.granted(requestCode);
    }

    @Override protected void onDestroy() {
        RuntimeTasks.unregister(this);
        if (apps != null) apps.close();
        dispose();
        if (isFinishing()) ProgramTransfer.forget(this, getIntent(), "preview");
        super.onDestroy();
    }
}
