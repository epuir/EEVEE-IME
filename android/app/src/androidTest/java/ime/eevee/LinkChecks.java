package ime.eevee;

import android.content.Context;
import android.media.session.PlaybackState;
import org.json.JSONArray;
import org.json.JSONObject;

final class LinkChecks {
    private static void check(boolean value,String why) { if (!value) throw new AssertionError(why); }
    /** Opt-in test for a disposable device with listener access already enabled. No playback. */
    static void player(android.app.Instrumentation test) throws Exception {
        Context context=test.getTargetContext();
        android.media.session.MediaSession session=new android.media.session.MediaSession(context,"EEVEE test");
        var next=new java.util.concurrent.CountDownLatch(1);
        var observed=new java.util.concurrent.CountDownLatch(1);
        MusicLink link=new MusicLink(context,state->{
            if ("test-track".equals(state.optString("title")) && state.optBoolean("playing")
                    && state.optLong("duration")==60000 && state.optBoolean("connected")) observed.countDown();
        });
        var failure=new java.util.concurrent.atomic.AtomicReference<Exception>();
        try {
            test.runOnMainSync(()->{
                session.setCallback(new android.media.session.MediaSession.Callback(){
                    @Override public void onSkipToNext() { next.countDown(); }
                });
                session.setPlaybackState(new PlaybackState.Builder().setState(PlaybackState.STATE_PLAYING,1000,1)
                        .setActions(PlaybackState.ACTION_SKIP_TO_NEXT).build());
                session.setMetadata(new android.media.MediaMetadata.Builder()
                        .putString(android.media.MediaMetadata.METADATA_KEY_TITLE,"test-track")
                        .putLong(android.media.MediaMetadata.METADATA_KEY_DURATION,60000).build());
                session.setActive(true);
                link.start();
            });
            check(observed.await(5,java.util.concurrent.TimeUnit.SECONDS),"media metadata");
            test.runOnMainSync(()->{
                try {
                    try { link.control("seek",100); failure.set(new Exception("unsupported command")); }
                    catch(java.io.IOException expected) { }
                    link.control("next",0);
                } catch(Exception failed) { failure.set(failed); }
            });
            if (failure.get()!=null) throw failure.get();
            check(next.await(3,java.util.concurrent.TimeUnit.SECONDS),"media command");
        } finally {
            test.runOnMainSync(()->{link.stop();session.release();});
        }
        check(!link.state().getBoolean("connected"),"release player");
    }

    // Use a new work and synthetic package names. Never read any real notification content.
    static void signals(android.app.Instrumentation test) throws Exception {
        Context context=test.getTargetContext();
        String html="""
                <!doctype html><html><head><meta name="eevee-runtime" content="1"><title>Link check</title></head>
                <body><script>
                const r=ee.runtime;
                r.onDevice('notifications',n=>{
                  if(n.event==='posted'||n.event==='removed')ee.set('last',n);
                });
                r.call('notifications',{action:'connect'}).then(s=>ee.set('connected',s.connected));
                r.call('media',{action:'connect'}).then(()=>ee.set('leak',true),()=>ee.set('denied',true));
                r.onDevice('devices',async s=>{
                  if(s.event==='disconnected')ee.set('after',await r.call('notifications',{action:'status'}));
                });
                </script></body></html>
                """;
        String id=CodeBook.create(context,html);
        var ui=(TerminalActivity)test.startActivitySync(new android.content.Intent(context,TerminalActivity.class)
                .addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK));
        var error=new java.util.concurrent.atomic.AtomicReference<String>();
        var host=new java.util.concurrent.atomic.AtomicReference<CodeView>();
        try {
            var grants=new java.util.HashSet<String>();
            grants.add("notifications"); grants.add("app:mock.allowed");
            context.getSharedPreferences("work_links",Context.MODE_PRIVATE).edit().putStringSet(id,grants).apply();
            test.runOnMainSync(()->{
                CodeView view=new CodeView(ui,error::set,ignored->{});
                host.set(view);
                ui.setContentView(view);
                view.work(id);view.load(CodeBook.load(context,id),"{}");
            });
            JSONObject start=waitFor(context,id,"denied",error);
            if (!start.has("connected")) start=waitFor(context,id,"connected",error);
            check(start.getBoolean("connected") && !start.has("leak"),"separate grants");
            test.runOnMainSync(()->ScenePorts.notice("mock.other",true));
            android.os.SystemClock.sleep(300);
            check(!new JSONObject(CodeBook.data(context,id)).has("last"),"unselected application");
            test.runOnMainSync(()->ScenePorts.notice("mock.allowed",true));
            JSONObject event=waitFor(context,id,"last",error).getJSONObject("last");
            check(event.length()==2 && event.getString("event").equals("posted")
                    && event.getString("package").equals("mock.allowed"),"only allowed package and event");
            test.runOnMainSync(()->host.get().disconnectLinks());
            JSONObject after=waitFor(context,id,"after",error).getJSONObject("after");
            check(!after.getBoolean("authorized") && !after.getBoolean("connected"),"grant cleared");
            test.runOnMainSync(()->ScenePorts.notice("mock.allowed",false));
            android.os.SystemClock.sleep(300);
            check(new JSONObject(CodeBook.data(context,id)).getJSONObject("last").getString("event").equals("posted"),
                    "no delivery after disconnect");
        } finally {
            test.runOnMainSync(()->{
                if (host.get()!=null) host.get().close();
                ui.finish();
                CodeBook.delete(context,id);
            });
        }
    }

    private static JSONObject waitFor(Context context,String id,String key,
                                       java.util.concurrent.atomic.AtomicReference<String> error) throws Exception {
        long end=android.os.SystemClock.uptimeMillis()+8000;
        while (android.os.SystemClock.uptimeMillis()<end && error.get()==null) {
            JSONObject current=new JSONObject(CodeBook.data(context,id));
            if (current.has(key)) return current;
            android.os.SystemClock.sleep(40);
        }
        throw new AssertionError("link event "+key+" / "+error.get()+" / "+CodeBook.data(context,id));
    }

    static void run(Context c) throws Exception {
        for (String command:new String[]{"让桌面收到微信通知时发光","做一个 NFC 标签信息页","接入 USB 数据设备",
                "按低音节奏振动","连接蓝牙灯带","用 MIDI 键盘弹奏","帮我整理文件夹","读取日历做日程提醒","桌面下一首切歌按钮"}) {
            TerminalRoute route=TerminalRoute.pick(command,true);
            check(route.kind==TerminalRoute.Kind.CAMERA_CODE && TerminalPlanner.direct(route,command)==TerminalPlanner.Target.RUNTIME,
                    "Device route: "+command+" got "+route.kind);
        }
        check(CodeBook.example(c,"links").contains("r.onDevice") && "links".equals(CodeBook.EXAMPLES[DeviceGuide.DEMO]),"device demo");
        check(CodeBook.prompt(c,"连接蓝牙并监听通知","").contains("r.onDevice"),"device prompt");
        JSONArray nonApp=new JSONArray();
        DeviceHub.describe(c,false,nonApp);
        check(!nonApp.toString().contains("directory") && !nonApp.toString().contains("ble"),"host capability isolation");
        check(ScenePorts.snapshot(c,"test").has("charging"),"system snapshot");
        check(ScenePorts.pattern(new JSONObject("{timings:[30,80,40],amplitudes:[70,0,200]}")).duration()==150,"waveform");
        for(String invalid:new String[]{"{ms:0}","{ms:501}","{strength:256}","{timings:[1],amplitudes:[]}",
                "{timings:[500,5,500],amplitudes:[99,0,99]}"}) {
            try { ScenePorts.pattern(new JSONObject(invalid));throw new AssertionError("unbounded haptics"); }
            catch(java.io.IOException expected) { }
        }
        PlaybackState state=new PlaybackState.Builder().setState(PlaybackState.STATE_PLAYING,2000,1.5f,1000).build();
        check(MusicLink.position(state,5000,2000)==3500 && MusicLink.position(state,5000,8000)==5000,"transport");
    }
}
