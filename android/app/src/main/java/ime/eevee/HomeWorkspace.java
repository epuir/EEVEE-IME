package ime.eevee;

import android.app.Activity;
import android.content.Intent;
import android.graphics.drawable.GradientDrawable;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.Toast;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;

import ime.eevee.HomeLayout.Cell;
import ime.eevee.LocalOpen.App;

/** Bind a sparse saved position to this device's current launcher inventory. */
final class HomeWorkspace implements HomeMenu.Actions {
    final HomeLayout layout;
    final HomeMenu menu;
    private final LauncherGrid grid;
    private final Activity owner;
    private final LauncherAppsStore store;
    private final HashMap<String, App> available = new HashMap<>();
    private Slot selection;

    final class Slot {
        final Cell[] cells;
        final Cell cell;
        final int index, row, col;
        final boolean dock;
        final String key;
        final ArrayList<App> apps = new ArrayList<>();

        Slot(int page, int index) {
            this.index = index;
            dock = page < 0;
            cells = dock ? layout.dock : layout.pages.get(page);
            cell = cells[index];
            row = dock ? layout.rows : index / layout.cols;
            col = dock ? index : index % layout.cols;
            key = dock ? "d" + (index+1) : "p" + (page+1) + "r" + (row+1) + "c" + (col+1);
            for (String id : cell.items) {
                App app = available.get(id);
                if (app != null) apps.add(app);
            }
        }

        String label() { return cell.folder() ? cell.title : apps.get(0).label; }

        View folderIcon(int size) {
            FrameLayout tile = new FrameLayout(owner);
            GradientDrawable background = new GradientDrawable();
            background.setColor(0x99ffffff);
            background.setCornerRadius(size * .28f);
            tile.setBackground(background);
            for (int i=0; i<Math.min(4,apps.size()); i++) {
                ImageView icon = new ImageView(owner);
                icon.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
                int side = Math.max(1, Math.round(size * .37f));
                FrameLayout.LayoutParams lp = new FrameLayout.LayoutParams(side,side);
                lp.leftMargin = Math.round(size * (.1f + (i%2)*.43f));
                lp.topMargin = Math.round(size * (.1f + (i/2)*.43f));
                tile.addView(icon,lp);
                bind(icon,apps.get(i));
            }
            return tile;
        }
    }

    HomeWorkspace(Activity owner, LauncherAppsStore store, LauncherGrid grid, HomeLayout layout, List<App> inventory) {
        this.owner = owner;
        this.store = store;
        this.grid = grid;
        this.layout = layout;
        menu = new HomeMenu(owner,store,layout.style,this, this::bind);
        for (App app : inventory) available.put(app.component.flattenToString(),app);
    }

    void bind(ImageView icon, App app) {
        if (!layout.themed || !HomeIconTheme.bind(icon,layout.themeId,app,store)) store.bind(icon,app);
    }

    void show(View tile, boolean hold) {
        selection = (Slot)tile.getTag();
        if (selection.cell.folder()) menu.folder(tile,selection.cell,selection.apps,hold);
        else menu.app(tile,selection.apps.get(0),true);
    }

    private Slot find(String key) {
        for (int p=-1; p<layout.pages.size(); p++) {
            Cell[] cells = p < 0 ? layout.dock : layout.pages.get(p);
            for (int i=0; i<cells.length; i++)
                if (cells[i] != null && cells[i].items.contains(key)) return new Slot(p,i);
        }
        return null;
    }

    void drawerMenu(App app) {
        selection = find(app.component.flattenToString());
        menu.app(null,app,selection != null);
    }

    private void toast(String message) { Toast.makeText(owner,message,Toast.LENGTH_SHORT).show(); }

    @Override public void open(App app) { grid.open(app); }
    @Override public void edit() {
        if (owner instanceof LauncherActivity launcher) launcher.layoutEditor();
    }

    @Override public void extend() {
        if (selection == null) return;
        String position = selection.dock ? "底栏第" + (selection.col+1) + "格"
                : "第" + (layout.pages.indexOf(selection.cells)+1) + "页第" +
                  (selection.row+1) + "行第" + (selection.col+1) + "列";
        String where = position + "（" + selection.key + "）的" + (selection.cell.folder() ? "文件夹" : "图标");
        owner.startActivity(TerminalCompose.open(owner, "伊布桌面，保留现有布局，为" + where + "添加功能，")
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
    }

    @Override public void remove(App app) {
        String key = app.component.flattenToString();
        if (selection == null || !selection.cell.items.remove(key)) return;
        selection.cells[selection.index] = selection.cell.items.isEmpty() ? null
                : new Cell(selection.cell.title, selection.cell.items);
        grid.saveWorkspace(layout);
    }

    @Override public void add(App app) {
        if (!layout.add(new Cell(app.component.flattenToString()),grid.pageIndex())) {
            toast("没有空位了，请先整理桌面");
            return;
        }
        grid.saveWorkspace(layout);
        toast("已添加到伊布桌面");
    }

    @Override public void rename(Cell folder,String title) {
        if (selection == null || selection.cell != folder) return;
        folder.title = Cell.name(title);
        grid.saveWorkspace(layout);
    }

    @Override public void dissolve(Cell folder) {
        if (selection == null || selection.cell != folder) return;
        int space = (12-layout.pages.size())*layout.rows*layout.cols;
        for (Cell[] page : layout.pages) for (Cell cell : page) if (cell == null) space++;
        for (HomeLayout.Widget w : layout.widgets) space -= w.spanX*w.spanY;
        if (space < folder.items.size()-1) { toast("没有足够的空位，请先整理桌面"); return; }
        selection.cells[selection.index] = new Cell(folder.items.get(0));
        for (int i=1; i<folder.items.size(); i++) layout.add(new Cell(folder.items.get(i)),grid.pageIndex());
        grid.saveWorkspace(layout);
    }
}
