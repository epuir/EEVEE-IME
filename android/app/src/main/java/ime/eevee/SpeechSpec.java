package ime.eevee;

import org.json.JSONObject;
import java.io.IOException;
import java.util.regex.Pattern;

/** Shared validation for the WebView runtime, native reader and isolated automation VM. */
final class SpeechSpec {
    static final int EXAMPLE=26, CLOCK=27, VOICES=174, LIMIT=16000;
    private static final Pattern INTENT=Pattern.compile("(?i)语音合成|合成语音|语音(?:播报|提醒|反馈|报时|朗读|讲解|旁白|提示)|听书|有声书|有声小说|朗读|念出|读给我听|读出来|播报|报时|(?:文字|文本|消息)转(?:声音|语音)|配音|开口说话|说一句|(?:伊布|桌宠|角色).{0,12}(?:说话|说早安|打招呼)|\\btts\\b|ee\\.(?:speak|speech)");
    private static final Pattern API=Pattern.compile("\\bee\\s*\\.\\s*(?:speech|speak)\\b|\\.\\s*call\\(\\s*['\"]speech['\"]");
    static boolean uses(String source){return source!=null && API.matcher(source).find();}
    static boolean foreground(String source){
        if(!uses(source))return false;
        if(!AutomationSpec.marked(source))return true;
        try{return uses(source.replace(AutomationSpec.parse(source).body,""));}
        catch(IOException e){return false;}
    }
    static boolean requested(String text){return text!=null && text.length()<=1800 && INTENT.matcher(text).find();}

    final String text;
    final int voice;
    final float speed, pitch, volume;
    final boolean append;
    SpeechSpec(Object value,Object options,boolean background) throws IOException {
        int max=background?120:LIMIT;
        if(!(value instanceof String input)||input.length()>max||input.trim().isEmpty())
            throw new IOException("请输入 1 到 "+max+" 个字符");
        if(!(options instanceof JSONObject o))throw new IOException("请传入语音参数对象");
        for(var keys=o.keys();keys.hasNext();) switch(keys.next()){
            case "voice","speed","pitch","volume","queue" -> {}
            default -> throw new IOException("不支持此语音参数");
        }
        text=input;
        double id=number(o,"voice",20,0,VOICES-1);
        if(id!=Math.floor(id)) throw new IOException("音色编号应为整数");
        voice=(int)id;
        speed=(float)number(o,"speed",1,.6,2);
        pitch=(float)number(o,"pitch",1,.75,1.35);
        volume=(float)number(o,"volume",1,0,1);
        String mode=o.optString("queue","replace");
        if(!mode.equals("replace") && !mode.equals("append"))throw new IOException("队列模式应为 replace 或 append");
        append=mode.equals("append");
    }
    private static double number(JSONObject o,String key,double value,double low,double high)throws IOException{
        if(!o.has(key))return value;
        if(o.opt(key) instanceof Number n && n.doubleValue()>=low && n.doubleValue()<=high)return n.doubleValue();
        throw new IOException("请将 "+key+" 设为 "+low+" 到 "+high+" 的数值");
    }

    // Split before synthesis. Keep UTF-16 positions aligned with JS; prefer a complete clause.
    static int end(String text,int start){
        int cap=Math.min(text.length(),start+36), boundary=cap;
        for(int i=start;i<cap;i++){
            char c=text.charAt(i);
            if("。！？!?；\n".indexOf(c)>=0 && i-start>=5)return i+1;
            if("，、,：\t ".indexOf(c)>=0 && i-start>=13)boundary=i+1;
        }
        if(cap==text.length())return cap;
        if(boundary==cap && Character.isHighSurrogate(text.charAt(cap-1)))return cap-1;
        return boundary;
    }

    static String api(String request,String source){
        if(!requested(request)&&!uses(source)&&!AutomationGuide.requested(request)&&!AutomationSpec.marked(source))return "";
        return """
                伊布内置普通话离线语音合成，无需录音、联网或系统 TTS。朗读时使用真实文字，绝不以提示音代替。仅在需求涉及说话时使用。
                前台界面、悬浮窗、桌面或小组件可 await ee.speech.speak('你好',{voice:20,speed:1,pitch:1,volume:1,queue:'replace'})，简写 ee.speak。返回排队状态，非播放完成。参数均可省略，voice 为整数 0..173，speed 0.6..2，pitch 0.75..1.35，volume 0..1，queue 可选 append 顺序追加或 replace 替换本窗口。每次 1..16000 字，最多排 6 条。
                await ee.speech.pause()、resume()、stop()、status()；ee.speech.on(s=>{}) 接收 {state,id,position,length,queued,error,voices,language,offline}，state 为 idle/queued/preparing/playing/paused/finished/stopped/error，position 为已读字符位置。捕获拒绝并提示在「声音」中开启，ee.sound.enabled 为发声状态。离开界面自动停止。禁止加载即出声、逐帧调用或朗读隐私。需要口述或语音互动，在主窗口真实点击后通过 await ee.runtime.call('dictate') 让用户确认本次离线听写，取得文字再执行已授权的操作，不后台监听。前台主窗口用户点击时用 await ee.runtime.call('readText') 读 UTF-8 文件，最多 64000 字节。
                后台自动化脚本必须在 data-actions 声明 speak，只能同步 ee.speak('当前电量为'+event.battery+'%',{voice:10})，参数同上，每次事件一个短句不超过 120 字，间隔至少 3 秒。用 if 和 state 避免重复播报。前台不重复播放。不能用浏览器 speechSynthesis。
                """;
    }
}
