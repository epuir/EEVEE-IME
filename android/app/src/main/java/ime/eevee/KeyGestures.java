package ime.eevee;

import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.util.TypedValue;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.widget.LinearLayout;
import android.widget.TextView;

/** Routes only streams that begin on the key grid. Toolbars and scroll views keep normal Android touch routing. */
final class KeyGestures {
    interface VoiceHold { void start(int pointer, float rawY); }

    private static final String LETTERS = "qwertyuiopasdfghjklzxcvbnm";
    private static final String ENGLISH = "1234567890@#$%&-+()!?:;/_=";
    private static final String CHINESE = "1234567890@#$%&-+（）！？：；/_=";

    static String hint(String key, boolean chinese) {
        if (key.length() != 1) return "";
        int index = LETTERS.indexOf(Character.toLowerCase(key.charAt(0)));
        return index < 0 ? "" : (chinese ? CHINESE : ENGLISH).substring(index, index + 1);
    }

    static float relative(float offset, int length) {
        return length <= 0 ? .5f : Math.max(0f, Math.min(1f, offset / length));
    }

    // A finger owns one outcome. Moving back after a cursor step cannot type a space.
    static final class Stroke {
        enum Mode { TAP, SYMBOL, CURSOR, HOLD, CANCEL }
        Mode mode = Mode.TAP;
        private final float slop, step, rise;
        private final boolean symbol, cursor;
        private float anchor;
        boolean mayHold = true;

        Stroke(float density, float touchSlop, float height, boolean symbol, boolean cursor) {
            slop = Math.max(6 * density, touchSlop);
            step = Math.max(12 * density, slop + 2 * density);
            rise = Math.max(step, Math.min(24 * density, height * .5f));
            this.symbol = symbol;
            this.cursor = cursor;
        }

        boolean hold() {
            if (mode != Mode.TAP || !mayHold) return false;
            mode = Mode.HOLD;
            return true;
        }

        int move(float dx, float dy) {
            if (mode == Mode.CANCEL) return 0;
            float x = Math.abs(dx), y = Math.abs(dy);
            if (x > slop || y > slop) mayHold = false;
            if (mode == Mode.TAP && cursor && x >= step && x > y * 1.35f) mode = Mode.CURSOR;
            if (mode == Mode.CURSOR) {
                if (y > rise * 1.75f) { mode = Mode.CANCEL; return 0; }
                int steps = (int) ((dx - anchor) / step);
                anchor += steps * step;
                return Math.max(-24, Math.min(24, steps));
            }
            if (mode == Mode.TAP && symbol && -dy >= rise && -dy > x * 1.25f) mode = Mode.SYMBOL;
            if (x > rise * 1.55f || dy > rise || -dy > (mode == Mode.SYMBOL ? 5 : 1.25f) * rise) {
                mode = Mode.CANCEL;
            }
            return 0;
        }
    }

    static final class Key {
        final String text, symbol;
        final boolean letter;

        Key(String text, boolean chinese, boolean gestures) {
            this.text = text;
            String alternative = hint(text, chinese);
            letter = !alternative.isEmpty();
            symbol = gestures ? alternative : "";
        }
    }

    private final KeyboardService ime;
    private final View root;
    private final LinearLayout grid;
    private final VoiceHold voice;
    private final KeyFeedback feedback;
    private final TypingPrefs prefs;
    private final float density, slop;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Runnable timer = this::hold;
    private boolean chinese, password, voiceAvailable, handling;
    private TextView pressed;
    private int pointer = -1;
    private float downX, downY, rawY, sampleX, sampleY;
    private Stroke stroke;

    KeyGestures(KeyboardService ime, View root, LinearLayout grid, KeyFeedback feedback, VoiceHold voice) {
        this.ime = ime;
        this.root = root;
        this.grid = grid;
        this.feedback = feedback;
        this.voice = voice;
        prefs = TypingPrefs.get(ime);
        density = root.getResources().getDisplayMetrics().density;
        slop = ViewConfiguration.get(ime).getScaledTouchSlop();
    }

    void layout(boolean chinese, boolean password) {
        cancel();
        this.chinese = chinese;
        this.password = password;
        voiceAvailable = false;
    }

    void spaceVoice(boolean available) {
        voiceAvailable = available;
        if (!available && pressed != null && "空格".equals(key().text)) root.removeCallbacks(timer);
    }

    void bind(TextView view, String text, int height) {
        Key face = new Key(text, chinese, prefs.gestures());
        view.setTag(face);
        view.setSoundEffectsEnabled(false);
        if (!face.symbol.isEmpty()) {
            view.setIncludeFontPadding(false);
            view.setPadding(0, Math.round(5 * density), 0, 0);
            view.setTextSize(TypedValue.COMPLEX_UNIT_PX, Math.min(view.getTextSize(), height * .44f));
        }
        // Accessible/programmatic clicks have no trustworthy physical coordinates.
        view.setOnClickListener(v -> {
            feedback.press(v, text);
            ime.press(text);
        });
    }

    private Key key() { return (Key) pressed.getTag(); }

    /** Choose a row first, so the staggered margin on A/L never points at Q/P. */
    static TextView hit(LinearLayout grid, float x, float y, int edge) {
        if (grid.getVisibility() != View.VISIBLE || x < -edge || x >= grid.getWidth() + edge ||
                y < 0 || y >= grid.getHeight() + edge) return null;
        y = Math.min(y, grid.getHeight() - 1);
        for (int i = 0; i < grid.getChildCount(); i++) {
            if (!(grid.getChildAt(i) instanceof LinearLayout row) || y < row.getTop() || y >= row.getBottom()) continue;
            TextView best = null;
            float distance = Float.MAX_VALUE;
            float localX = x - row.getLeft();
            for (int j = 0; j < row.getChildCount(); j++) {
                if (!(row.getChildAt(j) instanceof TextView cell) || cell.getWidth() <= 0 ||
                        cell.getVisibility() != View.VISIBLE || !cell.isEnabled()) continue;
                float gap = Math.max(0, Math.max(cell.getLeft() - localX, localX - cell.getRight()));
                if (gap < distance) { best = cell; distance = gap; }
            }
            return best;
        }
        return null;
    }

    private TextView target(MotionEvent event, int index) {
        return hit(grid, event.getX(index) - grid.getLeft(), event.getY(index) - grid.getTop(), Math.round(4 * density));
    }

    private void begin(TextView cell, MotionEvent event, int index) {
        View row = (View) cell.getParent();
        pressed = cell;
        pointer = event.getPointerId(index);
        downX = event.getX(index);
        downY = event.getY(index);
        rawY = event.getRawY() + downY - event.getY();
        sampleX = relative(downX - grid.getLeft() - row.getLeft() - cell.getLeft(), cell.getWidth());
        sampleY = relative(downY - grid.getTop() - row.getTop() - cell.getTop(), cell.getHeight());
        Key face = key();
        boolean space = "空格".equals(face.text);
        stroke = new Stroke(density, slop, cell.getHeight(), !face.symbol.isEmpty(),
                space && prefs.gestures() && ime.canSlideCursor());
        cell.setPressed(true);
        feedback.press(cell, face.text);
        if ("⌫".equals(face.text) || (space && voiceAvailable)) {
            root.postDelayed(timer, Math.max(180, prefs.holdMillis()));
        }
        root.invalidate();
    }

    private void hold() {
        if (pressed == null || !pressed.isShown() || !pressed.isPressed()) return;
        if (stroke.mode != Stroke.Mode.HOLD && !stroke.hold()) return;
        if ("⌫".equals(key().text)) {
            TextView current = pressed;
            ime.press("⌫");
            if (pressed == current) root.postDelayed(timer, Math.max(20, prefs.repeatMillis()));
        } else if (voiceAvailable) {
            int id = pointer;
            float y = rawY;
            release();
            voice.start(id, y);
        }
    }

    private int move(float x, float y) {
        if (pressed == null) return 0;
        Stroke.Mode before = stroke.mode;
        int steps = stroke.move(x - downX, y - downY);
        if (stroke.mode == Stroke.Mode.CANCEL) { release(); return 0; }
        if (before != stroke.mode) root.invalidate();
        return steps;
    }

    private void finish() {
        if (pressed == null) return;
        Stroke.Mode mode = stroke.mode;
        Key face = key();
        boolean visible = pressed.isShown();
        release();
        if (!visible) return;
        if (mode == Stroke.Mode.SYMBOL) ime.press(face.symbol);
        else if (mode == Stroke.Mode.TAP) {
            if (face.letter && Character.isLowerCase(face.text.charAt(0))) ime.pressAt(face.text, sampleX, sampleY);
            else ime.press(face.text);
        }
    }

    private void release() {
        if (pressed == null) return;
        root.removeCallbacks(timer);
        pressed.setPressed(false);
        pressed = null;
        stroke = null;
        pointer = -1;
        root.invalidate();
    }

    void cancel() {
        handling = false;
        release();
    }

    boolean dispatch(MotionEvent event) {
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_DOWN) {
            cancel();
            TextView cell = target(event, 0);
            if (cell == null) return false;
            handling = true;
            begin(cell, event, 0);
            return true;
        }
        if (!handling) return false;
        if (action == MotionEvent.ACTION_CANCEL) { cancel(); return true; }
        int index = pointer < 0 ? -1 : event.findPointerIndex(pointer);
        if (index >= 0) {
            int steps = 0;
            for (int h = 0; h < event.getHistorySize() && pressed != null; h++) {
                steps += move(event.getHistoricalX(index, h), event.getHistoricalY(index, h));
            }
            steps += move(event.getX(index), event.getY(index));
            // Android can batch several samples. Only refresh the editor once for the batch.
            if (pressed != null && steps != 0) {
                if (ime.canSlideCursor()) ime.slideCursor(Math.max(-24, Math.min(24, steps)));
                else release();
            }
        }
        int changed = event.getActionIndex();
        if (action == MotionEvent.ACTION_POINTER_DOWN && target(event, changed) != null) {
            // Rolling two thumbs can release in reverse order. Finish the older
            // key now and ignore its later UP instead of reversing the text.
            if (pressed == null || key().letter || ("空格".equals(key().text) && stroke.mode == Stroke.Mode.TAP)) {
                finish();
                TextView next = handling ? target(event, changed) : null;
                if (next != null) begin(next, event, changed);
            }
        } else if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_POINTER_UP) {
            if (event.getPointerId(changed) == pointer) finish();
            if (action == MotionEvent.ACTION_UP) cancel();
        }
        return true;
    }

    void draw(Canvas canvas, Skin skin) {
        if (grid.getVisibility() != View.VISIBLE) return;
        paint.setTypeface(Typeface.DEFAULT);
        paint.setTextAlign(Paint.Align.RIGHT);
        for (int i = 0; i < grid.getChildCount(); i++) {
            if (!(grid.getChildAt(i) instanceof LinearLayout row)) continue;
            paint.setTextSize(Math.min(11 * density, row.getHeight() * .24f));
            for (int j = 0; j < row.getChildCount(); j++) {
                View cell = row.getChildAt(j);
                if (!(cell.getTag() instanceof Key face) || face.symbol.isEmpty()) continue;
                paint.setColor(Character.isDigit(face.symbol.charAt(0)) ? skin.muted : skin.blend(skin.ink, 44));
                canvas.drawText(face.symbol, grid.getLeft() + row.getLeft() + cell.getRight() - 3 * density,
                        grid.getTop() + row.getTop() + cell.getTop() + paint.getTextSize(), paint);
            }
        }
        if (pressed == null || !key().letter || password || !prefs.bubbles() || !ime.canPreviewKeys()) return;
        View row = (View) pressed.getParent();
        float end = grid.getTop() + row.getTop() + pressed.getTop() - 2 * density;
        float height = Math.min(50 * density, end - 2 * density);
        float width = Math.min(54 * density, grid.getWidth());
        if (height < 20 * density || width <= 0) return;
        float left = grid.getLeft() + row.getLeft() + pressed.getLeft() + (pressed.getWidth() - width) / 2;
        left = Math.max(grid.getLeft(), Math.min(grid.getRight() - width, left));
        paint.setColor(skin.accent);
        canvas.drawRoundRect(left, end - height, left + width, end, density * 10, density * 10, paint);
        paint.setTypeface(Typeface.DEFAULT_BOLD);
        paint.setTextSize(.65f * height);
        paint.setTextAlign(Paint.Align.CENTER);
        paint.setColor(skin.onAccent);
        canvas.drawText(stroke.mode == Stroke.Mode.SYMBOL ? key().symbol : key().text, left + width / 2,
                end - (height + paint.ascent() + paint.descent()) / 2, paint);
    }
}
