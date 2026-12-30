package ime.eevee;

import android.graphics.Color;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.Locale;

/** Export only the validated design. The installed copy has its own isolated ee.get/ee.set storage. */
final class MiniExport {
    private MiniExport() {}

    /** An optional, validated local rule. Never copy the host's current field values or enabled state. */
    static JSONObject rule(MiniSpec spec) throws IOException {
        if (spec.rule == null) return null;
        try {
            JSONObject rule = new JSONObject(spec.source).getJSONObject("rule");
            return rule.put("trigger", spec.rule.trigger).put("value", spec.rule.value)
                    .put("message", spec.rule.message).put("initial", new JSONObject(spec.initial));
        } catch (JSONException invalid) {
            throw new IOException("无法导出自动化规则，请检查后重试。", invalid);
        }
    }

    static boolean usesBattery(MiniSpec spec) {
        if (spec.subtitle.contains("{battery}")) return true;
        if (spec.rule != null && (spec.rule.message.contains("{battery}")
                || spec.rule.action != null && readsBattery(spec.rule.action))) return true;
        for (MiniSpec.Block block : spec.blocks) if (readsBattery(block)) return true;
        return false;
    }

    private static boolean readsBattery(MiniSpec.Block b) {
        boolean usesText = b.type.equals("text") || b.type.equals("metric")
                || b.action.equals("set") || b.action.equals("calc");
        return b.type.equals("battery") || b.label.contains("{battery}") || usesText && b.text.contains("{battery}");
    }

    static String html(MiniSpec spec) throws IOException {
        try {
            JSONArray blocks = new JSONArray();
            for (MiniSpec.Block b : spec.blocks) {
                // Keep defaults, trimmed strings and initial value types identical to MiniState.
                blocks.put(new JSONObject().put("type", b.type).put("key", b.key)
                        .put("text", b.text).put("label", b.label).put("action", b.action)
                        .put("value", b.value).put("max", b.max).put("options", new JSONArray(b.options)));
            }
            int accent = spec.color;
            while (Color.luminance(accent) > .17f)
                accent = Color.rgb(Color.red(accent) * 9 / 10, Color.green(accent) * 9 / 10, Color.blue(accent) * 9 / 10);
            String data = new JSONObject().put("title", spec.title).put("subtitle", spec.subtitle)
                    .put("battery", usesBattery(spec))
                    .put("initial", new JSONObject(spec.initial)).put("blocks", blocks)
                    .put("accent", String.format(Locale.ROOT, "#%06x", accent & 0xffffff))
                    .put("soft", String.format(Locale.ROOT, "#%06x", Skin.tint(spec.color, 10) & 0xffffff))
                    .toString();
            // JSON is an inert script data block. Never interpolate a title/label/value into HTML or JS.
            return HTML + data.replace("<", "\\u003c") + "</script>\n<script>\n" + SCRIPT + "\n</script></body></html>";
        } catch (JSONException invalid) {
            throw new IOException("小应用设计无法导出，请检查后重试。", invalid);
        }
    }

    private static final String HTML = """
            <!doctype html><html lang="zh-CN"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <style>
            * {box-sizing:border-box;min-width:0}
            body {margin:0;padding:16px;background:#f6f8f9;color:#27323e;font:15px/1.5 sans-serif;
              overflow-wrap:anywhere;font-variant-numeric:tabular-nums}
            main {margin:0 auto;max-width:560px;padding:16px;background:white;
              border:1px solid var(--soft);border-radius:20px}
            main>*+* {margin-top:11px}
            h1 {font-size:21px;margin:0}
            h1+small {margin-top:3px}
            small,b {display:block;font-size:13px;color:#566270}
            h1,small,b,button,p,strong {white-space:pre-wrap}
            p {margin:0}
            strong {display:block;font-size:25px;color:var(--accent)}
            .row {display:flex;align-items:center;gap:8px}
            .row>* {flex:1}
            .metric,.timer,textarea,.secondary {background:var(--soft);border-radius:12px;
              padding:11px 12px;text-align:left}
            button,textarea {display:block;width:100%;font:inherit;color:inherit;border:0}
            textarea {resize:vertical;min-height:48px;max-height:160px;font-size:16px}
            :focus-visible {outline:2px solid var(--accent);outline-offset:2px}
            button {cursor:pointer;font-weight:bold;min-height:44px;border-radius:12px;
              padding:7px 8px;touch-action:manipulation;user-select:none}
            button:active {filter:brightness(.9)}
            .primary {background:var(--accent);color:white}
            .secondary {color:var(--accent);text-align:center}
            .timer strong {font-size:34px}
            .timer small {font-weight:normal}
            label {display:block}
            .toggle {display:flex;align-items:center;justify-content:space-between;min-height:44px;gap:8px}
            input {appearance:none;flex:none;margin:0;background:#bbc3cb;padding:3px;width:44px;border-radius:22px}
            input:after {content:"";display:block;background:white;width:20px;height:20px;border-radius:50%}
            input:checked {background:var(--accent)}
            input:checked:after {transform:translateX(18px)}
            .row small {flex:none}
            progress {appearance:none;display:block;width:100%;height:8px;margin-top:5px}
            progress::-webkit-progress-bar {background:var(--soft);border-radius:4px}
            progress::-webkit-progress-value {background:var(--accent);border-radius:4px}
            .art {padding:0;overflow:hidden}
            canvas {display:block;width:100%;height:146px}
            .fish {background:linear-gradient(135deg,#8be7df,#298ea8,#104a69)}
            .plant {background:linear-gradient(135deg,#fef4d7,#d8efdc,#a5d5c0)}
            .orbit {background:linear-gradient(135deg,#111532,var(--accent),#1a2041)}
            footer {max-width:560px;margin:10px auto;display:flex;align-items:center;gap:10px}
            footer button {color:var(--accent);width:auto;margin-left:auto;background:transparent;flex:none;font-size:13px}
            </style></head><body><main></main>
            <footer><small role="status">更改自动保存在本机</small><button>重置数据</button></footer>
            <script type="application/json" id="design">""";

    private static final String SCRIPT = """
            (() => {
              'use strict';
              const spec=JSON.parse(document.getElementById('design').textContent);
              const root=document.querySelector('main'), status=document.querySelector('footer small');
              document.title=spec.title;
              document.body.style.setProperty('--accent',spec.accent);
              document.body.style.setProperty('--soft',spec.soft);
              const initial=Object.assign(Object.create(null),spec.initial);
              const readFields=()=>Object.assign(Object.create(null),ee.get('fields',{}));
              let fields=readFields(),battery='—';
              const render=[];
              const pad=n=>String(n).padStart(2,'0');
              const time=d=>pad(d.getHours())+':'+pad(d.getMinutes());
              function get(key) {
                if(key==='battery')return battery;
                if(key==='time')return time(new Date());
                if(key==='date'){const d=new Date();return pad(d.getMonth()+1)+' 月 '+pad(d.getDate())+' 日';}
                if(key in fields)return fields[key];
                return initial[key]||'';
              }
              function number(key) {
                const s=get(key).trim(), n=Number(s);
                return /^[+-]?\\d+$/.test(s)&&n>=-2147483648&&n<=2147483647?n:0;
              }
              function format(text) {
                const out=text.replace(/\\{([a-zA-Z][a-zA-Z0-9_]{0,23})\\}/g,(_,key)=>get(key)||'0');
                return out.length>480?out.slice(0,479)+'…':out;
              }
              function refresh(){for(const fn of render)fn();}
              function save(){
                ee.set('fields',fields);
                refresh();
              }
              function set(key,value){
                fields[key]=String(value).slice(0,240).replace(/[\\uD800-\\uDBFF]$/,'');
                save();
              }
              // Same grammar as MiniMath. Input fields contribute numbers only, never code or operators.
              const output=new Intl.NumberFormat('en-US',{useGrouping:false,maximumFractionDigits:5});
              function calculate(source){
                const tokens=source.match(/\\{\\w+\\}|[\\d.]+|\\S/g);
                let i=0;
                function take(token){if(tokens[i]!==token)return false;i++;return true;}
                function factor(){
                  const sign=take('-')?-1:1;
                  if(take('(')){const n=sum();if(!take(')'))throw Error();return sign*n;}
                  const token=tokens[i++];
                  const raw=token[0]==='{'?(get(token.slice(1,-1)).trim()||'0'):token;
                  if(!/^[+-]?(?:\\d+(?:\\.\\d*)?|\\.\\d+)$/.test(raw))throw Error();
                  return sign*Number(raw);
                }
                function product(){
                  let n=factor();
                  while(true){
                    if(take('*'))n*=factor();
                    else if(take('/'))n/=factor();
                    else if(take('%'))n%=factor();
                    else return n;
                  }
                }
                function sum(){
                  let n=product();
                  while(true){
                    if(take('+'))n+=product();
                    else if(take('-'))n-=product();
                    else return n;
                  }
                }
                try {
                  const n=sum();
                  if(i!==tokens.length)throw Error();
                  if(!Number.isFinite(n)||Math.abs(n)>1e12)return '超出范围';
                  const result=output.format(n);
                  return result==='-0'?'0':result;
                } catch(_){return '请检查数字';}
              }
              const running=k=>Number(fields['@'+k])>Date.now();
              const left=b=>fields['@'+b.key]?Math.max(0,Number(fields['@'+b.key])-Date.now()):
                Number(fields['~'+b.key]||b.value*1000);
              function resetTimer(k){delete fields['@'+k];delete fields['~'+k];}
              function countdown(b){
                const s=Math.ceil(left(b)/1000);
                return (s>=3600?Math.floor(s/3600)+':':'')+pad(Math.floor(s/60)%60)+':'+pad(s%60);
              }
              function act(b){
                const {key:k,value:v,text,options}=b;
                switch(b.action){
                  case 'add':return set(k,Math.max(-999999999,Math.min(999999999,number(k)+v)));
                  case 'set':return set(k,text?format(text):v);
                  case 'reset':delete fields[k];resetTimer(k);return save();
                  case 'toggle':return set(k,number(k)?0:1);
                  case 'random':return set(k,v+Math.floor(Math.random()*(b.max-v+1)));
                  case 'pick':return set(k,options[Math.floor(Math.random()*options.length)]);
                  case 'cycle':return set(k,options[(options.indexOf(get(k))+1)%options.length]);
                  case 'calc':return set(k,calculate(text));
                  case 'timer':{
                    const pause=running(k),ms=left(b);
                    resetTimer(k);
                    return pause?set('~'+k,ms):set('@'+k,Date.now()+(ms||v*1000));
                  }
                }
              }
              function node(parent,tag,cls=''){
                const el=document.createElement(tag);
                if(cls)el.className=cls;
                parent.appendChild(el);
                return el;
              }
              function bind(el,fn){
                render.push(()=>{const text=fn();if(el.textContent!==text)el.textContent=text;});
              }
              function timer(el,b){
                bind(node(el,'strong'),()=>countdown(b));
                bind(node(el,'small'),()=>running(b.key)?'轻点暂停  ·  长按重置':'轻点开始  ·  长按重置');
                let hold,reset=false;
                el.onpointerdown=()=>{
                  reset=false;
                  hold=setTimeout(()=>{reset=true;resetTimer(b.key);save();},550);
                };
                el.onpointerup=el.onpointerleave=el.onpointercancel=()=>clearTimeout(hold);
                el.oncontextmenu=e=>e.preventDefault();
                el.onclick=e=>{if(!reset||!e.detail)act(b);reset=false;};
              }
              function art(box,b){
                const button=node(box,'button','art '+b.text);
                const canvas=node(button,'canvas'), c=canvas.getContext('2d');
                const label=node(box,'small');
                render.push(()=>{
                  const title=b.label?format(b.label):'轻点'+({fish:'投喂小鱼',plant:'浇水',orbit:'探索星系'})[b.text];
                  label.textContent=title;button.setAttribute('aria-label',title);
                });
                let tap=-5000,food=.5;
                button.onclick=e=>{
                  if(!still)tap=performance.now();
                  food=e.detail?Math.min(.88,Math.max(.12,e.offsetX/button.clientWidth)):.5;
                  act(b);
                };
                const dot=(x,y,r,color,h=r,angle=0)=>{
                  c.fillStyle=color;c.beginPath();c.ellipse(x,y,r,h,angle,0,Math.PI*2);c.fill();
                };
                const {sin,cos,PI}=Math;
                function draw(now){
                  const w=canvas.clientWidth;
                  if(!w)return;
                  const scale=Math.min(devicePixelRatio,2);
                  if(canvas.width!==Math.round(w*scale)||canvas.height!==Math.round(146*scale)){
                    canvas.width=Math.round(w*scale);canvas.height=Math.round(146*scale);
                    c.setTransform(scale,0,0,scale,0,0);
                  }
                  c.clearRect(0,0,w,146);
                  const t=now/1000,age=(now-tap)/1000,n=Math.max(0,number(b.key));
                  if(b.text==='plant'){
                    dot(.8*w,30,22,'#ffdf96');dot(w/2,153,w*.84,'#8fc4ae',45);
                    const growth=Math.min(8,n),x=w/2;
                    c.fillStyle='#226a54';c.fillRect(x-1,74-growth*6,3,28+growth*6);
                    for(let i=0;i<growth+3;i++){
                      let sign=i%2?1:-1;
                      dot(x+sign*13,85-i*6,16,sign>0?'#2e8860':'#62af68',7,sign*(-.5+.12*sin(t+i)));
                    }
                    if(growth>=5){
                      for(let i=0;i<6;i++)dot(x+7*sin(i*PI/3),74-growth*6+7*cos(i*PI/3),5,'#fc8a73');
                      dot(x,74-growth*6,5,'#ffe288');
                    }
                    if(age<1)for(let i=0;i<7;i++)dot(x+10*i-30,(i*30+age*100)%84,2,'#53a6c7');
                    c.fillStyle=spec.accent;c.fillRect(x-20,99,40,29);c.fillRect(x-25,95,50,8);
                    dot(x-7,111,2,'white');dot(x+7,111,2,'white');dot(x,117,3,'white',1.5);
                  }else if(b.text==='orbit'){
                    for(let i=0;i<38;i++)dot(i*127%41*w/41,i*37%140,1+.5*sin(t*2+i),'#ffffff99');
                    c.save();c.translate(w/2,73);c.rotate(-.23);
                    for(let i=1;i<=3;i++){
                      c.strokeStyle='#dff7ff55';c.beginPath();
                      c.ellipse(0,0,32+i*24,13+i*12,0,0,PI*2);c.stroke();
                    }
                    if(age<1.1)dot(0,0,28+age*80,'#ffffff33');
                    dot(0,0,31,'#ffbe7245');dot(0,0,21,'#fca84b');dot(-3,-3,17,'#ffdc82');
                    for(let i=0;i<3+Math.min(3,n);i++){
                      const ring=i%3+1,a=t*1.7/ring+i*2.8;
                      dot((32+ring*24)*sin(a),(13+ring*12)*cos(a),4+ring*1.4,
                        ['#75debc','#f69990','#8cbaff'][i%3]);
                    }
                    c.restore();
                  }else{
                    for(let i=0;i<15;i++)dot((i*7%15+.5)*w/15+4*sin(1.8*t+i),132-(i*21+t*(10+i))%140,1+i%4,'#ffffff55');
                    dot(.35*w,158,w*.85,'#12516c',31);dot(.85*w,158,w*.7,'#113952',30);
                    if(age<1.45)for(let i=-2;i<=2;i++)dot(food*w+6*i,age*47+i*i*2,2,'#ffdb8d');
                    for(let i=0;i<3;i++){
                      const a=t*(.5+i*.14)+i*2.6,follow=Math.max(0,Math.min(1,age,2.8-age));
                      const x=w*(.5+.36*sin(a)),y=37+i*28+9*sin(a*3),side=food*w>x?1:-1;
                      const size=.72+i*.17+.025*Math.min(n,5);
                      c.save();c.translate(x+(food*w-side*(12+i*10)-x)*follow,y+(30+Math.min(1.45,age)*25+14*(i-1)-y)*follow);
                      c.scale(size*(follow>.5?side:Math.sign(cos(a))),size);
                      dot(-21,0,7,'#f27948',11,.2*sin(7*t));dot(0,0,17,['#f58d84','#88cfff','#ffb248'][i],10);
                      dot(-3,0,3,'#ffffffaa',10);dot(9,-2,3.5,'white');dot(10,-2,2.2,'#1b3446');c.restore();
                    }
                  }
                }
                const still=matchMedia('(prefers-reduced-motion: reduce)').matches;
                if(still){render.push(()=>draw(0));window.addEventListener('resize',()=>draw(0));}
                else setInterval(()=>{if(!document.hidden)draw(performance.now());},60);
              }
              function block(parent,b,secondary){
                if(b.type==='button'){
                  const el=node(parent,'button',secondary?'secondary':'primary');
                  bind(el,()=>format(b.label));el.onclick=()=>act(b);return;
                }
                if(b.type==='toggle'){
                  const label=node(parent,'label','toggle');
                  bind(node(label,'span'),()=>format(b.label)||'开关');
                  const el=node(label,'input');el.type='checkbox';
                  render.push(()=>el.checked=number(b.key)!==0);
                  el.onchange=()=>act(b);return;
                }
                if(b.type==='progress'){
                  const box=node(parent,'div'),row=node(box,'div','row');
                  bind(node(row,'b'),()=>format(b.label));
                  bind(node(row,'small'),()=>number(b.key)+' / '+b.max);
                  const el=node(box,'progress');el.max=b.max;
                  render.push(()=>el.value=number(b.key));return;
                }
                if(b.type==='art'){art(node(parent,'div'),b);return;}
                const tag=b.type==='input'?'label':b.type==='timer'?'button':'div';
                const box=node(parent,tag,b.type==='clock'||b.type==='battery'?'metric':b.type);
                if(b.label)bind(node(box,'b'),()=>format(b.label));
                if(b.type==='input'){
                  const el=node(box,'textarea');el.rows=1;el.maxLength=240;el.placeholder='点此输入';
                  el.autocomplete='off';
                  el.oninput=()=>set(b.key,el.value);
                  let last;
                  render.push(()=>{
                    const value=get(b.key);
                    if(last===value)return;
                    last=value;
                    if(el.value!==value)el.value=value;
                    el.style.height='auto';
                    el.style.height=el.scrollHeight+'px';
                  });
                }else if(b.type==='battery'){
                  bind(node(box,'strong'),()=>battery==='—'?battery:battery+'%');
                }else if(b.type==='clock'){
                  bind(node(box,'strong'),()=>{const d=new Date();return time(d)+':'+pad(d.getSeconds());});
                }else if(b.type==='timer')timer(box,b);
                else bind(node(box,b.type==='metric'?'strong':'p'),()=>format(b.text));
              }
              node(root,'h1').textContent=spec.title;
              if(spec.subtitle)bind(node(root,'small'),()=>format(spec.subtitle));
              for(let i=0;i<spec.blocks.length;i++){
                const b=spec.blocks[i],next=spec.blocks[i+1];
                if((b.type==='metric'||b.type==='button')&&next&&next.type===b.type){
                  const row=node(root,'div','row');
                  block(row,b,false);block(row,next,true);i++;
                }else block(root,b,false);
              }
              const reset=document.querySelector('footer button');
              let confirmUntil=0,timeout;
              function cancel(){confirmUntil=0;reset.textContent='重置数据';status.textContent='更改自动保存在本机';}
              reset.onclick=()=>{
                clearTimeout(timeout);
                if(Date.now()<confirmUntil){
                  for(const k of Object.keys(fields))delete fields[k];
                  cancel();save();
                }else{
                  confirmUntil=Date.now()+4000;
                  status.textContent='将恢复初始数据';reset.textContent='确认重置';
                  timeout=setTimeout(cancel,4000);
                }
              };
              // A service or a second work surface can commit data while this view stays open.
              if(ee.runtime)ee.runtime.on('saved',()=>{fields=readFields();refresh();});
              if(spec.battery)ee.onSensors(s=>{
                const level=s&&s.batteryAvailable&&Number.isFinite(s.battery)?String(Math.round(s.battery*100)):'—';
                if(level!==battery){battery=level;refresh();}
              });
              refresh();
              if(spec.blocks.some(b=>b.type==='timer'||b.type==='clock')||/\\{(time|date)\\}/.test(JSON.stringify(spec))){
                setInterval(()=>{if(!document.hidden)refresh();},1000);
                document.addEventListener('visibilitychange',refresh);
              }
            })();
            """;
}
