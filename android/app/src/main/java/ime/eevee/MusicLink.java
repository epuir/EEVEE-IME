package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.media.MediaMetadata;
import android.media.session.MediaController;
import android.media.session.MediaSessionManager;
import android.media.session.PlaybackState;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.List;
import java.util.function.Consumer;

/** Follows the active media session. No audio data or artwork leaves the system player. */
final class MusicLink {
    private final Handler main=new Handler(Looper.getMainLooper());
    private final MediaSessionManager service;
    private final ComponentName access;
    private final Consumer<JSONObject> changes;
    private boolean listening;
    private MediaController controller;
    private long lastControl;
    private final MediaController.Callback callback=new MediaController.Callback() {
        @Override public void onPlaybackStateChanged(PlaybackState state) { schedule(); }
        @Override public void onMetadataChanged(MediaMetadata metadata) { schedule(); }
        @Override public void onSessionDestroyed() { schedule(); }
    };
    private final MediaSessionManager.OnActiveSessionsChangedListener sessions=list->schedule();
    private final Runnable refresh=this::refresh;
    private void refresh() {
        if (!listening) return;
        try {
            select(service.getActiveSessions(access));
            JSONObject current=state();
            changes.accept(current);
            if (listening && current.optBoolean("playing")) main.postDelayed(refresh,1000);
        } catch (RuntimeException | JSONException denied) {
            stop();
            changes.accept(DeviceHub.state("disconnected"));
        }
    }

    MusicLink(Context app,Consumer<JSONObject> changes) {
        service=app.getSystemService(MediaSessionManager.class);
        access=new ComponentName(app,HomeBadges.class);
        this.changes=changes;
    }
    private void schedule() {
        if (!listening) return;
        main.removeCallbacks(refresh);
        main.postDelayed(refresh,50);
    }
    void start() {
        if (listening || service==null) return;
        try {
            service.addOnActiveSessionsChangedListener(sessions,access,main);
            listening=true;
            select(service.getActiveSessions(access));
            schedule();
        } catch (RuntimeException denied) { stop(); }
    }
    void stop() {
        if (listening) try { service.removeOnActiveSessionsChangedListener(sessions); } catch (RuntimeException ignored) {}
        listening=false;
        drop();
        main.removeCallbacksAndMessages(null);
    }
    private void drop() {
        if (controller!=null) try { controller.unregisterCallback(callback); } catch (RuntimeException ignored) {}
        controller=null;
    }
    private void select(List<MediaController> all) {
        MediaController candidate=null;
        for (MediaController item:all) {
            if (candidate==null) candidate=item;
            PlaybackState state=item.getPlaybackState();
            if (state!=null && state.getState()==PlaybackState.STATE_PLAYING) { candidate=item;break; }
        }
        if (candidate!=null && controller!=null && controller.getSessionToken().equals(candidate.getSessionToken())) return;
        drop();
        controller=candidate;
        if (controller!=null) controller.registerCallback(callback,main);
    }
    private static String label(MediaMetadata data,String key) {
        if (data==null) return "";
        String text=data.getString(key);
        return text==null?"":text.substring(0,Math.min(180,text.length()));
    }
    static long position(PlaybackState state,long duration,long now) {
        if (state==null) return 0;
        long pos=Math.max(0,state.getPosition());
        if (state.getState()==PlaybackState.STATE_PLAYING && state.getLastPositionUpdateTime()>0)
            pos+=Math.round(Math.max(0,now-state.getLastPositionUpdateTime())*(double)state.getPlaybackSpeed());
        return Math.max(0,duration>0?Math.min(duration,pos):pos);
    }
    JSONObject state() throws JSONException {
        JSONObject data=DeviceHub.state("change").put("connected",listening).put("available",controller!=null);
        if (controller==null) return data.put("playing",false);
        MediaMetadata info=controller.getMetadata();
        PlaybackState state=controller.getPlaybackState();
        long duration=info==null?0:Math.max(0,info.getLong(MediaMetadata.METADATA_KEY_DURATION));
        String title=label(info,MediaMetadata.METADATA_KEY_TITLE);
        return data.put("playing",state!=null && state.getState()==PlaybackState.STATE_PLAYING)
                .put("title",title.isEmpty()?label(info,MediaMetadata.METADATA_KEY_DISPLAY_TITLE):title)
                .put("artist",label(info,MediaMetadata.METADATA_KEY_ARTIST)).put("duration",duration)
                .put("position",position(state,duration,SystemClock.elapsedRealtime()));
    }
    void control(String action,long pos) throws IOException {
        if (!listening || controller==null) throw new IOException("请先打开支持系统媒体控制的播放器");
        long now=SystemClock.elapsedRealtime();
        if (now-lastControl<500) throw new IOException("控制太频繁，请稍后重试");
        MediaController.TransportControls keys=controller.getTransportControls();
        PlaybackState state=controller.getPlaybackState();
        long actions=state==null?0:state.getActions();
        long flag=switch(action) {
            case "play" -> PlaybackState.ACTION_PLAY|PlaybackState.ACTION_PLAY_PAUSE;
            case "pause" -> PlaybackState.ACTION_PAUSE|PlaybackState.ACTION_PLAY_PAUSE;
            case "next" -> PlaybackState.ACTION_SKIP_TO_NEXT;
            case "previous" -> PlaybackState.ACTION_SKIP_TO_PREVIOUS;
            case "seek" -> PlaybackState.ACTION_SEEK_TO;
            default -> 0;
        };
        if ((actions&flag)==0) throw new IOException("当前播放器不支持此操作");
        lastControl=now;
        switch (action) {
            case "play" -> keys.play();
            case "pause" -> keys.pause();
            case "next" -> keys.skipToNext();
            case "previous" -> keys.skipToPrevious();
            case "seek" -> { if (pos<0) throw new IOException("请传入毫秒位置"); keys.seekTo(pos); }
        }
        schedule();
    }
}
