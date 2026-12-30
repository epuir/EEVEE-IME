package ime.eevee;

import android.app.AlertDialog;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import android.view.ViewGroup;
import android.webkit.WebResourceRequest;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.file.Files;
import java.text.DateFormat;
import java.util.Collections;
import java.util.Date;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

import static java.nio.charset.StandardCharsets.UTF_8;

/** Imports only source URLs. Locally produced HTML is the sole input to the offline reader. */
public final class WebLibraryActivity extends Page {
    private static final int IMPORT = 1, EXPORT = 2;
    private static final String LOCAL = "https://eevee-document.invalid/read";
    private final ExecutorService io = Executors.newSingleThreadExecutor();
    private String id;
    private WebView reader;
    private int revision;

    static void open(Context context, String id) {
        Intent intent = new Intent(context, WebLibraryActivity.class).putExtra("id", id);
        if (!(context instanceof android.app.Activity)) intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        context.startActivity(intent);
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        id = getIntent().getStringExtra("id");
        if (id == null) {
            header("网页资料库").addView(button("导入 HTML", ON_ACCENT, CLAY, v -> choose(IMPORT)));
            add(page, text("资料页可离线查看。拼接页只保存网址和布局，打开原站时需要联网。导入只提取伊布 HTML 中的公开网址。", 14, MUTED, false), 14);
            return;
        }
        boolean split = id.startsWith("split-");
        header(split ? "网页拼接" : id.startsWith("note-") ? "网页摘录" : "资料页")
                .addView(button("导出 HTML", CLAY, WASH, v -> choose(EXPORT)));
        io.execute(() -> {
            try {
                String html = read(WebDocuments.file(this, id));
                List<WebPage> pages = WebDocuments.links(html);
                post(() -> show(html, pages, split));
            } catch (IOException | RuntimeException missing) {
                post(() -> { notice("网页已删除或无法打开"); finish(); });
            }
        });
    }

    @Override protected void onStart() {
        super.onStart();
        if (id == null) refresh();
    }

    private static String read(File file) throws IOException {
        if (file.length() > WebDocuments.MAX_BYTES) throw new IOException();
        return new String(Files.readAllBytes(file.toPath()), UTF_8);
    }

    private void post(Runnable action) {
        runOnUiThread(() -> {
            if (!isDestroyed() && !isFinishing()) action.run();
        });
    }

    private void refresh() {
        int token = ++revision;
        page.removeViews(2, page.getChildCount() - 2);
        io.execute(() -> {
            List<File> files = WebDocuments.list(this);
            if (files.isEmpty()) post(() -> {
                if (token == revision) add(page, text("还没有保存网页。请在网页中心生成资料页，或勾选多个网址后拼接。", 16, INK, false), 28);
            });
            DateFormat format = DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT);
            for (File file : files) {
                if (Thread.currentThread().isInterrupted()) return;
                String title;
                try {
                    title = WebDocuments.title(read(file));
                } catch (IOException error) {
                    title = "无法读取的文件";
                }
                String label = title;
                String when = format.format(new Date(file.lastModified()));
                post(() -> {
                    if (token == revision) entry(file.getName(), label, when);
                });
            }
        });
    }

    private void entry(String key, String title, String date) {
        LinearLayout row = row();
        card(row);
        row.setPadding(dp(14), dp(12), dp(10), dp(12));
        LinearLayout body = column();
        TextView heading = text(title, 17, INK, true);
        heading.setMaxLines(2);
        add(body, heading, 0);
        String kind = key.startsWith("split-") ? "拼接页" : key.startsWith("note-") ? "网页摘录" : "资料页";
        add(body, text(kind + "  ·  " + date, 13, MUTED, false), 4);
        flex(row, body, 0);
        row.setOnClickListener(v -> open(this, key));
        row.addView(button("删除", CLAY, WASH, v -> new AlertDialog.Builder(this)
                .setTitle("删除本机网页？").setMessage(title)
                .setNegativeButton("保留", null).setPositiveButton("删除", (dialog, which) -> io.execute(() -> {
                    try {
                        Files.delete(WebDocuments.file(this, key).toPath());
                    } catch (IOException e) {
                        post(() -> notice("无法删除此文件"));
                    }
                    post(this::refresh);
                })).show()));
        add(page, row, 12);
    }

    private void show(String html, List<WebPage> sources, boolean split) {
        if (sources.isEmpty()) { notice("没有可用来源"); finish(); return; }
        LinearLayout actions = row();
        flex(actions, button("取回网址", CLAY, SAND, v -> WebActivity.collect(this, sources)), 0);
        if (split || sources.size() > 1) {
            flex(actions, button("打开分栏", ON_ACCENT, CLAY, v -> WebViewerActivity.open(this, sources)), 8);
        }
        add(page, actions, 10);
        if (split) {
            add(page, text("以下网址保存在本机，点「打开分栏」加载全部网站，或单独打开一个。", 14, MUTED, false), 18);
            for (WebPage source : sources) {
                Button link = button(source.url, CLAY, WASH, v -> visit(source));
                add(page, link, 12);
            }
            return;
        }
        try {
            reader = new WebView(this);
            WebViewerActivity.configure(reader, true);
            reader.setWebViewClient(new WebViewClient() {
                @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                    String url = request.getUrl().toString();
                    if (url.startsWith(LOCAL + "#")) return false;
                    if (request.isForMainFrame() && request.hasGesture()) {
                        for (WebPage source : sources) if (source.url.equals(WebUrls.clean(url))) {
                            visit(source);
                            break;
                        }
                    }
                    return true;
                }
            });
            scroll.removeView(page);
            page.setPadding(dp(10), dp(6), dp(10), dp(6));
            page.setBackgroundColor(PAPER);
            page.setFitsSystemWindows(true);
            setContentView(page);
            page.addView(reader, new LinearLayout.LayoutParams(-1, 0, 1));
            reader.loadDataWithBaseURL(LOCAL, html, "text/html", "UTF-8", null);
        } catch (RuntimeException unavailable) {
            notice("WebView 不可用，可以导出 HTML 后在浏览器查看");
        }
    }

    private void visit(WebPage page) {
        WebViewerActivity.open(this, Collections.singletonList(page));
    }

    private void choose(int request) {
        Intent picker = new Intent(request == IMPORT ? Intent.ACTION_OPEN_DOCUMENT : Intent.ACTION_CREATE_DOCUMENT)
                .addCategory(Intent.CATEGORY_OPENABLE).setType("text/html");
        if (request == EXPORT) picker.putExtra(Intent.EXTRA_TITLE, "EEVEE-" + id);
        try {
            startActivityForResult(picker, request);
        } catch (RuntimeException error) {
            notice("无法打开系统文件选择器");
        }
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (result != RESULT_OK || data == null || data.getData() == null) return;
        Uri uri = data.getData();
        if (!"content".equals(uri.getScheme())) { notice("请选择系统文件"); return; }
        if (request == IMPORT) io.execute(() -> importLinks(uri));
        if (request == EXPORT && id != null) io.execute(() -> {
            try (OutputStream output = getContentResolver().openOutputStream(uri, "wt")) {
                if (output == null) throw new IOException();
                Files.copy(WebDocuments.file(this, id).toPath(), output);
            } catch (IOException | RuntimeException e) {
                post(() -> notice("无法导出到所选位置"));
                return;
            }
            post(() -> notice("已导出 HTML，文件包含原站网址"));
        });
    }

    private void importLinks(Uri uri) {
        try (InputStream input = getContentResolver().openInputStream(uri)) {
            if (input == null) throw new IOException();
            byte[] chunk = new byte[8192];
            ByteArrayOutputStream data = new ByteArrayOutputStream();
            for (int n; (n = input.read(chunk)) != -1;) {
                if (data.size() + n > WebDocuments.MAX_BYTES) throw new IOException();
                data.write(chunk, 0, n);
            }
            List<WebPage> pages = WebDocuments.links(new String(data.toByteArray(), UTF_8));
            post(() -> {
                if (pages.isEmpty()) notice("未找到可用网址，请选择伊布生成的资料页或拼接页");
                else WebActivity.collect(this, pages);
            });
        } catch (IOException | RuntimeException e) {
            post(() -> notice("请选择不超过 2 MB 的伊布 HTML 文件"));
        }
    }

    private void notice(String message) {
        Toast.makeText(this, message, Toast.LENGTH_LONG).show();
    }

    @Override protected void onDestroy() {
        io.shutdownNow();
        if (reader != null) {
            if (reader.getParent() instanceof ViewGroup parent) parent.removeView(reader);
            reader.destroy();
        }
        super.onDestroy();
    }
}
