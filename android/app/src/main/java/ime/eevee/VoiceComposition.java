package ime.eevee;

import android.view.inputmethod.InputConnection;

/** One provisional composing span in the initiating editor. Never delete surrounding text. */
final class VoiceComposition {
    private final InputConnection target;
    private boolean composing;
    private boolean enabled;

    VoiceComposition(InputConnection target, int start, int end) {
        this.target = target;
        // Don't overwrite an existing selection with a hypothesis that the user may cancel.
        enabled = start >= 0 && start == end;
    }

    boolean preview(InputConnection current, String words) {
        if (current != target) return false;
        if (!enabled) return true;
        if (target.setComposingText(words, 1)) {
            composing = true;
            return true;
        }
        enabled = false; // Editor rejected composing. The keyboard can still preview the text.
        return !composing;
    }

    boolean selectionChanged(int start, int end, int composingStart, int composingEnd) {
        if (!composing) return true;
        if (composingStart < 0 || composingEnd <= composingStart) {
            // The app already ended composition. Don't append the sentence a second time.
            composing = false;
            return false;
        }
        return start == end && end == composingEnd;
    }

    boolean finish(InputConnection current, String words) {
        if (current != target) return false;
        boolean accepted = target.commitText(words, 1);
        if (!accepted && composing) target.finishComposingText();
        composing = false;
        return accepted;
    }

    void discard(InputConnection current) {
        if (composing && current == target) {
            target.setComposingText("", 1);
            target.finishComposingText();
        }
        composing = false;
    }
}
