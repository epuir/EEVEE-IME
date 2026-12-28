package ime.eevee;

import android.content.Context;
import android.text.InputType;

import java.util.Arrays;
import java.util.HashSet;

/** Exercise the packaged asset and JNI bridge in the target application. */
public final class KeyboardChecks {
    public static void run(Context context) {
        if (!Pinyin.prepare(context)) throw new AssertionError("Cannot open the packaged dictionary");
        for (String[] sample : new String[][] {
                {"nihaosj", "你好世界"}, {"woxiangquly", "我想去旅游"},
                {"zhguo", "中国"}, {"zhongwenshurufa", "中文输入法"},
                {"xi'an", "西安"}, {"nhao", "你好"}, {"nh", "你好"}
        }) {
            String[] words = Pinyin.candidates(sample[0]);
            if (words.length == 0 || !sample[1].equals(words[0])
                    || new HashSet<>(Arrays.asList(words)).size() != words.length) {
                throw new AssertionError("Unexpected candidates for " + sample[0]);
            }
        }
        if (Pinyin.candidates("w''o").length != 0 || Pinyin.candidates("").length != 0) {
            throw new AssertionError("Invalid spelling accepted");
        }
        for (int variation : new int[] {
                InputType.TYPE_TEXT_VARIATION_PASSWORD, InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD,
                InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD
        }) {
            if (!KeyboardService.isPassword(InputType.TYPE_CLASS_TEXT | variation)) {
                throw new AssertionError("Unrecognized password variation " + variation);
            }
        }
        if (!KeyboardService.isPassword(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_VARIATION_PASSWORD)
                || KeyboardService.isPassword(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI)
                || KeyboardService.isPassword(InputType.TYPE_CLASS_TEXT)) {
            throw new AssertionError("Incorrect editor classification");
        }
    }
}
