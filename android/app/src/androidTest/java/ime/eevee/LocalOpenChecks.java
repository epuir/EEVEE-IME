package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.provider.DocumentsContract;

import java.util.List;

/** Resolve installed launchers and validate intents without launching any other app. */
final class LocalOpenChecks {
    static void run(Context target) {
        check(LocalOpen.parse("我想让屏幕变成灰色") == null && LocalOpen.parse("不要打开微信") == null
                && LocalOpen.parse("统计打开应用次数") == null, "unrelated command");
        for (String[] pair : new String[][]{
                {"打开应用", ""}, {"打开设置", "设置"}, {"帮我启动时钟", "时钟"}, {"请帮我打开微信。", "微信"},
                {"打开我的世界", "我的世界"}, {"打开 WhatsApp", "WhatsApp"}, {"启动应用：相机", "相机"},
                {"<打开手机上的计算器>", "计算器"}, {"我想打开一下微信", "微信"}
        }) {
            LocalOpen.Request request = LocalOpen.parse(pair[0]);
            check(request != null && !request.folder && request.name.equals(pair[1]), "app routing " + pair[0]);
        }
        for (String[] pair : new String[][]{
                {"打开文件夹", ""}, {"打开下载", "Download"}, {"打开下载文件夹", "Download"},
                {"打开文档", "Documents"}, {"打开音乐目录", "Music"}, {"打开文件夹 Download/xxx", "Download/xxx"},
                {"帮我打开文件夹：下载/项目 A", "Download/项目 A"}, {"打开 /sdcard/Documents", "Documents"},
                {"打开文件夹 /storage/emulated/0/Pictures/旅行", "Pictures/旅行"}
        }) {
            LocalOpen.Request request = LocalOpen.parse(pair[0]);
            check(request != null && request.folder, "folder routing " + pair[0]);
            Intent intent = LocalOpen.picker(request.name);
            Uri location = (Uri) intent.getExtras().get(DocumentsContract.EXTRA_INITIAL_URI);
            check(Intent.ACTION_OPEN_DOCUMENT.equals(intent.getAction()) && intent.hasCategory(Intent.CATEGORY_OPENABLE)
                    && intent.getData() == null && intent.getFlags() == 0 && "*/*".equals(intent.getType())
                    && "com.android.externalstorage.documents".equals(location.getAuthority())
                    && ("primary:" + pair[1]).equals(DocumentsContract.getDocumentId(location)), "location " + pair[0]);
        }
        for (String unsafe : new String[]{"打开 intent://camera", "打开文件夹 ../secret", "打开 /data/private",
                "打开文件夹 Android/data/other", "打开文件夹 Android/obb", "打开文件夹 Download/../Documents",
                "打开文件夹 content://media/a", "打开文件夹 %2e%2e", "打开文件夹 Download//x", "打开文件夹 file:///etc"}) {
            try {
                LocalOpen.Request request = LocalOpen.parse(unsafe);
                if (request != null && request.folder) LocalOpen.picker(request.name);
                throw new AssertionError("unsafe target accepted " + unsafe);
            } catch (IllegalArgumentException expected) { /* Invalid requests stay local. */ }
        }
        LocalOpen.App clock = new LocalOpen.App("Clock", new ComponentName("com.android.deskclock", "Clock"));
        check(clock.exact("时钟") && clock.exact("clock") && !clock.exact("时"), "clock alias");
        LocalOpen.App wechat = new LocalOpen.App("WeChat", new ComponentName("com.tencent.mm", "Main"));
        check(wechat.exact("微信") && !wechat.exact("微信读书"), "wechat alias");
        List<LocalOpen.App> apps = LocalOpen.launchers(target);
        boolean ownLauncher = false;
        for (LocalOpen.App app : apps) {
            Intent intent = app.intent();
            check(Intent.ACTION_MAIN.equals(intent.getAction()) && intent.hasCategory(Intent.CATEGORY_LAUNCHER)
                    && intent.getComponent().equals(app.component) && intent.getData() == null && intent.getExtras() == null,
                    "explicit launcher intent");
            if (target.getPackageName().equals(app.component.getPackageName())) ownLauncher = true;
        }
        check(ownLauncher, "launcher visibility");
    }

    private static void check(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
    }
}
