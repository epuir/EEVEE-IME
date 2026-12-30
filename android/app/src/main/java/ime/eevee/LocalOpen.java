package ime.eevee;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ActivityInfo;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.net.Uri;
import android.os.Process;
import android.provider.DocumentsContract;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.TextView;
import android.widget.Toast;

import java.text.Collator;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Explicit local requests only. Never interpret the target as an intent, URI or shell command. */
final class LocalOpen {
    private static final int PICK_FILE = 0x4556;
    private static final Pattern COMMAND = Pattern.compile(
            "^(?:请|麻烦你?|我想要?|我要|能不能|可以)?\\s*(?:帮我|给我|替我|帮忙)?\\s*(?:打开|启动)(?:一下|下(?!载))?\\s*");
    private static final Pattern APP = Pattern.compile("(?i)^(?:应用程序|应用|软件|app(?![a-z0-9]))\\s*[:：]?\\s*");
    private static final Pattern FOLDER = Pattern.compile("^(?:文件夹|目录)\\s*[:：]?\\s*");
    private static final Pattern UNSAFE = Pattern.compile("[\\p{C}\\p{Zl}\\p{Zp}:<>\"?*#|%]");
    private static int generation;

    static final class Request {
        final boolean folder;
        final String name;

        Request(boolean folder, String name) {
            this.folder = folder;
            this.name = name;
        }
    }

    private static String unwrap(String command) {
        return command.trim().replaceFirst("^[<＜]", "").replaceFirst("[>＞]$", "").trim();
    }

    static boolean matches(String command) {
        return COMMAND.matcher(unwrap(command)).find();
    }

    static Request parse(String command) {
        String text = unwrap(command);
        Matcher verb = COMMAND.matcher(text);
        if (!verb.find()) return null;
        String name = text.substring(verb.end()).trim().replaceFirst("(?:吧|一下)?[。！!？?]*$", "")
                .replaceFirst("^(?:手机上?的|手机上)", "").trim();
        if (name.length() > 512 || name.matches("(?s).*[\\p{C}\\p{Zl}\\p{Zp}].*")) {
            throw new IllegalArgumentException("请只写一个应用名或文件夹名");
        }
        Matcher folder = FOLDER.matcher(name);
        if (folder.find()) return new Request(true, name.substring(folder.end()).trim());
        if (name.endsWith("文件夹") || name.endsWith("目录")) {
            return new Request(true, name.replaceFirst("(?:文件夹|目录)$", "").trim());
        }
        if (name.equals("文件")) return new Request(true, "");
        if (name.matches("(?i)下载|文档|downloads?|documents") || name.contains("/") || name.contains("\\")) {
            return new Request(true, name);
        }
        String target = APP.matcher(name).replaceFirst("").replaceFirst("(?i)(应用程序|应用|软件|(?<![a-z0-9])app)$", "").trim();
        if (UNSAFE.matcher(target).find()) throw new IllegalArgumentException("请使用桌面上的应用名称");
        return new Request(false, target);
    }

    static boolean handle(Activity activity, String command) {
        try {
            Request request = parse(command);
            if (request == null) return false;
            int ticket = ++generation;
            if (request.folder) {
                Intent picker = picker(request.name);
                try {
                    activity.startActivityForResult(picker, PICK_FILE);
                    notice(activity, "选中文件即可查看。若没有定位到目标文件夹，请在系统中手动选择");
                } catch (android.content.ActivityNotFoundException | SecurityException unavailable) {
                    notice(activity, "无法打开文件，请检查系统文件选择器是否已启用");
                }
            } else {
                // Resolve labels off the UI thread, and discard stale queries if the user leaves.
                Context context = activity.getApplicationContext();
                new Thread(() -> {
                    List<App> apps;
                    try {
                        apps = launchers(context);
                    } catch (RuntimeException unavailable) {
                        activity.runOnUiThread(() -> notice(activity, "无法读取可启动的应用列表"));
                        return;
                    }
                    activity.runOnUiThread(() -> {
                        if (ticket == generation && !activity.isFinishing() && !activity.isDestroyed()
                                && activity.hasWindowFocus()) select(activity, apps, request.name);
                    });
                }, "eevee-launchers").start();
            }
        } catch (IllegalArgumentException invalid) {
            notice(activity, invalid.getMessage());
        }
        // Consume even unresolvable or invalid targets locally.
        return true;
    }

    static final class App {
        final String label;
        final ComponentName component;

        App(String label, ComponentName component) {
            this.label = label;
            this.component = component;
        }

        Intent intent() {
            return Intent.makeMainActivity(component)
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_RESET_TASK_IF_NEEDED);
        }

        boolean exact(String name) {
            String pkg = component.getPackageName();
            if (name.equalsIgnoreCase(label) || name.equalsIgnoreCase(pkg)) return true;
            return switch (name) {
                case "设置", "系统设置" -> pkg.equals("com.android.settings");
                case "时钟", "闹钟" -> pkg.equals("com.android.deskclock") || pkg.equals("com.google.android.deskclock")
                        || pkg.equals("com.sec.android.app.clockpackage");
                case "微信" -> pkg.equals("com.tencent.mm");
                case "计算器" -> pkg.equals("com.android.calculator2") || pkg.equals("com.google.android.calculator")
                        || pkg.equals("com.miui.calculator");
                default -> false;
            };
        }
    }

    static List<App> launchers(Context context) {
        PackageManager pm = context.getPackageManager();
        Intent query = new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER);
        List<App> apps = new ArrayList<>();
        HashSet<ComponentName> seen = new HashSet<>();
        for (ResolveInfo info : pm.queryIntentActivities(query, 0)) {
            ActivityInfo details = info.activityInfo;
            if (details == null || !details.enabled || !details.exported || !details.applicationInfo.enabled) continue;
            ComponentName component = new ComponentName(details.packageName, details.name);
            if (!seen.add(component)) continue;
            String label = info.loadLabel(pm).toString().replaceAll("[\\p{C}\\p{Zl}\\p{Zp}]", "").trim();
            apps.add(new App(label.isEmpty() ? details.packageName : label, component));
        }
        Collator order = Collator.getInstance();
        apps.sort((a, b) -> order.compare(a.label, b.label));
        return apps;
    }

    private static void select(Activity activity, List<App> apps, String name) {
        if (apps.isEmpty()) {
            notice(activity, "没有找到可启动的应用");
            return;
        }
        if (name.isEmpty()) {
            choose(activity, "打开应用", apps);
            return;
        }
        List<App> exact = new ArrayList<>(), partial = new ArrayList<>();
        String lower = name.toLowerCase(Locale.ROOT);
        for (App app : apps) {
            if (app.exact(name)) exact.add(app);
            else if (app.label.toLowerCase(Locale.ROOT).contains(lower)) partial.add(app);
        }
        if (exact.size() == 1) launch(activity, exact.get(0));
        else if (!exact.isEmpty()) choose(activity, "请选择同名应用", exact);
        else if (!partial.isEmpty()) choose(activity, "请选择要打开的应用", partial);
        else new AlertDialog.Builder(activity).setTitle("未找到应用")
                    .setMessage("请确认已安装「" + name + "」，或从本机可启动的应用中选择。")
                    .setPositiveButton("查看全部", (d, w) -> choose(activity, "打开应用", apps))
                    .setNegativeButton("取消", null).show();
    }

    private static void choose(Activity activity, String title, List<App> apps) {
        ArrayAdapter<App> adapter = new ArrayAdapter<>(activity, android.R.layout.simple_list_item_2, apps) {
            @Override public View getView(int index, View row, ViewGroup parent) {
                if (row == null) row = activity.getLayoutInflater().inflate(android.R.layout.simple_list_item_2, parent, false);
                App item = apps.get(index);
                ((TextView)row.findViewById(android.R.id.text1)).setText(item.label);
                ((TextView)row.findViewById(android.R.id.text2)).setText(item.component.getPackageName());
                return row;
            }
        };
        new AlertDialog.Builder(activity).setTitle(title).setAdapter(adapter, (d, i) -> launch(activity, apps.get(i)))
                .setNegativeButton("取消", null).show();
    }

    private static void launch(Activity activity, App item) {
        try {
            activity.startActivity(item.intent());
        } catch (android.content.ActivityNotFoundException | SecurityException unavailable) {
            notice(activity, "应用无法启动，可能已被禁用或移除");
        }
    }

    static Intent picker(String name) {
        String path = name.replace('\\', '/').replaceFirst("^(?:/storage/emulated/0|/sdcard)(?:/|$)", "");
        if (path.endsWith("/") && path.length() > 1) path = path.substring(0, path.length() - 1);
        String[] parts = path.split("/", -1);
        if (!path.isEmpty()) {
            for (String part : parts) {
                if (part.trim().isEmpty() || part.trim().equals(".") || part.trim().equals("..")
                        || UNSAFE.matcher(part).find()) {
                    throw new IllegalArgumentException("请使用手机内部存储中的相对路径，例如 Download/图片");
                }
            }
            if (parts[0].equalsIgnoreCase("Android") && parts.length > 1
                    && (parts[1].equalsIgnoreCase("data") || parts[1].equalsIgnoreCase("obb"))) {
                throw new IllegalArgumentException("系统限制访问应用专用目录，请选择公共文件夹");
            }
            parts[0] = switch (parts[0].toLowerCase(Locale.ROOT)) {
                case "下载", "downloads", "download" -> "Download";
                case "文档", "documents" -> "Documents";
                case "图片", "pictures" -> "Pictures";
                case "音乐", "music" -> "Music";
                case "视频", "movies" -> "Movies";
                case "相机" -> "DCIM/Camera";
                default -> parts[0];
            };
        }
        Uri initial = DocumentsContract.buildDocumentUri("com.android.externalstorage.documents",
                "primary:" + String.join("/", parts));
        return new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                .setType("*/*").putExtra(DocumentsContract.EXTRA_INITIAL_URI, initial);
    }

    static boolean onResult(Activity activity, int requestCode, int resultCode, Intent data) {
        if (requestCode != PICK_FILE) return false;
        if (resultCode != Activity.RESULT_OK || data == null) return true;
        String error = viewFile(activity, data.getData());
        if (error != null) notice(activity, error);
        return true;
    }

    static boolean granted(Activity activity, Uri uri, int mode) {
        return uri != null && "content".equals(uri.getScheme()) && uri.getAuthority() != null
                && activity.checkUriPermission(uri, Process.myPid(), Process.myUid(), mode)
                == PackageManager.PERMISSION_GRANTED;
    }

    static String viewFile(Activity activity, Uri uri) {
        try {
            if (!granted(activity, uri, Intent.FLAG_GRANT_READ_URI_PERMISSION))
                return "没有获得所选文件的读取授权，请重新选择";
            String mime = activity.getContentResolver().getType(uri);
            activity.startActivity(new Intent(Intent.ACTION_VIEW).setDataAndType(uri, mime == null ? "*/*" : mime)
                    .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION));
            return null;
        } catch (android.content.ActivityNotFoundException | SecurityException | IllegalArgumentException unavailable) {
            return "无法查看所选文件，请检查访问权限或安装对应的查看器";
        }
    }

    private static void notice(Context context, String text) {
        Toast.makeText(context, text, Toast.LENGTH_LONG).show();
    }
}
