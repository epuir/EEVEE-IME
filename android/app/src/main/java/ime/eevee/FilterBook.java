package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;

import java.io.IOException;
import java.util.ArrayList;
import java.util.List;

/** Keep the original FilterCenterActivity preferences and title-based recipe identity. */
final class FilterBook {
    private static final int LIMIT = 12;

    static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences(FilterCenterActivity.class.getSimpleName(), Context.MODE_PRIVATE);
    }

    static List<FilterDesign> items(Context c) {
        SharedPreferences storage = prefs(c);
        List<FilterDesign> recipes = new ArrayList<>();
        for (int i = 0; i < LIMIT; i++) {
            String json = storage.getString("saved" + i, null);
            if (json != null) try { recipes.add(FilterDesign.parse(json)); }
            catch (IOException ignored) { /* Skip a stale local recipe. */ }
        }
        return recipes;
    }

    static long modified(Context c, String title) { return prefs(c).getLong("modified_" + title, 0); }

    static boolean save(Context c, FilterDesign recipe) {
        List<FilterDesign> recipes = items(c);
        recipes.removeIf(item -> item.title.equals(recipe.title));
        if (recipes.size() >= LIMIT) return false;
        recipes.add(0, recipe);
        write(prefs(c).edit().putLong("modified_" + recipe.title, System.currentTimeMillis()), recipes);
        return true;
    }

    static void remove(Context c, String title) {
        List<FilterDesign> recipes = items(c);
        if (recipes.removeIf(item -> item.title.equals(title))) {
            write(prefs(c).edit().remove("modified_" + title), recipes);
            WorkTiles.delete(c,"filter:"+title);
        }
    }

    private static void write(SharedPreferences.Editor editor, List<FilterDesign> recipes) {
        for (int i = 0; i < LIMIT; i++) {
            if (i < recipes.size()) editor.putString("saved" + i, recipes.get(i).encode());
            else editor.remove("saved" + i);
        }
        editor.apply();
    }

    private FilterBook() {}
}
