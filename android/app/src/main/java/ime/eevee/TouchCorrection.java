package ime.eevee;

import java.util.Arrays;

/** A single adjacent-key alternative. Keeps the user's raw spelling and exact words intact. */
final class TouchCorrection {
    private static final String[] ROWS = {"qwertyuiop", "asdfghjkl", "zxcvbnm"};
    private static final float[] OFFSET = {0f, .5f, 1.5f};
    private final float[] dx = new float[48], dy = new float[48];
    private int length;

    void touch(int at, float x, float y) {
        if (at < 0 || at >= dx.length) return;
        dx[at] = Math.max(-.65f, Math.min(.65f, x - .5f));
        dy[at] = Math.max(-.65f, Math.min(.65f, y - .5f));
        length = at + 1;
    }

    void truncate(int size) {
        if (size < length) {
            Arrays.fill(dx, size, length, 0);
            Arrays.fill(dy, size, length, 0);
            length = size;
        }
    }

    static final class Offer {
        final String spelling, word;
        final float confidence;
        Offer(String spelling, String word, float confidence) {
            this.spelling = spelling;
            this.word = word;
            this.confidence = confidence;
        }
    }

    Offer find(String code, ChatLexicon lexicon) {
        if (lexicon == null || code.length() < 4 || code.length() > 22 || length == 0
                || code.indexOf('\'') >= 0) return null;
        Offer best = null;
        // A clear tap on the wrong key can still produce an impossible spelling. Only
        // offer a unique whole-word neighbour in that case, never as the first choice.
        boolean rescue = code.length() >= 5 && lexicon.exact(code).isEmpty() && !lexicon.shortcut(code);
        Offer fallback = null;
        boolean ambiguous = false;
        char[] keys = code.toCharArray();
        for (int i = 0; i < Math.min(keys.length, length); i++) {
            float x = dx[i], y = dy[i];
            if (!rescue && Math.max(Math.abs(x), Math.abs(y)) < .26f) continue;
            char original = keys[i];
            int row = 0;
            while (row < ROWS.length && ROWS[row].indexOf(original) < 0) row++;
            if (row >= ROWS.length) continue;
            float center = ROWS[row].indexOf(original) + OFFSET[row];
            for (int r = Math.max(0, row - 1); r <= Math.min(2, row + 1); r++) {
                int first = Math.max(0, (int) Math.ceil(center - OFFSET[r] - 1));
                for (int j = first; j < ROWS[r].length() && j + OFFSET[r] <= center + 1; j++) {
                    float u = j + OFFSET[r] - center, v = r - row;
                    float distance = u * u + v * v;
                    if (distance == 0 || distance > 1.25f) continue;
                    // Projection toward the neighbour's centre, normalized by inter-key spacing.
                    float score = (x * u + y * v) / distance;
                    if ((score < .27f && !rescue) || (best != null && best.confidence >= score)) continue;
                    keys[i] = ROWS[r].charAt(j);
                    String alternative = new String(keys);
                    keys[i] = original;
                    String word = lexicon.exact(alternative);
                    if (word.length() < 2) continue;
                    if (score >= .27f) best = new Offer(alternative, word, score);
                    else if (fallback == null) fallback = new Offer(alternative, word, 0);
                    else if (!fallback.word.equals(word)) ambiguous = true;
                }
            }
        }
        return best != null || ambiguous ? best : fallback;
    }
}
