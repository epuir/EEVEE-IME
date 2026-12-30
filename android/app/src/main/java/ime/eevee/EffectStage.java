package ime.eevee;

import android.content.Context;
import android.view.View;
import java.util.function.Consumer;
import ime.eevee.TaskBook.Entry;

/** Shared lifecycle for task previews, expanded views and non-interactive overlays. */
final class EffectStage {
    final View view;
    private final CreativeView creative;
    private final EffectView nativeView;

    EffectStage(Context context, Entry task, boolean overlay, Consumer<String> onError) {
        if (task.creative != null) {
            nativeView = null;
            creative = new CreativeView(context, task, overlay, onError);
            view = creative;
        } else {
            creative = null;
            nativeView = new EffectView(context, task, overlay, false);
            view = nativeView;
            tune(task);
        }
    }

    void tune(Entry item) {
        if (creative != null) creative.tune(item);
        else {
            nativeView.setIntensity(item.intensity);
            nativeView.setWind(item.wind);
            nativeView.setSpeed(item.speed);
        }
    }

    void setPaused(boolean pause) {
        if (creative != null) creative.setPaused(pause);
        else nativeView.setPaused(pause);
    }

    void reactToTap() {
        if (creative != null) creative.touch(.5f, .5f, false, true);
        else nativeView.reactToTap();
    }

    boolean ready() { return creative == null || creative.ready(); }
    void enableSensors(java.util.Set<Signal> signals) {
        if (creative != null) creative.enableSensors(signals);
    }
    String error() { return creative == null ? null : creative.error(); }

    void release() {
        if (creative != null) creative.release();
        else nativeView.setPaused(true);
    }
}
