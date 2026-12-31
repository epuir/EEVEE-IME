package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.content.SharedPreferences;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashSet;
import java.util.List;

/** Sparse local workspace. Images and widget contents never enter the layout JSON. */
final class HomeLayout {
    enum Action {
        EDIT("编辑布局"), MANAGE("桌面管理"), DRAWER("所有应用"), SEARCH("搜索应用"),
        TERMINAL("伊布终端"), CHAT("和伊布聊聊"), FIRST("回到首页"), FEED("快捷页"), NONE("无操作");
        final String title;
        Action(String title) { this.title = title; }
    }

    enum Search {
        APPS("搜索应用"), WEB("搜索网页"), CHAT("和伊布聊聊"), TERMINAL("伊布终端");
        final String title;
        Search(String title) { this.title = title; }
    }

    static final class Widget {
        final String idKey, provider;
        final int widgetId, page, col, row, spanX, spanY;

        Widget(String idKey, int widgetId, String provider, int page, int col, int row, int spanX, int spanY) {
            this.idKey = idKey;
            this.widgetId = widgetId;
            this.provider = provider;
            this.page = page;
            this.col = col;
            this.row = row;
            this.spanX = spanX;
            this.spanY = spanY;
        }
        Widget moved(int page,int col,int row) {
            return new Widget(idKey,widgetId,provider,page,col,row,spanX,spanY);
        }
        Widget resized(int spanX,int spanY) {
            return new Widget(idKey,widgetId,provider,page,col,row,spanX,spanY);
        }
        boolean local() { return widgetId == 0; }
        String position() { return "p"+(page+1)+"r"+(row+1)+"c"+(col+1); }
        boolean covers(int p,int x,int y) {
            return p == page && x>=col && x<col+spanX && y>=row && y<row+spanY;
        }
    }

    static final class Cell {
        String title;
        final ArrayList<String> items;
        Cell(String key) { this("", Collections.singletonList(key)); }
        Cell(String title, List<String> keys) {
            items = new ArrayList<>(new LinkedHashSet<>(keys));
            if (items.isEmpty() || items.size() > 16) throw new IllegalArgumentException("每个文件夹最多放 16 个应用");
            this.title = folder() ? name(title) : "";
        }
        boolean folder() { return items.size() > 1; }
        static String name(String input) {
            String text = input == null ? "" : input.replaceAll("[\\p{Cc}\\p{Cf}]", "").trim();
            if (text.isEmpty()) return "文件夹";
            return text.codePointCount(0, text.length()) <= 20 ? text : text.substring(0, text.offsetByCodePoints(0,20));
        }
    }

    HomeStyle style;
    final int cols, rows, dockCount;
    final ArrayList<Cell[]> pages = new ArrayList<>();
    final Cell[] dock;
    Action[] gestures;
    String themeId = "";
    boolean themed, searchBar, searchTop;
    Search search = Search.APPS;
    Action searchHold = Action.CHAT;
    final ArrayList<Widget> widgets = new ArrayList<>();

    Widget widgetAt(int page,int col,int row) {
        for (Widget widget : widgets) if (widget.covers(page,col,row)) return widget;
        return null;
    }

    boolean fits(Widget w) {
        if (w.page < 0 || w.page >= pages.size() || w.spanX<1 || w.spanY<1 ||
                w.col<0 || w.row<0 || w.col>cols-w.spanX || w.row>rows-w.spanY) return false;
        Cell[] cells = pages.get(w.page);
        for (int y=w.row; y<w.row+w.spanY; y++) for (int x=w.col; x<w.col+w.spanX; x++) {
            Widget other = widgetAt(w.page,x,y);
            if (cells[y*cols+x]!=null || other!=null && !other.idKey.equals(w.idKey)) return false;
        }
        return true;
    }

    void insertPage(int index) {
        if (pages.size()>=12) throw new IllegalArgumentException("最多支持 12 页");
        pages.add(index,new Cell[cols*rows]);
        widgets.replaceAll(w -> w.page>=index ? w.moved(w.page+1,w.col,w.row) : w);
    }

    void removePage(int index) {
        if (pages.size()==1) throw new IllegalArgumentException("至少保留一页");
        pages.remove(index);
        widgets.removeIf(w -> w.page==index);
        widgets.replaceAll(w -> w.page>index ? w.moved(w.page-1,w.col,w.row) : w);
    }

    void swapPages(int a,int b) {
        Collections.swap(pages,a,b);
        widgets.replaceAll(w -> w.page==a || w.page==b ? w.moved(w.page==a ? b : a,w.col,w.row) : w);
    }

    private HomeLayout(HomeStyle style, int cols, int rows, int dockCount, int count) {
        if (cols < 4 || cols > 6 || rows < 4 || rows > 8 || dockCount < 0 || dockCount > 6
                || count < 1 || count > 12) throw new IllegalArgumentException("请检查行列数和页数");
        this.cols = cols;
        this.rows = rows;
        this.dockCount = dockCount;
        dock = new Cell[dockCount];
        for (int i=0; i<count; i++) pages.add(new Cell[cols * rows]);
        useStyle(style);
    }

    static HomeLayout create(HomeStyle style) {
        return new HomeLayout(style, style.cols, style.rows, style.dockCount, 1);
    }

    static HomeLayout automatic(List<LocalOpen.App> apps, int columns, int lines) {
        int c = Math.max(4,Math.min(6,columns)), r = Math.max(4,Math.min(8,lines)), size = c*r;
        if (apps.size() > 12*size) return null;
        HomeLayout out = new HomeLayout(HomeStyle.detect(),c,r,0,Math.max(1,(apps.size()+size-1)/size));
        out.searchBar = out.searchTop = true;
        for (int i=0; i<apps.size(); i++) if (apps.get(i) != null)
            out.pages.get(i/size)[i%size] = new Cell(apps.get(i).component.flattenToString());
        return out;
    }

    void useStyle(HomeStyle next) {
        style = next;
        gestures = new Action[]{Action.MANAGE, Action.DRAWER, Action.SEARCH, Action.NONE, Action.EDIT, Action.FEED};
        switch (next) {
            case SAMSUNG -> { gestures[0] = Action.EDIT; gestures[2] = Action.DRAWER; }
            case HUAWEI, HONOR -> gestures[0] = Action.EDIT;
            case PIXEL -> { gestures[1] = Action.SEARCH; gestures[2] = Action.NONE; }
            case VIVO -> gestures[1] = Action.SEARCH;
            case GENERIC -> gestures[2] = Action.NONE;
            default -> { }
        }
    }

    private HomeLayout sized(int c, int r, int d, int count) {
        HomeLayout copy = new HomeLayout(style, c, r, d, count);
        copy.gestures = gestures.clone();
        copy.searchBar = searchBar;
        copy.searchTop = searchTop;
        copy.search = search;
        copy.searchHold = searchHold;
        copy.themed = themed;
        copy.themeId = themeId;
        return copy;
    }

    HomeLayout blank(int count) { return sized(cols, rows, dockCount, count); }

    HomeLayout resized(int c, int r, int d) {
        HomeLayout out = sized(c, r, d, pages.size());
        for (Widget w : widgets) {
            if (!out.fits(w)) throw new IllegalArgumentException("请先移动或缩小超出范围的小组件");
            out.widgets.add(w);
        }
        ArrayList<Cell> extra = new ArrayList<>();
        for (int page=0; page<pages.size(); page++) {
            Cell[] src = pages.get(page), dest = out.pages.get(page);
            for (int k=0; k<src.length; k++) if (src[k] != null) {
                int x=k%cols, y=k/cols;
                Cell copy = new Cell(src[k].title, src[k].items);
                if (x<c && y<r) dest[y*c+x] = copy;
                else extra.add(copy);
            }
        }
        // Reserve all surviving positions before filling gaps on any other page.
        for (Cell item : extra) if (!out.add(item, 0))
            throw new IllegalArgumentException("格子不够，请增加行数或列数");
        for (int k=0; k<dock.length; k++) if (dock[k] != null) {
            Cell copy = new Cell(dock[k].title, dock[k].items);
            if (k<d) out.dock[k] = copy;
            else if (!out.add(copy, 0)) throw new IllegalArgumentException("没有空位放下底栏应用");
        }
        return out;
    }

    boolean add(Cell item, int startPage) {
        for (int n=0; n<pages.size(); n++) {
            int p = (n+startPage) % pages.size();
            Cell[] cells = pages.get(p);
            for (int i=0; i<cells.length; i++) if (cells[i] == null && widgetAt(p,i%cols,i/cols)==null) {
                cells[i] = item;
                return true;
            }
        }
        if (pages.size() == 12) return false;
        Cell[] cells = new Cell[cols*rows];
        cells[0] = item;
        pages.add(cells);
        return true;
    }

    static boolean canMerge(Cell a, Cell b) {
        return a != null && b != null && !a.folder() && b.items.size() < 16 && !b.items.contains(a.items.get(0));
    }

    static boolean move(Cell[] from, int src, Cell[] to, int dst, boolean merge) {
        Cell a = from[src], b = to[dst];
        if (a == null || a == b) return false;
        if (merge && canMerge(a, b)) {
            ArrayList<String> group = new ArrayList<>(b.items);
            group.addAll(a.items);
            to[dst] = new Cell(b.title, group);
            from[src] = null;
        } else {
            to[dst] = a;
            from[src] = b;
        }
        return true;
    }

    private static JSONArray cells(Cell[] slots) throws JSONException {
        JSONArray data = new JSONArray();
        for (Cell cell : slots) {
            if (cell == null) data.put(JSONObject.NULL);
            else data.put(new JSONObject().put("title", cell.title).put("apps", new JSONArray(cell.items)));
        }
        return data;
    }

    private static void restore(JSONArray data, Cell[] slots) throws JSONException {
        if (data.length() != slots.length) throw new JSONException("grid");
        for (int i=0; i<slots.length; i++) if (!data.isNull(i)) {
            JSONObject cell = data.getJSONObject(i);
            JSONArray apps = cell.getJSONArray("apps");
            if (apps.length() < 1 || apps.length() > 16) throw new JSONException("folder");
            ArrayList<String> keys = new ArrayList<>();
            for (int k=0; k<apps.length(); k++) {
                String key = apps.getString(k);
                if (key.length()>1024 || ComponentName.unflattenFromString(key)==null) throw new JSONException("component");
                keys.add(key);
            }
            slots[i] = new Cell(cell.getString("title"), keys);
        }
    }

    String encode() {
        try {
            JSONArray sheets = new JSONArray(), actions = new JSONArray();
            for (Cell[] page : pages) sheets.put(cells(page));
            for (Action action : gestures) actions.put(action.name());
            JSONArray hosted = new JSONArray();
            for (Widget w : widgets) hosted.put(new JSONObject().put("key",w.idKey).put("id",w.widgetId)
                    .put("provider",w.provider).put("page",w.page).put("col",w.col).put("row",w.row)
                    .put("width",w.spanX).put("height",w.spanY));
            return new JSONObject().put("version", 2).put("style", style.name()).put("cols", cols)
                    .put("theme",themeId).put("themed",themed).put("widgets",hosted)
                    .put("bar",searchBar).put("top",searchTop).put("search",search.name()).put("hold",searchHold.name())
                    .put("rows", rows).put("pages", sheets).put("dock", cells(dock))
                    .put("gestures", actions).toString();
        } catch (JSONException invalid) { throw new IllegalStateException(invalid); }
    }

    static HomeLayout decode(String raw) {
        if (raw == null || raw.isEmpty()) return null;
        try {
            JSONObject data = new JSONObject(raw);
            int version = data.getInt("version");
            if (version != 1 && version != 2) return null;
            JSONArray pages = data.getJSONArray("pages"), dock = data.getJSONArray("dock");
            HomeLayout out = new HomeLayout(HomeStyle.valueOf(data.getString("style")), data.getInt("cols"),
                    data.getInt("rows"), dock.length(), pages.length());
            for (int i=0; i<pages.length(); i++) restore(pages.getJSONArray(i), out.pages.get(i));
            restore(dock, out.dock);
            JSONArray actions = data.getJSONArray("gestures");
            if (actions.length() < 5) return null;
            for (int i=0; i<Math.min(actions.length(),out.gestures.length); i++)
                out.gestures[i] = Action.valueOf(actions.getString(i));
            if (version == 1) return out;
            out.themeId = data.optString("theme");
            if (!out.themeId.matches("[a-zA-Z0-9_-]{0,80}")) out.themeId = "";
            out.themed = !out.themeId.isEmpty() && data.optBoolean("themed");
            out.searchBar = data.optBoolean("bar");
            out.searchTop = data.optBoolean("top");
            out.search = Search.valueOf(data.optString("search","APPS"));
            out.searchHold = Action.valueOf(data.optString("hold","CHAT"));
            JSONArray hosted = data.getJSONArray("widgets");
            if (hosted.length() > out.cols*out.rows*pages.length()) return null;
            java.util.HashSet<String> keys = new java.util.HashSet<>();
            java.util.HashSet<Integer> ids = new java.util.HashSet<>();
            for (int i=0; i<hosted.length(); i++) {
                JSONObject item = hosted.getJSONObject(i);
                Widget w = new Widget(item.getString("key"),item.getInt("id"),item.getString("provider"),
                        item.getInt("page"),item.getInt("col"),item.getInt("row"),item.getInt("width"),item.getInt("height"));
                if (!keys.add(w.idKey) || w.idKey.isEmpty() || !out.fits(w)) return null;
                if (w.local()) {
                    if (!HomeWork.valid(w)) return null;
                } else if (w.widgetId<0 || !ids.add(w.widgetId) || ComponentName.unflattenFromString(w.provider)==null)
                    return null;
                out.widgets.add(w);
            }
            return out;
        } catch (RuntimeException | JSONException invalid) { return null; }
    }

    static void cleanup(Context c) {
        String raw = saved(c), prev = prefs(c).getString("previous", "");
        HomeLayout current = decode(raw), undo = decode(prev);
        if (current==null && !raw.isEmpty() || undo==null && !prev.isEmpty()) return;
        HomeWidgets.cleanup(c, current, undo);
        HomeWork.cleanup(c,current,undo);
        HomeInputs.cleanup(c,current,undo);
        HomeIconTheme.clean(c);
    }

    private static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("home_workspace", Context.MODE_PRIVATE);
    }
    static String saved(Context c) { return prefs(c).getString("layout", ""); }
    static HomeLayout load(Context c) { return decode(saved(c)); }
    static boolean canUndo(Context c) { return prefs(c).contains("previous"); }
    static void undo(Context c) {
        if (!canUndo(c)) return;
        HomeSync.disable(c);
        replace(c, prefs(c).getString("previous", ""));
    }
    static void reset(Context c) { HomeSync.disable(c); replace(c, ""); }
    void save(Context c) {
        String old = saved(c), value = encode();
        if (value.equals(old)) return;
        SharedPreferences.Editor edit = prefs(c).edit().putString("previous",old).putString("layout",value);
        HomeSync.localEdit(c,edit,old,this);
        edit.apply();
    }

    private static void replace(Context c, String value) {
        String old = saved(c);
        if (!value.equals(old)) prefs(c).edit().putString("previous",old).putString("layout",value).apply();
    }
}
