package ime.eevee;

import android.content.Context;
import android.util.AtomicFile;

import java.io.BufferedInputStream;
import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.File;
import java.io.FileNotFoundException;
import java.io.FileOutputStream;
import java.io.IOException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.TreeMap;
import java.util.concurrent.Future;
import java.util.concurrent.ScheduledThreadPoolExecutor;
import java.util.concurrent.TimeUnit;

/** Local aggregate word counts. No editor identifiers, timestamps or input history. */
final class TypingMemory {
    private static final int WORDS = 1536, CHARS = 6, CONTEXTS = 4, CANDIDATES = 60;
    private static final int FORMAT = 1;
    private static final ScheduledThreadPoolExecutor WRITER = new ScheduledThreadPoolExecutor(1);
    static {
        WRITER.setRemoveOnCancelPolicy(true);
        WRITER.setKeepAliveTime(15, TimeUnit.SECONDS);
        WRITER.allowCoreThreadTimeOut(true);
    }

    private static TypingMemory instance;

    static synchronized TypingMemory get(Context context) {
        if (instance == null)
            instance = new TypingMemory(new File(context.getNoBackupFilesDir(), "typing-words.dat"));
        return instance;
    }

    private static final class Entry {
        final String text;
        String code = "", initials = "", alternate = "";
        int uses;
        boolean selected;
        final Map<String, Integer> after = new LinkedHashMap<>();

        Entry(String text) { this.text = text; }

        void follow(String prefix) {
            if (prefix.isEmpty() || prefix.equals(text)) return;
            if (!after.containsKey(prefix) && after.size() == CONTEXTS)
                after.remove(Collections.min(after.entrySet(), Map.Entry.comparingByValue()).getKey());
            after.put(prefix, Math.min(15, after.getOrDefault(prefix, 0) + 1));
        }

        int affinity(String context) {
            int best = 0;
            for (Map.Entry<String, Integer> pair : after.entrySet()) {
                if (context.endsWith(pair.getKey()))
                    best = Math.max(best, pair.getKey().length() * 4 + pair.getValue());
            }
            return best;
        }
    }

    private final AtomicFile file;
    private final LinkedHashMap<String, Entry> words = new LinkedHashMap<>();
    private boolean enabled = true;
    private Runnable onCountChanged;
    private Future<?> pending;
    // Only these references span consecutive picks. The editor explicitly invalidates them.
    private Entry previous, compound;
    private int pieces;

    TypingMemory(File path) {
        file = new AtomicFile(path);
        load();
    }

    synchronized boolean enabled() { return enabled; }
    synchronized int count() { return words.size(); }
    synchronized void watch(Runnable listener) { onCountChanged = listener; }
    synchronized void unwatch(Runnable listener) { if (onCountChanged == listener) onCountChanged = null; }
    synchronized boolean contains(String word) { return enabled && words.containsKey(word); }

    synchronized void setEnabled(boolean value) {
        if (enabled == value) return;
        enabled = value;
        boundary();
        save(true);
    }

    synchronized void clear() {
        words.clear();
        boundary();
        save(true);
    }

    synchronized void forget(String text) {
        if (!han(text)) return;
        boundary();
        Set<String> removed = new HashSet<>();
        removed.add(text);
        words.values().removeIf(entry -> {
            if (entry.text.equals(text) || (!entry.selected && entry.text.contains(text))) {
                removed.add(entry.text);
                return true;
            }
            return false;
        });
        for (Entry entry : words.values()) entry.after.keySet().removeAll(removed);
        words.values().removeIf(entry -> entry.code.isEmpty() && entry.after.isEmpty());
        save(true);
    }

    synchronized void boundary() {
        previous = null;
        compound = null;
        pieces = 0;
    }

    private static boolean han(String value) {
        if (value == null || value.isEmpty() || value.length() > CHARS) return false;
        for (int i = 0; i < value.length(); i++) {
            char c = value.charAt(i);
            if (c < '\u4e00' || c > '\u9fff') return false;
        }
        return true;
    }

    private static String normalize(String input) {
        if (input == null || input.length() > CHARS * 7) return "";
        String code = input.toLowerCase(Locale.ROOT).replace('ü', 'v').replace("'", "");
        if (code.length() > CHARS * 6) return "";
        for (int i = 0; i < code.length(); i++) {
            char c = code.charAt(i);
            if (c < 'a' || c > 'z') return "";
        }
        return code;
    }

    synchronized void learn(String spelling, String word, String before) {
        if (!enabled || !han(word)) {
            boundary();
            return;
        }
        String code = normalize(spelling);
        if (spelling != null && !spelling.isEmpty() &&
                (code.length() < word.length() || code.length() > word.length() * 6)) {
            boundary();
            return;
        }
        String context = before == null ? "" : before;
        if (previous != null && !context.endsWith(previous.text)) boundary();
        // Link the previous selected word, never the incoming editor buffer. For a standalone
        // prediction from the editor, take at most the final two Han characters.
        String prefix = previous == null ? context.substring(Math.max(0, context.length() - 2)) : previous.text;
        if (previous != null && previous.text.length() == 1 && compound != null
                && context.endsWith(compound.text)) prefix = compound.text;
        if (!han(prefix)) prefix = "";
        if (code.isEmpty() && prefix.isEmpty() && !words.containsKey(word)) {
            boundary();
            return;
        }

        Entry current = touch(word, code, initials(spelling, word.length()), true);
        current.follow(prefix);
        // At most three adjacent selections can form one short term. Do not recursively
        // concatenate an unbounded run of text or combine picks across cursor changes.
        Entry left = pieces < 3 && compound != null && context.endsWith(compound.text)
                ? compound : previous;
        if (left != null && !left.code.isEmpty() && !current.code.isEmpty()
                && left.text.length() + word.length() <= CHARS && !left.text.equals(word)) {
            pieces = left == compound ? pieces + 1 : 2;
            compound = touch(left.text + word, left.code + current.code,
                    left.initials + current.initials, false);
        } else {
            pieces = 1;
            compound = current;
        }
        previous = current;
        save(false);
    }

    private Entry touch(String word, String code, String initials, boolean selected) {
        Entry entry = words.remove(word);
        if (entry == null) entry = new Entry(word);
        if (!code.isEmpty()) {
            // A later initials-only pick must not overwrite the known full pronunciation.
            if (code.length() > entry.code.length() || entry.code.isEmpty()) {
                if (!entry.code.equals(initials)) entry.alternate = entry.code;
                entry.code = code;
                entry.initials = initials;
            } else if (!code.equals(entry.code) && !code.equals(entry.initials)) {
                entry.alternate = code;
            }
            if (selected) {
                for (Entry other : words.values()) {
                    if (other.uses > 1 && (other.code.equals(code) || other.alternate.equals(code)))
                        other.uses = Math.max(entry.uses == 0 ? 2 : 1, other.uses / 3);
                }
            }
        }
        entry.selected |= selected;
        entry.uses = Math.min(12, entry.uses + 1);
        if (words.size() >= WORDS) {
            Entry victim = Collections.min(words.values(),
                    (a, b) -> Integer.compare(a.uses + (a.selected ? 1 : 0), b.uses + (b.selected ? 1 : 0)));
            words.remove(victim.text);
        }
        words.put(word, entry);
        return entry;
    }

    private static final class Match {
        final Entry entry;
        final int score;
        final int position;

        Match(Entry entry, int score, int position) {
            this.entry = entry;
            this.score = score;
            this.position = position;
        }
    }

    synchronized String[] rank(String spelling, String[] base, String context) {
        if (base == null) base = new String[0];
        String code = normalize(spelling);
        if (!enabled || code.isEmpty() || words.isEmpty()) return base;
        String before = context == null ? "" : context;
        List<Match> choices = new ArrayList<>();
        for (Entry entry : words.values()) {
            boolean exact = entry.code.equals(code) || entry.alternate.equals(code) || entry.initials.equals(code);
            if (!exact && !(code.length() >= 2 && entry.initials.startsWith(code))
                    && !(code.length() >= 3 && entry.code.startsWith(code))) continue;
            int affinity = entry.affinity(before);
            int score = (exact ? 1000 : 0) + affinity * 16 + entry.uses * 4
                    + (entry.selected ? 2 : 0) + (entry.code.equals(code) ? 1 : 0);
            // A single selection reaches the first few candidates. Require a repeat, a known
            // context or an existing first place to displace the dictionary's default.
            boolean promote = entry.uses >= 2 || affinity > 0
                    || (base.length > 0 && entry.text.equals(base[0]));
            choices.add(new Match(entry, score, !exact ? 3 : promote ? 0 : 1));
        }
        if (choices.isEmpty()) return base;
        choices.sort((a, b) -> Integer.compare(a.score, b.score));
        Set<String> merged = new LinkedHashSet<>();
        int cursor = 0, inserted = 0;
        for (int i = choices.size() - 1; i >= 0 && inserted < 4; i--, inserted++) {
            Match match = choices.get(i);
            while (cursor < base.length && merged.size() < match.position) merged.add(base[cursor++]);
            merged.add(match.entry.text);
        }
        while (cursor < base.length && merged.size() < CANDIDATES) merged.add(base[cursor++]);
        return merged.toArray(new String[0]);
    }

    synchronized String[] predict(String context) {
        if (!enabled || context == null || context.isEmpty()) return new String[0];
        List<Match> choices = new ArrayList<>();
        for (Entry entry : words.values()) {
            int value = entry.affinity(context);
            if (value > 0) choices.add(new Match(entry, value * 16 + entry.uses, 0));
        }
        choices.sort((a, b) -> Integer.compare(a.score, b.score));
        String[] result = new String[Math.min(7, choices.size())];
        for (int i = 0; i < result.length; i++) result[i] = choices.get(choices.size() - 1 - i).entry.text;
        return result;
    }

    // Pinyin finals from the bundled reading table. Use the selected Han count to disambiguate
    // adjacent syllables, retaining apostrophe boundaries and accepting mixed initials.
    private static final Set<String> FINALS = new HashSet<>(Arrays.asList((
            "a ai an ang ao e ei en eng er i ia ian iang iao ie in ing iong iu o ong ou " +
            "u ua uai uan uang ue ui un uo v ve").split(" ")));

    private static boolean syllable(String value) {
        if (value.length() == 1 || value.equals("hm")) return true;
        int start = "aeo".indexOf(value.charAt(0)) >= 0 ? 0 : 1;
        if ("zcs".indexOf(value.charAt(0)) >= 0 && value.charAt(1) == 'h') start++;
        return start == value.length() || FINALS.contains(value.substring(start));
    }

    private static String initials(String spelling, int count) {
        if (spelling == null || spelling.isEmpty()) return "";
        String input = spelling.toLowerCase(Locale.ROOT).replace('ü', 'v');
        int n = input.length();
        if (count == 1) return normalize(input).substring(0, 1);
        String[][] best = new String[n + 1][count + 1];
        int[][] costs = new int[n + 1][count + 1];
        best[0][0] = "";
        for (int i = 0; i < n; i++) {
            int start = input.charAt(i) == '\'' ? i + 1 : i;
            for (int j = start + 1; j <= Math.min(start + 6, n); j++) {
                String part = input.substring(start, j);
                if (part.endsWith("'")) break;
                if (!syllable(part)) continue;
                int penalty = part.length() == 1 && "aeo".indexOf(part.charAt(0)) < 0 ? 10 : 0;
                if (i > 0 && i == start && "aeo".indexOf(part.charAt(0)) >= 0) penalty++;
                for (int k = 1; k <= count; k++) {
                    if (best[i][k - 1] == null) continue;
                    int cost = costs[i][k - 1] + penalty;
                    if (best[j][k] == null || cost < costs[j][k]) {
                        costs[j][k] = cost;
                        best[j][k] = best[i][k - 1] + part.charAt(0);
                    }
                }
            }
        }
        return best[n][count] == null ? "" : best[n][count];
    }

    // Coalesce normal picks; explicit privacy actions jump ahead of the pending timer.
    // A single writer preserves ordering even when clear() races an in-flight file write.
    private void save(boolean now) {
        if (onCountChanged != null) onCountChanged.run();
        if (pending != null) {
            if (!now) return;
            pending.cancel(false);
        }
        pending = WRITER.schedule(this::write, now ? 0 : 500, TimeUnit.MILLISECONDS);
    }

    synchronized Future<?> flush() {
        save(true);
        return pending;
    }

    private synchronized byte[] snapshot() throws IOException {
        pending = null;
        if (enabled && words.isEmpty()) return null;
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        try (DataOutputStream out = new DataOutputStream(buffer)) {
            out.writeByte(FORMAT);
            out.writeBoolean(enabled);
            out.writeShort(words.size());
            // Sort by word instead of serializing the order of the user's last selections.
            for (Entry entry : new TreeMap<>(words).values()) {
                out.writeUTF(entry.text);
                out.writeUTF(entry.code);
                out.writeUTF(entry.initials);
                out.writeUTF(entry.alternate);
                out.writeByte(entry.uses);
                out.writeBoolean(entry.selected);
                out.writeByte(entry.after.size());
                for (Map.Entry<String, Integer> pair : entry.after.entrySet()) {
                    out.writeUTF(pair.getKey());
                    out.writeByte(pair.getValue());
                }
            }
        }
        return buffer.toByteArray();
    }

    private void write() {
        FileOutputStream output = null;
        try {
            byte[] bytes = snapshot();
            if (bytes == null) {
                file.delete();
                return;
            }
            output = file.startWrite();
            output.write(bytes);
            file.finishWrite(output);
        } catch (IOException failure) {
            if (output != null) file.failWrite(output);
        }
    }

    private void load() {
        try (DataInputStream in = new DataInputStream(new BufferedInputStream(file.openRead()))) {
            if (in.available() > WORDS * 224 || in.readUnsignedByte() != FORMAT) throw new IOException();
            enabled = in.readBoolean();
            int count = in.readUnsignedShort();
            if (count > WORDS) throw new IOException();
            for (int i = 0; i < count; i++) {
                Entry entry = new Entry(in.readUTF());
                entry.code = in.readUTF();
                entry.initials = in.readUTF();
                entry.alternate = in.readUTF();
                entry.uses = in.readUnsignedByte();
                entry.selected = in.readBoolean();
                int pairs = in.readUnsignedByte();
                if (!han(entry.text) || !entry.code.equals(normalize(entry.code))
                        || !entry.initials.equals(normalize(entry.initials)) || entry.initials.length() > CHARS
                        || !entry.alternate.equals(normalize(entry.alternate))
                        || entry.uses < 1 || entry.uses > 12 || pairs > CONTEXTS) throw new IOException();
                for (int j = 0; j < pairs; j++) {
                    String prefix = in.readUTF();
                    int weight = in.readUnsignedByte();
                    if (!han(prefix) || weight < 1 || weight > 15) throw new IOException();
                    entry.after.put(prefix, weight);
                }
                words.put(entry.text, entry);
            }
            if (in.read() != -1) throw new IOException();
        } catch (FileNotFoundException freshInstall) {
            enabled = !file.getBaseFile().exists();
        } catch (IOException damaged) {
            words.clear();
            enabled = false;
        }
    }
}
