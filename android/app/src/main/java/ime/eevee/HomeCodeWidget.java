package ime.eevee;

import android.app.Activity;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.view.Gravity;
import android.widget.FrameLayout;

import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayDeque;
import java.util.LinkedHashMap;
import java.util.function.Consumer;

/** A saved HTML work inside one grid tile. Its "screen" is this view, even for multi-window guests. */
@android.annotation.SuppressLint("ViewConstructor")
final class HomeCodeWidget extends FrameLayout {
    private final String workId, source;
    private final Consumer<String> error;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final LinkedHashMap<String,Panel> panels = new LinkedHashMap<>();
    private final ArrayDeque<Long> births = new ArrayDeque<>();
    private final float density;
    private int sw, sh;
    private boolean closed, stopping;
    private boolean audible;
    private String musicFrame="{\"status\":\"off\"}", readings="{}";

    HomeCodeWidget(Activity ui, String workId, String source, Consumer<String> error) {
        super(ui);
        this.workId = workId;
        this.source = source;
        this.error = error;
        density = getResources().getDisplayMetrics().density;
        setClipChildren(true);
        setSaveFromParentEnabled(false);
    }

    @Override protected void onSizeChanged(int w, int h, int oldW, int oldH) {
        super.onSizeChanged(w,h,oldW,oldH);
        // Create WebViews outside the layout pass, only for a mounted tile.
        main.removeCallbacks(reflow);
        if (!closed && w > 0 && h > 0) main.post(reflow);
    }

    private final Runnable reflow = this::sizePanels;

    private void sizePanels() {
        if (closed || stopping || !isAttachedToWindow()) return;
        sw = Math.max(1,Math.round(getWidth()/density));
        sh = Math.max(1,Math.round(getHeight()/density));
        if (panels.isEmpty()) {
            if (source == null || !source.equals(CodeBook.load(getContext(), workId))) {
                fail("原作品已移除，请重新添加");
                return;
            }
            create("main",null);
        } else for (Panel p : panels.values()) p.position(null);
    }

    private void create(String name, JSONObject config) {
        if (!ProgramWindows.valid(name)) return;
        Panel prior = panels.get(name);
        if (prior != null) { prior.position(config); return; }
        long now = SystemClock.uptimeMillis();
        while (!births.isEmpty() && now - births.peekFirst() > 10000) births.removeFirst();
        if (panels.size() >= ProgramWindows.MAX_WINDOWS || births.size() >= 8) return;
        births.addLast(now);
        Panel p = new Panel(name);
        panels.put(name,p);
        p.position(config);
        p.view.load(source,CodeBook.data(getContext(),workId));
    }

    private final class Panel {
        final String name;
        final ProgramWindows.Bounds bounds = ProgramWindows.Bounds.widget();
        final GradientDrawable shape = new GradientDrawable();
        final CodeView view;
        String lastBounds;

        Panel(String name) {
            this.name = name;
            view = new CodeView(getContext(), message -> {
                if (live()) fail(message);
            }, data -> {
                if (live() && name.equals("main")) CodeBook.save(getContext(),workId,data);
            });
            view.work(workId);
            view.bindWidget(name,this::command,this::ready);
            view.widgetSound(audible);
            shape.setColor(Color.TRANSPARENT);
            view.setBackground(shape);
            view.setClipToOutline(true);
        }

        boolean live() { return !closed && !stopping && panels.get(name) == this; }

        private void ready() {
            if (!live()) return;
            view.event('B',lastBounds);
            view.event('A',"[]");
            view.music(musicFrame);
            view.sensors(readings);
        }

        // Bounds are in logical dp. Scale both edges into actual tile pixels
        // so a full-bleed work has no one-pixel seam on fractional densities.
        @android.annotation.SuppressLint("RtlHardcoded")
        void position(JSONObject config) {
            bounds.apply(config,sw,sh);
            String next = bounds.json(sw,sh);
            if (config != null && next.equals(lastBounds)) return;
            int x = bounds.left*getWidth()/sw, y = bounds.top*getHeight()/sh;
            int right = (bounds.left+bounds.w)*getWidth()/sw;
            int bottom = (bounds.top+bounds.h)*getHeight()/sh;
            LayoutParams lp = new LayoutParams(Math.max(1,right-x),Math.max(1,bottom-y),Gravity.TOP|Gravity.LEFT);
            lp.leftMargin = x;
            lp.topMargin = y;
            shape.setCornerRadius(bounds.corner*density);
            view.invalidateOutline();
            if (view.getParent() == null) addView(view,lp);
            else view.setLayoutParams(lp);
            lastBounds = next;
            if (view.ready()) view.event('B',next);
        }

        void command(JSONObject message) {
            if (!live()) return;
            String target = message.optString("name","");
            JSONObject options = message.optJSONObject("arg");
            boolean primary = name.equals("main");
            try {
                switch (message.optString("op")) {
                    case "bounds" -> { if (options != null) position(options); }
                    case "create" -> { if (primary && !target.equals("main")) create(target,options); }
                    case "post" -> {
                        Panel dest = panels.get(target);
                        if (dest != null) dest.view.event('N', new JSONObject().put("from",name)
                                .put("data",message.opt("arg")).toString());
                    }
                    case "close" -> {
                        if (primary && target.equals("main")) { fail("作品已关闭"); return; }
                        if (!primary && !target.equals(name)) return;
                        Panel other = panels.get(target);
                        if (other != null) main.post(() -> {
                            if (panels.remove(target,other)) other.dispose();
                        });
                    }
                    // No native device control, app launches or external windows.
                }
            } catch (JSONException | RuntimeException invalid) {
                fail("无法调整组件内的窗口");
            }
        }

        void dispose() {
            view.close();
            removeView(view);
        }
    }

    private void fail(String message) {
        if (closed || stopping) return;
        stopping = true;
        main.post(() -> {
            if (closed) return;
            close();
            error.accept(message);
        });
    }

    boolean ready() {
        Panel primary=panels.get("main");
        return primary!=null && primary.live() && primary.view.ready();
    }

    void sound(boolean enabled) {
        audible=enabled;
        for (Panel p:panels.values()) p.view.widgetSound(enabled);
    }

    void music(String json) {
        musicFrame=json;
        for (Panel p:panels.values()) p.view.music(json);
    }

    void sensors(String json) {
        readings=json;
        for (Panel p:panels.values()) p.view.sensors(json);
    }

    void camera(String frame) {
        Panel primary=panels.get("main");
        if (primary!=null && primary.live()) primary.view.camera(frame);
    }

    void close() {
        if (closed) return;
        closed = true;
        main.removeCallbacksAndMessages(null);
        for (Panel p : panels.values()) p.dispose();
        panels.clear();
    }

    @Override protected void onDetachedFromWindow() {
        close();
        super.onDetachedFromWindow();
    }
}
