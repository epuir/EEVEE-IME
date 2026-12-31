package ime.eevee;

import java.io.IOException;

/** Executes the packaged JNI library rather than an alternate desktop JS runtime. */
final class AutomationJsChecks {
    private static void rejected(String program, String reason) throws Exception {
        try {
            AutomationJs.evaluate(program);
            throw new AssertionError("Automation script unexpectedly accepted");
        } catch (IOException expected) {
            if (!expected.getMessage().contains(reason)) throw expected;
        }
    }

    static void run() throws Exception {
        String value = AutomationJs.evaluate("""
                (() => {
                    globalThis.transientKey = 123;
                    const events = [{battery: 90}, {battery: 38}, {battery: 15}];
                    return JSON.stringify(['伊布✨🚀',events.filter(e=>e.battery<40).map(e=>e.battery)]);
                })()
                """);
        if (!"[\"伊布✨🚀\",[38,15]]".equals(value)) throw new AssertionError("JS UTF-8 " + value);
        String isolated = AutomationJs.evaluate("""
                JSON.stringify(['transientKey','std','os','require','fetch','WebSocket','document',
                    'Android','java','process','setTimeout'].every(name => !(name in globalThis)))
                """);
        if (!"true".equals(isolated)) throw new AssertionError("JS isolation");
        rejected("(() =>", "编译");
        rejected("Promise.resolve(1)", "同步");
        rejected("throw { toString() { while(true) {} } }", "异常");
        rejected("'文'.repeat(24000)", "64 KiB");
        rejected("JSON.stringify(new Uint8Array(32 * 1024 * 1024).length)", "内存");
        rejected("function recurse(){ return 1+recurse() } recurse()", "异常");
        rejected("while (true) {}", "超时");
        if (!"42".equals(AutomationJs.evaluate("JSON.stringify(6 * 7)")))
            throw new AssertionError("JS runtime did not recover");
    }
}
