package ime.eevee;

import android.content.Context;
import android.media.AudioAttributes;
import android.media.AudioManager;
import android.os.VibrationEffect;
import android.os.Vibrator;
import android.provider.Settings;
import android.view.HapticFeedbackConstants;
import android.view.View;

/** Feedback for the typing surface only. A missing motor or sound service must never interrupt input. */
final class KeyFeedback {
    private static final AudioAttributes TOUCH = new AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_ASSISTANCE_SONIFICATION)
            .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build();
    private final TypingPrefs prefs;
    private final AudioManager audio;
    private final Vibrator motor;

    KeyFeedback(Context context) {
        prefs = TypingPrefs.get(context);
        audio = context.getSystemService(AudioManager.class);
        motor = context.getSystemService(Vibrator.class);
    }

    @SuppressWarnings("deprecation") // Touch attributes also work on Android 8–12.
    void tactile(View view) {
        int level = prefs.haptics();
        if (level == 0 || !view.isHapticFeedbackEnabled()) return;
        try {
            if (level == 1 || motor == null || !motor.hasVibrator()) {
                view.performHapticFeedback(HapticFeedbackConstants.KEYBOARD_TAP);
                return;
            }
            if (Settings.System.getInt(view.getContext().getContentResolver(),
                    Settings.System.HAPTIC_FEEDBACK_ENABLED, 1) == 0) return;
            int duration = level == 2 ? 5 : level == 3 ? 10 : 16;
            int strength = level == 2 ? 55 : level == 3 ? 125 : 210;
            motor.vibrate(VibrationEffect.createOneShot(duration,
                    motor.hasAmplitudeControl() ? strength : VibrationEffect.DEFAULT_AMPLITUDE), TOUCH);
        } catch (RuntimeException ignored) {
            // Some vendor drivers reject one-shot effects.
        }
    }

    void press(View view, String key) {
        tactile(view);
        int volume = prefs.sound();
        if (volume <= 0 || audio == null) return;
        try {
            if (audio.getRingerMode() != AudioManager.RINGER_MODE_NORMAL ||
                    audio.isStreamMute(AudioManager.STREAM_SYSTEM) ||
                    Settings.System.getInt(view.getContext().getContentResolver(),
                            Settings.System.SOUND_EFFECTS_ENABLED, 1) == 0) return;
            int effect = switch (key) {
                case "⌫" -> AudioManager.FX_KEYPRESS_DELETE;
                case "空格" -> AudioManager.FX_KEYPRESS_SPACEBAR;
                case "换行", "回车", "发送", "完成", "搜索", "下一项", "前往" -> AudioManager.FX_KEYPRESS_RETURN;
                default -> AudioManager.FX_KEYPRESS_STANDARD;
            };
            audio.playSoundEffect(effect, Math.min(100, volume) / 100f);
        } catch (RuntimeException ignored) {
            // Respect devices where UI sound effects are unavailable.
        }
    }
}
