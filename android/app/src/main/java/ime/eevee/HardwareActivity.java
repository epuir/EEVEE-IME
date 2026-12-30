package ime.eevee;

import android.app.AlertDialog;
import android.hardware.ConsumerIrManager;
import android.hardware.camera2.CameraAccessException;
import android.hardware.camera2.CameraManager;
import android.os.Build;
import android.os.Bundle;
import android.os.VibrationEffect;
import android.os.Vibrator;
import android.os.VibratorManager;
import android.text.InputFilter;
import android.text.InputType;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;

/** Physical outputs are local, single-shot controls. Effect programs cannot invoke them. */
public final class HardwareActivity extends Page {
    private CameraManager cameras;
    private String torch;
    private boolean on, watching;
    private Button light;
    private TextView status;
    private final Runnable off = this::stopLight;
    private final CameraManager.TorchCallback callback = new CameraManager.TorchCallback() {
        @Override public void onTorchModeChanged(String id, boolean lit) {
            if (id.equals(torch)) light.setEnabled(!lit && !on);
        }
        @Override public void onTorchModeUnavailable(String id) {
            if (id.equals(torch)) light.setEnabled(false);
        }
    };

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        header("硬件测试");
        add(page, text("仅由你手动触发，每次测试一次。AI 和画布无法操作这些硬件。", 14, MUTED, false), 12);
        status = text("", 14, CLAY, true);
        status.setAccessibilityLiveRegion(TextView.ACCESSIBILITY_LIVE_REGION_POLITE);
        add(page, status, 6);

        Vibrator motor = motor();
        LinearLayout touch = section("震动马达", "短振 80 毫秒，系统设置可能会限制震动。");
        boolean canVibrate = motor != null && motor.hasVibrator();
        Button vibrate = button(canVibrate ? "轻振一次" : "未检测到马达", CLAY, WASH, v -> {
            try {
                motor.vibrate(VibrationEffect.createOneShot(80, VibrationEffect.DEFAULT_AMPLITUDE));
                status.setText("已请求短振");
            } catch (RuntimeException denied) { status.setText("系统未允许震动"); }
        });
        vibrate.setEnabled(canVibrate);
        add(touch, vibrate, 10);

        cameras = getSystemService(CameraManager.class);
        torch = CameraLight.backCamera(this, true);
        LinearLayout flash = section("手电筒", "请避开眼睛。点亮后 2 秒自动关闭，离开页面也会关闭。");
        light = button(torch == null ? "未检测到后置闪光灯" : "点亮 2 秒", CLAY, WASH, v -> {
            if (!Signal.CAMERA.granted(this)) {
                requestPermissions(Signal.CAMERA.permissions(), 1);
                return;
            }
            try {
                cameras.setTorchMode(torch, true);
                on = true;
                light.setEnabled(false);
                light.postDelayed(off, 2000);
                status.setText("手电筒已开启");
            } catch (CameraAccessException | RuntimeException error) { status.setText("闪光灯正在使用或无法开启"); }
        });
        light.setEnabled(false);
        light.setFilterTouchesWhenObscured(true);
        add(flash, light, 10);

        LinearLayout ir = section("红外发射", "支持标准 NEC 38 kHz。按设备说明填写十进制地址和指令，各为 0 到 255。请对准自己的设备。");
        ConsumerIrManager emitter = getSystemService(ConsumerIrManager.class);
        if (!supportsIr(emitter)) {
            add(ir, text("系统未提供可用的红外发射器。", 14, MUTED, false), 10);
            return;
        }
        LinearLayout fields = row();
        EditText address = number("设备地址"), command = number("指令");
        flex(fields, address, 0);
        flex(fields, command, 8);
        add(ir, fields, 10);
        Button send = button("发送一次", ON_ACCENT, CLAY, v -> {
            int a = parse(address), c = parse(command);
            if (a < 0 || c < 0) return;
            new AlertDialog.Builder(this).setTitle("发送红外指令？")
                    .setMessage("将向地址 " + a + " 发送指令 " + c + "，附近兼容设备可能响应。")
                    .setNegativeButton("取消", null).setPositiveButton("发送", (d,w) -> {
                        try {
                            emitter.transmit(38000, nec(a,c));
                            status.setText("已发射，请检查设备响应");
                        } catch (RuntimeException unavailable) { status.setText("设备不支持此次发射"); }
                    }).show();
        });
        send.setFilterTouchesWhenObscured(true);
        add(ir, send, 10);
    }

    @SuppressWarnings("deprecation")
    private Vibrator motor() {
        if (Build.VERSION.SDK_INT >= 31) {
            VibratorManager service = getSystemService(VibratorManager.class);
            return service == null ? null : service.getDefaultVibrator();
        }
        return getSystemService(Vibrator.class);
    }

    private LinearLayout section(String title, String description) {
        LinearLayout box = column();
        card(box);
        box.setPadding(dp(14), dp(12), dp(14), dp(14));
        add(box, text(title, 17, INK, true), 0);
        add(box, text(description, 14, MUTED, false), 6);
        add(page, box, 12);
        return box;
    }

    private EditText number(String label) {
        EditText field = editor(label, 1, 1, false);
        field.setInputType(InputType.TYPE_CLASS_NUMBER);
        field.setFilters(new InputFilter[]{new InputFilter.LengthFilter(3)});
        return field;
    }

    private int parse(EditText field) {
        String text = field.getText().toString();
        if (text.matches("[0-9]{1,3}") && Integer.parseInt(text) <= 255) return Integer.parseInt(text);
        field.setError("请填 0 到 255 的整数");
        return -1;
    }

    private boolean supportsIr(ConsumerIrManager manager) {
        try { return manager != null && manager.hasIrEmitter(); }
        catch (RuntimeException unavailable) { return false; }
    }

    static int[] nec(int address, int command) {
        int[] pulses = new int[67];
        pulses[0] = 9000;
        pulses[1] = 4500;
        int index = 2;
        for (int b : new int[]{address, ~address, command, ~command}) {
            for (int i = 0; i < 8; i++) {
                pulses[index++] = 563;
                pulses[index++] = (b & (1 << i)) == 0 ? 563 : 1688;
            }
        }
        pulses[index] = 563;
        return pulses;
    }

    private void stopLight() {
        light.removeCallbacks(off);
        if (!on) return;
        try {
            cameras.setTorchMode(torch, false);
            on = false;
            status.setText("手电筒已关闭");
        } catch (CameraAccessException | RuntimeException unavailable) {
            status.setText("请在系统控制中心确认手电筒已关闭");
        }
    }

    @Override public void onRequestPermissionsResult(int code, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(code, permissions, results);
        if (code == 1) status.setText(Signal.CAMERA.granted(this) ? "已授权，再点一次即可测试" : "闪光灯需要相机权限");
    }

    @Override protected void onResume() {
        super.onResume();
        if (torch != null) try {
            cameras.registerTorchCallback(callback, null);
            watching = true;
        } catch (RuntimeException unavailable) { light.setEnabled(false); }
    }

    @Override protected void onPause() {
        stopLight();
        if (watching) cameras.unregisterTorchCallback(callback);
        watching = false;
        super.onPause();
    }
}
