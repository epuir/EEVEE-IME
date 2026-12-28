package ime.eevee;

import android.app.Activity;
import android.app.Instrumentation;
import android.os.Bundle;
import java.io.File;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

/** Offline checks; do not contact any AI service or change the user's IME. */
public final class DeviceChecks extends Instrumentation {
    @Override public void onCreate(Bundle args) {
        super.onCreate(args);
        start();
    }

    @Override public void onStart() {
        Bundle report = new Bundle();
        try {
            KeyboardChecks.run(getTargetContext());
            AiChecks.run();
            TaskChecks.run(getTargetContext());
            runOnMainSync(() -> OverlayChecks.run(getTargetContext()));
            check(false, TaskBook.SCRIPTS[0], TaskBook.INPUTS[0], 0, "3 小林");
            check(true, TaskBook.SCRIPTS[1], TaskBook.INPUTS[1], 0, "平均数 25");
            check(false, "printf 'ok:'; cat; exit 7", "你好", 7, "ok:你好");
            check(false, "for i in 3 1 2; do echo $i; done | sort | head -n 2", "", 0, "1\n2");
            check(false, "help", "", 0, "grep");
            check(false, "echo 'a' | wc -l", "", 0, "1");
            check(false, "sleep 20", "", -1, "已停止运行");
            check(false, "echo ready", "", 0, "ready");
            check(false, "unknown_command_eevee", "", 127, "不支持");
            check(false, "seq 20000", "", 1, "已截断");
            check(false, "if then", "", 2, "shell");
            check(true, "import math, sys, json\nprint(math.factorial(5), json.dumps([1]), input())",
                    "伊布", 0, "120 [1] 伊布");
            check(true, "print(1/0)", "", 1, "ZeroDivisionError");
            check(true, "from collections import Counter\nprint(Counter('abcd')['a'])", "", 0, "1");
            check(true, "import csv, zlib, random, statistics, re, unicodedata\n"
                    + "print(statistics.mean([1, 3]), unicodedata.normalize('NFC', input()))",
                    "你好🌿", 0, "2 你好🌿");
            check(true, "print('x' * 33000)", "", 1, "已截断");
            File marker = File.createTempFile("isolation", ".txt", getTargetContext().getFilesDir());
            try {
                check(false, "test -r '" + marker + "' && echo LEAK || echo isolated", "", 0, "isolated");
                check(true, "import os\nprint(os.access('" + marker + "', os.R_OK))", "", 0, "False");
            } finally {
                marker.delete();
            }
            report.putString("stream", "\nPASS: pinyin, passwords, AI protocol, task revisions, overlay rendering, samples, history, favorites, shell, Python, isolated files, cancel and restart\n");
            finish(Activity.RESULT_OK, report);
        } catch (Throwable failure) {
            report.putString("stream", "\nFAIL: " + android.util.Log.getStackTraceString(failure) + "\n");
            finish(Activity.RESULT_CANCELED, report);
        }
    }

    private void check(boolean python, String script, String stdin, int status, String expected) throws Exception {
        CountDownLatch finished = new CountDownLatch(1);
        String[] failure = {null};
        runOnMainSync(() -> {
            ScriptRunner worker = new ScriptRunner(getTargetContext(), python, script, stdin, (code, text) -> {
                if (status != code || !text.contains(expected)) {
                    failure[0] = script + " returned " + code + " [" + text + "], expected " + status + " [" + expected + "]";
                }
                finished.countDown();
            });
            worker.start();
            if (status == -1) new android.os.Handler(android.os.Looper.getMainLooper()).postDelayed(worker::cancel, 350);
        });
        if (!finished.await(35, TimeUnit.SECONDS)) throw new AssertionError("No callback");
        if (failure[0] != null) throw new AssertionError(failure[0]);
    }
}
