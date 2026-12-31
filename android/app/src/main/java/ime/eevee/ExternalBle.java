package ime.eevee;

import android.Manifest;
import android.annotation.SuppressLint;
import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothGatt;
import android.bluetooth.BluetoothGattCallback;
import android.bluetooth.BluetoothGattCharacteristic;
import android.bluetooth.BluetoothGattDescriptor;
import android.bluetooth.BluetoothGattService;
import android.bluetooth.BluetoothManager;
import android.bluetooth.BluetoothProfile;
import android.bluetooth.BluetoothStatusCodes;
import android.bluetooth.le.BluetoothLeScanner;
import android.bluetooth.le.ScanCallback;
import android.bluetooth.le.ScanResult;
import android.content.pm.PackageManager;
import android.os.Build;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.UUID;

import static android.bluetooth.BluetoothGattCharacteristic.*;
import static ime.eevee.ExternalPorts.*;

/** Short native BLE scan, then one explicitly selected peripheral. No device list crosses the bridge. */
@SuppressWarnings("deprecation")
@SuppressLint("MissingPermission")
final class ExternalBle extends ExternalPorts.Port {
    private static final UUID CCCD=UUID.fromString("00002902-0000-1000-8000-00805f9b34fb");
    private final ArrayList<BluetoothDevice> devices=new ArrayList<>();
    private final ArrayList<BluetoothGattCharacteristic> channels=new ArrayList<>();
    private final Set<Integer> subscribed=new HashSet<>();
    private BluetoothAdapter adapter;
    private BluetoothLeScanner scanner;
    private BluetoothGatt gatt;
    private int grantCode=-1;
    private boolean canWrite;
    private String operation="";
    private int target=-1;

    ExternalBle(ExternalPorts host) { super(host,"ble"); }

    @Override void open() {
        BluetoothManager manager=ui.getSystemService(BluetoothManager.class);
        adapter=manager==null ? null : manager.getAdapter();
        if (adapter==null || !ui.getPackageManager().hasSystemFeature(PackageManager.FEATURE_BLUETOOTH_LE)) {
            stop("设备不支持低功耗蓝牙"); return;
        }
        approve("查找蓝牙外设？","扫描附近的低功耗蓝牙设备 5 秒，作品只会接入你选定的设备。"+
                (Build.VERSION.SDK_INT<31?"旧版 Android 扫描需要位置权限。":""),"扫描",()->{
            String[] permissions=Build.VERSION.SDK_INT>=31 ?
                    new String[]{Manifest.permission.BLUETOOTH_SCAN,Manifest.permission.BLUETOOTH_CONNECT} :
                    new String[]{Manifest.permission.ACCESS_FINE_LOCATION};
            for (String permission:permissions) if (ui.checkSelfPermission(permission)!=PackageManager.PERMISSION_GRANTED) {
                authorizing=true;
                grantCode=host.permissionCode();
                ui.requestPermissions(permissions,grantCode);
                return;
            }
            scan();
        });
    }

    boolean permission(int code) {
        if (grantCode<0 || code!=grantCode) return false;
        grantCode=-1;
        afterGrant(this::scan);
        return true;
    }

    private boolean allowed() {
        if (Build.VERSION.SDK_INT>=31)
            return ui.checkSelfPermission(Manifest.permission.BLUETOOTH_SCAN)==PackageManager.PERMISSION_GRANTED &&
                    ui.checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT)==PackageManager.PERMISSION_GRANTED;
        return ui.checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION)==PackageManager.PERMISSION_GRANTED;
    }

    private final ScanCallback scanListener=new ScanCallback() {
        @Override public void onScanResult(int type,ScanResult result) {
            if (result==null || !result.isConnectable()) return;
            post(()->{
                if (scanner!=null && devices.size()<40 && !devices.contains(result.getDevice()))
                    devices.add(result.getDevice());
            });
        }
        @Override public void onScanFailed(int error) {
            post(()->{ if (scanner!=null) stop("扫描失败，请稍后重试"); });
        }
    };
    private final Runnable present=()->safe(this::listDevices);

    private void scan() {
        if (!allowed()) { stop("未授予蓝牙扫描权限"); return; }
        if (!adapter.isEnabled()) { stop("请打开系统蓝牙"); return; }
        scanner=adapter.getBluetoothLeScanner();
        if (scanner==null) { stop("无法启动蓝牙扫描"); return; }
        show(new Prompt.Builder(ui).setTitle("正在扫描蓝牙外设").setMessage("请让设备进入可连接状态。5 秒后显示结果。"));
        scanner.startScan(scanListener);
        main.postDelayed(present,5000);
    }
    private void endScan() {
        main.removeCallbacks(present);
        BluetoothLeScanner old=scanner;
        scanner=null;
        if (old!=null) try { old.stopScan(scanListener); } catch (RuntimeException ignored) { }
    }
    private void listDevices() {
        endScan();
        if (devices.isEmpty()) { stop("未找到可连接的蓝牙外设"); return; }
        String[] labels=new String[devices.size()];
        for (int i=0;i<devices.size();i++) {
            BluetoothDevice device=devices.get(i);
            String addr=device.getAddress();
            labels[i]=label(device.getName(),"蓝牙外设")+" · "+addr.substring(Math.max(0,addr.length()-5));
        }
        choose("选择蓝牙外设",labels,i->access("连接蓝牙外设？",labels[i],true,true,write->{
            canWrite=write;
            BluetoothDevice device=devices.get(i);
            devices.clear();
            gatt=device.connectGatt(ui,false,callbacks,BluetoothDevice.TRANSPORT_LE);
            if (gatt==null) { stop("无法连接蓝牙设备"); return; }
            show(new Prompt.Builder(ui).setTitle("正在连接蓝牙外设").setMessage("连接后作品可以访问选定外设的 GATT 数据。"));
            main.postDelayed(connectionTimeout,12000);
        }));
    }

    private final Runnable connectionTimeout=()->{ if (current() && !live()) stop("蓝牙连接超时"); };

    private final BluetoothGattCallback callbacks=new BluetoothGattCallback() {
        @Override public void onConnectionStateChange(BluetoothGatt link,int status,int next) {
            post(()->{
                if (link!=gatt) return;
                if (status!=BluetoothGatt.GATT_SUCCESS || next==BluetoothProfile.STATE_DISCONNECTED)
                    stop("蓝牙外设已断开");
                else if (next==BluetoothProfile.STATE_CONNECTED && !live() && !link.discoverServices())
                    stop("无法查询蓝牙服务");
            });
        }
        @Override public void onServicesDiscovered(BluetoothGatt link,int status) {
            post(()->{
                if (link!=gatt || live()) return;
                if (status!=BluetoothGatt.GATT_SUCCESS) { stop("读取蓝牙服务失败"); return; }
                discover(link.getServices());
            });
        }
        @Override public void onServiceChanged(BluetoothGatt link) {
            post(()->{ if (link==gatt) stop("蓝牙服务已变更，请重新连接"); });
        }
        @Override public void onCharacteristicRead(BluetoothGatt link,BluetoothGattCharacteristic c,int status) {
            byte[] value=c.getValue();
            read(link,c,value==null ? new byte[0] : value.clone(),status);
        }
        @Override public void onCharacteristicRead(BluetoothGatt link,BluetoothGattCharacteristic c,byte[] value,int status) {
            read(link,c,value,status);
        }
        private void read(BluetoothGatt link,BluetoothGattCharacteristic c,byte[] value,int status) {
            post(()->{
                if (link==gatt && active(c,"read")) complete(status,numbers(value));
            });
        }
        @Override public void onCharacteristicWrite(BluetoothGatt link,BluetoothGattCharacteristic c,int status) {
            post(()->{ if (link==gatt && active(c,"write")) complete(status,true); });
        }
        @Override public void onCharacteristicChanged(BluetoothGatt link,BluetoothGattCharacteristic c) {
            byte[] value=c.getValue();
            if (value!=null) changed(link,c,value.clone());
        }
        @Override public void onCharacteristicChanged(BluetoothGatt link,BluetoothGattCharacteristic c,byte[] value) {
            changed(link,c,value);
        }
        private void changed(BluetoothGatt link,BluetoothGattCharacteristic c,byte[] value) {
            if (!acceptEvent(80)) return;
            post(()->{
                int id=channels.indexOf(c);
                if (link==gatt && subscribed.contains(id))
                    emit(object("event","data","id",id,"bytes",numbers(value)));
            });
        }
        @Override public void onDescriptorWrite(BluetoothGatt link,BluetoothGattDescriptor descriptor,int status) {
            post(()->{
                BluetoothGattCharacteristic c=descriptor.getCharacteristic();
                if (link!=gatt || !CCCD.equals(descriptor.getUuid()) ||
                        !(active(c,"subscribe") || active(c,"unsubscribe"))) return;
                if (status==BluetoothGatt.GATT_SUCCESS) {
                    if ("subscribe".equals(operation)) subscribed.add(target);
                    else subscribed.remove(target);
                } else link.setCharacteristicNotification(c,subscribed.contains(target));
                complete(status,true);
            });
        }
    };

    private boolean active(BluetoothGattCharacteristic c,String expected) {
        return expected.equals(operation) && target>=0 && channels.get(target)==c;
    }
    private void complete(int result,Object value) {
        operation="";
        target=-1;
        if (result==BluetoothGatt.GATT_SUCCESS) finish(value);
        else reject("蓝牙操作失败，检查设备权限或配对状态");
    }

    static boolean allowedService(UUID uuid) {
        String service=uuid.toString();
        // Exclude generic access, system services, identifying information and input devices.
        return !service.equals("00001800-0000-1000-8000-00805f9b34fb") &&
                !service.equals("00001801-0000-1000-8000-00805f9b34fb") &&
                !service.equals("0000180a-0000-1000-8000-00805f9b34fb") &&
                !service.equals("00001812-0000-1000-8000-00805f9b34fb");
    }
    private boolean writable(BluetoothGattCharacteristic c) {
        return canWrite && (c.getProperties()&(PROPERTY_WRITE|PROPERTY_WRITE_NO_RESPONSE))!=0;
    }
    private static boolean notifiable(BluetoothGattCharacteristic c) {
        return (c.getProperties()&(PROPERTY_NOTIFY|PROPERTY_INDICATE))!=0 && c.getDescriptor(CCCD)!=null;
    }
    private void discover(List<BluetoothGattService> services) {
        JSONArray info=new JSONArray();
        for (BluetoothGattService service:services) {
            if (!allowedService(service.getUuid())) continue;
            for (BluetoothGattCharacteristic c:service.getCharacteristics()) {
                if (channels.size()>=96) break;
                boolean read=(c.getProperties()&PROPERTY_READ)!=0;
                if (!read && !writable(c) && !notifiable(c)) continue;
                info.put(object("id",channels.size(),"service",service.getUuid().toString(),
                        "uuid",c.getUuid().toString(),"read",read,"write",writable(c),"notify",notifiable(c)));
                channels.add(c);
            }
        }
        if (channels.isEmpty()) { stop("未找到已授权的蓝牙数据通道"); return; }
        main.removeCallbacks(connectionTimeout);
        hideDialog();
        connected(object("connected",true,"channels",info));
    }

    @Override void run(String action,JSONObject args) {
        int id=integer(args.opt("id"),0,channels.size()-1);
        BluetoothGattCharacteristic c=channels.get(id);
        byte[] value="write".equals(action) ? bytes(args,20) : null;
        target=id;
        operation=action;
        boolean started=switch (action) {
            case "read" -> (c.getProperties()&PROPERTY_READ)!=0 && gatt.readCharacteristic(c);
            case "write" -> writable(c) && write(c,value);
            case "subscribe","unsubscribe" -> notifiable(c) && subscribe(c,"subscribe".equals(action));
            default -> false;
        };
        if (!started) {
            target=-1;
            operation="";
            reject("通道不支持此操作或没有授权");
        }
    }

    private boolean write(BluetoothGattCharacteristic c,byte[] data) {
        int mode=(c.getProperties()&PROPERTY_WRITE)!=0 ? WRITE_TYPE_DEFAULT : WRITE_TYPE_NO_RESPONSE;
        if (Build.VERSION.SDK_INT>=33)
            return gatt.writeCharacteristic(c,data,mode)==BluetoothStatusCodes.SUCCESS;
        c.setWriteType(mode);
        return c.setValue(data) && gatt.writeCharacteristic(c);
    }

    private boolean subscribe(BluetoothGattCharacteristic c,boolean on) {
        BluetoothGattDescriptor descriptor=c.getDescriptor(CCCD);
        byte[] data=!on ? BluetoothGattDescriptor.DISABLE_NOTIFICATION_VALUE :
                (c.getProperties()&PROPERTY_NOTIFY)!=0 ? BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE :
                        BluetoothGattDescriptor.ENABLE_INDICATION_VALUE;
        if (!gatt.setCharacteristicNotification(c,on)) return false;
        boolean started=Build.VERSION.SDK_INT>=33 ?
                gatt.writeDescriptor(descriptor,data)==BluetoothStatusCodes.SUCCESS :
                descriptor.setValue(data) && gatt.writeDescriptor(descriptor);
        if (!started) gatt.setCharacteristicNotification(c,subscribed.contains(target));
        return started;
    }

    @Override void release() {
        endScan();
        main.removeCallbacks(connectionTimeout);
        devices.clear();
        if (gatt!=null) {
            try { gatt.disconnect(); } finally { gatt.close(); }
        }
    }
}
