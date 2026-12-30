package ime.eevee;

import android.app.AlertDialog;
import android.content.Intent;
import android.os.Bundle;
import android.text.TextUtils;
import android.view.WindowManager;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.util.Collections;
import java.util.List;

/** Two independently erasable lists. Browser observations never enter the saved list. */
public final class RecentSitesActivity extends Page {
    private LinearLayout temporary;
    private final Runnable refresh = new Runnable() {
        @Override public void run() {
            showTemporary(RecentSitesActivity.this, temporary);
            page.postDelayed(this, 10000);
        }
    };

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        setup();
    }

    @Override protected void onResume() {
        super.onResume();
        render();
    }

    @Override protected void onPause() {
        page.removeCallbacks(refresh);
        super.onPause();
    }

    private LinearLayout section(String name) {
        LinearLayout box = column();
        card(box);
        box.setPadding(dp(14), dp(12), dp(14), dp(14));
        add(box, text(name, 17, INK, true), 0);
        add(page, box, 12);
        return box;
    }

    private void render() {
        page.removeCallbacks(refresh);
        page.removeAllViews();
        header("最近网站").addView(button("网页中心", CLAY, WASH,
                v -> startActivity(new Intent(this, WebActivity.class))));
        boolean enabled = WebMemory.enabled(this);
        LinearLayout shortTerm = section("短期记忆" + (enabled ? " · 10 分钟" : " · 已关闭"));
        temporary = column();
        add(shortTerm, temporary, 0);
        if (enabled) refresh.run();
        else add(shortTerm, text("开启后，最近两页可在其他应用的伊布键盘里引用。", 14, MUTED, false), 8);
        add(shortTerm, button(enabled ? "管理短期记忆" : "设置短期记忆", CLAY, WASH,
                v -> startActivity(new Intent(this, WebMemoryActivity.class))), 10);

        boolean save = RecentSites.enabled(this);
        List<WebPage> pages = RecentSites.list(this);
        LinearLayout local = section(save ? "本机记录 · " + pages.size() + " / 20" : "本机记录 · 已关闭");
        add(local, text("只加密保存你在伊布打开、读取或点「记住」的公开网页标题和网址，最多 20 页。"
                + "不保存正文和外部浏览器的自动记录。重启后仍可查看。", 14, MUTED, false), 6);
        if (!save) {
            add(local, button("开启本机记录", ON_ACCENT, CLAY, v -> {
                if (!RecentSites.enable(this, true)) notice("未能开启，请重试");
                render();
            }), 12);
            return;
        }
        LinearLayout controls = row();
        flex(controls, button("关闭并清空", CLAY, WASH, v -> erase(true)), 0);
        if (!pages.isEmpty() || RecentSites.unreadable()) {
            flex(controls, button("清空记录", CLAY, WASH, v -> erase(false)), 8);
        }
        add(local, controls, 10);
        if (RecentSites.unreadable()) {
            add(local, text("本机记录无法读取，可清空后重新记录。", 14, CLAY, false), 12);
        } else if (pages.isEmpty()) {
            add(local, text("从开启后开始记录。去网页中心打开一篇公开文章试试。", 14, MUTED, false), 12);
        }
        for (WebPage item : pages) {
            entry(this, local, item, "", () -> {
                if (!RecentSites.forget(this, item.url)) notice("未能删除，请重试");
                render();
            });
        }
    }

    private void erase(boolean disable) {
        new AlertDialog.Builder(this).setTitle(disable ? "关闭并清空本机记录？" : "清空本机记录？")
                .setMessage("已保存的最近网站会被删除，短期记忆和官网记忆不变。")
                .setNegativeButton("取消", null).setPositiveButton("确认", (d, w) -> {
                    if (!(disable ? RecentSites.enable(this, false) : RecentSites.clear(this))) notice("未能清空，请重试");
                    render();
                }).show();
    }

    static void showTemporary(Page host, LinearLayout box) {
        box.removeAllViews();
        List<WebPage> pages = WebMemory.recent(host);
        String reason = WebMemory.skipped(host);
        if (!reason.isEmpty()) host.add(box, host.text(reason + "。", 14, host.CLAY, false), 10);
        if (pages.isEmpty()) {
            host.add(box, host.text("暂无记录。打开一篇公开文章，或把链接分享给伊布后点「记住」。仅搜索不会留下记录。", 14, host.MUTED, false), 10);
            return;
        }
        for (WebPage item : pages) {
            String hint = "剩余约 " + WebMemory.remainingMinutes(item) + " 分钟 · "
                    + (item.excerpt.isEmpty() ? "仅链接" : "含摘录");
            entry(host, box, item, hint, () -> {
                WebMemory.forget(host, item.url);
                showTemporary(host, box);
            });
        }
        host.add(box, host.button("清空短期记忆", host.CLAY, host.WASH, v -> {
            WebMemory.clear(host);
            showTemporary(host, box);
        }), 10);
    }

    private static void entry(Page host, LinearLayout box, WebPage item, String hint, Runnable forget) {
        LinearLayout line = host.row(), words = host.column();
        TextView title = host.text(WebTools.name(item), 15, host.INK, true);
        title.setMaxLines(2);
        title.setEllipsize(TextUtils.TruncateAt.END);
        host.add(words, title, 0);
        TextView link = host.text(item.url, 13, host.MUTED, false);
        link.setSingleLine();
        link.setEllipsize(TextUtils.TruncateAt.MIDDLE);
        host.add(words, link, 2);
        if (!hint.isEmpty()) host.add(words, host.text(hint, 13, host.CLAY, false), 2);
        host.flex(line, words, 0);
        line.addView(host.button("打开", host.CLAY, host.CARD, v -> {
            if (!hint.isEmpty() && !WebMemory.recent(host).contains(item)) {
                showTemporary(host, box);
                return;
            }
            WebViewerActivity.open(host, Collections.singletonList(item));
        }));
        line.addView(host.button("忘记", host.CLAY, host.WASH, v -> forget.run()));
        host.add(box, line, 14);
    }

    private void notice(String message) { Toast.makeText(this, message, Toast.LENGTH_SHORT).show(); }
}
