package ime.eevee;

import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.hardware.usb.UsbConstants;
import android.hardware.usb.UsbDevice;
import android.hardware.usb.UsbDeviceConnection;
import android.hardware.usb.UsbEndpoint;
import android.hardware.usb.UsbInterface;
import android.hardware.usb.UsbManager;
import android.os.Build;

import org.json.JSONObject;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Locale;
import java.util.UUID;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

import static ime.eevee.ExternalPorts.*;

/** User-selected USB bulk interface. No control transfers or forced driver detach. */
final class ExternalUsb extends ExternalPorts.Port {
    private static final ExecutorService IO=Executors.newSingleThreadExecutor();
    private record Interface(UsbDevice device,UsbInterface iface,UsbEndpoint in,UsbEndpoint out) { }
    private UsbManager manager;
    private PendingIntent grant;
    private BroadcastReceiver receiver;
    private Interface selected;
    private boolean canWrite;
    private UsbDeviceConnection connection;
    private volatile boolean cancelled;

    ExternalUsb(ExternalPorts host) { super(host,"usb"); }

    static boolean bulkAllowed(int type,int subclass) {
        // Do not open HID, storage, audio, networking, ADB or fastboot interfaces.
        return type==UsbConstants.USB_CLASS_CDC_DATA ||
                type==UsbConstants.USB_CLASS_VENDOR_SPEC && subclass!=0x42;
    }

    @Override void open() {
        manager=ui.getSystemService(UsbManager.class);
        if (manager==null) { stop("不支持 USB 主机模式"); return; }
        ArrayList<String> names=new ArrayList<>();
        ArrayList<Interface> choices=new ArrayList<>();
        for (UsbDevice device:manager.getDeviceList().values()) {
            for (int i=0;i<device.getInterfaceCount();i++) {
                UsbInterface iface=device.getInterface(i);
                if (!bulkAllowed(iface.getInterfaceClass(),iface.getInterfaceSubclass()) ||
                        iface.getAlternateSetting()!=0) continue;
                UsbEndpoint in=null,out=null;
                for (int j=0;j<iface.getEndpointCount();j++) {
                    UsbEndpoint ep=iface.getEndpoint(j);
                    if (ep.getType()!=UsbConstants.USB_ENDPOINT_XFER_BULK) continue;
                    if (ep.getDirection()==UsbConstants.USB_DIR_IN) {
                        if (in==null) in=ep;
                    } else if (out==null) out=ep;
                }
                if (in==null && out==null) continue;
                names.add(label(device.getProductName(),"USB 外设")+
                        String.format(Locale.ROOT," · %04X:%04X · 接口 %d",device.getVendorId(),device.getProductId(),iface.getId()));
                choices.add(new Interface(device,iface,in,out));
            }
        }
        if (names.isEmpty()) { stop("未找到可用的 USB 串口数据或自定义批量接口，请检查 OTG"); return; }
        choose("选择 USB 数据接口",names.toArray(new String[0]),i->{
            selected=choices.get(i);
            access("连接 USB 外设？",names.get(i),selected.in!=null,selected.out!=null,this::authorize);
        });
    }

    @android.annotation.SuppressLint("UnspecifiedRegisterReceiverFlag")
    private void authorize(boolean write) {
        canWrite=write;
        String action=ui.getPackageName()+".usb."+UUID.randomUUID();
        receiver=new BroadcastReceiver() {
            @Override public void onReceive(Context context,Intent intent) {
                if (!current()) return;
                if (UsbManager.ACTION_USB_DEVICE_DETACHED.equals(intent.getAction())) {
                    safe(()->{
                        if (!attached()) stop("USB 设备已拔出");
                    });
                } else if (action.equals(intent.getAction()) && grant!=null) {
                    grant.cancel();
                    grant=null;
                    safe(()->{
                        if (!manager.hasPermission(selected.device)) stop("未获此 USB 设备的授权");
                        else afterGrant(ExternalUsb.this::connect);
                    });
                }
            }
        };
        IntentFilter filter=new IntentFilter(action);
        filter.addAction(UsbManager.ACTION_USB_DEVICE_DETACHED);
        if (Build.VERSION.SDK_INT>=33) ui.registerReceiver(receiver,filter,Context.RECEIVER_NOT_EXPORTED);
        else ui.registerReceiver(receiver,filter);
        if (manager.hasPermission(selected.device)) { connect(); return; }
        authorizing=true;
        grant=PendingIntent.getBroadcast(ui,0,new Intent(action).setPackage(ui.getPackageName()),
                PendingIntent.FLAG_ONE_SHOT | PendingIntent.FLAG_IMMUTABLE);
        manager.requestPermission(selected.device,grant);
    }

    private boolean attached() {
        UsbDevice expected=selected.device;
        UsbDevice current=manager.getDeviceList().get(expected.getDeviceName());
        return current!=null && current.getVendorId()==expected.getVendorId() &&
                current.getProductId()==expected.getProductId();
    }

    private void connect() {
        if (!attached()) { stop("USB 设备已变更"); return; }
        IO.execute(()->{
            if (cancelled) return;
            UsbDeviceConnection opened=null;
            try {
                opened=manager.openDevice(selected.device);
                if (opened==null || !opened.claimInterface(selected.iface,false))
                    throw new IllegalStateException();
            } catch (RuntimeException failed) {
                if (opened!=null) opened.close();
                post(()->stop("无法打开 USB 接口，可能已被占用"));
                return;
            }
            UsbDeviceConnection owned=opened;
            main.post(()->{
                if (!current()) { owned.close(); return; }
                connection=owned;
                connected(object("connected",true,"read",selected.in!=null,"write",canWrite));
            });
        });
    }

    @Override void run(String action,JSONObject args) {
        boolean read="read".equals(action);
        if (!(read || "write".equals(action) && canWrite)) { reject("此接口未允许写入"); return; }
        UsbEndpoint endpoint=read ? selected.in : selected.out;
        if (endpoint==null) { reject("设备不支持此方向"); return; }
        byte[] packet=read ? new byte[args.has("size")?integer(args.opt("size"),1,1024):64] : bytes(args,1024);
        UsbDeviceConnection session=connection;
        IO.execute(()->{
            if (cancelled) return;
            try {
                int n=session.bulkTransfer(endpoint,packet,packet.length,600);
                post(()->{
                    if (n<0) {
                        if (!attached()) stop("USB 设备已断开");
                        else reject("USB 传输超时或失败");
                    } else if (read) finish(numbers(Arrays.copyOf(packet,n)));
                    else if (n!=packet.length) reject("USB 设备仅接受了部分数据");
                    else finish(true);
                });
            } catch (RuntimeException broken) { post(()->stop("USB 设备已断开")); }
        });
    }

    @Override void release() {
        cancelled=true;
        if (grant!=null) grant.cancel();
        UsbDeviceConnection session=connection;
        if (session!=null) IO.execute(()->{
            try { session.releaseInterface(selected.iface); } catch (RuntimeException ignored) { }
            finally { session.close(); }
        });
        if (receiver!=null) ui.unregisterReceiver(receiver);
    }
}
