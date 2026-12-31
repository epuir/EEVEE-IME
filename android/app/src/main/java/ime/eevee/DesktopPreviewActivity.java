package ime.eevee;

import android.content.Context;
import android.content.Intent;

/** Internal activity. Unlike the exported HOME entry this can preview a draft from the code editor. */
public final class DesktopPreviewActivity extends LauncherActivity {
    static Intent combined(Context c) {
        return new Intent(c, DesktopPreviewActivity.class).putExtra("combined", true);
    }

    static Intent preview(Context c, String source) {
        return ProgramTransfer.put(c, new Intent(c, DesktopPreviewActivity.class), "preview", source);
    }

    static Intent saved(Context c, String id) {
        return new Intent(c, DesktopPreviewActivity.class).putExtra("id", id);
    }
}
