package ime.eevee;

import android.content.Context;

import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashSet;
import java.util.Locale;
import java.util.Map;
import java.util.Set;

/** Read-only Android vocabulary. The native decoder handles all syllable segmentation. */
final class ChatLexicon {
    private static final String[] EMPTY = {};
    private static final int NEXT_LIMIT = 8;
    private final Map<String, String> common = new HashMap<>();
    private final Map<String, String> spellings = new HashMap<>();
    private final Map<String, String[]> priority = new HashMap<>();
    private final Map<String, String[]> links = new HashMap<>();
    private final Set<String> shortcuts = new HashSet<>();
    private int longest;

    private ChatLexicon() {}

    static ChatLexicon load(Context context) {
        ChatLexicon lexicon = new ChatLexicon();
        try (BufferedReader in = new BufferedReader(new InputStreamReader(
                context.getAssets().open("pinyin/chat.tsv"), StandardCharsets.UTF_8))) {
            String line;
            while ((line = in.readLine()) != null) lexicon.read(line);
            return lexicon;
        } catch (IOException e) {
            // A missing optional index must not disable native input.
            return new ChatLexicon();
        }
    }

    // chat_lexicon.py separates correction targets from abbreviations and alternate readings.
    private void read(String row) throws IOException {
        if (row.startsWith("@")) {
            shortcuts.add(row.substring(1));
            return;
        }
        int tab = row.indexOf('\t');
        if (tab < 1 || tab == row.length() - 1) throw new IOException("Invalid chat index");
        String value = row.substring(tab + 1);
        switch (row.charAt(0)) {
            case '+':
                priority.put(row.substring(1, tab), value.split("\t"));
                break;
            case '>':
                links.put(row.substring(1, tab), value.split("\t"));
                longest = Math.max(longest, tab - 1);
                break;
            case '=':
                spellings.put(row.substring(1, tab), value);
                break;
            default:
                String key = row.substring(0, tab);
                common.put(key, value);
                spellings.put(value, key);
        }
    }

    private static String key(String spelling) {
        return spelling == null ? "" : spelling.toLowerCase(Locale.ROOT).replace('ü', 'v');
    }

    String exact(String spelling) {
        return common.getOrDefault(key(spelling), "");
    }

    boolean shortcut(String spelling) {
        return shortcuts.contains(key(spelling));
    }

    String code(String word) {
        return spellings.getOrDefault(word, "");
    }

    // Longest context first. Back off through shorter suffixes to fill a sparse page.
    String[] predict(String context) {
        if (context == null || context.isEmpty()) return EMPTY;
        Set<String> next = new LinkedHashSet<>();
        for (int n = Math.min(longest, context.length()); n > 0; n--) {
            String[] row = links.get(context.substring(context.length() - n));
            if (row == null) continue;
            for (String word : row) {
                next.add(word);
                if (next.size() == NEXT_LIMIT) return next.toArray(EMPTY);
            }
        }
        return next.toArray(EMPTY);
    }

    String[] rank(String spelling, String[] base, String context) {
        String key = key(spelling);
        // Respect explicit boundaries and established shortcuts, including single initials.
        if (key.isEmpty() || key.indexOf('\'') >= 0 || shortcuts.contains(key)) return base;
        String[] promoted = priority.get(key);
        String[] expected = predict(context);
        if (expected.length == 0 && promoted == null) return base;

        Set<String> ranked = new LinkedHashSet<>();
        for (String word : expected) if (key.equals(code(word))) ranked.add(word);
        if (promoted != null) Collections.addAll(ranked, promoted);

        // A contextual prefix can disambiguate a longer sentence or mixed spelling.
        // Only reorder actual native matches here; a valid whole word wins over initials.
        if (ranked.isEmpty() && !common.containsKey(key)) {
            int best = 0;
            String winner = null;
            for (String word : base) {
                for (String suggestion : expected) {
                    if (suggestion.length() > best && word.startsWith(suggestion)) {
                        winner = word;
                        best = suggestion.length();
                    }
                }
            }
            if (winner != null) ranked.add(winner);
        }
        if (ranked.isEmpty()) return base;
        Collections.addAll(ranked, base);
        return ranked.toArray(EMPTY);
    }
}
