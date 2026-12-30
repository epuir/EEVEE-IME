package ime.eevee;

import android.content.Context;
import android.content.ComponentName;
import android.content.pm.ActivityInfo;
import java.io.IOException;

final class DeviceBridgeChecks {
    static void run(Context context) throws Exception {
        android.content.pm.ProviderInfo provider = context.getPackageManager().getProviderInfo(
                new ComponentName(context, ToneProvider.class), 0);
        check(!provider.exported && !provider.grantUriPermissions
                && provider.processName.equals(context.getPackageName() + ":device_bridge"));
        ActivityInfo page = context.getPackageManager().getActivityInfo(
                new ComponentName(context, DeviceBridgeActivity.class), 0);
        check(!page.exported && page.processName.equals(context.getPackageName() + ":device_bridge"));
        check(DeviceAction.opensBridge("打开本机 ADB") && DeviceAction.opensBridge("增强权限"));
        check(!DeviceAction.opensBridge("adb shell") && !DeviceAction.opensBridge("打开微信"));
        check(DeviceAction.pairingInput("配对码 123456") && DeviceAction.pairingInput("adb pair 127.0.0.1:34962"));
        check(!DeviceAction.pairingInput("查看电池温度"));
        check(DeviceBridge.validPort(37099) && DeviceBridge.validPort(65535));
        for (int port : new int[]{-1, 0, 80, 5555, 65536}) {
            check(!DeviceBridge.validPort(port));
            try {
                DeviceBridge.pair(context, port, "123456");
                throw new AssertionError("Invalid port accepted");
            } catch (IOException expected) { check(!expected.getMessage().contains("123456")); }
        }
        for (String pin : new String[]{null, "12345", "1234567", "00x000", "123456\n"}) {
            try {
                DeviceBridge.pair(context, 37099, pin);
                throw new AssertionError("Invalid PIN accepted");
            } catch (IOException expected) { check(!DeviceBridge.connected()); }
        }
        for (DeviceAction action : DeviceAction.values()) {
            try {
                DeviceBridge.execute(context, action);
                throw new AssertionError("Disconnected action accepted");
            } catch (IOException expected) { check(!DeviceBridge.connected()); }
        }
    }

    private static void check(boolean value) {
        if (!value) throw new AssertionError("Device bridge boundary");
    }
}
