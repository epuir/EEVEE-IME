package ime.eevee;

import android.app.Activity;
import android.content.Intent;
import android.graphics.Bitmap;
import android.net.Uri;
import android.os.SystemClock;
import android.view.View;
import android.widget.Button;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** A work can offer a canvas, but only this native button can request one image. */
final class CameraAlbum {
    private static final ExecutorService IO=Executors.newSingleThreadExecutor();
    private static final int COPY=6076;
    private final CodeRunActivity ui;
    private final LinearLayout bar;
    private final Button save;
    private final TextView detail;
    private CodeView program;
    private String pending;
    private long deadline;
    private boolean writing;
    private Uri copying;
    private Prompt viewer;
    private int generation;

    CameraAlbum(CodeRunActivity page, LinearLayout host) {
        ui=page;
        bar=ui.row();
        bar.setVisibility(View.GONE);
        bar.setPadding(ui.dp(12),ui.dp(6),ui.dp(12),ui.dp(6));
        LinearLayout link=ui.column();
        TextView title=ui.text("伊布照片",14,ui.CLAY,true);
        title.setCompoundDrawables(null,null,ui.icon(R.drawable.home_next,ui.CLAY,15),null);
        title.setCompoundDrawablePadding(ui.dp(4));
        link.addView(title,-2,-2);
        detail=ui.text("",12,ui.MUTED,false);
        link.addView(detail);
        link.setFilterTouchesWhenObscured(true);
        link.setOnClickListener(v->show());
        link.setMinimumHeight(ui.dp(44));
        ui.flex(bar,link,0);
        save=ui.button("存效果图",ui.ON_ACCENT,ui.CLAY,v->capture());
        save.setFilterTouchesWhenObscured(true);
        bar.addView(save);
        host.addView(bar,-1,-2);
    }

    int indexIn(LinearLayout host) { return host.indexOfChild(bar); }
    boolean picking() { return copying!=null; }

    void offer(CodeView work) {
        if (program==work) return;
        program=work;
        detail.setText("查看原片和效果图");
        bar.setVisibility(View.VISIBLE);
    }

    private void capture() {
        if (program==null || !ui.active(program) || pending!=null || writing) return;
        pending="X"+java.util.UUID.randomUUID()+":";
        deadline=SystemClock.uptimeMillis()+6000;
        save.setEnabled(false);
        save.setText("保存中…");
        bar.postDelayed(timeout,6000);
        program.event('X',pending.substring(1));
    }

    private final Runnable timeout=()->{
        if (pending!=null) finishSave("未收到画面，请重试");
    };

    void receive(CodeView source,String response) {
        if (source!=program || pending==null || !response.startsWith(pending)) return;
        if (!ui.active(source) || SystemClock.uptimeMillis()>deadline) {
            finishSave("保存已取消");
            return;
        }
        int offset=pending.length();
        pending=null;
        bar.removeCallbacks(timeout);
        if (response.length()<=offset+1 || response.length()-offset>CameraFiles.MAX_BASE64) {
            finishSave("画面过大或暂不可用，请调低尺寸后重试");
            return;
        }
        writing=true;
        IO.execute(()->{
            String error=null;
            try { CameraFiles.saveCanvas(ui.getApplicationContext(),response.substring(offset)); }
            catch (IOException | RuntimeException e) { error="保存失败，请检查画面或可用空间"; }
            String result=error;
            ui.runOnUiThread(()->{ if (source==program) finishSave(result); });
        });
    }

    private void finishSave(String error) {
        bar.removeCallbacks(timeout);
        pending=null;
        writing=false;
        save.setEnabled(true);
        save.setText("存效果图");
        if (error!=null) { toast(error); return; }
        detail.setText(CameraFiles.PUBLIC ? "已存到 DCIM/EEVEE" : "已存到伊布，点此另存");
        toast(CameraFiles.PUBLIC ? "效果图已保存 · 点「伊布照片」查看" : "已存入应用，点「伊布照片」另存到手机");
    }

    void clear() {
        bar.removeCallbacks(timeout);
        generation++;
        if (viewer!=null) viewer.dismiss();
        program=null;
        pending=null;
        writing=false;
        save.setEnabled(true);
        save.setText("存效果图");
        bar.setVisibility(View.GONE);
    }

    void show() {
        int request=++generation;
        IO.execute(()->{
            try {
                List<CameraFiles.Photo> photos=CameraFiles.recent(ui.getApplicationContext());
                ui.runOnUiThread(()->{
                    if (generation!=request || ui.isFinishing() || ui.isDestroyed()) return;
                    if (photos.isEmpty()) toast("还没有可查看的伊布照片。保存作品只会保存程序代码。");
                    else display(photos);
                });
            } catch (RuntimeException failed) { ui.runOnUiThread(()->toast("暂时无法读取伊布照片")); }
        });
    }

    private void display(List<CameraFiles.Photo> photos) {
        LinearLayout content=ui.column();
        ImageView image=new ImageView(ui);
        image.setScaleType(ImageView.ScaleType.FIT_CENTER);
        image.setBackgroundColor(ui.WASH);
        content.addView(image,-1,Math.min(ui.dp(340),ui.getResources().getDisplayMetrics().heightPixels*2/5));
        TextView info=ui.text("",13,ui.MUTED,false);
        ui.add(content,info,10);
        LinearLayout buttons=ui.row();
        Button prior=ui.button("上一张",ui.CLAY,ui.WASH,null);
        Button next=ui.button("下一张",ui.CLAY,ui.WASH,null);
        ui.flex(buttons,prior,0);
        ui.flex(buttons,next,8);
        if (photos.size()>1) ui.add(content,buttons,10);
        class Selection {
            int index;
            void show(int i) {
                index=i;
                int request=++generation;
                CameraFiles.Photo item=photos.get(i);
                prior.setEnabled(i>0);
                next.setEnabled(i+1<photos.size());
                prior.setAlpha(i>0?1f:.45f);
                next.setAlpha(i+1<photos.size()?1f:.45f);
                String path=(i+1)+" / "+photos.size()+"   "+(item.name().endsWith(".png")?"效果图":"相机原片")
                        +"\n"+item.directory()+item.name();
                info.setText(path);
                image.setImageDrawable(null);
                IO.execute(()->{
                    Bitmap preview;
                    try { preview=item.preview(ui.getApplicationContext()); }
                    catch (IOException | RuntimeException bad) { preview=null; }
                    Bitmap result=preview;
                    ui.runOnUiThread(()->{
                        if (generation!=request) return;
                        if (result!=null) image.setImageBitmap(result);
                        else info.append("\n预览不可用，请检查原文件");
                    });
                });
            }
        }
        Selection selected=new Selection();
        prior.setOnClickListener(v->selected.show(selected.index-1));
        next.setOnClickListener(v->selected.show(selected.index+1));
        viewer=new Prompt.Builder(ui).setTitle("伊布照片").setView(content)
                .setNegativeButton("关闭",null)
                .setPositiveButton("另存一份",(d,w)->copy(photos.get(selected.index)))
                .setOnDismissListener(d->{ viewer=null;generation++; }).show();
        viewer.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
        selected.show(0);
    }

    private void copy(CameraFiles.Photo photo) {
        copying=photo.uri();
        try {
            ui.startActivityForResult(new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                    .setType(photo.name().endsWith(".png")?"image/png":"image/jpeg")
                    .putExtra(Intent.EXTRA_TITLE,photo.name()),COPY);
        } catch (RuntimeException blocked) { copying=null; toast("无法打开文件选择器"); }
    }

    boolean result(int request,int result,Intent data) {
        if (request!=COPY) return false;
        Uri source=copying;
        copying=null;
        if (result!=Activity.RESULT_OK || data==null || data.getData()==null) return true;
        Uri target=data.getData();
        if (source==null || !"content".equals(target.getScheme()) || source.equals(target)) {
            toast("未另存，请重新选择文件"); return true;
        }
        IO.execute(()->{
            try {
                try (InputStream in=ui.getContentResolver().openInputStream(source);
                     OutputStream out=ui.getContentResolver().openOutputStream(target,"wt")) {
                    if (in==null || out==null) throw new IOException();
                    byte[] buffer=new byte[65536];
                    for (int n;(n=in.read(buffer))!=-1;) out.write(buffer,0,n);
                }
                ui.runOnUiThread(()->toast("已另存到所选位置"));
            } catch (IOException | RuntimeException failed) { ui.runOnUiThread(()->toast("另存失败，请检查所选位置")); }
        });
        return true;
    }

    private void toast(String text) {
        Toast.makeText(ui.getApplicationContext(),text,Toast.LENGTH_SHORT).show();
    }
}
