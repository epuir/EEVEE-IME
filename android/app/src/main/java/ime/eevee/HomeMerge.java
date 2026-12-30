package ime.eevee;

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;

import ime.eevee.HomeLayout.Cell;

/** Three-way merge of launcher positions. Only the local workspace owns widgets and interactions. */
final class HomeMerge {
    private HomeMerge() {}

    private static final class Slot {
        final int page, index;
        final Cell cell;

        Slot(int page, int index, Cell cell) {
            this.page = page;
            this.index = index;
            this.cell = cell;
        }

        boolean matches(HomeLayout layout) {
            if (layout == null || page >= layout.pages.size()) return false;
            Cell old = (page < 0 ? layout.dock : layout.pages.get(page))[index];
            return old != null && old.items.equals(cell.items) && old.title.equals(cell.title);
        }

        boolean place(HomeLayout out, Cell value) {
            if (page >= 0 && out.widgetAt(page, index % out.cols, index / out.cols) != null) return false;
            while (page >= out.pages.size()) out.insertPage(out.pages.size());
            Cell[] cells = page < 0 ? out.dock : out.pages.get(page);
            if (cells[index] != null) return false;
            cells[index] = value;
            return true;
        }
    }

    private static List<Slot> slots(HomeLayout layout) {
        List<Slot> result = new ArrayList<>();
        if (layout == null) return result;
        for (int p = -1; p < layout.pages.size(); p++) {
            Cell[] cells = p < 0 ? layout.dock : layout.pages.get(p);
            for (int i = 0; i < cells.length; i++)
                if (cells[i] != null) result.add(new Slot(p, i, cells[i]));
        }
        return result;
    }

    private static boolean sameGrid(HomeLayout a, HomeLayout b) {
        return a.cols == b.cols && a.rows == b.rows && a.dockCount == b.dockCount;
    }

    static HomeLayout merge(HomeLayout local, HomeLayout base, HomeLayout incoming,
                            Set<String> autoPlaced, boolean partial) {
        if (!sameGrid(local, incoming) || base != null && !sameGrid(local, base))
            throw new IllegalArgumentException("桌面行列数或底栏已变化，请先核对网格再同步。");

        List<Slot> ours = slots(local), theirs = slots(incoming);
        Set<String> seen = new HashSet<>(), duplicates = new HashSet<>();
        for (Slot s : ours) for (String key : s.cell.items)
            if (!seen.add(key)) duplicates.add(key);

        // A component in the old source but absent locally was removed by the user.
        // Admit genuinely new targets, then release unedited local cells before placing
        // anything. This lets icons swap positions, change pages and regroup into folders.
        Set<String> reported = new HashSet<>();
        for (Slot s : theirs) reported.addAll(s.cell.items);
        Set<String> accept = new HashSet<>(reported);
        for (Slot s : slots(base)) accept.removeAll(s.cell.items);

        boolean followPages = !partial && base != null && base.pages.size() == local.pages.size();
        int pages = followPages ? Math.max(local.pages.size(), incoming.pages.size()) : local.pages.size();
        HomeLayout out = local.blank(pages);
        for (HomeLayout.Widget w : local.widgets) out.widgets.add(w.moved(w.page, w.col, w.row));
        Map<String, Slot> released = new HashMap<>();
        for (Slot s : ours) {
            Cell cell = s.cell;
            String key = cell.items.get(0);
            // Scans cannot see inside folders, nor distinguish a missing icon from a deletion.
            boolean visible = !cell.folder() && reported.contains(key);
            boolean managed = base == null ? visible : s.matches(base) && (!partial || visible);
            if ((managed || visible && autoPlaced.contains(key)) && !s.matches(incoming)
                    && Collections.disjoint(cell.items, duplicates)) {
                accept.addAll(cell.items);
                for (String item : cell.items) released.put(item, s);
            } else {
                accept.removeAll(cell.items);
                if (!s.place(out, new Cell(cell.title, cell.items)))
                    throw new IllegalArgumentException("本地布局与小组件重叠，请先检查桌面。");
            }
        }

        List<Slot> conflicts = new ArrayList<>();
        for (Slot s : theirs) {
            List<String> keys = new ArrayList<>();
            for (String key : s.cell.items) if (accept.remove(key)) keys.add(key);
            if (keys.isEmpty()) continue;
            Cell value = new Cell(s.cell.title, keys);
            if (!s.place(out, value)) conflicts.add(new Slot(s.page, s.index, value));
        }
        // Local changes and hosted widgets win. Give conflicting items their old
        // positions if still free, or an empty cell only after all exact matches.
        for (Slot s : conflicts) {
            Slot old = released.get(s.cell.items.get(0));
            if (old != null && old.place(out, s.cell)) continue;
            if (!out.add(s.cell, Math.max(0, s.page)))
                throw new IllegalArgumentException("没有足够的空位，已保留原布局。请整理桌面后重试。");
        }
        if (followPages && incoming.pages.size() < local.pages.size()) {
            for (int p = out.pages.size() - 1; p >= incoming.pages.size(); p--) {
                if (occupied(out, p)) break;
                out.removePage(p);
            }
        }
        return out;
    }

    private static boolean occupied(HomeLayout layout, int page) {
        for (Cell cell : layout.pages.get(page)) if (cell != null) return true;
        for (HomeLayout.Widget w : layout.widgets) if (w.page == page) return true;
        return false;
    }
}
