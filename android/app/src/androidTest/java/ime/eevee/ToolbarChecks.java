package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.text.Editable;
import android.text.Selection;
import android.view.View;
import android.view.inputmethod.BaseInputConnection;

import java.util.Collections;
import java.util.List;
import java.util.UUID;

final class ToolbarChecks {
    static void run(Context context) {
        String key = "test-toolbar-" + UUID.randomUUID();
        SharedPreferences prefs = context.getSharedPreferences(key, Context.MODE_PRIVATE);
        try {
            List<KeyboardTool> order = KeyboardTool.read(prefs);
            check(order.equals(KeyboardTool.defaults()));
            check("表情".equals(KeyboardTool.EMOJI.title));
            check(order.get(0) == KeyboardTool.ASSIST && order.get(1) == KeyboardTool.EMOJI
                    && order.get(2) == KeyboardTool.VOICE && KeyboardTool.PINNED == 3);
            Collections.swap(order, 0, order.indexOf(KeyboardTool.TERMINAL));
            check(!KeyboardTool.read(prefs).equals(order));
            KeyboardTool.save(prefs, order);
            check(KeyboardTool.read(prefs).equals(order));
            prefs.edit().putString("order", "EMOJI,ASSIST,VOICE").apply();
            check(KeyboardTool.read(prefs).get(0) == KeyboardTool.EMOJI);
            KeyboardTool.save(prefs, order);
            KeyboardTool.save(prefs, order.subList(0, 3));
            check(KeyboardTool.read(prefs).equals(order));
            prefs.edit().putString("order", "OLD,WEB,,WEB,TRANSLATE,ASSIST").apply();
            List<KeyboardTool> recovered = KeyboardTool.read(prefs);
            check(recovered.size() == KeyboardTool.values().length && recovered.containsAll(KeyboardTool.defaults()));
            check(recovered.get(0) == KeyboardTool.WEB && recovered.get(1) == KeyboardTool.TRANSLATE);
            KeyboardTool.save(prefs, KeyboardTool.defaults());
            check(KeyboardTool.read(prefs).equals(KeyboardTool.defaults()));
        } finally {
            context.deleteSharedPreferences(key);
        }

        BaseInputConnection input = new BaseInputConnection(new View(context), true);
        Editable field = input.getEditable();
        field.append("前Hello后Hello");
        Selection.setSelection(field, 1, 6);
        KeyboardEdit edit = KeyboardEdit.begin(KeyboardTool.POLISH, 1, 6, input);
        check(edit.replaces() && "Hello".equals(edit.original));
        check(edit.matches(6, 1, input) && edit.prompt(edit.original).startsWith("润色"));
        edit.action = KeyboardTool.TRANSLATE;
        check(edit.prompt("Hello").startsWith("翻译") && edit.prompt("Hello").endsWith("Hello"));
        check("前Hello后Hello".contentEquals(field));
        Selection.setSelection(field, 7, 12);
        check(!edit.matches(7, 12, input));
        field.replace(1, 6, "World");
        Selection.setSelection(field, 1, 6);
        check(!edit.matches(1, 6, input));
        KeyboardEdit updated = KeyboardEdit.begin(KeyboardTool.TRANSLATE, 6, 1, input);
        check(updated.matches(1, 6, input) && input.commitText("世界", 1) && "前世界后Hello".contentEquals(field));
        KeyboardEdit empty = KeyboardEdit.begin(KeyboardTool.POLISH, 2, 2, input);
        check(!empty.replaces() && empty.matches(2, 2, input) && !empty.matches(2, 3, input));
        try {
            KeyboardEdit.begin(KeyboardTool.POLISH, 0, 8001, input);
            throw new AssertionError("Oversized selection was accepted");
        } catch (IllegalArgumentException expected) { /* preserve the original */ }
    }

    private static void check(boolean passed) {
        if (!passed) throw new AssertionError("Toolbar ordering or text selection failed");
    }
}
