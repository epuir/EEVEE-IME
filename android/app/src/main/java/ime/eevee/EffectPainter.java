package ime.eevee;

import android.graphics.Canvas;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RadialGradient;
import android.graphics.Shader;

import java.util.Random;

import ime.eevee.EffectProgram.Layer;

/** Canvas interpreter for validated visual layers. Each layer owns a fixed pool so a fast
 * background emitter cannot evict the particles under the user's finger. */
final class EffectPainter {
    private static final float RAD = (float) Math.PI / 180;
    private static final int PARTICLES = 320, FRACTURES = 16;
    private static final float OVERLAY_Y = .16f;
    private final Random random = new Random(78123);
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Emitter[] emitters;
    private final boolean overlay, wallpaper, local;
    private final int[] colors;
    private final Path star = new Path(), heart = new Path(), petal = new Path(), shard = new Path();
    private final Path facet = new Path();
    private Shader sky;
    private float w, h, idle, lastX, lastY, sinceDrag, density = 1, budget;
    private boolean preview, interactive, ambient, touched, signalDriven, animating;

    private static boolean fracture(Layer layer) {
        return layer.shape.equals("crack") || layer.shape.equals("bolt");
    }

    private static final class Particle {
        float x, y, vx, vy, angle, phase, size, age, duration;
        int tint;
        RadialGradient halo;
        Fracture lines;
        boolean demo, held;
    }

    /** Paths are generated only on emission. Coordinates are relative to the impact, in radii. */
    private static final class Fracture {
        final Path main = new Path(), fine = new Path(), glass = new Path();
        float innerX, innerY, outerX, outerY;
    }

    private static final class Emitter {
        final Layer layer;
        final Particle[] pool;
        final RadialGradient[] light;
        final Path polygon = new Path();
        final float interval;
        int cursor;
        float next;

        Emitter(Layer layer, int capacity) {
            this.layer = layer;
            pool = new Particle[capacity];
            for (int i = 0; i < capacity; i++) {
                pool[i] = new Particle();
                if (fracture(layer)) pool[i].lines = new Fracture();
            }
            interval = Math.max(layer.interval, (layer.life + layer.delay) / capacity);
            light = new RadialGradient[layer.colors.length];
            for (int i = 0; i < light.length; i++) {
                int rgb = layer.colors[i] & 0xffffff;
                light[i] = new RadialGradient(0, 0, 1,
                        new int[]{0xe0000000 | rgb, 0x52000000 | rgb, rgb},
                        new float[]{0, .36f, 1}, Shader.TileMode.CLAMP);
            }
            if (layer.shape.equals("polygon")) {
                float[] points = layer.points;
                polygon.moveTo(points[0], points[1]);
                for (int i = 2; i < points.length; i += 2) polygon.lineTo(points[i], points[i + 1]);
                polygon.close();
            }
        }
    }

    EffectPainter(EffectProgram program, boolean overlay, boolean wallpaper) {
        this(program, overlay, wallpaper, false);
    }

    EffectPainter(EffectProgram program, boolean overlay, boolean wallpaper, boolean local) {
        // An in-app layer is transparent but receives real points in its own coordinate space.
        this.overlay = overlay && !local;
        this.wallpaper = wallpaper;
        this.local = local;
        signalDriven = local;
        colors = program.background;
        emitters = new Emitter[program.layers.length];
        int ordinary = 0, lines = 0;
        for (Layer l : program.layers) {
            if (fracture(l)) lines += l.count;
            else ordinary += l.count;
            interactive |= !l.trigger.equals("auto");
            ambient |= l.trigger.equals("auto") && l.opacity > 0;
        }
        // Keep the original working set for ordinary scenes. Grow only the pools used by a denser design.
        int fragments=Math.min(96,Math.max(FRACTURES,lines*2));
        int dots=Math.min(1024,Math.max(PARTICLES,ordinary*2));
        for (int i = 0; i < emitters.length; i++) {
            Layer l = program.layers[i];
            int capacity = fracture(l) ? fragments * l.count / lines : dots * l.count / ordinary;
            emitters[i] = new Emitter(l, Math.max(1, capacity));
        }
        for (int i = 0; i < 10; i++) {
            float a = (36 * i - 90) * RAD;
            float radius = i % 2 == 0 ? 1 : .44f;
            if (i == 0) star.moveTo(0, -1);
            else star.lineTo(radius * cos(a), radius * sin(a));
        }
        star.close();
        heart.moveTo(0, -.5f);
        heart.cubicTo(-.48f, -1.35f, -1.44f, -.48f, -.72f, .25f);
        heart.quadTo(-.49f, .51f, 0, .89f);
        heart.quadTo(.49f, .51f, .72f, .25f);
        heart.cubicTo(1.44f, -.48f, .48f, -1.35f, 0, -.5f);
        heart.close();
        petal.moveTo(0, 1);
        petal.cubicTo(-1, .05f, -.64f, -1.42f, -.07f, -.79f);
        petal.cubicTo(.56f, -1.48f, .91f, -.03f, 0, 1);
        petal.close();
        shard.moveTo(-.84f, -.12f);
        shard.lineTo(.03f, -1);
        shard.lineTo(.69f, -.39f);
        shard.lineTo(.24f, 1);
        shard.close();
        facet.moveTo(-.84f, -.12f);
        facet.lineTo(.69f, -.39f);
        facet.lineTo(.24f, 1);
        facet.close();
    }

    // Called before attaching the pass-through window. A real signal and an idle demo
    // must never both drive the touch layers. Ambient layers keep their own clock.
    void waitForPulse() {
        if (overlay) signalDriven = true;
    }

    boolean needsFrame() {
        return (!wallpaper && !signalDriven) || ambient || animating;
    }

    void resize(float width, float height) {
        w = width;
        h = height;
        if (!overlay && !local && w > 0 && h > 0) {
            sky = new LinearGradient(w * .24f, 0, w * .76f, h,
                    colors[0], colors[1], Shader.TileMode.CLAMP);
        }
        preview = true;
        touched = false;
        seed();
    }

    private void seed() {
        random.setSeed(78123);
        idle = 0;
        sinceDrag = .018f;
        for (Emitter e : emitters) {
            e.cursor = 0;
            for (Particle p : e.pool) p.duration = 0;
            Layer l = e.layer;
            boolean auto = l.trigger.equals("auto");
            e.next = e.interval;
            if (!auto && (signalDriven || wallpaper)) continue;
            // Show a representative instant even for a stopped thumbnail or a delayed layer.
            int groups = auto ? Math.min(24, (int) (.9f * l.life / e.interval)) : 1;
            for (int i = Math.max(1, groups) - 1; i >= 0; i--) {
                float age = Math.min(.24f, l.life * .24f) + i * e.interval;
                emit(e, w * .5f, h * (overlay ? OVERLAY_Y : .47f), Math.min(.94f * l.life, age), !auto, false);
            }
        }
    }

    void background(Canvas canvas) {
        if (overlay || sky == null) return;
        paint.setStyle(Paint.Style.FILL);
        paint.setAlpha(255);
        paint.setShader(sky);
        canvas.drawRect(0, 0, w, h, paint);
        paint.setShader(null);
        if (wallpaper) {
            paint.setColor(0x2504071b);
            canvas.drawRect(0, 0, w, h, paint);
        }
    }

    void touch(float x, float y, boolean down) {
        if (w <= 0 || h <= 0) return;
        touched = true;
        // The contact itself must move even if this MOVE/UP is too close to
        // the last sample to emit another trail. Keep the same fracture paths.
        for (Emitter e : emitters) {
            if (!e.layer.trigger.equals("follow")) continue;
            for (Particle p : e.pool) {
                if (down) {
                    p.duration = 0;
                    p.held = false;
                } else if (p.held) {
                    p.x = x;
                    p.y = y;
                }
            }
        }
        float dx = x - lastX, dy = y - lastY;
        if (!down && (sinceDrag < .018f || dx * dx + dy * dy < 4)) return;
        preview = false;
        lastX = x;
        lastY = y;
        // A quick swipe may reach its first MOVE before any frame has been drawn.
        sinceDrag = down ? .018f : 0;
        idle = 0;
        for (Emitter e : emitters) {
            Layer l = e.layer;
            if (l.trigger.equals("auto")) continue;
            if (down) clearDemo(e);
            if (!down && (l.trigger.equals("tap") || l.trigger.equals("follow"))) continue;
            if (down && l.trigger.equals("drag")) continue;
            emit(e, x, y, -l.delay, false, !down);
        }
    }

    void release() {
        for (Emitter e : emitters) {
            if (!e.layer.trigger.equals("follow")) continue;
            for (Particle p : e.pool) p.held = false;
        }
    }

    void pulse() {
        preview = false;
        burst(false);
    }

    private void burst(boolean demo) {
        // Outside presses carry no usable target here. Keep the response in a
        // predictable spot instead of imitating a tap on a random app icon.
        float x = overlay ? w * .5f : w * (.2f + .6f * random.nextFloat());
        float y = overlay ? h * OVERLAY_Y : h * (.24f + .52f * random.nextFloat());
        idle = 0;
        for (Emitter e : emitters) {
            if (interactive && e.layer.trigger.equals("auto")) continue;
            if (overlay && !e.layer.trigger.equals("auto")) {
                for (Particle p : e.pool) p.duration = 0;
            } else if (!demo) clearDemo(e);
            emit(e, x, y, -e.layer.delay, demo, false);
        }
    }

    private static void clearDemo(Emitter e) {
        for (Particle p : e.pool) if (p.demo) p.duration = 0;
    }

    private void emit(Emitter e, float x, float y, float age, boolean demo, boolean drag) {
        Layer l = e.layer;
        int count = Math.max(1, Math.round(l.count * density * (drag ? .22f : 1)));
        count = Math.min(count, e.pool.length);
        if (l.trigger.equals("auto")) {
            // Thin dense streams instead of truncating every particle before it can travel.
            int batches = Math.max(1, (int) Math.ceil((l.life + l.delay) / e.interval));
            count = Math.min(count, Math.max(1, e.pool.length / batches));
            x = w * (.1f + .8f * random.nextFloat());
            y = h * (.1f + .8f * random.nextFloat());
        }
        if (l.origin.equals("center")) { x = w * .5f; y = h * .5f; }
        if (l.origin.equals("point")) { x = w * l.x; y = h * l.y; }
        Fracture previous = null;
        boolean aligned = l.origin.equals("point") || l.origin.equals("touch") || l.origin.equals("center");
        boolean bolt = l.shape.equals("bolt");
        for (int i = 0; i < count; i++) {
            Particle p = e.pool[e.cursor];
            e.cursor = (e.cursor + 1) % e.pool.length;
            p.x = x;
            p.y = y;
            switch (l.origin) {
                case "top" -> { p.x = w * random.nextFloat(); p.y = 0; }
                case "bottom" -> { p.x = w * random.nextFloat(); p.y = h; }
                case "random" -> { p.x = w * random.nextFloat(); p.y = h * random.nextFloat(); }
            }
            float slot = count == 1 && p.lines != null ? .5f : (i + .18f + .64f * random.nextFloat()) / count;
            float a = (l.angle + (slot - .5f) * l.spread) * RAD;
            float speed = l.speed * (.72f + .51f * random.nextFloat());
            p.vx = cos(a) * speed;
            p.vy = sin(a) * speed;
            p.age = age;
            p.duration = l.life;
            p.phase = random.nextFloat() * 6.283185f;
            p.angle = switch (l.shape) {
                case "shard", "petal" -> p.phase / RAD;
                case "spark" -> a / RAD;
                default -> 0;
            };
            p.size = switch (l.shape) {
                case "ring", "crack", "bolt", "polygon" -> 1;
                default -> .55f + random.nextFloat() * .65f;
            };
            int k = random.nextInt(l.colors.length);
            p.tint = l.colors[k];
            p.halo = e.light[k];
            p.demo = demo;
            p.held = !overlay && !demo && l.trigger.equals("follow");
            if (p.lines != null) {
                makeLines(p.lines, a, bolt, previous);
                if (!bolt && aligned && l.speed == 0 && count > 3 && l.spread / count < 95) previous = p.lines;
            }
        }
    }

    private void makeLines(Fracture f, float a, boolean bolt, Fracture previous) {
        f.main.rewind();
        f.fine.rewind();
        f.glass.rewind();
        f.main.moveTo(0, 0);
        float dx = cos(a), dy = sin(a);
        int steps = bolt ? 13 : 9;
        float length = bolt ? 1 : .7f + random.nextFloat() * .4f;
        for (int i = 1; i <= steps; i++) {
            float t = i / (float) steps;
            float r = (t + (random.nextFloat() - .5f) * .055f) * length;
            float offset = (random.nextFloat() - .5f) * (bolt ? .17f : .042f + .09f * t);
            float x = r * dx - offset * dy, y = r * dy + offset * dx;
            f.main.lineTo(x, y);
            if (i == 1) {
                f.innerX = x;
                f.innerY = y;
                if (previous != null) {
                    f.fine.moveTo(x, y);
                    f.fine.lineTo(previous.innerX, previous.innerY);
                    f.glass.moveTo(0, 0);
                    f.glass.lineTo(x, y);
                    f.glass.lineTo(previous.innerX, previous.innerY);
                    f.glass.close();
                }
            } else if (i == 3) {
                f.outerX = x;
                f.outerY = y;
                if (previous != null && random.nextFloat() < .75f) {
                    f.fine.moveTo(x, y);
                    f.fine.lineTo((x + previous.outerX) * .44f, (y + previous.outerY) * .44f);
                    f.fine.lineTo(previous.outerX, previous.outerY);
                }
            }
            if (i == 2 || i == 5 || i == 7) {
                float sign = random.nextBoolean() ? 1 : -1;
                float angle = a + sign * (.47f + random.nextFloat() * .66f);
                f.fine.moveTo(x, y);
                for (int j = 0; j < 4; j++) {
                    float step = .02f + .056f * random.nextFloat();
                    x += cos(angle) * step;
                    y += sin(angle) * step;
                    f.fine.lineTo(x, y);
                    if (j == 1) {
                        f.fine.lineTo(x + .064f * dx, y + .064f * dy);
                        f.fine.moveTo(x, y);
                    }
                    angle += (random.nextFloat() - .5f) * 1.55f;
                }
            }
        }
    }

    void draw(Canvas c, float dt, float intensity, float wind) {
        if (w <= 0 || h <= 0) return;
        background(c);
        if (density != intensity) {
            density = intensity;
            if (preview) seed();
        }
        if (dt > 0) {
            preview = false;
            idle += dt;
            sinceDrag += dt;
            if (interactive && !touched && !wallpaper && !signalDriven && idle >= 3.2f) burst(true);
        }
        // Approximate fill-rate budget for pathological combinations of many large translucent shapes.
        budget = w * h * (overlay ? 2 : 5);
        animating = false;
        for (Emitter e : emitters) {
            Layer l = e.layer;
            if (dt > 0 && l.trigger.equals("auto")) {
                e.next -= dt;
                if (e.next <= 0) {
                    emit(e, 0, 0, -l.delay - e.next - dt, false, false);
                    e.next += e.interval;
                    if (e.next <= 0) e.next = e.interval;
                }
            }
            for (Particle p : e.pool) {
                if (p.age >= p.duration) continue;
                p.age += dt;
                if (p.held) p.age = Math.min(p.age, Math.min(.14f, p.duration * .25f));
                if (p.age >= p.duration || l.opacity <= 0) continue;
                animating = true;
                if (p.age < 0) continue;
                drawParticle(c, e, p, wind);
            }
        }
    }

    private void drawParticle(Canvas c, Emitter e, Particle p, float wind) {
        Layer l = e.layer;
        float t = p.age, life = t / p.duration;
        float radius = (l.size + (l.endSize - l.size) * life) * p.size;
        if (radius < .06f) return;
        // Integrate the rotating, exponentially damped velocity analytically. This also lets
        // a stopped preview age its particles without iterating over any missed animation frames.
        float d = l.drag, turn = l.swirl * RAD;
        float u = t, v = 0;
        float denom = d * d + turn * turn;
        if (denom > .000001f) {
            float damping = (float) Math.exp(-d * t);
            float real = 1 - damping * cos(turn * t);
            float imag = damping * sin(turn * t);
            u = (d * real + turn * imag) / denom;
            v = (turn * real - d * imag) / denom;
        }
        float x = p.x + p.vx * u - p.vy * v + (p.held ? 0 : wind * 40 * t);
        float y = p.y + p.vy * u + p.vx * v + l.gravity * .5f * t * t;
        if (l.wave != 0) x += l.wave * (sin(p.phase + t * 3.1f) - sin(p.phase));
        if (overlay) {
            // Reduce the whole burst around its origin, including velocity and gravity.
            // A large filled polygon can otherwise cover several launcher icons.
            if (!l.trigger.equals("auto") && l.origin.equals("touch")) {
                float scale = Math.min(.46f, h * .13f / 128);
                x = p.x + (x - p.x) * scale;
                y = p.y + (y - p.y) * scale;
                radius *= scale;
            }
        }
        float margin = radius * 1.55f + 8;
        if (x < -margin || x > w + margin || y < -margin || y > h + margin) return;
        float fade = Math.min(1, (1 - life) * (p.lines == null ? 2.3f : 3.4f));
        float alpha = l.opacity * fade * (overlay ? .85f : 1);
        if (alpha < .004f) return;
        if (p.lines == null) {
            float area = l.shape.equals("ring") ? radius * (l.glow > 0 ? 52 : 10) : radius * radius * 3;
            if (budget <= 0 && radius > 10) return;
            budget -= area;
        }
        int save = c.save();
        c.translate(x, y);
        if (l.glow > 0 && p.lines == null && !l.shape.equals("ring") && budget > 0) {
            float haloRadius = Math.min(66, radius * (1.6f + 2.2f * l.glow) + 2);
            float area = 3 * haloRadius * haloRadius;
            if (area < budget) {
                budget -= area;
                int halo = c.save();
                c.scale(haloRadius, haloRadius);
                paint.setShader(p.halo);
                paint.setAlpha((int) (210 * l.glow * alpha));
                paint.setStyle(Paint.Style.FILL);
                c.drawCircle(0, 0, 1, paint);
                paint.setShader(null);
                c.restoreToCount(halo);
            }
        }
        float spin = l.spin * t;
        c.rotate(p.angle + spin + (l.shape.equals("spark") ? l.swirl * t : 0));
        switch (l.shape) {
            case "crack", "bolt" -> {
                boolean bolt = l.shape.equals("bolt");
                float growth = Math.min(1, t * 7 + .32f);
                float length = radius * (1 - (1 - growth) * (1 - growth));
                if (bolt) alpha *= .84f + .16f * sin(t * 54 + p.phase);
                c.scale(length, length);
                Fracture f = p.lines;
                if (!f.glass.isEmpty()) {
                    fill(p.tint, alpha * .24f);
                    c.drawPath(f.glass, paint);
                }
                stroke(0xff07203d, alpha * .58f, 1.65f / length);
                c.drawPath(f.main, paint);
                if (l.glow > 0) {
                    stroke(p.tint, alpha * .22f * l.glow, (bolt ? 6 : 3.2f) / length);
                    c.drawPath(f.main, paint);
                }
                stroke(p.tint, alpha * .83f, (bolt ? .8f : .48f) / length);
                c.drawPath(f.fine, paint);
                stroke(p.tint, alpha, (bolt ? 1.75f : .89f) / length);
                c.drawPath(f.main, paint);
                if (bolt) {
                    stroke(0xffffffff, alpha * .93f, .64f / length);
                    c.drawPath(f.main, paint);
                }
            }
            case "ring" -> {
                float width = .45f + 1.2f * (1 - life);
                if (l.glow > 0) {
                    stroke(p.tint, alpha * l.glow * .21f, width * 4.5f);
                    c.drawCircle(0, 0, radius, paint);
                }
                stroke(p.tint, alpha, width);
                c.drawCircle(0, 0, radius, paint);
            }
            case "spark" -> {
                stroke(p.tint, alpha, Math.max(.5f, radius * .42f));
                c.drawLine(-radius * 1.6f, 0, radius, 0, paint);
                fill(0xffffffff, alpha * .92f);
                c.drawCircle(radius * .82f, 0, radius * .23f, paint);
            }
            case "shard" -> {
                float tilt = Math.abs(cos(p.phase + spin * RAD));
                c.scale(radius, radius * (.29f + .71f * tilt));
                fill(p.tint, alpha * (.32f + .38f * tilt));
                c.drawPath(shard, paint);
                fill(0xfff2fbff, alpha * (.13f + .58f * tilt * tilt));
                c.drawPath(facet, paint);
                stroke(p.tint, alpha, .6f / radius);
                c.drawPath(shard, paint);
                stroke(0xffffffff, alpha * .87f, .52f / radius);
                c.drawLine(-.84f, -.12f, .69f, -.39f, paint);
            }
            case "dot" -> {
                fill(p.tint, alpha);
                c.drawCircle(0, 0, radius, paint);
            }
            default -> {
                boolean flower = l.shape.equals("petal");
                float tilt = flower ? .72f + .28f * cos(p.phase + spin * RAD) : 1;
                c.scale(radius * tilt, radius);
                Path path = switch (l.shape) {
                    case "star" -> star;
                    case "heart" -> heart;
                    case "petal" -> petal;
                    default -> e.polygon;
                };
                fill(p.tint, alpha);
                c.drawPath(path, paint);
                if (flower) {
                    stroke(0xffffffff, alpha * .48f, .09f);
                    c.drawLine(0, .86f, -.06f, -.39f, paint);
                } else if (l.shape.equals("heart")) {
                    fill(0xffffffff, alpha * .55f);
                    c.drawCircle(-.49f, -.42f, .13f, paint);
                }
            }
        }
        c.restoreToCount(save);
    }

    private void fill(int color, float opacity) {
        paint.setStyle(Paint.Style.FILL);
        paint.setColor(color);
        paint.setAlpha((int) (255 * opacity));
    }

    private void stroke(int color, float opacity, float width) {
        paint.setStyle(Paint.Style.STROKE);
        paint.setColor(color);
        paint.setAlpha((int) (255 * opacity));
        paint.setStrokeWidth(width);
        paint.setStrokeJoin(Paint.Join.ROUND);
        paint.setStrokeCap(Paint.Cap.ROUND);
    }

    private static float cos(float value) { return (float) Math.cos(value); }
    private static float sin(float value) { return (float) Math.sin(value); }
}
