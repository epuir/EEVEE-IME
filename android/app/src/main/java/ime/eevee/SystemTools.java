package ime.eevee;

import android.Manifest;
import android.app.AppOpsManager;
import android.app.usage.UsageStatsManager;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.hardware.ConsumerIrManager;
import android.os.Process;
import android.provider.AlarmClock;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.Locale;

/** Platform adapters. The foreground work must obtain its own grant or confirmation first. */
final class SystemTools {
    private SystemTools() {}

    static JSONObject status(Context c,String op) throws JSONException {
        JSONObject result=new JSONObject();
        boolean supported,granted;
        switch (op) {
            case "usage" -> {
                supported=c.getSystemService(UsageStatsManager.class)!=null;
                granted=usageGranted(c);
            }
            case "alarm" -> {
                boolean alarm=available(c,AlarmClock.ACTION_SET_ALARM);
                boolean timer=available(c,AlarmClock.ACTION_SET_TIMER);
                result.put("alarm",alarm).put("timer",timer);
                supported=alarm || timer;
                granted=permitted(c,Manifest.permission.SET_ALARM);
            }
            case "infrared" -> {
                supported=emitter(c)!=null;
                granted=permitted(c,Manifest.permission.TRANSMIT_IR);
            }
            default -> throw new IllegalArgumentException("不支持的系统操作");
        }
        return result.put("supported",supported).put("granted",supported && granted);
    }

    private static boolean permitted(Context c,String permission) {
        return c.checkSelfPermission(permission)==PackageManager.PERMISSION_GRANTED;
    }

    private static boolean available(Context c,String action) {
        return new Intent(action).resolveActivity(c.getPackageManager())!=null;
    }

    @SuppressWarnings("deprecation")
    private static boolean usageGranted(Context c) {
        AppOpsManager ops=c.getSystemService(AppOpsManager.class);
        if (ops==null) return false;
        int mode=ops.checkOpNoThrow(AppOpsManager.OPSTR_GET_USAGE_STATS,Process.myUid(),c.getPackageName());
        return mode==AppOpsManager.MODE_ALLOWED ||
                (mode==AppOpsManager.MODE_DEFAULT && permitted(c,Manifest.permission.PACKAGE_USAGE_STATS));
    }

    static int days(JSONObject args) {
        return args.has("days") ? integer(args.opt("days"),1,7,"统计天数") : 1;
    }

    static JSONObject usage(Context c,JSONObject args) throws Exception {
        int days=days(args);
        UsageStatsManager service=c.getSystemService(UsageStatsManager.class);
        if (service==null) throw new IOException("此设备不支持应用使用统计");
        if (!usageGranted(c)) throw new IOException("请先开启使用情况访问权限");
        JSONObject result=SystemToolsUsage.read(c,service,days);
        if (!usageGranted(c)) throw new IOException("使用情况访问权限已关闭");
        return result;
    }

    private static int integer(Object value,int min,int max,String name) {
        if (value instanceof Number n) {
            double d=n.doubleValue();
            if (d>=min && d<=max && d==(int)d) return (int)d;
        }
        throw new IllegalArgumentException(name+"须为 "+min+" 至 "+max+" 的整数");
    }

    static Intent alarm(Context c,JSONObject args) throws IOException {
        Intent intent=clockIntent(args);
        if (intent.resolveActivity(c.getPackageManager())==null)
            throw new IOException("未找到支持此操作的时钟应用");
        return intent;
    }

    static Intent clockIntent(JSONObject args) {
        Intent intent=switch (args.optString("action")) {
            case "alarm" -> new Intent(AlarmClock.ACTION_SET_ALARM)
                    .putExtra(AlarmClock.EXTRA_HOUR,integer(args.opt("hour"),0,23,"小时"))
                    .putExtra(AlarmClock.EXTRA_MINUTES,integer(args.opt("minute"),0,59,"分钟"));
            case "timer" -> new Intent(AlarmClock.ACTION_SET_TIMER)
                    .putExtra(AlarmClock.EXTRA_LENGTH,integer(args.opt("seconds"),1,86400,"计时秒数"));
            default -> throw new IllegalArgumentException("请选择设置闹钟或计时器");
        };
        if (args.has("label")) {
            if (!(args.opt("label") instanceof String label) || label.codePointCount(0,label.length())>64
                    || label.matches("(?s).*[\\p{Cc}\\p{Cf}\\p{Zl}\\p{Zp}].*"))
                throw new IllegalArgumentException("标签应为最多 64 个字的单行文本");
            if (!label.trim().isEmpty()) intent.putExtra(AlarmClock.EXTRA_MESSAGE,label.trim());
        }
        // False still permits immediate execution by some clocks. Confirm in the host first.
        return intent.putExtra(AlarmClock.EXTRA_SKIP_UI,false);
    }

    static String alarmSummary(Intent intent) {
        String label=intent.getStringExtra(AlarmClock.EXTRA_MESSAGE);
        String time=AlarmClock.ACTION_SET_TIMER.equals(intent.getAction())
                ? "计时器 "+intent.getIntExtra(AlarmClock.EXTRA_LENGTH,0)+" 秒"
                : String.format(Locale.ROOT,"闹钟 %02d:%02d",intent.getIntExtra(AlarmClock.EXTRA_HOUR,0),
                        intent.getIntExtra(AlarmClock.EXTRA_MINUTES,0));
        return label==null ? time : time+"\n标签　"+label;
    }

    private static ConsumerIrManager emitter(Context c) {
        try {
            ConsumerIrManager service=c.getSystemService(ConsumerIrManager.class);
            if (service!=null && service.hasIrEmitter()) return service;
        } catch (RuntimeException unavailable) { }
        return null;
    }

    private static final class Signal {
        final int carrierHz;
        final int[] pattern;
        final String summary;

        Signal(JSONObject args) {
            boolean raw=args.has("pattern") || args.has("carrierHz");
            String protocol=raw ? "raw" : "nec";
            if ((args.has("protocol") && !protocol.equalsIgnoreCase(args.optString("protocol"))) ||
                    (raw && (args.has("address") || args.has("command"))))
                throw new IllegalArgumentException("请选择标准 NEC 或原始红外波形");
            if (!raw) {
                int address=integer(args.opt("address"),0,255,"NEC 地址");
                int command=integer(args.opt("command"),0,255,"NEC 指令");
                carrierHz=38000;
                pattern=HardwareActivity.nec(address,command);
                summary="NEC 38 kHz，地址 "+address+"，指令 "+command;
                return;
            }
            carrierHz=integer(args.opt("carrierHz"),20000,60000,"载波频率（Hz）");
            JSONArray values=args.optJSONArray("pattern");
            if (values==null || values.length()<2 || values.length()>512)
                throw new IllegalArgumentException("原始波形须含 2 至 512 段脉冲");
            pattern=new int[values.length()];
            int total=0;
            for (int i=0;i<pattern.length;i++) {
                pattern[i]=integer(values.opt(i),1,500000,"脉冲时长（微秒）");
                total+=pattern[i];
                if (total>500000) throw new IllegalArgumentException("红外波形总时长不能超过 0.5 秒");
            }
            summary="原始红外波形，"+carrierHz+" Hz，"+pattern.length+" 段，共 "+total+" 微秒";
        }
    }

    static String irSummary(JSONObject args) {
        return new Signal(args).summary;
    }

    static JSONObject infrared(Context c,JSONObject args) throws Exception {
        Signal signal=new Signal(args);
        ConsumerIrManager service=emitter(c);
        if (service==null) throw new IOException("此设备没有可用的红外发射器");
        ConsumerIrManager.CarrierFrequencyRange[] ranges=service.getCarrierFrequencies();
        if (ranges==null) throw new IOException("无法读取红外发射器的载波频率");
        for (ConsumerIrManager.CarrierFrequencyRange range:ranges) {
            if (signal.carrierHz>=range.getMinFrequency() && signal.carrierHz<=range.getMaxFrequency()) {
                if (Thread.currentThread().isInterrupted()) throw new InterruptedException();
                service.transmit(signal.carrierHz,signal.pattern);
                return new JSONObject().put("transmitted",true).put("carrierHz",signal.carrierHz);
            }
        }
        throw new IllegalArgumentException("发射器不支持所选载波频率");
    }
}
