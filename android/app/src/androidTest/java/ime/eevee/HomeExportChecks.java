package ime.eevee;

import android.content.ComponentName;
import android.content.Context;

import java.util.Arrays;
import java.util.List;

final class HomeExportChecks {
    static void run(Context app) {
        HomeLayout template = HomeLayout.create(HomeStyle.XIAOMI);
        template.themeId = "old";
        template.themed = true;
        template.searchHold = HomeLayout.Action.TERMINAL;
        template.pages.get(0)[2] = new HomeLayout.Cell("old/.Item");
        String before = template.encode();
        List<LocalOpen.App> apps = Arrays.asList(
                new LocalOpen.App("One", new ComponentName("local.one", "local.one.Main")),
                new LocalOpen.App("A", new ComponentName("local.two", "local.two.A")),
                new LocalOpen.App("B", new ComponentName("local.two", "local.two.B")));
        String xml = """
                <?xml version="1.0" encoding="UTF-8"?>
                <workspace rows="4" columns="5">
                  <appwidget container="desktop" x="0" y="0" className="example.QuickSearch" spanX="4"/>
                  <appwidget container="desktop" x="1" y="2" className="example.Clock" appWidgetId="42"/>
                  <autoinstall container="desktop" x="4" y="1" screen="0" packageName="local.one" className=".Main"/>
                  <folder container="desktop" x="2" y="2" screen="1" titleText="Test &amp; Apps">
                    <autoinstall packageName="local.two" className="local.two.A"/>
                    <autoinstall packageName="private.app" className=".Hidden"/>
                    <autoinstall packageName="local.two" className=".B"/>
                  </folder>
                  <autoinstall container="hotseat" rank="3" packageName="local.one"/>
                  <autoinstall container="hotseat" rank="1" packageName="local.two"/>
                  <shortcut packageName="local.one" shortcutId="private"/>
                </workspace>
                """;
        HomeLayout result = HomeExport.parse(xml, apps, template);
        check(result != null && result.cols == 5 && result.rows == 4 && result.pages.size() == 2, "grid");
        check(result.dock[3].items.get(0).equals("local.one/local.one.Main") && result.dock[1] == null, "dock");
        HomeLayout.Cell[] first = result.pages.get(0);
        check(first[9].items.equals(result.dock[3].items) && first[2] == null, "position");
        HomeLayout.Cell folder = result.pages.get(1)[12];
        check(folder.folder() && folder.title.equals("Test & Apps") &&
                folder.items.equals(Arrays.asList("local.two/local.two.A","local.two/local.two.B")), "folder");
        check(result.searchBar && result.searchTop && result.searchHold == HomeLayout.Action.TERMINAL, "search");
        check(!result.themed && result.themeId.isEmpty() && result.widgets.isEmpty(), "no host resources");
        check(HomeLayout.decode(result.encode()) != null && template.encode().equals(before), "isolated draft");

        String lite = "<workspace><autoinstall container='hotseat' rank='5' packageName='local.one'/></workspace>";
        HomeLayout inferred = HomeExport.parse(lite, apps, template);
        check(inferred != null && inferred.dockCount == 6 && inferred.dock[5] != null && !inferred.searchBar, "infer grid");
        for (String invalid : new String[] {null, "", "<workspace/>", "<other/>",
                "<!DOCTYPE workspace>" + lite, lite.replace("local.one", "local.two"),
                lite.replace("rank='5'","rank='-1'"), lite.replace("rank='5'","rank='6'"),
                lite.replace("</workspace>", ""), xml.replace("screen=\"1\"", "screen=\"12\""),
                xml.replace("columns=\"5\"", "columns=\"4\""),
                lite.replace("</workspace>", "<autoinstall container='hotseat' rank='5' packageName='local.one'/></workspace>")}) {
            check(HomeExport.parse(invalid, apps, template) == null, "invalid export accepted");
        }
        check(HomeExport.authority(app, "bad/package") == null
                && HomeExport.read(app, app.getPackageName(), apps, template) == null, "foreign provider");
    }

    private static void check(boolean ok, String issue) {
        if (!ok) throw new AssertionError("HomeExport " + issue);
    }
}
