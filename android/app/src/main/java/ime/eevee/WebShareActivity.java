package ime.eevee;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;
import android.widget.Toast;
import java.util.List;

/** External shares only stage public links. They cannot trigger navigation, storage or a request. */
public final class WebShareActivity extends Activity {
    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        try {
            if (Intent.ACTION_SEND.equals(getIntent().getAction())) {
                List<WebPage> links = WebTools.links(getIntent().getStringExtra(Intent.EXTRA_TEXT));
                if (!links.isEmpty()) {
                    WebActivity.collect(this, links);
                    return;
                }
            }
            Toast.makeText(this, "分享内容中没有可用的公开 HTTPS 链接", Toast.LENGTH_SHORT).show();
        } catch (RuntimeException bad) {
            Toast.makeText(this, "无法读取分享内容", Toast.LENGTH_SHORT).show();
        } finally {
            finish();
        }
    }
}
