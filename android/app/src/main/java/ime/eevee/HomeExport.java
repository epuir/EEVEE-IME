package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.content.pm.PackageManager;
import android.content.pm.ProviderInfo;
import android.net.Uri;
import android.os.Bundle;
import android.util.Xml;

import org.xmlpull.v1.XmlPullParser;
import org.xmlpull.v1.XmlPullParserException;

import java.io.IOException;
import java.io.StringReader;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/** Read-only LauncherProvider workspace export. Unsupported launchers fall back to visible pages. */
final class HomeExport {
    private HomeExport() {}

    private static ProviderInfo provider(Context app, String launcherPackage) {
        if (launcherPackage == null || launcherPackage.length() > 255
                || !launcherPackage.matches("[a-zA-Z][a-zA-Z0-9_]*(\\.[a-zA-Z0-9_]+)+")
                || launcherPackage.equals(app.getPackageName())) return null;
        String name = launcherPackage + ".settings";
        ProviderInfo info = app.getPackageManager().resolveContentProvider(name, 0);
        if (info == null || !info.enabled || !info.exported || !launcherPackage.equals(info.packageName)
                || info.authority == null) return null;
        for (String alias : info.authority.split(";")) if (name.equals(alias)) return info;
        return null;
    }

    static String authority(Context app, String launcherPackage) {
        try {
            ProviderInfo info = provider(app, launcherPackage);
            return info == null ? null : launcherPackage + ".settings";
        } catch (RuntimeException unavailable) { return null; }
    }

    // Blocking by contract. Call from the import worker, never from the editor's main thread.
    @SuppressWarnings("deprecation")
    static HomeLayout read(Context app, String launcherPackage, List<LocalOpen.App> apps, HomeLayout template) {
        try {
            ProviderInfo info = provider(app, launcherPackage);
            if (info == null || info.readPermission != null
                    && app.checkSelfPermission(info.readPermission) != PackageManager.PERMISSION_GRANTED) return null;
            Uri uri = new Uri.Builder().scheme("content").authority(launcherPackage + ".settings").build();
            Bundle result = app.getContentResolver().call(uri, "EXPORT_LAYOUT_XML", null, null);
            if (result == null) return null;
            Object status = result.get("KEY_RESULT");
            if (status != null && !"success".equals(status) && !Boolean.TRUE.equals(status)) return null;
            return parse(result.getString("KEY_LAYOUT"), apps, template);
        } catch (RuntimeException unavailable) { return null; }
    }

    static HomeLayout parse(String xml, List<LocalOpen.App> apps, HomeLayout template) {
        if (xml == null || xml.length() > 512 * 1024 || xml.contains("<!DOCTYPE") || xml.contains("<!ENTITY"))
            return null;
        try {
            XmlPullParser parser = Xml.newPullParser();
            if (parser.getFeature(XmlPullParser.FEATURE_PROCESS_DOCDECL))
                parser.setFeature(XmlPullParser.FEATURE_PROCESS_DOCDECL, false);
            parser.setInput(new StringReader(xml));
            if (parser.nextTag() != XmlPullParser.START_TAG || !"workspace".equals(parser.getName())) return null;
            return workspace(parser, apps, template);
        } catch (IOException | XmlPullParserException | RuntimeException invalid) { return null; }
    }

    private static HomeLayout workspace(XmlPullParser xml, List<LocalOpen.App> apps, HomeLayout template)
            throws IOException, XmlPullParserException {
        Map<String,String> targets = new HashMap<>();
        for (LocalOpen.App app : apps) {
            ComponentName component = app.component;
            String key = component.flattenToString();
            targets.put(key, key);
            targets.put(component.flattenToShortString(), key);
            // Some providers omit className. Never guess among several launcher activities.
            String pkg = component.getPackageName();
            targets.put(pkg, targets.containsKey(pkg) ? null : key);
        }

        int cols = number(xml, "columns", -1), rows = number(xml, "rows", -1);
        int dock = number(xml, "hotseatCount", -1);
        int width = 0, height = 0, pages = 1, bottom = 0, searchRow = -1;
        List<Item> items = new ArrayList<>();
        Item group = null;
        int starts = 0;
        boolean complete = false;
        for (int event = xml.next(); event != XmlPullParser.END_DOCUMENT; event = xml.next()) {
            if (Thread.currentThread().isInterrupted()) return null;
            int depth = xml.getDepth();
            if (event == XmlPullParser.END_TAG && depth == 1) complete = true;
            if (event == XmlPullParser.END_TAG && depth == 2) group = null;
            if (event != XmlPullParser.START_TAG) continue;
            if (++starts > 4096 || depth > 8 || depth < 2 || xml.getAttributeCount() > 48) return null;
            String tag = xml.getName();
            boolean app = "autoinstall".equals(tag) || "favorite".equals(tag);
            if (depth != 2) {
                if (depth == 3 && group != null && app) group.add(xml, targets);
                continue;
            }
            boolean folder = "folder".equals(tag) || "apppair".equals(tag);
            boolean widget = "appwidget".equals(tag) || "searchwidget".equals(tag);
            if (!app && !folder && !widget) continue;
            String container = attr(xml, "container");
            boolean fixed = "hotseat".equals(container) || "-101".equals(container);
            if (!fixed && !container.isEmpty() && !"desktop".equals(container) && !"-100".equals(container)) continue;
            int page = fixed ? -1 : number(xml, "screen", 0);
            int x = fixed ? number(xml, "rank", -1) : number(xml, "x", -1);
            if (fixed && x < 0) x = number(xml, "screen", -1);
            int y = fixed ? 0 : number(xml, "y", -1);
            if (widget) {
                // Other hosts' appWidgetIds and widget configuration must never be reused.
                String type = attr(xml, "className").toLowerCase(Locale.ROOT);
                if ("searchwidget".equals(tag) || type.contains("search") || type.contains("qsb"))
                    searchRow = fixed ? 8 : Math.max(0, y);
                continue;
            }
            if (page >= 12 || x < 0 || x >= 6 || y < 0 || y >= 8) return null;
            if (fixed) bottom = Math.max(bottom, x + 1);
            else {
                pages = Math.max(pages, page + 1);
                width = Math.max(width, x + 1);
                height = Math.max(height, y + 1);
            }
            Item item = new Item(page, x, y, attr(xml, "titleText"));
            if (folder) group = item;
            else item.add(xml, targets);
            items.add(item);
        }

        if (!complete) return null;
        if (cols < 0) cols = Math.max(template.cols, width);
        if (rows < 0) rows = Math.max(template.rows, height);
        if (dock < 0) dock = Math.max(template.dockCount, bottom);
        if (cols < width || rows < height || dock < bottom) return null;
        HomeLayout layout = template.blank(pages).resized(cols, rows, dock);
        // The workspace XML has no icon artwork. Use the device's public app icons.
        layout.themeId = "";
        layout.themed = false;
        layout.searchBar = searchRow >= 0;
        layout.searchTop = layout.searchBar && searchRow < rows / 2;
        boolean matched = false;
        for (Item item : items) {
            if (item.keys.isEmpty()) continue;
            HomeLayout.Cell[] slots = item.page < 0 ? layout.dock : layout.pages.get(item.page);
            int pos = item.y * cols + item.x;
            if (slots[pos] != null) return null;
            slots[pos] = new HomeLayout.Cell(item.title, item.keys);
            matched = true;
        }
        return matched ? layout : null;
    }

    private static String attr(XmlPullParser xml, String name) {
        String value = xml.getAttributeValue(null, name);
        return value == null ? "" : value;
    }

    private static int number(XmlPullParser xml, String name, int missing) {
        String value = attr(xml, name);
        if (value.isEmpty()) return missing;
        int n = Integer.parseInt(value);
        if (n < 0) throw new IllegalArgumentException();
        return n;
    }

    private static final class Item {
        final int page, x, y;
        final String title;
        final List<String> keys = new ArrayList<>();

        Item(int page, int x, int y, String title) {
            this.page = page;
            this.x = x;
            this.y = y;
            this.title = title;
        }

        void add(XmlPullParser xml, Map<String,String> targets) {
            String pkg = attr(xml, "packageName"), cls = attr(xml, "className");
            if (pkg.isEmpty() || pkg.contains("/")) return;
            String key = targets.get(cls.isEmpty() ? pkg : pkg + "/" + cls);
            if (key != null && !keys.contains(key) && keys.size() < 16) keys.add(key);
        }
    }
}
