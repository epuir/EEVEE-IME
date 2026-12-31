package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.graphics.Bitmap;
import android.os.SystemClock;
import android.view.TextureView;
import android.widget.FrameLayout;

import java.util.Arrays;
import java.util.concurrent.atomic.AtomicInteger;

/** An explicit debug-only software Vulkan test. No CPU fallback for normal desktop works. */
final class VulkanChecks {
    private FrameLayout host;
    private VulkanBackdrop effect;
    private final float[] data=new float[4];

    static String run(Instrumentation test) {
        return new VulkanChecks().check(test);
    }

    private String check(Instrumentation test) {
        TerminalActivity ui=(TerminalActivity)test.startActivitySync(
                new Intent(test.getTargetContext(),TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            test.runOnMainSync(()->{
                FrameLayout root=new FrameLayout(ui);
                host=new FrameLayout(ui);
                root.addView(host,new FrameLayout.LayoutParams(256,384));
                ui.setContentView(root);
                effect=new VulkanBackdrop(host,()->{},true);
                effect.show(true);
            });
            int first=sample(test,0f,0);
            int second=sample(test,9f,first);
            test.runOnMainSync(()->{
                effect.show(false);
                host.setLayoutParams(new FrameLayout.LayoutParams(300,220));
                effect.show(true);
            });
            sample(test,17f,second);
            test.runOnMainSync(()->{
                effect.close();
                effect=new VulkanBackdrop(host,()->{},true,"return vec3(data.x,uv.y,0.7);");
                effect.show(true);
            });
            int dim=sample(test,0,0);
            data[0]=1;
            sample(test,0,dim);
            test.runOnMainSync(()->{
                effect.close();
                effect=new VulkanBackdrop(host,()->{},true,"while(true){}");
                effect.show(true);
            });
            long deadline=SystemClock.uptimeMillis()+5000;
            AtomicInteger failure=new AtomicInteger();
            while (SystemClock.uptimeMillis()<deadline && failure.get()==0) {
                test.runOnMainSync(()->{
                    if(effect.failed() && !effect.diagnostic().isEmpty()) failure.set(1);
                });
                SystemClock.sleep(50);
            }
            if(failure.get()!=1) throw new AssertionError("invalid pixel code was not rejected");
            return "PASS Vulkan changing pixels, resize, release, uniform delivery and invalid source rejection";
        } finally {
            test.runOnMainSync(()->{
                if (effect!=null) effect.close();
                ui.finish();
            });
        }
    }

    private int sample(Instrumentation test,float time,int previous) {
        long end=SystemClock.uptimeMillis()+12000;
        AtomicInteger hash=new AtomicInteger();
        while (SystemClock.uptimeMillis()<end) {
            test.runOnMainSync(()->{
                if (effect.failed()) { hash.set(-1); return; }
                float p=time==0 ? -1f : .5f;
                effect.frame(time,p,p,.3f,0f,.4f,1f,data);
                if (!effect.ready()) return;
                TextureView tex=(TextureView)host.getChildAt(0);
                if (time>10 && (tex.getWidth()!=300 || tex.getHeight()!=220)) return;
                Bitmap b=tex.getBitmap(24,32);
                if (b==null) return;
                int[] pixels=new int[24*32];
                b.getPixels(pixels,0,24,0,0,24,32);
                b.recycle();
                if (effect.programmable() && Math.abs(((pixels[0]>>16)&255)-data[0]*255)>4) return;
                for (int px:pixels) if (px!=pixels[0] && (px&255)>40) {
                    hash.set(Arrays.hashCode(pixels) & Integer.MAX_VALUE);
                    return;
                }
            });
            int result=hash.get();
            if (result<0) throw new AssertionError("Vulkan initialization/present failed, check EeveeGlass");
            if (result!=0 && result!=previous) return result;
            SystemClock.sleep(60);
        }
        throw new AssertionError("No new Vulkan pixels at t="+time);
    }
}
