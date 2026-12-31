package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/** Access is scoped to an immutable saved revision, never to a name supplied by a guest. */
final class SystemGrants {
    static final String[] KEYS={"brightness","volume","volume.ring","volume.alarm","dnd","usage"};
    private final Context app;
    private final String id;
    private final Set<String> preview=new HashSet<>();

    SystemGrants(Context context,String id) {
        this.app=context.getApplicationContext();
        this.id=id;
    }
    static SharedPreferences store(Context c) {
        return c.getSharedPreferences("work_system_grants",Context.MODE_PRIVATE);
    }
    static String label(String key) {
        return switch(key) {
            case "brightness" -> "屏幕亮度";
            case "volume" -> "媒体音量";
            case "volume.ring" -> "铃声音量";
            case "volume.alarm" -> "闹钟音量";
            case "dnd" -> "伊布勿扰规则";
            case "usage" -> "应用使用统计";
            default -> throw new IllegalArgumentException("未知系统能力");
        };
    }
    static String key(String op,String stream) {
        if (!"volume".equals(op)) { label(op);return op; }
        return switch(stream) {
            case "music" -> "volume";
            case "ring","alarm" -> "volume."+stream;
            default -> throw new IllegalArgumentException("音量类型应为 music、ring 或 alarm");
        };
    }
    private Set<String> values() {
        return id==null ? preview : store(app).getStringSet(id,Collections.emptySet());
    }
    boolean allowed(String key) { return values().contains(key); }
    String summary() {
        List<String> names=new ArrayList<>();
        for (String key:KEYS) if (allowed(key)) names.add(label(key));
        return String.join("、",names);
    }
    void grant(String key) throws IOException {
        label(key);
        if (id==null) { preview.add(key); return; }
        if (CodeBook.load(app,id)==null) throw new IOException("作品已删除");
        Set<String> updated=new HashSet<>(values());
        updated.add(key);
        store(app).edit().putStringSet(id,updated).apply();
    }
    void revoke(String key) {
        Set<String> updated=new HashSet<>(values());
        if (key==null) updated.clear(); else updated.remove(key);
        if (id==null) { preview.clear();preview.addAll(updated); }
        else if (updated.isEmpty()) delete(app,id);
        else store(app).edit().putStringSet(id,updated).apply();
        SystemPorts.revoked(this,id,key);
    }
    static void delete(Context c,String id) {
        if (id!=null) store(c).edit().remove(id).apply();
    }
    static void revokeAdjustments(Context c) {
        for (String id:store(c).getAll().keySet()) {
            SystemGrants grants=new SystemGrants(c,id);
            for (String key:KEYS) if (!key.equals("usage") && grants.allowed(key)) grants.revoke(key);
        }
        SystemPorts.clearPreviewAdjustments();
    }
}
