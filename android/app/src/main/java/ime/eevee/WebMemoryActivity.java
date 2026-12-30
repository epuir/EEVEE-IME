package ime.eevee;

import android.app.AlertDialog;
import android.content.Intent;
import android.os.Bundle;
import android.provider.Settings;
import android.text.InputFilter;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.Toast;

import java.net.URI;
import java.util.List;

/** Manage temporary browser context separately from the persistent, encrypted homepages. */
public final class WebMemoryActivity extends Page {
    private LinearLayout recents;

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

    private final Runnable refresh = new Runnable() {
        @Override public void run() {
            showRecent();
            page.postDelayed(this, 10000);
        }
    };

    private LinearLayout section(String name, String help) {
        LinearLayout card = column();
        card(card);
        card.setPadding(dp(14), dp(14), dp(14), dp(14));
        add(card, text(name, 17, INK, true), 0);
        add(card, text(help, 14, MUTED, false), 6);
        add(page, card, 14);
        return card;
    }

    private void render() {
        page.removeCallbacks(refresh);
        page.removeAllViews();
        header("网页记忆").addView(button("最近网站", CLAY, WASH,
                v -> startActivity(new Intent(this, RecentSitesActivity.class))));
        boolean enabled = WebMemory.enabled(this);
        LinearLayout recent = section("网页短期记忆" + (enabled ? " · 已开启" : " · 已关闭"),
                "在伊布打开、读取、记住公开网页或用键盘插入链接后，最近两页在内存保留 10 分钟，进程结束会清空。"
                + "确认引用时会把标题和摘录发给所选 AI。站内搜索可附上当前平台类别。");
        add(recent, button(enabled ? "关闭并清空" : "开启短期记忆", enabled ? CLAY : ON_ACCENT, enabled ? WASH : CLAY, v -> {
            WebMemory.enable(this, !enabled);
            if (enabled) PageObserverService.stopObserving();
            render();
        }), 12);
        recents = column();
        add(recent, recents, 0);
        if (enabled) refresh.run();

        LinearLayout observer = section("跨应用自动记忆", "可选。兼容的 Chrome 和 Edge 普通标签页需要显示完整 HTTPS 地址和可见正文。"
                + "无痕、登录、支付、表单或无法识别的页面会跳过记忆。自动记录仅用于短期记忆。使用站内搜索时，键盘可根据当前公开站点匹配搜索场景。");
        boolean requested = WebMemory.observing(this);
        boolean connected = PageObserverService.connected();
        String status = !enabled ? "请先开启上方的短期记忆" : !requested ? "已关闭"
                : connected ? "已连接浏览器记忆服务" : "还需在系统无障碍设置中开启服务";
        add(observer, text(status, 14, CLAY, true), 12);
        if (enabled && (!requested || !connected)) {
            add(observer, button(requested ? "去系统设置" : "了解并开启", ON_ACCENT, CLAY, v -> consent()), 10);
        }
        if (requested || connected) {
            add(observer, button("停用自动记忆并清空", CLAY, WASH, v -> {
                WebMemory.observe(this, false);
                PageObserverService.stopObserving();
                render();
            }), 10);
        }
        String blocked = WebMemory.exclusions(this);
        LinearLayout exclusions = section("排除网站", "域名和子域名不进入短期记忆和本机记录，也不会学习为官网。");
        if (!blocked.isEmpty()) add(exclusions, text(blocked, 13, INK, false), 8);
        add(exclusions, button("编辑排除列表", CLAY, WASH, v -> editDomains()), 10);

        List<WebPage> sites = SiteBook.list(this);
        boolean active = SiteBook.enabled(this);
        LinearLayout saved = section("官网记忆", "确认使用的官网首页名称和地址在本机加密保存，最多 128 条。"
                + "关闭后暂停学习和使用，已保存的记录仍会保留。内置官网快捷方式不受影响。");
        add(saved, button(active ? "暂停官网记忆" : "开启官网记忆", active ? CLAY : ON_ACCENT, active ? WASH : CLAY, v -> {
            SiteBook.enable(this, !active);
            render();
        }), 10);
        if (SiteBook.unreadable()) add(saved, text("官网记录无法读取。可清空后重新学习。", 14, CLAY, false), 10);
        else if (sites.isEmpty()) add(saved, text("还没有记住的官网", 14, MUTED, false), 12);
        if (SiteBook.unreadable() || !sites.isEmpty()) {
            add(saved, button("清空官网记录", CLAY, WASH, v -> new AlertDialog.Builder(this)
                    .setTitle("清空官网记录？").setMessage("本机保存的官网名称和地址会被删除。")
                    .setNegativeButton("取消", null).setPositiveButton("清空", (dialog, which) -> {
                        SiteBook.clear(this);
                        render();
                    }).show()), 8);
        }
        for (WebPage site : sites) {
            LinearLayout item = row();
            LinearLayout words = column();
            add(words, text(site.title, 15, INK, true), 0);
            add(words, text(URI.create(site.url).getHost(), 13, MUTED, false), 2);
            flex(item, words, 0);
            item.addView(button("忘记", CLAY, WASH, v -> {
                if (!SiteBook.forget(this, site.url)) notice("未能删除，请重试");
                render();
            }));
            add(saved, item, 12);
        }
    }

    private void showRecent() {
        RecentSitesActivity.showTemporary(this, recents);
    }

    private void consent() {
        new AlertDialog.Builder(this).setTitle("允许读取公开网页？")
                .setMessage("系统无障碍权限允许读取屏幕内容。伊布仅在 Chrome 和 Edge 前台读取可识别的普通网页地址、标题和少量可见正文。"
                        + "不会操作屏幕或记录输入。过滤无法识别所有私密内容，请先排除不想记住的网站。\n\n"
                        + "浏览时不上传。引用网页会分享相关内容。站内搜索会在本机匹配平台，生成时仅附平台类别，不附当前地址或正文。"
                        + "可随时在这里关闭并清空，也可在系统设置中停用「伊布 · 网页短期记忆」。")
                .setNegativeButton("取消", null).setPositiveButton("同意并继续", (d, i) -> {
                    WebMemory.observe(this, true);
                    if (!PageObserverService.connected()) {
                        try {
                            startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS));
                        } catch (RuntimeException unavailable) {
                            notice("请在系统无障碍设置里开启「伊布 · 网页短期记忆」");
                        }
                    }
                    render();
                }).show();
    }

    private void editDomains() {
        EditText input = editor("example.com", 3, 6, true);
        input.setFilters(new InputFilter[]{new InputFilter.LengthFilter(26000)});
        input.setText(WebMemory.exclusions(this));
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle("排除网站")
                .setMessage("每行一个域名，不带路径。最多 100 个。保存后会清空短期记忆，并删除被排除网站的本机记录。")
                .setView(input).setNegativeButton("取消", null).setPositiveButton("保存", null).show();
        Button save = dialog.getButton(AlertDialog.BUTTON_POSITIVE);
        save.setOnClickListener(v -> {
            try {
                WebMemory.exclude(this, input.getText().toString());
                dialog.dismiss();
                render();
            } catch (IllegalArgumentException invalid) {
                input.setError("请检查域名格式和数量");
            }
        });
    }

    private void notice(String message) {
        Toast.makeText(this, message, Toast.LENGTH_SHORT).show();
    }
}
