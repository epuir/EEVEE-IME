package ime.eevee;

import android.content.ActivityNotFoundException;
import android.content.ContentResolver;
import android.content.Intent;
import android.content.res.ColorStateList;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.io.InputStream;
import java.util.Locale;
import java.util.concurrent.CancellationException;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.function.IntConsumer;

/** A local still-image editor. The document picker is the only source of user images. */
public final class PhotoLabActivity extends Page {
    private static final int PHOTO = 1, CUBE = 2, SAVE = 3;
    private Session session;
    private ImageView preview;
    private Bitmap displayed;
    private TextView status;
    private Button choose, compare, save;
    private LinearLayout controls;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        session = (Session) getLastNonConfigurationInstance();
        if (session == null) session = new Session(getApplicationContext().getContentResolver());
        session.host = this;
        header("图片试色").addView(button("重置", CLAY, WASH, v -> {
            session.reset();
            sliders();
            session.render();
        }));

        FrameLayout frame = new FrameLayout(this);
        frame.setBackground(round(SAND, 16));
        frame.setClipToOutline(true);
        float[] tap = {Float.NaN, Float.NaN};
        preview = new ImageView(this) {
            @Override public boolean dispatchTouchEvent(MotionEvent event) {
                // Observe the position only. The framework decides whether a tap becomes a click.
                if (event.getActionMasked() == MotionEvent.ACTION_UP) {
                    tap[0] = event.getX();
                    tap[1] = event.getY();
                }
                boolean handled = super.dispatchTouchEvent(event);
                if (event.getActionMasked() == MotionEvent.ACTION_UP) post(() -> tap[0] = tap[1] = Float.NaN);
                return handled;
            }
        };
        preview.setScaleType(ImageView.ScaleType.FIT_CENTER);
        preview.setContentDescription("图片预览，点按可从原图取色");
        preview.setOnClickListener(v -> {
            // Keyboard and accessibility clicks have no touch position. Sample the center.
            sampleAt(Float.isNaN(tap[0]) ? v.getWidth() / 2f : tap[0],
                    Float.isNaN(tap[1]) ? v.getHeight() / 2f : tap[1]);
        });
        int height = Math.max(168, Math.min(325, getResources().getConfiguration().screenHeightDp / 3));
        frame.addView(preview, -1, dp(height));
        status = text("", 12, android.graphics.Color.WHITE, true);
        status.setBackground(round(0xb3222533, 9));
        status.setPadding(dp(9), dp(5), dp(9), dp(5));
        FrameLayout.LayoutParams corner = new FrameLayout.LayoutParams(-2, -2, Gravity.TOP | Gravity.START);
        corner.topMargin = dp(9);
        corner.setMarginStart(dp(9));
        frame.addView(status, corner);
        add(page, frame, 12);

        LinearLayout actions = row();
        choose = button("选择图片", CLAY, SAND, v -> pick(PHOTO));
        compare = button("看原图", CLAY, SAND, v -> {
            session.before = !session.before;
            show();
        });
        save = button("导出 PNG", ON_ACCENT, CLAY, v -> pick(SAVE));
        flex(actions, choose, 0);
        flex(actions, compare, 8);
        flex(actions, save, 8);
        add(page, actions, 10);

        controls = column();
        add(page, controls, 8);
        sliders();
        add(page, text("本机处理，按预览尺寸导出。大图缩至长边 2048 像素、250 万像素以内。", 12, MUTED, false), 12);
        show();
        if (session.source == null && !session.busy) session.document(PHOTO, null);
    }

    private void sampleAt(float x, float y) {
        Bitmap image = session.source;
        if (image == null || preview.getDrawable() == null) return;
        Matrix inverse = new Matrix();
        if (!preview.getImageMatrix().invert(inverse)) return;
        float[] pos = {x, y};
        inverse.mapPoints(pos);
        float u = pos[0] / preview.getDrawable().getIntrinsicWidth();
        float v = pos[1] / preview.getDrawable().getIntrinsicHeight();
        if (!(u >= 0 && v >= 0 && u < 1 && v < 1)) return;
        int pixel = image.getPixel((int) (u * image.getWidth()), (int) (v * image.getHeight()));
        float[] hsv = new float[3];
        Color.colorToHSV(pixel, hsv);
        if (Color.alpha(pixel) == 0 || hsv[1] < .04f) {
            message("这里接近灰色或透明，请点选有颜色的区域");
            return;
        }
        session.from = Math.round(hsv[0]) % 360;
        session.local = true;
        session.tab = 0;
        sliders();
        session.render();
    }

    private void sliders() {
        controls.removeAllViews();
        slider(controls, "总强度", session.strength, 0, 100, "%", n -> session.strength = n);
        LinearLayout bar = row();
        String[] names = {"局部换色", "3D LUT", "风格"};
        for (int i = 0; i < names.length; i++) {
            int index = i;
            Button tab = button(names[i], CLAY, WASH, v -> {
                session.tab = index;
                sliders();
            });
            choice(tab, i == session.tab);
            flex(bar, tab, i == 0 ? 0 : 6);
        }
        add(controls, bar, 4);
        LinearLayout panel = column();
        card(panel);
        panel.setPadding(dp(12), dp(6), dp(12), dp(12));
        add(controls, panel, 8);
        switch (session.tab) {
            case 0 -> {
                Switch enabled = new Switch(this);
                enabled.setText("只对选中的色相换色");
                enabled.setTextColor(INK);
                enabled.setTextSize(14);
                enabled.setMinHeight(dp(44));
                enabled.setChecked(session.local);
                enabled.setOnCheckedChangeListener((button, checked) -> {
                    session.local = checked;
                    session.render();
                });
                add(panel, enabled, 0);
                slider(panel, "原色", session.from, 0, 359, "°", n -> {
                    session.from = n;
                    enabled.setChecked(true);
                });
                slider(panel, "换为", session.to, 0, 359, "°", n -> {
                    session.to = n;
                    enabled.setChecked(true);
                });
                slider(panel, "范围 ±", session.radius, 1, 90, "°", n -> {
                    session.radius = n;
                    enabled.setChecked(true);
                });
                add(panel, text("点按图片可取原色。保留明暗和饱和度，灰色不变。", 12, MUTED, false), 4);
            }
            case 1 -> {
                add(panel, text("全图调色", 15, INK, true), 6);
                LinearLayout presets = row();
                lutButton(presets, "关闭", null);
                lutButton(presets, "暖阳", PhotoLut.WARM);
                lutButton(presets, "蓝调", PhotoLut.COOL);
                lutButton(presets, "银盐", PhotoLut.SILVER);
                add(panel, presets, 10);
                LinearLayout files = row();
                flex(files, button("导入 .cube", CLAY, SAND, v -> pick(CUBE)), 0);
                if (session.imported != null)
                    lutButton(files, "自定义 " + session.imported.size + "³", session.imported);
                add(panel, files, 8);
                add(panel, text("支持 2³ 至 65³ 的 3D LUT，文件不超过 16 MB。仅本次使用。", 12, MUTED, false), 8);
            }
            case 2 -> {
                slider(panel, "像素块", session.block, 0, 48, " px", n -> session.block = n);
                slider(panel, "描边", session.ink, 0, 100, "%", n -> session.ink = n);
                add(panel, text("先将画面分成像素块，再用漫画描边强化轮廓。滑到最左可关闭。", 12, MUTED, false), 6);
            }
        }
    }

    private void lutButton(LinearLayout row, String label, PhotoLut lut) {
        Button b = button(label, CLAY, WASH, v -> {
            session.lut = lut;
            sliders();
            session.render();
        });
        choice(b, session.lut == lut);
        flex(row, b, row.getChildCount() == 0 ? 0 : 5);
    }

    private void choice(Button b, boolean selected) {
        b.setSelected(selected);
        b.setTextColor(selected ? ON_ACCENT : CLAY);
        surface(b, selected ? CLAY : WASH, 11);
    }

    private void slider(LinearLayout panel, String name, int value, int min, int max, String unit, IntConsumer changed) {
        LinearLayout line = row();
        TextView label = text("", 13, INK, true);
        label.setMinWidth(dp(92));
        line.addView(label);
        SeekBar seek = new SeekBar(this);
        seek.setContentDescription(name);
        seek.setMax(max);
        seek.setMin(min);
        seek.setProgress(value);
        boolean hue = max == 359;
        if (hue) {
            GradientDrawable spectrum = new GradientDrawable(GradientDrawable.Orientation.LEFT_RIGHT,
                    new int[]{Color.RED, Color.YELLOW, Color.GREEN, Color.CYAN, Color.BLUE, Color.MAGENTA, Color.RED});
            spectrum.setCornerRadius(dp(8));
            seek.setProgressTintList(null);
            seek.setProgressDrawable(spectrum);
            seek.setSplitTrack(false);
            seek.setLayoutDirection(View.LAYOUT_DIRECTION_LTR);
        } else {
            seek.setProgressTintList(ColorStateList.valueOf(CLAY));
        }
        IntConsumer update = n -> {
            label.setText(String.format(Locale.getDefault(), "%s %d%s", name, n, unit));
            int color = hue ? Color.HSVToColor(new float[]{n, .91f, .76f}) : CLAY;
            seek.setThumbTintList(ColorStateList.valueOf(color));
        };
        update.accept(value);
        seek.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar bar, int progress, boolean user) {
                if (!user) return;
                update.accept(progress);
                changed.accept(progress);
                session.render();
            }
            @Override public void onStartTrackingTouch(SeekBar bar) {}
            @Override public void onStopTrackingTouch(SeekBar bar) {}
        });
        line.addView(seek, new LinearLayout.LayoutParams(0, dp(44), 1));
        add(panel, line, 0);
    }

    private void show() {
        Session s = session;
        Bitmap image = s.before || s.result == null ? s.source : s.result;
        if (displayed != image) preview.setImageBitmap(displayed = image);
        compare.setText(s.before ? "看效果" : "看原图");
        if (s.busy) status.setText("处理中…");
        else if (s.rendering) status.setText("试色中…");
        else if (s.result == null) status.setText("暂无效果");
        else status.setText(String.format(Locale.getDefault(), "%s  ·  %d × %d",
                s.before ? "原图" : s.example ? "试色样片" : "效果", image.getWidth(), image.getHeight()));
        available(choose, !s.busy);
        available(compare, !s.busy && s.result != null);
        available(save, !s.busy && !s.before && !s.rendering && s.result != null);
    }

    private static void available(Button b, boolean enabled) {
        b.setEnabled(enabled);
        b.setAlpha(enabled ? 1f : .45f);
    }

    private void pick(int request) {
        if (session.busy) return;
        Intent intent = new Intent(request == SAVE ? Intent.ACTION_CREATE_DOCUMENT : Intent.ACTION_OPEN_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.putExtra(Intent.EXTRA_LOCAL_ONLY, true);
        intent.setType(request == PHOTO ? "image/*" : request == CUBE ? "*/*" : "image/png");
        if (request == SAVE) {
            session.output = session.result;
            intent.putExtra(Intent.EXTRA_TITLE, "伊布试色.png");
        }
        try {
            startActivityForResult(intent, request);
        } catch (ActivityNotFoundException | SecurityException unavailable) {
            session.output = null;
            message("无法打开系统文件选择器");
        }
    }

    @Override protected void onActivityResult(int request, int code, Intent data) {
        super.onActivityResult(request, code, data);
        if (request < PHOTO || request > SAVE) return;
        if (code == RESULT_OK && data != null && data.getData() != null) {
            if (request == SAVE && session.output == null) message("试色会话已结束，请重新选择图片");
            else session.document(request, data.getData());
        }
        session.output = null;
    }

    private void message(String text) { Toast.makeText(this, text, Toast.LENGTH_LONG).show(); }

    @Override public Object onRetainNonConfigurationInstance() { return session; }

    @Override protected void onDestroy() {
        session.host = null;
        if (!isChangingConfigurations()) {
            session.cancelPreview();
            session.worker.shutdown();
        }
        super.onDestroy();
    }

    /** Survives rotation without parceling bitmaps or persisting access to photo or LUT URIs. */
    private static final class Session {
        final ContentResolver resolver;
        final ExecutorService worker = Executors.newSingleThreadExecutor();
        final Handler main = new Handler(Looper.getMainLooper());
        final Runnable delayed = this::startPreview;
        PhotoLabActivity host;
        Bitmap source, result, output;
        PhotoLut imported, lut;
        boolean local = true, example, before, busy, rendering;
        int from, to = 270, radius = 26, strength = 100, block, ink, tab, revision;
        Future<?> pending;

        Session(ContentResolver resolver) { this.resolver = resolver; }

        void reset() {
            local = false;
            lut = null;
            from = block = ink = 0;
            to = 270;
            radius = 26;
            strength = 100;
        }

        void cancelPreview() {
            revision++;
            main.removeCallbacks(delayed);
            if (pending != null) pending.cancel(true);
            rendering = false;
        }

        void render() {
            cancelPreview();
            before = false;
            if (!busy && source != null) {
                rendering = true;
                main.postDelayed(delayed, 65);
            }
            if (host != null) host.show();
        }

        void startPreview() {
            int id = revision;
            Bitmap input = source;
            PhotoFilters filters = new PhotoFilters(from, to, local ? radius : 0, lut, block, ink, strength);
            pending = worker.submit(() -> {
                try {
                    Bitmap next = filters.render(input);
                    main.post(() -> {
                        if (id != revision) {
                            next.recycle();
                            return;
                        }
                        rendering = false;
                        result = next;
                        if (host != null) host.show();
                    });
                } catch (CancellationException ignored) {
                    // The slider has moved again.
                } catch (RuntimeException | OutOfMemoryError failure) {
                    main.post(() -> {
                        if (id != revision) return;
                        rendering = false;
                        result = null;
                        if (host != null) {
                            host.show();
                            host.message("无法处理这张图，请试试小一些的图片");
                        }
                    });
                }
            });
        }

        void document(int request, Uri uri) {
            cancelPreview();
            busy = true;
            if (host != null) host.show();
            Bitmap snapshot = output;
            worker.execute(() -> {
                try {
                    if (request == PHOTO) {
                        Bitmap image = uri == null ? PhotoImages.sample() : PhotoImages.read(resolver, uri);
                        main.post(() -> {
                            source = image;
                            result = null;
                            example = uri == null;
                            finish(null);
                        });
                    } else if (request == CUBE) {
                        PhotoLut table;
                        try (InputStream stream = PhotoImages.open(resolver, uri)) {
                            table = PhotoLut.read(stream);
                        }
                        main.post(() -> {
                            imported = lut = table;
                            finish("已套用 " + table.size + "³ 自定义 LUT");
                        });
                    } else {
                        PhotoImages.save(resolver, uri, snapshot);
                        main.post(() -> finish("已导出 PNG"));
                    }
                } catch (IOException | RuntimeException | OutOfMemoryError failure) {
                    main.post(() -> finish(request == PHOTO ? "无法读取图片，请检查文件大小和格式"
                            : request == CUBE ? "无法读取 LUT，请检查 .cube 文件和网格大小" : "导出失败，请检查保存位置"));
                }
            });
        }

        void finish(String notice) {
            busy = false;
            if (worker.isShutdown()) return;
            if (host != null) {
                if (notice != null) host.message(notice);
                host.sliders();
            }
            render();
        }
    }
}
