package ime.eevee;

import android.content.Context;
import android.content.Intent;
import android.os.Bundle;
import org.json.JSONArray;
import java.io.IOException;
import java.util.ArrayList;
import java.util.List;
import ime.eevee.AiProfile.Turn;
import ime.eevee.TaskBook.Entry;

/** A discussion can request a new draft, never execution or replacement of the original. */
final class TaskRevision {
    private final Entry base;
    private final String scope;
    private final List<Turn> prior;

    private TaskRevision(Context app, Entry base, Bundle context) {
        this.base = base;
        scope = context.getString("scope", "");
        prior = recent(app, context);
    }

    // Match AiProfile.sameModel without carrying a key, settings object or runtime data.
    static String scope(AiProfile profile) {
        if (profile == null) return "";
        JSONArray values = new JSONArray().put(profile.service.name()).put(profile.endpoint)
                .put(profile.model).put(profile.credentialId);
        AioaConfig options = profile.aioa;
        if (options != null) values.put(options.model).put(options.expert).put(options.stream)
                .put(options.summary).put(new JSONArray(options.connectors));
        return values.toString();
    }

    static Bundle history(AiProfile profile, List<Turn> turns) {
        return selectedHistory(null, profile, Turn.recent(turns));
    }

    static Bundle history(Context app, AiProfile profile, List<Turn> turns) {
        return selectedHistory(app, profile, Turn.recent(app, turns));
    }

    private static Bundle selectedHistory(Context app, AiProfile profile, List<Turn> turns) {
        Bundle context = new Bundle();
        context.putString("scope", scope(profile));
        ArrayList<String> pairs = new ArrayList<>();
        int length = 0;
        for (Turn turn : turns) {
            pairs.add(turn.question);
            pairs.add(turn.answer);
            length += turn.question.length() + turn.answer.length();
        }
        if (length > ProgramTransfer.INLINE)
            ProgramTransfer.put(app, context, "pairs", new JSONArray(pairs).toString());
        else context.putStringArrayList("turns", pairs);
        return context;
    }

    static List<Turn> recent(Context app, Bundle context) {
        ArrayList<String> pairs = context.getStringArrayList("turns");
        List<Turn> turns = new ArrayList<>();
        if (pairs == null) {
            String text = ProgramTransfer.get(app, context, "pairs");
            if (text == null) return turns;
            try {
                JSONArray data = new JSONArray(text);
                pairs = new ArrayList<>(data.length());
                for (int i = 0; i < data.length(); i++) pairs.add(data.getString(i));
            } catch (org.json.JSONException invalid) { return turns; }
        }
        if (pairs != null) for (int i=1; i<pairs.size(); i+=2)
            turns.add(new Turn(pairs.get(i-1), pairs.get(i)));
        return turns;
    }

    static TaskRevision from(Context app, Intent intent) {
        Bundle context = intent.getBundleExtra("revision");
        if (context == null || !context.containsKey("scope")) return null;
        Entry base = Entry.decode(ProgramTransfer.get(app, context, "base"));
        return base == null ? null : new TaskRevision(app, base, context);
    }

    String title() { return base.title; }
    boolean offline() { return base.visual(); }

    String disclosure() {
        String material = base.creative != null ? "特效源码" : base.program != null ? "图层设计"
                : base.visual() ? "特效参数" : "脚本源码";
        return "当前" + material + (base.visual() ? "、绘图能力摘要" : "")
                + (prior.isEmpty() ? "" : "和最近 " + prior.size() + " 轮讨论");
    }

    Intent generate(Context app, String command, AiProfile profile) throws IOException {
        if (!scope.isEmpty() && !scope.equals(scope(profile)))
            throw new IOException("AI 服务已切换，请返回讨论重新发起修改。");
        Entry version;
        if (profile == null) {
            if (!offline()) throw new IOException("修改脚本需要先设置 AI 服务。");
            version = EffectChanges.offline(base, command);
        } else {
            AiProfile.Purpose kind = !base.visual() ? AiProfile.Purpose.SCRIPT
                    : base.creative != null ? AiProfile.Purpose.CREATIVE : AiProfile.Purpose.DESIGN;
            version = ProjectEngine.create(app,kind,command,base.encode(),profile,prior).taskEntry();
        }
        return new Intent().putExtra("version", version.encode()).putExtra("request", command)
                .putExtra("scope", scope(profile));
    }
}
