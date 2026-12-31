package ime.eevee;

import android.app.Activity;
import android.graphics.drawable.GradientDrawable;
import android.widget.FrameLayout;

import java.util.function.Consumer;

/** A live, local scene. Only a scripted effect accepts widget-scoped inputs. */
@android.annotation.SuppressLint("ViewConstructor")
final class HomeEffectWidget extends FrameLayout {
    private final EffectStage stage;
    private boolean closed;

    HomeEffectWidget(Activity ui, TaskBook.Entry task, Consumer<String> error) {
        super(ui);
        if (task == null || !task.visual()) throw new IllegalArgumentException("需要可绘制的特效作品");
        setSaveFromParentEnabled(false);
        // The regular interactive views already handle local coordinates, pointer
        // history and the CANCEL sent by the launcher when a long hold wins.
        stage = new EffectStage(ui, task, false, error);
        if (stage.view instanceof CreativeView creative) {
            creative.asWidget();
            GradientDrawable backdrop = new GradientDrawable();
            backdrop.setColor(0xff090f20);
            backdrop.setCornerRadius(16 * getResources().getDisplayMetrics().density);
            creative.setBackground(backdrop);
            creative.setClipToOutline(true);
        } else if (stage.view instanceof EffectView scene) {
            scene.limitIdleFrames();
        }
        addView(stage.view, LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT);
    }

    @Override public void onVisibilityAggregated(boolean visible) {
        super.onVisibilityAggregated(visible);
        if (!closed) stage.setPaused(!visible);
    }

    boolean ready() { return !closed && stage.ready(); }

    void inputs(int mask, boolean sound) {
        if (!closed && stage.view instanceof CreativeView creative) creative.widgetInputs(mask,sound);
    }

    void music(String json) {
        if (!closed && stage.view instanceof CreativeView creative) creative.widgetMusic(json);
    }

    void close() {
        if (closed) return;
        closed = true;
        stage.release();
    }

    @Override protected void onDetachedFromWindow() {
        close();
        super.onDetachedFromWindow();
    }
}
