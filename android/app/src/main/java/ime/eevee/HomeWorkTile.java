package ime.eevee;

import android.app.Activity;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.Rect;
import android.graphics.drawable.GradientDrawable;
import android.view.Gravity;
import android.view.PixelCopy;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.TextView;

/** A native tile owns the gesture boundary. Guests only see this tile's local viewport. */
@android.annotation.SuppressLint("ViewConstructor")
final class HomeWorkTile extends FrameLayout {
    private final Activity ui;
    private final HomeInputs inputs;
    private TextView cameraStop;
    private final TextView cover;
    private final Runnable start = this::mount;
    private View guest;
    private ImageView arrival;
    private boolean active;
    private int revision;

    HomeWorkTile(Activity ui,HomeInputs inputs) {
        super(ui);
        this.ui = ui;
        this.inputs = inputs;
        setSaveFromParentEnabled(false);
        setClipChildren(true);
        setClipToOutline(true);
        GradientDrawable panel = new GradientDrawable();
        panel.setCornerRadius(18*getResources().getDisplayMetrics().density);
        panel.setColor(0xe6122036);
        setBackground(panel);
        cover = new TextView(ui);
        cover.setTextColor(Color.WHITE);
        cover.setGravity(Gravity.CENTER);
        cover.setTextSize(14);
        cover.setMaxLines(3);
        int pad = Math.round(10*getResources().getDisplayMetrics().density);
        cover.setPadding(pad,pad,pad,pad);
        addView(cover,-1,-1);
    }

    void bind(HomeLayout.Widget w) {
        if (guest!=null) return;
        String title = HomeWork.title(ui,w);
        setContentDescription(title + "，长按移动或调整大小");
        cover.setText(title);
    }

    void active(boolean value) {
        if (active == value) return;
        active = value;
        if (value) schedule();
        else release();
    }

    @Override public void onVisibilityAggregated(boolean visible) {
        super.onVisibilityAggregated(visible);
        if (inputs!=null && guest!=null) inputs.update();
    }

    void cameraControl(Runnable stop) {
        if (cameraStop!=null) removeView(cameraStop);
        cameraStop=null;
        if (stop==null) return;
        float density=getResources().getDisplayMetrics().density;
        cameraStop=new TextView(ui);
        cameraStop.setText("● 关相机");
        cameraStop.setGravity(Gravity.CENTER);
        cameraStop.setTextSize(12);
        cameraStop.setSingleLine();
        cameraStop.setTextColor(0xffffdfda);
        GradientDrawable pill=new GradientDrawable();
        pill.setColor(0xf077192b);
        pill.setCornerRadius(18*density);
        cameraStop.setBackground(pill);
        cameraStop.setElevation(8*density);
        cameraStop.setOnClickListener(v -> stop.run());
        LayoutParams lp=new LayoutParams(Math.round(76*density),Math.round(40*density),Gravity.TOP|Gravity.END);
        lp.topMargin=lp.rightMargin=Math.round(3*density);
        addView(cameraStop,lp);
    }

    // Canvas on a software bitmap cannot draw a hardware WebView's canvas.
    // Copy only this tile from our own window before the resize handles appear.
    // The image stays with this single selection, never in the work or on disk.
    static final class Lift {
        private Bitmap image;
        private ImageView waiting;

        void attach(ImageView ghost) {
            if (image!=null) ghost.setImageBitmap(image);
            else waiting=ghost;
        }

        private void complete(Bitmap pixels) {
            image=pixels;
            if (waiting!=null) waiting.setImageBitmap(pixels);
            waiting=null;
        }
    }

    Lift lift() {
        if (cameraStop!=null) {
            inputs.stopCamera();
            return new Lift();
        }
        int w=getWidth(), h=getHeight();
        if (!isShown() || w<=0 || h<=0 || getHandler()==null) return null;
        int[] xy=new int[2];
        getLocationInWindow(xy);
        Rect region=new Rect(xy[0],xy[1],xy[0]+w,xy[1]+h);
        float scale=Math.min(1f,1024f/Math.max(w,h));
        Bitmap pixels=Bitmap.createBitmap(Math.max(1,Math.round(w*scale)),
                Math.max(1,Math.round(h*scale)),Bitmap.Config.ARGB_8888);
        Lift lift=new Lift();
        try {
            PixelCopy.request(ui.getWindow(),region,pixels,result -> {
                if (result==PixelCopy.SUCCESS) lift.complete(pixels);
            },getHandler());
            return lift;
        } catch (IllegalArgumentException unavailable) {
            return null;
        }
    }

    // Bridge a cross-page reload with the frame under the user's finger.
    void arrive(Lift lift) {
        if (guest!=null || lift==null || lift.image==null || !active) return;
        clearArrival();
        arrival=new ImageView(ui);
        arrival.setScaleType(ImageView.ScaleType.FIT_XY);
        arrival.setImageBitmap(lift.image);
        addView(arrival,-1,-1);
        postDelayed(checkArrival,80);
        postDelayed(endArrival,2200);
    }

    private final Runnable endArrival=this::clearArrival;
    private final Runnable checkArrival=this::checkFrame;

    private void checkFrame() {
        if (arrival==null) return;
        if (guest instanceof HomeEffectWidget fx && fx.ready() || guest instanceof HomeCodeWidget code && code.ready()) {
            arrival.animate().alpha(0).setStartDelay(48).setDuration(120).withEndAction(endArrival).start();
        } else postDelayed(checkArrival,60);
    }

    private void clearArrival() {
        removeCallbacks(checkArrival);
        removeCallbacks(endArrival);
        if (arrival==null) return;
        arrival.animate().cancel();
        removeView(arrival);
        arrival=null;
    }

    private void schedule() {
        if (!active || guest != null || !isAttachedToWindow() || getWidth()==0 || getHeight()==0) return;
        removeCallbacks(start);
        postOnAnimation(start);
    }

    @Override protected void onSizeChanged(int w,int h,int oldW,int oldH) {
        super.onSizeChanged(w,h,oldW,oldH);
        schedule();
    }

    @Override protected void onAttachedToWindow() {
        super.onAttachedToWindow();
        schedule();
    }

    private void mount() {
        if (!active || guest!=null || !isAttachedToWindow() || ui.isFinishing() || ui.isDestroyed()) return;
        int ticket = ++revision;
        HomeLayout.Widget w = (HomeLayout.Widget)getTag();
        java.util.function.Consumer<String> error = reason -> post(() -> {
            if (ticket == revision) {
                release();
                cover.setText(ui.getString(R.string.home_work_issue,reason));
            }
        });
        try {
            String id = HomeWork.codeId(w);
            String source;
            if (id != null) {
                source = CodeBook.load(ui,id);
                if (source == null || EeveeRuntime.desktopOnly(source)) {
                    cover.setText("作品不可用\n长按可移除");
                    return;
                }
                guest = new HomeCodeWidget(ui,id,source,error);
            } else {
                TaskBook.Entry task=HomeWork.effect(ui,w);
                guest = new HomeEffectWidget(ui,task,error);
                source=task.creative==null ? null : task.creative.source;
            }
            addView(guest,-1,-1);
            inputs.attach(this,guest,source);
            if (arrival!=null) arrival.bringToFront();
            cover.setVisibility(GONE);
        } catch (RuntimeException unavailable) {
            release();
            cover.setText("无法显示作品\n长按可管理");
        }
    }

    private void release() {
        inputs.detach(this);
        clearArrival();
        revision++;
        removeCallbacks(start);
        if (guest instanceof HomeEffectWidget effect) effect.close();
        if (guest instanceof HomeCodeWidget program) program.close();
        if (guest != null) removeView(guest);
        guest = null;
        cover.setVisibility(VISIBLE);
    }

    @Override protected void onDetachedFromWindow() {
        active(false);
        super.onDetachedFromWindow();
    }
}
