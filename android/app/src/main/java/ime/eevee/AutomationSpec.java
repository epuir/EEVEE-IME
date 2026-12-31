package ime.eevee;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.IOException;
import java.util.Arrays;
import java.util.LinkedHashSet;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** One immutable program per saved revision. Only this non-browser script runs in the worker. */
final class AutomationSpec {
    static final int FOCUS=24, POWER=25;
    static final String TYPE="application/eevee-automation";
    private static final Pattern TAG=Pattern.compile("(?is)<script\\s+([^>]{1,1024})>(.*?)</script\\s*>");
    private static String attr(String fields,String name) {
        Matcher m=Pattern.compile("(?i)(?:^|\\s)"+name+"\\s*=\\s*(['\"])(.*?)\\1").matcher(fields);
        return m.find()?m.group(2).trim():"";
    }
    private static final String EVENTS="start manual tile message interval minute power battery screen network wifi shake light";
    private static final String ACTIONS="notify vibrate tile emit brightness volume dnd media filter effect speak";
    private static final String[] LABELS={"开启","手动运行","磁贴点击","作品消息","循环","每分钟","插拔电源","电量变化",
            "亮屏、熄屏或解锁","网络变化","Wi-Fi 名称","摇动","环境光","发送通知","短振动","磁贴状态","同步作品",
            "屏幕亮度","媒体音量","伊布勿扰规则","系统播放器","暂停或继续当前滤镜","暂停或继续当前特效","离线语音播报"};
    final String body;
    final Set<String> events,actions;
    final int seconds;
    static boolean marked(String source) {
        return source!=null && source.contains(TYPE);
    }
    static boolean hasTile(String source) {
        if (!marked(source)) return false;
        try { return parse(source).events.contains("tile"); } catch (IOException invalid) { return false; }
    }
    static AutomationSpec parse(String source) throws IOException {
        if (!marked(source)) throw new IOException("没有自动化代码");
        Matcher m=TAG.matcher(source);
        AutomationSpec rule=null;
        while (m.find()) if (TYPE.equals(attr(m.group(1),"type"))) {
            if (rule!=null) throw new IOException("请将多个触发条件写在同一段自动化代码内");
            rule=new AutomationSpec(m.group(1),m.group(2).trim());
        }
        if (rule==null) throw new IOException("请检查自动化 script 标签及引号");
        return rule;
    }
    private static Set<String> parseList(String value,String allowed,String name) throws IOException {
        Set<String> fields=new LinkedHashSet<>();
        if (!value.isEmpty()) for (String field:value.split("[,\\s]+")) {
            if (!Arrays.asList(allowed.split(" ")).contains(field)) throw new IOException("未知"+name+" "+field);
            fields.add(field);
        }
        return fields;
    }
    private AutomationSpec(String attrs,String script) throws IOException {
        if (script.isEmpty() || script.length()>32768) throw new IOException("自动化代码应为 1 至 32768 字符");
        body=script;
        events=parseList(attr(attrs,"data-events"),EVENTS,"触发条件");
        actions=parseList(attr(attrs,"data-actions"),ACTIONS,"动作");
        if (events.isEmpty()) throw new IOException("请在 data-events 中声明触发条件");
        if (events.contains("interval")) {
            try { seconds=Integer.parseInt(attr(attrs,"data-interval")); }
            catch (NumberFormatException e) { throw new IOException("请用 data-interval 指定循环秒数"); }
            if (seconds<10 || seconds>86400) throw new IOException("循环间隔应为 10 至 86400 秒");
        } else seconds=0;
    }
    String names(boolean trigger) {
        var labels=new java.util.ArrayList<String>();
        var keys=Arrays.asList((EVENTS+" "+ACTIONS).split(" "));
        for (String key:trigger?events:actions) {
            int index=trigger ? keys.indexOf(key) : keys.lastIndexOf(key);
            labels.add(key.equals("interval")?"每 "+seconds+" 秒":LABELS[index]);
        }
        return labels.isEmpty()?"仅更新本作数据":String.join("、",labels);
    }
    boolean adjusts() {
        return actions.contains("brightness") || actions.contains("volume") || actions.contains("dnd");
    }

    // Each event gets an independent JS context. Treat its entire result as untrusted data.
    String program(JSONObject event,JSONObject state) {
        return """
                (function(event,state) {
                'use strict';
                const calls=[];
                const act=(name,...args)=>{if(calls.length>=12)throw Error('单次最多 12 个动作');calls.push([name,...args])};
                const ee=Object.freeze({
                  notify:text=>act('notify',text), vibrate:(ms=70)=>act('vibrate',ms),
                  tile:(active,text='')=>act('tile',active,text), emit:value=>act('emit',value),
                  brightness:percent=>act('brightness',percent), volume:percent=>act('volume',percent),
                  dnd:enabled=>act('dnd',enabled), media:op=>act('media',op),
                  filter:enabled=>act('filter',enabled), effect:enabled=>act('effect',enabled),
                  speak:(text,options={})=>act('speak',text,options),
                  restore:key=>act('restore',key)
                });
                (function(){
                """+body+"\n"+"""
                })();
                return JSON.stringify({state,calls})
                })(JSON.parse(
                """+JSONObject.quote(event.toString())+"),JSON.parse("+JSONObject.quote(state.toString())+"))";
    }

    private static boolean intRange(Object x,int lo,int hi) {
        return x instanceof Number n && n.doubleValue()==n.intValue() && n.intValue()>=lo && n.intValue()<=hi;
    }
    private static boolean text(Object x,int max) {
        return x instanceof String s && s.length()<=max && !s.matches("(?s).*?[\\p{Cc}\\u202a-\\u202e\\u2066-\\u2069].*");
    }
    // Bound nested data before org.json materialises it in the host process.
    static JSONObject decode(String value) throws Exception {
        try (android.util.JsonReader reader=new android.util.JsonReader(new java.io.StringReader(value))) {
            int depth=0;
            while (reader.peek()!=android.util.JsonToken.END_DOCUMENT) {
                switch(reader.peek()) {
                    case BEGIN_ARRAY -> { reader.beginArray();depth++; }
                    case BEGIN_OBJECT -> { reader.beginObject();depth++; }
                    case END_ARRAY -> { reader.endArray();depth--; }
                    case END_OBJECT -> { reader.endObject();depth--; }
                    case NAME -> reader.nextName();
                    default -> reader.skipValue();
                }
                if(depth>48)throw new IOException("自动化数据嵌套过深");
            }
        }
        return new JSONObject(value);
    }
    JSONArray validate(JSONObject output) throws Exception {
        if (output.getJSONObject("state").toString().length()>8192) throw new IOException("自动化存档超过 8192 字符");
        JSONArray calls=output.getJSONArray("calls");
        if (calls.length()>12) throw new IOException("单次最多 12 个动作");
        boolean spoken=false;
        for (int i=0;i<calls.length();i++) {
            JSONArray call=calls.getJSONArray(i);
            Object x=call.opt(1);
            String op=call.getString(0);
            boolean ok=switch(op) {
                case "restore" -> x instanceof String && ("brightness".equals(x) || "volume".equals(x) || "dnd".equals(x));
                case "brightness" -> intRange(x,1,100);
                case "volume" -> intRange(x,0,100);
                case "dnd","filter","effect" -> x instanceof Boolean;
                case "media" -> x instanceof String && ("play".equals(x)||"pause".equals(x)||"next".equals(x)||"previous".equals(x));
                case "tile" -> x instanceof Boolean && text(call.opt(2),24);
                case "speak" -> {
                    if(spoken)throw new IOException("每次事件只允许一次播报");
                    spoken=true;
                    new SpeechSpec(x,call.opt(2),true);
                    yield true;
                }
                case "notify" -> text(x,180) && !x.toString().trim().isEmpty();
                case "vibrate" -> intRange(x,1,500);
                case "emit" -> x!=null && call.toString().length()<=4096;
                default -> false;
            };
            if (!ok || call.length()!=(op.equals("tile")||op.equals("speak")?3:2)) throw new IOException("自动化动作或参数无效 "+op);
            if (!actions.contains(op.equals("restore")?(String)x:op)) throw new IOException("未声明自动化动作 "+op);
        }
        return calls;
    }
}
