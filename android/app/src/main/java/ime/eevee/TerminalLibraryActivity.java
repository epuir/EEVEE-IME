package ime.eevee;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;

/** Compatibility route for the existing editor shortcuts. The shelf lives in the terminal. */
public final class TerminalLibraryActivity extends Activity {
    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        startActivity(new Intent(this, TerminalActivity.class).putExtra(TerminalActivity.OPEN_WORKS, true));
        finish();
    }
}
