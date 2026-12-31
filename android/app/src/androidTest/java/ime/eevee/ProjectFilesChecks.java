package ime.eevee;

import java.io.IOException;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.Map;

import static ime.eevee.ProjectFiles.INDEX;

/** No network, permissions or installed apps needed. */
final class ProjectFilesChecks {
    private interface Action { void run() throws IOException; }

    private static void check(boolean ok, String test) {
        if (!ok) throw new AssertionError("project files: " + test);
    }

    private static void fails(Action action) {
        try { action.run(); throw new AssertionError("accepted invalid project"); }
        catch (IOException expected) { /* original source remains intact */ }
    }

    static void run() throws Exception {
        String html = "<!doctype html><html><head><title>时钟</title><link rel=\"stylesheet\" href=\"theme.css\">"
                + "</head><body><span>计时</span><script src=\"app.js\"></script></body></html>";
        LinkedHashMap<String,String> project = ProjectFiles.unpack(html);
        project.put("theme.css", "span{color:red}\n");
        project.put("app.js", "document.querySelector('span').textContent='你好 ⏱️';");
        String page = ProjectFiles.pack(project);
        check(page.contains("<style>span{color:red}\n</style>") && page.contains("<script>document.querySelector")
                        && page.endsWith("</html>") && !page.contains(" src="), "offline HTML");
        check(ProjectFiles.unpack(page).equals(project) && ProjectFiles.count(page) == 3, "all files restored");
        check(ProjectFiles.pack(ProjectFiles.unpack(page)).equals(page), "canonical round trip");
        ProjectFiles.patch(project, "theme.css", "color:red", "color:blue");
        check(ProjectFiles.pack(project).equals(page.replace("color:red","color:blue")), "only CSS was changed");
        Map<String,String> snapshot = new LinkedHashMap<>(project);
        fails(() -> ProjectFiles.patch(project, INDEX,"script", ""));
        fails(() -> ProjectFiles.patch(project, "theme.css","missing", ""));
        fails(() -> ProjectFiles.patch(project, "theme.css","", ""));
        fails(() -> ProjectFiles.patch(project, "../app.js","a", "b"));
        check(project.equals(snapshot), "rejected edit is atomic");
        project.put("app.js", "aaa");
        fails(() -> ProjectFiles.patch(project, "app.js","aa", "x"));
        check(project.get("app.js").equals("aaa"), "overlapping matches");
        String old = "<html><head><title>单文件</title></head><body>"
                + "<!-- <script src='../bad.js'></script> -->"
                + "<script>let t='<link rel=\"stylesheet\" href=\"unused.css\">';</script>"
                + "<input value=\"<script src='unused.js'>\"></body></html>";
        Map<String,String> edit = ProjectFiles.unpack(old);
        check(ProjectFiles.pack(edit).equals(old) && edit.size() == 1, "legacy HTML untouched");
        ProjectFiles.add(edit,"css/主题-1.css");
        ProjectFiles.add(edit,"logic/main.min.js");
        edit.put("logic/main.min.js","let message='界面';");
        check(ProjectFiles.unpack(ProjectFiles.pack(edit)).equals(edit), "new files attached");
        fails(() -> ProjectFiles.add(edit, "logic/main.min.js"));
        fails(() -> ProjectFiles.remove(edit, INDEX));
        ProjectFiles.remove(edit,"css/主题-1.css");
        check(ProjectFiles.count(ProjectFiles.pack(edit)) == 2 && !edit.get(INDEX).contains("主题-1.css"), "unlink");
        Map<String,String> tiny = ProjectFiles.unpack("<!doctype html><html><body>tiny</body></html>");
        ProjectFiles.add(tiny,"app.css");
        check(ProjectFiles.pack(tiny).startsWith("<!doctype html><html>"), "doctype before resources");
        String marked = "<html><head><meta name=\"eevee-runtime\"><link href='./a.css' media='screen' rel='stylesheet' />"
                + "</head><body><SCRIPT data-x='>' src = './js/main.js' type='text/javascript'>\n</SCRIPT></body></html>";
        Map<String,String> flags = ProjectFiles.unpack(marked);
        flags.put("a.css", "a {margin:0}");
        flags.put("js/main.js", "let x=1;");
        String intact = ProjectFiles.pack(flags);
        check(intact.contains("<meta name=\"eevee-runtime\">") && intact.contains("media='screen'")
                && intact.contains("type='text/javascript'") && ProjectFiles.unpack(intact).equals(flags), "tags/attributes");
        for (String path : new String[]{"", "/", "../x.js","a/../b.js",".hidden.js","files\\x.js",
                "http://site/app.js","//site/app.js","data:text/javascript,x.js","a/%2f.js","/app.js",
                "main.js?1","theme.css#abc","nested/index.html", "x.js\n"}) check(!ProjectFiles.validPath(path), "unsafe name");
        fails(() -> ProjectFiles.pack(ProjectFiles.unpack(html)));
        fails(() -> ProjectFiles.pack(ProjectFiles.unpack("<html><script src='https://host/a.js'></script></html>")));
        fails(() -> ProjectFiles.unpack(page.replace("<!--/eevee:file:v1-->", "")));
        fails(() -> ProjectFiles.unpack(page.replace("<style>", "<style id='removed'>")));
        fails(() -> ProjectFiles.unpack(page.replace("<!--eevee:file:v1:", "<!--eevee:file:v1:*")));
        project.put("app.js", "let tag='</script>';");
        fails(() -> ProjectFiles.pack(project));
        project.put("app.js", "alert(1)");
        project.put(INDEX, html.replace("</body>", "<script src='./app.js'></script></body>"));
        fails(() -> ProjectFiles.pack(project));
        project.put(INDEX, html);
        project.put("orphan.js", "unused()");
        fails(() -> ProjectFiles.pack(project));
        project.remove("orphan.js");
        project.put("app.js", String.join("", Collections.nCopies(20000, "letName();\n")));
        check(ProjectFiles.unpack(ProjectFiles.pack(project)).equals(project), "larger than old code limit");
        project.put("app.js", String.join("", Collections.nCopies(CodeBook.LIMIT, "x")));
        fails(() -> ProjectFiles.pack(project));
    }
}
