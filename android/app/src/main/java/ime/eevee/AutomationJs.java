package ime.eevee;

import java.io.IOException;
import java.nio.charset.StandardCharsets;

/** Synchronous evaluator for a single rule event. Only UTF-8 text crosses the boundary. */
final class AutomationJs {
    private static final int MAX_INPUT = 512 * 1024;
    private AutomationJs() { }

    private static native byte[] execute(byte[] input) throws IOException;

    static String evaluate(String program) throws IOException {
        if (program == null || program.isEmpty() || program.length() > MAX_INPUT)
            throw new IOException("自动化代码为空或过长");
        // JNI modified UTF-8 cannot round-trip the JS engine's ordinary UTF-8 output.
        byte[] source = program.getBytes(StandardCharsets.UTF_8);
        if (source.length > MAX_INPUT) throw new IOException("自动化代码超过 512 KiB");
        try {
            System.loadLibrary("eeveeautomation");
            return new String(execute(source), StandardCharsets.UTF_8);
        } catch (LinkageError unavailable) {
            throw new IOException("此设备无法加载离线自动化引擎", unavailable);
        }
    }
}
