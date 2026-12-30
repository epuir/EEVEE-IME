package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.graphics.Bitmap;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.util.UUID;

final class HomeCopyChecks {
    static void run(Context c) throws Exception {
        android.content.pm.ProviderInfo provider = c.getPackageManager().getProviderInfo(
                new ComponentName(c,HomeSource.class),0);
        check(!provider.exported && !provider.grantUriPermissions &&
                provider.processName.equals(c.getPackageName()+":device_bridge"),"private transport");
        check(!c.getPackageManager().getServiceInfo(new ComponentName(c,HomeCopyService.class),0).exported,"private service");
        check(new LauncherAppsStore.PublicIcons(c).load(new ComponentName(c,MainActivity.class))!=null,"launcher art");
        ComponentName expected=new ComponentName("local.home","local.home.Main");
        String window="  mCurrentFocus=Window{1abc u0 local.home/local.home.Main}\n";
        String record="  mFocusedApp=ActivityRecord{00ff u0 local.home/.Main t12}\n";
        check(HomeSource.focused(window+record,expected,0),"alias");
        check(!HomeSource.focused(window,expected,0),"missing app");
        check(!HomeSource.focused(window+record,expected,10),"another user");
        check(!HomeSource.focused(window.replace("local.home/","local.home.other/")+record,expected,0),"overlay");
        check(!HomeSource.focused(window+record.replace(".Main",".Private"),expected,0),"switched");
        check(!HomeSource.focused(window+record+"mCurrentFocus=null\n",expected,0),"ambiguous displays");
        check(HomeSource.target(c,new ComponentName(c,LauncherActivity.class))==null,"own launcher");
        check(HomeSource.target(c,new ComponentName(c,MainActivity.class))==null,"non-launcher");
        String xml="<workspace><autoinstall x=\"0\" y=\"1\"/></workspace>";
        check(xml.equals(HomeSource.exportXml("Result: Bundle[{KEY_LAYOUT=<?xml version=\"1.0\"?>"+xml+", KEY_RESULT=true}]")),"export");
        check(HomeSource.exportXml("KEY_LAYOUT="+xml+", KEY_RESULT=false")==null,"denied");
        check(HomeSource.exportXml("KEY_LAYOUT=<workspace>")==null,"truncated");
        check(HomeSource.gesture(1200,2670,false).equals("input touchscreen swipe 972 1441 228 1441 295"),"left");
        check(HomeSource.gesture(1200,2670,true).equals("input touchscreen swipe 228 1441 972 1441 295"),"right");
        try { HomeSource.gesture(2670,1200,true); throw new AssertionError("landscape"); }
        catch (IOException expectedFailure) { }
        Bitmap icon=Bitmap.createBitmap(24,24,Bitmap.Config.ARGB_8888);
        ByteArrayOutputStream file=new ByteArrayOutputStream();
        icon.compress(Bitmap.CompressFormat.PNG,100,file);
        icon.recycle();
        byte[] raw=file.toByteArray();
        ByteBuffer png=ByteBuffer.allocateDirect(raw.length);
        png.put(raw,0,raw.length-1);
        check(!HomeSource.completePng(png),"truncated PNG");
        png.put(raw[raw.length-1]);
        check(HomeSource.completePng(png),"real PNG");
        HomeLayout direct=HomeLayout.create(HomeStyle.XIAOMI);
        direct.dock[0]=new HomeLayout.Cell("local.one/local.one.Main");
        HomeLayout visual=HomeLayout.create(HomeStyle.PIXEL);
        visual.searchBar=visual.searchTop=visual.themed=true;
        visual.themeId=UUID.randomUUID().toString();
        check(HomeCopyService.merge(null,visual)==visual,"scan fallback");
        check(HomeCopyService.merge(direct,visual)==direct && direct.dock[0]!=null && direct.searchTop &&
                direct.themed && direct.themeId.equals(visual.themeId),"direct positions win");
    }
    private static void check(boolean ok,String reason) {
        if (!ok) throw new AssertionError("HOME import: "+reason);
    }
}
