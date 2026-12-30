package ime.eevee;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;

import java.io.IOException;
import java.util.UUID;

/** Offline only. Verify the entire command set against a synthetic stream and private test state. */
final class DeviceActionChecks {
    static void run(Context target) throws Exception {
        for (DeviceAction action : DeviceAction.values()) {
            check(DeviceAction.match(action.title) == action, "route " + action);
        }
        check(DeviceAction.match("<请帮我查看手机电池温度>") == DeviceAction.BATTERY, "battery");
        check(DeviceAction.match("查一下剩余内存") == DeviceAction.MEMORY, "memory");
        check(DeviceAction.match("看看手机还剩多少存储空间？") == DeviceAction.STORAGE, "storage");
        check(DeviceAction.match("查看屏幕 DPI") == DeviceAction.DISPLAY, "density");
        check(DeviceAction.match("我想把屏幕休眠时间改成两分钟") == DeviceAction.TIMEOUT_2M, "set");
        check(DeviceAction.match("设置十分钟后自动熄屏") == DeviceAction.TIMEOUT_10M, "set first");
        check(DeviceAction.match("还原原来的息屏时长") == DeviceAction.RESTORE_TIMEOUT, "restore");
        for (String invalid : new String[]{"", "手机", "内存不足怎么办", "不要设置30秒息屏", "设置30秒倒计时", "清理内存",
                "屏幕永不关闭", "自动息屏设为0秒", "自动息屏设为5分钟", "设置2分钟后锁屏", "查看电量; echo 1",
                "恢复自动息屏\n", "查看屏幕分辨率然后重启", "adb shell wm size", "帮我写个脚本查看电池温度"}) {
            check(DeviceAction.match(invalid) == null, "unrelated action " + invalid);
        }

        String isolated = "test_device_actions_" + UUID.randomUUID();
        Context app = new ContextWrapper(target) {
            @Override public SharedPreferences getSharedPreferences(String name, int mode) {
                return super.getSharedPreferences(isolated, mode);
            }
        };
        FakeShell test = new FakeShell();
        try {
            String battery = DeviceAction.BATTERY.perform(app, test);
            check(battery.contains("75%") && battery.contains("31.6") && !battery.contains("other"), "filtered level and scale");
            check(DeviceAction.MEMORY.perform(app, test).contains("2.00 GiB"), "available memory");
            check(DeviceAction.STORAGE.perform(app, test).contains("3.50 GiB"), "partition");
            check(DeviceAction.STORAGE.perform(app, command -> test.run(command).replace("/data", "/data/user/0"))
                    .contains("3.50 GiB"), "user mount");
            rejected(DeviceAction.TIMEOUT_2M, app, command -> "2147483647");
            String display = DeviceAction.DISPLAY.perform(app, test);
            check(display.contains("1080 × 2400") && display.contains("420 dpi"), "overridden display");
            check(test.writes == 0 && !DeviceAction.DISPLAY.writes && DeviceAction.TIMEOUT_2M.writes
                    && DeviceAction.RESTORE_TIMEOUT.writes, "read-only actions");
            for (DeviceAction action : DeviceAction.values()) {
                rejected(action, app, command -> "untrusted response");
            }
            rejected(DeviceAction.TIMEOUT_30S, app, command -> "30000; untrusted response");
            rejected(DeviceAction.MEMORY, app, command -> "MemTotal: 100 kB\nMemAvailable: 200 kB");
            rejected(DeviceAction.BATTERY, app, command -> "level: 250\nscale: 100\ntemperature: 312");

            test.timeout = 12345;
            rejected(DeviceAction.TIMEOUT_2M, app, test);
            check(test.writes == 0, "leave custom value alone");
            test.timeout = 15000;
            DeviceAction.TIMEOUT_30S.perform(app, test);
            DeviceAction.TIMEOUT_30S.perform(app, test);
            check(test.timeout == 30000 && test.writes == 1, "skip duplicate");
            DeviceAction.TIMEOUT_2M.perform(app, test);
            check(test.timeout == 120000, "update");
            test.deny = true;
            rejected(DeviceAction.TIMEOUT_10M, app, test);
            check(test.timeout == 120000, "failed readback");
            test.deny = false;
            DeviceAction.RESTORE_TIMEOUT.perform(app, test);
            check(test.timeout == 15000, "restore original after multiple changes");
            rejected(DeviceAction.RESTORE_TIMEOUT, app, test);
            test.interrupt = true;
            rejected(DeviceAction.TIMEOUT_10M, app, test);
            check(test.timeout == 600000, "loss after write");
            test.interrupt = false;
            DeviceAction.RESTORE_TIMEOUT.perform(app, test);
            check(test.timeout == 15000, "recover after interruption");
            DeviceAction.TIMEOUT_30S.perform(app, test);
            test.timeout = 60000;
            rejected(DeviceAction.RESTORE_TIMEOUT, app, test);
            check(test.timeout == 60000, "do not overwrite external change");
        } finally {
            target.deleteSharedPreferences(isolated);
        }
    }

    private static void rejected(DeviceAction action, Context app, DeviceAction.Shell shell) {
        try {
            action.perform(app, shell);
            throw new AssertionError("Device action should fail " + action);
        } catch (IOException expected) {
            check(!expected.getMessage().contains("untrusted response"), "raw data not displayed");
        }
    }

    private static final class FakeShell implements DeviceAction.Shell {
        int timeout = 15000, writes;
        boolean deny, interrupt;

        @Override public String run(String command) throws IOException {
            return switch (command) {
                case "dumpsys battery" -> "other\r\n  level: 150\r\n  scale: 200\r\n  temperature: 316\r\n";
                case "cat /proc/meminfo" -> "MemTotal:     8388608 kB\nMemAvailable: 2097152 kB\n";
                case "df -k /data" -> "Filesystem 1K-blocks Used Available Use% Mounted on\n"
                        + "/dev/block/example  8388608  4718592  3670016  56% /data\r\n";
                case "wm size" -> "Physical size: 1200x2670\nOverride size: 1080x2400";
                case "wm density" -> "Physical density: 440\r\nOverride density: 420\r\n";
                case "settings --user current get system screen_off_timeout" -> timeout + "\r\n";
                case "settings --user current put system screen_off_timeout 15000" -> change(15000);
                case "settings --user current put system screen_off_timeout 30000" -> change(30000);
                case "settings --user current put system screen_off_timeout 120000" -> change(120000);
                case "settings --user current put system screen_off_timeout 600000" -> change(600000);
                default -> throw new AssertionError("Unexpected device command " + command);
            };
        }

        private String change(int time) throws IOException {
            writes++;
            if (!deny) timeout = time;
            if (interrupt) throw new IOException("连接中断");
            return "";
        }
    }

    private static void check(boolean ok, String reason) {
        if (!ok) throw new AssertionError("Device action: " + reason);
    }
}
