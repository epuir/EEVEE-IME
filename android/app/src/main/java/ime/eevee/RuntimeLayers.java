package ime.eevee;

import android.view.MotionEvent;
import android.view.View;
import android.widget.FrameLayout;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.Collections;
import java.util.Iterator;

/** One host's content, filter, then particles. Only the host dispatches input or opens devices. */
final class RuntimeLayers implements AutoCloseable {
    private final FrameLayout host;
    private ScreenFilterView filter;
    private FilterDesign design;
    private EffectView effect;
    private TaskBook.Entry entry;
    private String effectSource;

    RuntimeLayers(FrameLayout host) { this.host = host; }

    String filterDraft() throws IOException {
        if (design == null) throw new IOException("请先设置作品滤镜");
        return design.encode();
    }

    String effectDraft() throws IOException {
        if (entry == null) throw new IOException("请先设置作品特效");
        return entry.encode();
    }

    void set(String op, JSONObject args) throws IOException {
        boolean fx = "effect".equals(op);
        if (!fx && !"filter".equals(op)) throw new IOException("不支持的图层操作");
        if (args == null || args.length() == 0) throw new IOException("请指定图层或调整参数");
        if (args.has("clear")) {
            if (args.length() != 1 || !Boolean.TRUE.equals(args.opt("clear")))
                throw new IOException("清除图层时请单独传入 clear: true");
            if (fx) clearEffect(); else clearFilter();
            return;
        }
        boolean custom = args.has("layers");
        if (custom && args.has("preset")) throw new IOException("preset 和 layers 只能选一个");
        for (Iterator<String> keys = args.keys(); keys.hasNext();) {
            boolean valid = switch (keys.next()) {
                case "preset" -> args.opt("preset") instanceof String;
                case "layers", "strength" -> true;
                case "title" -> custom;
                case "background" -> custom && fx;
                case "speed", "intensity", "wind" -> fx;
                case "system" -> throw new IOException("局部图层不能修改系统显示");
                default -> false;
            };
            if (!valid) throw new IOException("图层参数无效，请检查字段和类型");
        }
        double strength = number(args, "strength", -1, 0, 100);
        if (strength != Math.rint(strength)) throw new IOException("strength 应为 0 到 100 的整数");
        try {
            if (fx) setEffect(args, (int) strength);
            else setFilter(args, (int) strength);
        } catch (JSONException | IllegalArgumentException invalid) {
            throw new IOException("图层格式有误，请检查预设名和参数", invalid);
        }
    }

    private static double number(JSONObject args, String key, double fallback, double min, double max)
            throws IOException {
        if (!args.has(key)) return fallback;
        if (args.opt(key) instanceof Number n && n.doubleValue() >= min && n.doubleValue() <= max)
            return n.doubleValue();
        throw new IOException(key + " 应为 " + min + " 到 " + max + " 之间的数字");
    }

    private static FilterDesign presetFilter(String name) throws IOException {
        for (FilterDesign item : FilterDesign.presets()) {
            // Even bundled presets may normally request tilt, gyroscope or light.
            if (name.equals(item.title)) return FilterCompatibility.adapt(item, Collections.emptySet(), 0).design;
        }
        for (String type : FilterDesign.TYPES) {
            if (name.equals(type))
                return new FilterDesign(type, 80, Collections.singletonList(FilterDesign.defaultLayer(type)));
        }
        throw new IOException("没有这个滤镜预设");
    }

    private void setFilter(JSONObject args, int strength) throws IOException, JSONException {
        FilterDesign next = design;
        if (args.has("preset")) next = presetFilter(args.getString("preset"));
        else if (args.has("layers")) {
            JSONObject recipe = new JSONObject(args, new String[]{"title", "layers"});
            if (!args.has("title")) recipe.put("title", "局部滤镜");
            recipe.put("strength", strength < 0 ? 80 : strength);
            next = FilterDesign.parse(recipe.toString());
            for (FilterDesign.Layer layer : next.layers) {
                if (layer.signal != null || layer.react != 0)
                    throw new IOException("局部滤镜不直接读取传感器，请用程序已有的数据调整 strength");
            }
        }
        if (next == null) throw new IOException("请先指定滤镜 preset 或 layers");
        if (strength >= 0 && strength != next.strength)
            next = new FilterDesign(next.title, strength, next.layers);
        if (next == design) return;
        if (filter == null) {
            filter = new ScreenFilterView(host.getContext());
            filter.setActive(true);
            host.addView(filter, effect == null ? -1 : host.indexOfChild(effect), new FrameLayout.LayoutParams(-1, -1));
        }
        filter.setFilter(next);
        design = next;
    }

    private static TaskBook.Entry presetEffect(String name) throws IOException {
        return switch (name) {
            case "窗沿接雨", "rain" -> TaskBook.sample(0);
            case "指尖光影", "light" -> TaskBook.sample(1);
            case "彩虹粒子", "stars" -> TaskBook.sample(2);
            case "指尖扫雪", "snow" -> TaskBook.sample(3);
            case "触点碎裂", "crack" -> EffectDesigns.example(0);
            case "星河花雨", "petals" -> EffectDesigns.example(1);
            default -> throw new IOException("没有这个特效预设");
        };
    }

    private void setEffect(JSONObject args, int strength) throws IOException, JSONException {
        float speed = (float) number(args, "speed", 1, .5, 2);
        float intensity = (float) number(args, "intensity", 1, .5, 2);
        float wind = (float) number(args, "wind", 0, -1, 1);
        // Keep the particle pools and any held gesture alive during continuous adjustments.
        boolean replace = args.has("preset") || args.has("layers");
        if (replace) {
            boolean preset = args.has("preset");
            String source = preset ? "preset:" + args.getString("preset")
                    : new JSONObject(args, new String[]{"title", "background", "layers"}).toString();
            if (source == null) throw new IOException("特效图层格式有误");
            if (!source.equals(effectSource)) {
                TaskBook.Entry task = preset ? presetEffect(args.getString("preset"))
                        : TaskBook.design(EffectProgram.parse(source));
                EffectView next = EffectView.local(host.getContext(), task);
                clearEffect();
                effect = next;
                entry = task;
                effectSource = source;
                host.addView(effect, new FrameLayout.LayoutParams(-1, -1));
            }
        }
        if (effect == null) throw new IOException("请先指定特效 preset 或 layers");
        if (replace || args.has("speed")) effect.setSpeed(speed);
        if (replace || args.has("intensity")) effect.setIntensity(intensity);
        if (replace || args.has("wind")) effect.setWind(wind);
        if (replace || strength >= 0) {
            effect.setAlpha(strength < 0 ? 1f : strength * .01f);
            effect.setVisibility(strength == 0 ? View.INVISIBLE : View.VISIBLE);
        }
    }

    void touch(MotionEvent event) {
        if (effect == null || effect.getVisibility() != View.VISIBLE) return;
        if ((event.getFlags() & MotionEvent.FLAG_WINDOW_IS_OBSCURED) != 0)
            effect.localTouch(MotionEvent.ACTION_CANCEL, 0, 0);
        else effect.localTouch(event.getActionMasked(), event.getX(), event.getY());
    }

    void point(float x, float y, boolean down) {
        if (effect != null && effect.getVisibility() == View.VISIBLE) effect.localPoint(x, y, down);
    }

    private void clearFilter() {
        if (filter == null) return;
        filter.release();
        host.removeView(filter);
        filter = null;
        design = null;
    }

    private void clearEffect() {
        if (effect == null) return;
        effect.setPaused(true);
        host.removeView(effect);
        effect = null;
        entry = null;
        effectSource = null;
    }

    @Override public void close() {
        clearEffect();
        clearFilter();
    }
}
