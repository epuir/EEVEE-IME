package ime.eevee;

import android.view.Choreographer;
import android.view.View;
import org.json.JSONArray;
import java.util.EnumSet;
import java.util.function.Consumer;

/** Shares the terminal's display rotation, gravity, shake and battery calculations. */
public final class PlayerSensors {
    private final EnumSet<Signal> inputs = EnumSet.noneOf(Signal.class);
    private final SensorFrame frame = new SensorFrame();
    private final SensorStream stream;
    private final Choreographer display = Choreographer.getInstance();
    private final Choreographer.FrameCallback publish;
    private boolean active, scheduled;

    public PlayerSensors(View screen, JSONArray requested, Consumer<String> output) {
        if (requested != null) for (int i = 0; i < requested.length(); i++) {
            try {
                Signal signal = Signal.valueOf(requested.optString(i));
                if (signal.supported(screen.getContext())) inputs.add(signal);
            } catch (IllegalArgumentException unknown) { /* Ignore unsupported input names. */ }
        }
        publish = now -> {
            scheduled = false;
            output.accept(frame.json());
        };
        stream = new SensorStream(screen, (signal, values) -> {
            if (!active || !inputs.contains(signal)) return;
            frame.sample(signal, values);
            if (!scheduled) {
                scheduled = true;
                display.postFrameCallback(publish);
            }
        });
    }

    public JSONArray names() {
        JSONArray names = new JSONArray();
        for (Signal signal : inputs) names.put(signal.name);
        return names;
    }

    public void enable(boolean on) {
        if (active == on || inputs.isEmpty()) return;
        active = on;
        if (on) stream.start(inputs);
        else {
            stream.stop();
            frame.clear();
            display.removeFrameCallback(publish);
            publish.doFrame(0); // Explicitly revoke the last sample.
        }
    }
}
