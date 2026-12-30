package ime.eevee;

import java.util.Arrays;
import java.util.Collections;
import java.util.HashSet;
import java.util.Set;

import ime.eevee.HomeLayout.Cell;

final class HomeMergeChecks {
    private static final String A = "a/a.Main", B = "b/b.Main", C = "c/c.Main",
            D = "d/d.Main", E = "e/e.Main", F = "f/f.Main";
    private static final Set<String> NONE = Collections.emptySet();

    static void run() {
        HomeLayout base = HomeLayout.create(HomeStyle.XIAOMI);
        base.pages.get(0)[0] = new Cell(A);
        base.pages.get(0)[1] = new Cell(B);
        base.dock[0] = new Cell("旧名", Arrays.asList(C, D));
        base.dock[1] = new Cell(E);
        HomeLayout local = HomeLayout.decode(base.encode());
        local.searchBar = true;
        local.search = HomeLayout.Search.WEB;
        local.searchHold = HomeLayout.Action.TERMINAL;
        local.gestures[1] = HomeLayout.Action.CHAT;
        local.themeId = "mine";
        local.themed = true;
        local.widgets.add(new HomeLayout.Widget("clock", 2, "clock/.Widget", 0, 2, 0, 2, 2));

        HomeLayout next = base.blank(2);
        next.pages.get(0)[0] = new Cell(B);
        next.pages.get(0)[1] = new Cell(A);
        next.pages.get(1)[5] = new Cell("工作", Arrays.asList(D, C));
        next.dock[0] = new Cell(F);
        String l = local.encode(), b = base.encode(), n = next.encode();
        HomeLayout out = HomeMerge.merge(local, base, next, NONE, false);
        check(out.pages.size() == 2 && out.pages.get(0)[0].items.contains(B)
                && out.pages.get(0)[1].items.contains(A), "swap");
        check(out.dock[0].items.contains(F) && out.dock[1] == null, "dock and genuine source removal");
        Cell group = out.pages.get(1)[5];
        check(group.title.equals("工作") && group.items.equals(Arrays.asList(D, C)), "folder order and page");
        check(out.searchBar && out.search == local.search && out.searchHold == local.searchHold
                && out.gestures[1] == HomeLayout.Action.CHAT && out.themeId.equals("mine") && out.themed
                && out.widgetAt(0, 3, 1).widgetId == 2, "host configuration");
        check(HomeLayout.decode(out.encode()) != null
                && HomeMerge.merge(out, next, next, NONE, false).encode().equals(out.encode()), "stable repeat");
        check(HomeMerge.merge(out, next, base, NONE, false).encode().equals(l), "shrink empty source page");
        out.gestures[1] = HomeLayout.Action.NONE;
        group.items.clear();
        check(l.equals(local.encode()) && b.equals(base.encode()) && n.equals(next.encode()), "isolated result");

        // Local move, removal and folder edits must survive a concurrent remote edit.
        HomeLayout edited = HomeLayout.decode(l);
        HomeLayout.move(edited.pages.get(0), 0, edited.pages.get(0), 9, false);
        edited.pages.get(0)[1] = null;
        edited.dock[0].title = "本地名称";
        edited.pages.get(0)[8] = new Cell("mine/.OnlyHere");
        out = HomeMerge.merge(edited, base, next, NONE, false);
        check(out.pages.get(0)[9].items.contains(A) && out.dock[0].title.equals("本地名称")
                && out.pages.get(0)[8].items.contains("mine/.OnlyHere"), "preserve local edits");
        check(keys(out).equals(new HashSet<>(Arrays.asList(A, C, D, F, "mine/.OnlyHere"))),
                "no resurrected deletion or lost app");

        HomeLayout scan = base.blank(1);
        scan.pages.get(0)[4] = new Cell(B);
        scan.pages.get(0)[2] = new Cell(A); // Occupied by a widget.
        scan.pages.get(0)[3] = new Cell(F);
        scan.pages.get(0)[5] = new Cell(C);
        scan.dock[4] = new Cell(B); // Ambiguous source, take only one.
        for (HomeLayout old : new HomeLayout[]{null, base}) {
            out = HomeMerge.merge(local, old, scan, NONE, true);
            check(out.dock[0].items.equals(Arrays.asList(C, D)) && out.dock[1].items.contains(E)
                    && out.dock[4].items.contains(B), "partial movement and hidden folder");
            check(out.widgetAt(0, 2, 0) != null && out.pages.get(0)[2] == null
                    && out.pages.get(0)[3] == null && out.pages.get(0)[0].items.contains(A), "widget conflict");
            check(keys(out).size() == 6 && HomeLayout.decode(out.encode()) != null, "partial union");
        }

        HomeLayout extra = HomeLayout.decode(l);
        extra.pages.get(0)[4] = new Cell(F);
        out = HomeMerge.merge(extra, base, next, NONE, false);
        check(out.pages.get(0)[4].items.contains(F) && out.dock[0] == null, "manual new item");
        out = HomeMerge.merge(extra, base, next, Collections.singleton(F), false);
        check(out.pages.get(0)[4] == null && out.dock[0].items.contains(F), "auto placement follows source");

        HomeLayout full = base.blank(12);
        int index = 0;
        for (Cell[] page : full.pages)
            for (int i = 0; i < page.length; i++) page[i] = new Cell("app/.First" + index++);
        String untouched = full.encode();
        try {
            HomeMerge.merge(full, null, scan, NONE, true);
            throw new AssertionError("HomeMerge capacity");
        } catch (IllegalArgumentException expected) {
            check(full.encode().equals(untouched), "atomic failure");
        }
        try {
            HomeMerge.merge(local, base, next.resized(5, 6, 5), NONE, false);
            throw new AssertionError("HomeMerge incompatible grid");
        } catch (IllegalArgumentException expected) {
            check(l.equals(local.encode()), "grid failure");
        }
    }

    private static Set<String> keys(HomeLayout layout) {
        Set<String> result = new HashSet<>();
        for (int p = -1; p < layout.pages.size(); p++)
            for (Cell cell : p < 0 ? layout.dock : layout.pages.get(p))
                if (cell != null) for (String key : cell.items) check(result.add(key), "duplicate " + key);
        return result;
    }

    private static void check(boolean ok, String issue) {
        if (!ok) throw new AssertionError("HomeMerge " + issue);
    }
}
