package ime.eevee;

import android.content.Context;
import android.media.AudioAttributes;
import android.media.AudioFocusRequest;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioTrack;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;

import com.k2fsa.sherpa.onnx.GeneratedAudio;
import com.k2fsa.sherpa.onnx.OfflineTts;
import com.k2fsa.sherpa.onnx.OfflineTtsConfig;
import com.k2fsa.sherpa.onnx.OfflineTtsModelConfig;
import com.k2fsa.sherpa.onnx.OfflineTtsVitsModelConfig;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.ArrayDeque;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.function.Consumer;

/** Main-thread, sentence-fair queue. Only the synthesis thread touches the native model.
 * A session belongs to exactly one visible host or authorized automation, never a JS-supplied id.
 */
final class SpeechEngine {
    private static final Handler main=new Handler(Looper.getMainLooper());
    private static final ExecutorService worker=Executors.newSingleThreadExecutor(r->new Thread(r,"eevee-speech"));
    private static final ArrayDeque<Session> ready=new ArrayDeque<>();
    private static final AudioAttributes attrs=new AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_SPEECH).build();
    private static OfflineTts engine;
    private static final Runnable unload=()->worker.execute(()->{
        if(engine!=null){engine.release();engine=null;}
    });
    private static Session active;
    private static AudioTrack track;
    private static AudioFocusRequest focus;
    private static long deadline;
    private static int serial,focusToken;

    private static final class Line {
        final int id=++serial;
        final SpeechSpec request;
        int start,head;
        boolean audible;
        Part part;
        Line(SpeechSpec request){this.request=request;}
    }
    private static final class Part {
        final int start,end;
        volatile boolean cancelled;
        Part next;
        short[] samples;
        int rate;
        boolean done,failed;
        Part(Line line,int start){
            this.start=start;
            this.end=SpeechSpec.end(line.request.text,start);
        }
        void cancel(){
            cancelled=true;
            if(next!=null)next.cancel();
        }
    }

    static final class Session implements AutoCloseable {
        private final Context app;
        private Consumer<JSONObject> callback;
        private final ArrayDeque<Line> lines=new ArrayDeque<>();
        private String state="idle",error="";
        private int id,position,length;
        private boolean closed,paused;
        Session(Context context,Consumer<JSONObject> callback){
            app=context.getApplicationContext();
            this.callback=callback;
        }
        JSONObject status(){
            try{return new JSONObject().put("state",state).put("id",id).put("position",position)
                    .put("length",length).put("queued",lines.size()).put("error",error)
                    .put("voices",SpeechSpec.VOICES).put("language","zh-CN").put("offline",true);}
            catch(JSONException impossible){throw new AssertionError(impossible);}
        }
        private void signal(String value){
            state=value;
            Line line=lines.peek();
            if(line!=null && !state.equals("finished")){
                id=line.id;length=line.request.text.length();position=line.start;
                Part p=line.part;
                if(p!=null && p.samples!=null && p.samples.length>0)
                    position+=(int)((long)(p.end-p.start)*line.head/p.samples.length);
            }
            if(callback!=null){
                JSONObject snapshot=status();
                main.post(()->{if(!closed)callback.accept(snapshot);});
            }
        }
        JSONObject speak(SpeechSpec request)throws IOException{
            if(closed)throw new IOException("朗读窗口已关闭");
            if(SynthBus.level(app)<=0)throw new IOException("请先打开伊布合成器总音量");
            if(request.append && lines.size()>=6)throw new IOException("本窗口朗读队列已满");
            if(!request.append)clear();
            error="";
            lines.add(new Line(request));
            signal(paused?"paused":active==this?state:"queued");
            schedule();
            return status();
        }
        private void schedule(){
            if(!closed && !paused && !lines.isEmpty() && this!=active && !ready.contains(this))ready.add(this);
            pump();
        }
        void pause(){
            if(paused || lines.isEmpty())return;
            paused=true;
            ready.remove(this);
            if(active==this){
                if(track!=null)lines.getFirst().head=track.getPlaybackHeadPosition();
                detach();
            }
            signal("paused");
            pump();
        }
        void resume(){
            if(paused){paused=false;signal("queued");schedule();}
        }
        private void clear(){
            ready.remove(this);
            if(active==this)detach();
            for(Line line:lines)if(line.part!=null)line.part.cancel();
            lines.clear();paused=false;
        }
        void stop(){
            if(lines.isEmpty())return;
            clear();error="";signal("stopped");pump();
        }
        private void fail(String why){
            clear();error=why;signal("error");pump();
        }
        @Override public void close(){
            closed=true;callback=null;clear();pump();
        }
    }

    static void updateLevel(Context c){
        if(SynthBus.level(c)<=0){
            while(!ready.isEmpty())ready.getFirst().stop();
            if(active!=null)active.stop();
        }else if(track!=null)volume();
    }

    private static void pump(){
        if(active!=null)return;
        main.removeCallbacks(unload);
        active=ready.poll();
        if(active==null){main.postDelayed(unload,60000);return;}
        if(SynthBus.level(active.app)<=0){active.stop();return;}
        Line line=active.lines.getFirst();
        active.signal("preparing");
        if(line.part==null)line.part=prepare(active.app,line,line.start);
        if(line.part.done)play(line.part);
    }

    // Only one part of look-ahead per playing session. No work queues containing whole books.
    private static Part prepare(Context app,Line line,int start){
        Part p=new Part(line,start);
        worker.execute(()->{
            if(p.cancelled)return;
            try{
                short[] samples=render(app,line.request,p);
                if(p.cancelled)return;
                p.samples=samples;
            }catch(RuntimeException | LinkageError failed){p.failed=true;}
            main.post(()->{
                if(p.cancelled)return;
                p.done=true;
                if(active!=null && active.lines.getFirst().part==p)play(p);
            });
        });
        return p;
    }

    private static void play(Part p){
        if(p.failed){active.fail("离线语音合成失败，请换一段中文重试");return;}
        if(p.samples.length==0){main.post(check);return;}
        Line line=active.lines.getFirst();
        if(line.head>=p.samples.length){main.post(check);return;}
        try{
            Session owner=active;
            if(focus==null){
                int token=++focusToken;
                AudioManager manager=owner.app.getSystemService(AudioManager.class);
                focus=new AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK)
                        .setAudioAttributes(attrs).setWillPauseWhenDucked(true)
                        .setOnAudioFocusChangeListener(loss->{
                            if(loss<0 && active==owner && focusToken==token)owner.stop();
                        },main).build();
                if(manager.requestAudioFocus(focus)!=AudioManager.AUDIOFOCUS_REQUEST_GRANTED){
                    owner.fail("当前无法播放语音，请在通话或其他音频结束后重试");return;
                }
            }
            track=new AudioTrack.Builder().setAudioAttributes(attrs)
                    .setAudioFormat(new AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                        .setSampleRate(p.rate).setChannelMask(AudioFormat.CHANNEL_OUT_MONO).build())
                    .setTransferMode(AudioTrack.MODE_STATIC).setBufferSizeInBytes(p.samples.length*2).build();
            if(track.write(p.samples,0,p.samples.length)!=p.samples.length ||
                    track.setPlaybackRate(p.rate)!=AudioTrack.SUCCESS ||
                    line.head>0 && track.setPlaybackHeadPosition(line.head)!=AudioTrack.SUCCESS)
                throw new IllegalStateException();
            volume();
            track.play();
            line.audible=true;
            deadline=SystemClock.elapsedRealtime()+3000L+1000L*p.samples.length/p.rate;
            owner.signal("playing");
            main.postDelayed(check,75);
            if(p.next==null && p.end<line.request.text.length())p.next=prepare(owner.app,line,p.end);
        }catch(RuntimeException unavailable){active.fail("无法播放语音，请检查媒体输出");}
    }

    private static void volume(){
        track.setVolume(Math.min(1,SynthBus.level(active.app)/100f)*active.lines.getFirst().request.volume);
    }
    private static final Runnable check=SpeechEngine::progress;
    private static void progress(){
        Session owner=active;
        Line line=owner.lines.getFirst();
        Part p=line.part;
        if(track!=null){
            int before=owner.position;
            line.head=track.getPlaybackHeadPosition();
            if(line.head<p.samples.length){
                if(SystemClock.elapsedRealtime()>deadline){owner.fail("语音播放已中断");return;}
                if(line.start+(long)(p.end-p.start)*line.head/p.samples.length>before)owner.signal("playing");
                main.postDelayed(check,75);return;
            }
        }
        // Keep music ducked across adjacent sentences instead of pumping volume at every pause.
        detach(ready.isEmpty() && p.end<line.request.text.length());
        line.head=0;line.start=p.end;line.part=p.next;
        if(line.start==line.request.text.length()){
            if(!line.audible){owner.fail("没有可朗读的中文或数字");return;}
            owner.position=owner.length;
            owner.lines.remove();
            owner.signal("finished");
        }
        if(!owner.lines.isEmpty())owner.signal("queued");
        owner.schedule();
    }

    private static void detach(){detach(false);}
    private static void detach(boolean keepFocus){
        main.removeCallbacks(check);
        if(track!=null){track.release();track=null;}
        if(!keepFocus && focus!=null){
            ++focusToken;
            active.app.getSystemService(AudioManager.class).abandonAudioFocusRequest(focus);
            focus=null;
        }
        active=null;
    }

    static String normalize(String input){
        String text=java.text.Normalizer.normalize(input,java.text.Normalizer.Form.NFKC)
                .replaceAll("(?i)eevee","伊布").replaceAll("(?i)wi-?fi","无线网")
                .replaceAll("(?i)(?<![a-z])AI(?![a-z])","人工智能").replaceAll("([0-9]{1,6}(?:\\.[0-9]{1,4})?)%","百分之$1")
                .replaceAll("[^\\u4e00-\\u9fa5\\d，。！？、,.!?:;\\- ]"," ")
                .replaceAll("[ \\t]+"," ").trim();
        if(text.length()>160)throw new IllegalArgumentException();
        if(!text.matches(".*[\\u4e00-\\u9fa50-9].*"))return "";
        // Bound numeral expansion for untrusted, repeated digits.
        if(text.matches(".*[0-9]{9,}.*")){
            StringBuilder raw=new StringBuilder();
            for(char c:text.toCharArray())raw.append(c>='0'&&c<='9'?"零一二三四五六七八九".charAt(c-'0'):c);
            text=raw.toString();
        }
        return text;
    }

    private static short[] render(Context app,SpeechSpec v,Part part){
        String text=normalize(v.text.substring(part.start,part.end));
        if(text.isEmpty())return new short[0];
        if(engine==null){
            OfflineTtsVitsModelConfig model=new OfflineTtsVitsModelConfig();
            model.setModel("tts/model.onnx");model.setLexicon("tts/lexicon.txt");model.setTokens("tts/tokens.txt");
            OfflineTtsModelConfig config=new OfflineTtsModelConfig();
            config.setVits(model);config.setNumThreads(2);config.setProvider("cpu");config.setDebug(false);
            OfflineTtsConfig tts=new OfflineTtsConfig();
            tts.setModel(config);tts.setMaxNumSentences(1);
            tts.setRuleFsts("tts/phone.fst,tts/date.fst,tts/number.fst");
            engine=new OfflineTts(app.getAssets(),tts);
        }
        if(part.cancelled)return new short[0];
        GeneratedAudio audio=engine.generate(text,v.voice,v.speed/v.pitch);
        part.rate=Math.round(audio.getSampleRate()*v.pitch);
        float[] pcm=audio.getSamples();
        if(pcm.length>audio.getSampleRate()*60)throw new IllegalArgumentException();
        // Peak normalize softly recorded speakers before applying the host's volume.
        float peak=.08f;
        for(float value:pcm)peak=Math.max(peak,Math.abs(value));
        short[] out=new short[pcm.length];
        for(int i=0;i<pcm.length;i++)out[i]=(short)(pcm[i]*28000/peak);
        return out;
    }
}
