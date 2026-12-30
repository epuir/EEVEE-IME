package ime.eevee;

import android.content.Context;
import java.util.ArrayDeque;
import java.util.Arrays;
import java.util.LinkedHashSet;
import java.util.Set;

/** Per-editor state. Only successful Chinese conversions made in this session provide context. */
final class TypingSession {
    private static final String[] EMPTY = {};
    private final TypingPrefs prefs;
    private final TypingMemory memory;
    final TouchCorrection touches = new TouchCorrection();
    private final ArrayDeque<Integer> awaitingSelection = new ArrayDeque<>();
    private String context = "";
    private String[] predictions = EMPTY;
    private TouchCorrection.Offer correction;
    ChatLexicon lexicon;

    TypingSession(Context application) {
        this(TypingPrefs.get(application), TypingMemory.get(application));
    }

    TypingSession(TypingPrefs prefs, TypingMemory memory) {
        this.prefs = prefs;
        this.memory = memory;
    }

    void boundary() {
        context = "";
        awaitingSelection.clear();
        predictions = EMPTY;
        correction = null;
        touches.truncate(0);
        memory.boundary();
    }

    // An editor may coalesce several consecutive commits into one selection callback.
    boolean moved(int start, int end) {
        if (context.isEmpty()) return false;
        if (start == end && awaitingSelection.contains(start)) {
            while (awaitingSelection.removeFirst() != start) { /* drain acknowledged edits */ }
            return false;
        }
        boundary();
        return true;
    }

    String[] rank(String spelling, String[] plain, boolean personalized) {
        correction = null;
        touches.truncate(spelling.length());
        if (spelling.isEmpty()) return EMPTY;
        predictions = EMPTY;
        String prefix = personalized && prefs.prediction() ? context : "";
        String[] words = lexicon == null ? plain : lexicon.rank(spelling, plain, prefix);
        if (!personalized) return words;
        words = memory.rank(spelling, words, prefix);
        if (!prefs.correction() || lexicon == null) return words;
        TouchCorrection.Offer suggested = touches.find(spelling, lexicon);
        if (suggested == null || (words.length > 0 && words[0].equals(suggested.word))) return words;
        boolean protect = words.length > 0 && (lexicon.shortcut(spelling)
                || !lexicon.exact(spelling).isEmpty() || memory.contains(words[0]));
        int index = protect || suggested.confidence < .42f ? 1 : 0;
        Set<String> result = new LinkedHashSet<>();
        if (index == 1 && words.length > 0) result.add(words[0]);
        result.add(suggested.word);
        result.addAll(Arrays.asList(words));
        correction = suggested;
        return result.toArray(EMPTY);
    }

    boolean corrected(String word) { return correction != null && word.equals(correction.word); }

    boolean learned(String word) { return memory.contains(word); }

    void forget(String word) {
        memory.forget(word);
        if (!context.isEmpty()) predict();
    }

    void committed(String code, String word, int start) {
        if (word.isEmpty() || !word.matches("[一-鿿]+")) {
            boundary();
            return;
        }
        if (corrected(word)) code = correction.spelling;
        else if (code.isEmpty() && lexicon != null) code = lexicon.code(word);
        memory.learn(code, word, context);
        context += word;
        if (context.length() > 20) context = context.substring(context.length() - 20);
        int at = awaitingSelection.isEmpty() ? start : awaitingSelection.getLast();
        if (at >= 0) {
            if (awaitingSelection.size() >= 16) awaitingSelection.removeFirst();
            awaitingSelection.addLast(at + word.length());
        }
        predict();
    }

    private void predict() {
        if (lexicon == null || !prefs.prediction()) {
            predictions = EMPTY;
            return;
        }
        Set<String> next = new LinkedHashSet<>();
        next.addAll(Arrays.asList(memory.predict(context)));
        next.addAll(Arrays.asList(lexicon.predict(context)));
        next.remove("");
        predictions = next.toArray(EMPTY);
        if (predictions.length > 12) predictions = Arrays.copyOf(predictions, 12);
    }

    String[] predictions() { return predictions; }
    void dismiss() { predictions = EMPTY; }
}
