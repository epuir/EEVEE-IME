package ime.eevee;

import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.Map;
import java.util.function.Consumer;
import java.util.function.IntConsumer;

/** One foreground work owns its selected ports. Device addresses, IDs and handles stay in Android. */
final class ExternalPorts implements DeviceChannel {
    final CodeRunActivity ui;
    final Handler main=new Handler(Looper.getMainLooper());
    private final Events events;
    private final Map<String,Port> ports=new HashMap<>();
    private boolean closed,paused;
    private int bleRequest=7200;

    ExternalPorts(CodeRunActivity ui,Events events) {
        this.ui=ui;
        this.events=events;
    }

    @Override public void request(String op,JSONObject args,boolean tapped,Result reply) {
        String action=args.optString("action","");
        Port live=ports.get(op);
        if ("status".equals(action)) {
            reply.finish(live!=null && live.state!=null ? live.state : object("connected",false),null);
            return;
        }
        if ("disconnect".equals(action)) {
            if (live!=null) live.stop("已断开连接");
            reply.finish(true,null);
            return;
        }
        if (!foreground()) {
            reply.finish(null,"请回到作品前台操作");
            return;
        }
        if ("connect".equals(action)) {
            if (!tapped) { reply.finish(null,"请点按按钮并选择要连接的外设"); return; }
            if (live!=null && live.state!=null) { reply.finish(live.state,null); return; }
            for (Port p:ports.values()) if (p.state==null) {
                reply.finish(null,"请先完成正在进行的外设连接");
                return;
            }
            Port port=switch (op) {
                case "usb" -> new ExternalUsb(this);
                case "ble" -> new ExternalBle(this);
                case "midi" -> new ExternalMidi(this);
                case "nfc" -> new ExternalNfc(this);
                default -> null;
            };
            if (port==null) { reply.finish(null,"未知外设类型"); return; }
            ports.put(op,port);
            port.begin(reply,60_000);
            port.safe(port::open);
            return;
        }
        if (live==null || live.state==null) {
            reply.finish(null,"请先连接外设");
            return;
        }
        if (live.pending!=null) { reply.finish(null,"请等待上次外设操作完成"); return; }
        live.begin(reply,5_000);
        try { live.run(action,args); }
        catch (IllegalArgumentException bad) { live.reject(bad.getMessage()); }
        catch (RuntimeException bad) { live.stop("设备通信失败，请重新连接"); }
    }

    int permissionCode() {
        bleRequest=bleRequest>=7299 ? 7200 : bleRequest+1;
        return bleRequest;
    }

    @Override public boolean permission(int code,String[] permissions,int[] results) {
        Port port=ports.get("ble");
        return port instanceof ExternalBle ble && ble.permission(code);
    }

    String connections() {
        StringBuilder text=new StringBuilder();
        for (Port port:ports.values()) if (port.live())
            text.append(port.key.toUpperCase(java.util.Locale.ROOT)).append("  ");
        return text.toString();
    }

    @Override public boolean picking() {
        for (Port port:ports.values()) if (port.authorizing) return true;
        return false;
    }

    boolean foreground() {
        return !closed && !paused && ui.hasWindowFocus() && !ui.isDestroyed() && !ui.isFinishing();
    }

    @Override public void pause() {
        paused=true;
        for (Port port:new ArrayList<>(ports.values()))
            if (!port.authorizing) port.stop("离开前台，已断开外设");
    }

    @Override public void resume() {
        paused=false;
        if (foreground()) for (Port port:new ArrayList<>(ports.values())) port.continueGrant();
    }

    @Override public void close() {
        closed=true;
        for (Port port:new ArrayList<>(ports.values())) port.stop("作品已关闭");
    }

    /** Main-thread state machine. Every queued callback checks the same session before using it. */
    abstract static class Port {
        final ExternalPorts host;
        final String key;
        final CodeRunActivity ui;
        final Handler main;
        private Result pending;
        private JSONObject state;
        private Prompt dialog;
        private Runnable granted;
        boolean authorizing;
        private final Runnable timeout=()->stop("外设操作超时，请重新连接");

        Port(ExternalPorts host,String key) {
            this.host=host;
            this.key=key;
            ui=host.ui;
            main=host.main;
        }

        abstract void open();
        abstract void release();
        void run(String action,JSONObject args) { reject("不支持该外设操作"); }

        final boolean current() { return !host.closed && host.ports.get(key)==this; }
        final boolean live() { return current() && state!=null; }
        final void safe(Runnable action) {
            if (!current()) return;
            try { action.run(); }
            catch (SecurityException denied) { stop("缺少系统授权，请检查权限和设备状态"); }
            catch (RuntimeException e) { stop("设备不可用，请检查连接"); }
        }
        final void post(Runnable action) { main.post(()->safe(action)); }
        final void begin(Result reply,long ms) {
            pending=reply;
            main.postDelayed(timeout,ms);
        }
        final void connected(JSONObject info) {
            if (!current()) return;
            state=info;
            finish(info);
        }
        final void finish(Object value) { complete(value,null); }
        final void reject(String error) { complete(null,error); }
        private void complete(Object value,String error) {
            main.removeCallbacks(timeout);
            Result reply=pending;
            pending=null;
            if (reply!=null && !host.closed) reply.finish(value,error);
        }
        final void emit(JSONObject data) {
            if (live() && host.foreground()) host.events.emit(key,data);
        }
        final void stop(String reason) {
            if (host.ports.get(key)!=this) return;
            host.ports.remove(key);
            granted=null;
            authorizing=false;
            hideDialog();
            try { release(); } catch (RuntimeException ignored) { }
            reject(reason);
            if (state!=null && !host.closed) host.events.emit(key,object("event","disconnected","reason",reason));
        }

        // Only a system permission dialog can keep a not-yet-open port pending across onPause.
        final void afterGrant(Runnable next) {
            granted=next;
            continueGrant();
        }
        final void continueGrant() {
            if (!current() || !host.foreground() || granted==null) return;
            authorizing=false;
            Runnable next=granted;
            granted=null;
            safe(next);
        }
        final void show(Prompt.Builder builder) {
            hideDialog();
            dialog=builder.setNegativeButton("取消",(d,w)->stop("已取消连接"))
                    .setOnCancelListener(d->stop("已取消连接")).show();
            MiniService.protect(dialog);
            dialog.getWindow().getDecorView().setFilterTouchesWhenObscured(true);
        }
        final void hideDialog() {
            if (dialog!=null) {
                if (dialog.isShowing()) dialog.dismiss();
                dialog=null;
            }
        }
        final void choose(String title,String[] names,IntConsumer chosen) {
            if (names.length==0) { stop("未发现可用设备"); return; }
            show(new Prompt.Builder(ui).setTitle(title).setItems(names,
                    (d,i)->safe(()->chosen.accept(i))));
        }
        final void approve(String title,String body,String button,Runnable next) {
            show(new Prompt.Builder(ui).setTitle(title).setMessage(body+"\n仅对当前作品生效，离开前台即断开。")
                    .setPositiveButton(button,(d,w)->safe(next)));
        }
        final void access(String title,String device,boolean read,boolean write,Consumer<Boolean> next) {
            String body=device+"\n授权仅在作品前台生效。";
            if (write) body+="允许写入后作品可自动向设备发指令，只连接可信且协议匹配的外设。";
            Prompt.Builder prompt=new Prompt.Builder(ui).setTitle(title).setMessage(body);
            if (read && write) prompt.setNeutralButton("仅读取",(d,w)->safe(()->next.accept(false)));
            prompt.setPositiveButton(write ? (read?"允许读写":"允许写入") : "仅读取",
                    (d,w)->safe(()->next.accept(write)));
            show(prompt);
        }

        // Bound callback traffic before it reaches the main looper.
        private long epoch;
        private int count;
        final synchronized boolean acceptEvent(int perSecond) {
            long now=SystemClock.uptimeMillis();
            if (now-epoch>=1000) { epoch=now; count=0; }
            return ++count<=perSecond;
        }
    }

    static JSONObject object(Object... pairs) {
        try {
            JSONObject out=new JSONObject();
            for (int i=0;i<pairs.length;i+=2) out.put((String)pairs[i],pairs[i+1]);
            return out;
        } catch (JSONException impossible) { throw new IllegalArgumentException("外设数据格式错误"); }
    }
    static int integer(Object value,int lo,int hi) {
        if (value instanceof Number n && n.intValue()>=lo && n.intValue()<=hi && n.doubleValue()==n.intValue())
            return n.intValue();
        throw new IllegalArgumentException("外设参数须为范围内整数");
    }
    static byte[] bytes(JSONObject args,int limit) {
        JSONArray data=args.optJSONArray("bytes");
        if (data==null || data.length()<1 || data.length()>limit)
            throw new IllegalArgumentException("请传入 1 到 "+limit+" 个字节");
        byte[] result=new byte[data.length()];
        for (int i=0;i<result.length;i++) result[i]=(byte)integer(data.opt(i),0,255);
        return result;
    }
    static JSONArray numbers(byte[] bytes) {
        JSONArray list=new JSONArray();
        for (byte b:bytes) list.put(b&255);
        return list;
    }
    static String label(String name,String fallback) {
        if (name==null) return fallback;
        String clean=name.replaceAll("[\\p{C}\\p{Zl}\\p{Zp}]"," ").trim();
        return clean.isEmpty() ? fallback : clean.substring(0,Math.min(clean.length(),40));
    }
}
