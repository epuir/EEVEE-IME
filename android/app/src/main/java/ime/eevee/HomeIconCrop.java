package ime.eevee;

import android.app.AlertDialog;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Rect;
import android.graphics.RectF;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.widget.LinearLayout;
import android.widget.SeekBar;
import android.widget.TextView;

import java.util.function.Consumer;

/** In-memory, explicit correction for themes that replace the app's original art completely. */
@android.annotation.SuppressLint("ViewConstructor")
final class HomeIconCrop extends View {
    private final Bitmap image;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final Rect source = new Rect();
    private final RectF bounds = new RectF();
    private final RectF cursor = new RectF();
    private final RectF magnifier = new RectF();
    private float x=.5f, y=.5f;
    private final float density;
    private int percent;

    private HomeIconCrop(Page owner,Bitmap image,int size) {
        super(owner);
        this.image=image;
        density=getResources().getDisplayMetrics().density;
        percent=size;
        setContentDescription("点按或拖动，定位要保留的图标");
        setClickable(true);
    }

    static AlertDialog show(Page ui, String label, Bitmap image,int columns,Consumer<Bitmap> save) {
        LinearLayout body=new LinearLayout(ui);
        body.setOrientation(LinearLayout.VERTICAL);
        body.setPadding(ui.dp(18),0,ui.dp(18),0);
        TextView info=new TextView(ui);
        info.setGravity(Gravity.CENTER);
        info.setText("点图标中心，拖动微调。只保存框内图案，请避开角标和私人信息。");
        info.setTextSize(13);
        body.addView(info,-1,-2);
        HomeIconCrop crop=new HomeIconCrop(ui,image,Math.round(59f/columns));
        int room = ui.getResources().getConfiguration().screenHeightDp;
        body.addView(crop,-1,ui.dp(Math.max(124,Math.min(490,room-270))));
        SeekBar size=new SeekBar(ui);
        size.setMax(26);
        size.setProgress(crop.percent-4);
        size.setContentDescription("图标裁切大小");
        size.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onStartTrackingTouch(SeekBar v) {}
            @Override public void onStopTrackingTouch(SeekBar v) {}
            @Override public void onProgressChanged(SeekBar v,int value,boolean user) {
                crop.percent=value+4;
                crop.invalidate();
            }
        });
        body.addView(size,-1,ui.dp(44));
        AlertDialog dialog = new AlertDialog.Builder(ui).setTitle("校正「"+label+"」")
                .setView(body).setNegativeButton("取消",null)
                .setPositiveButton("使用图标",(d,w) -> {
                    if (crop.source.isEmpty()) return;
                    Bitmap result=Bitmap.createBitmap(160,160,Bitmap.Config.ARGB_8888);
                    new Canvas(result).drawBitmap(image,crop.source,new Rect(0,0,160,160),crop.paint);
                    save.accept(result);
                }).show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
        return dialog;
    }

    @Override protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        int w=image.getWidth(), h=image.getHeight();
        float scale=Math.min((float)getWidth()/w,(float)getHeight()/h);
        float l=(getWidth()-w*scale)*.5f,t=(getHeight()-h*scale)*.5f;
        bounds.set(l,t,l+w*scale,t+h*scale);
        int side=Math.max(1,Math.min(Math.round(w*percent*.01f),Math.min(w,h)));
        int left=Math.max(0,Math.min(w-side,Math.round(x*w-side*.5f)));
        int top=Math.max(0,Math.min(h-side,Math.round(y*h-side*.5f)));
        source.set(left,top,left+side,top+side);
        cursor.set(l+source.left*scale,t+source.top*scale,l+source.right*scale,t+source.bottom*scale);
        paint.setStyle(Paint.Style.FILL);
        paint.setColor(Color.WHITE);
        canvas.drawBitmap(image,null,bounds,paint);
        float s=Math.min(68*density,getHeight()*.32f);
        float start=cursor.centerX()>getWidth()*.5f ? 0 : getWidth()-s;
        float above=cursor.centerY()>getHeight()*.5f ? 0 : getHeight()-s;
        magnifier.set(start,above,start+s,above+s);
        canvas.drawBitmap(image,source,magnifier,paint);
        paint.setStyle(Paint.Style.STROKE);
        paint.setColor(0xff171b29);
        paint.setStrokeWidth(3*density);
        canvas.drawRect(cursor,paint);
        paint.setStrokeWidth(1.5f*density);
        paint.setColor(0xffffdc58);
        canvas.drawRect(cursor,paint);
        canvas.drawRect(magnifier,paint);
    }

    @Override public boolean onTouchEvent(MotionEvent e) {
        if (bounds.isEmpty() || e.getActionMasked()==MotionEvent.ACTION_CANCEL) return false;
        x=Math.max(0,Math.min(1,(e.getX()-bounds.left)/bounds.width()));
        y=Math.max(0,Math.min(1,(e.getY()-bounds.top)/bounds.height()));
        invalidate();
        if (e.getActionMasked()==MotionEvent.ACTION_UP) performClick();
        return true;
    }

    @Override public boolean performClick() { super.performClick(); return true; }
}
