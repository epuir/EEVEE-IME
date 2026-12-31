package ime.eevee;

import android.media.midi.MidiDevice;
import android.media.midi.MidiDeviceInfo;
import android.media.midi.MidiInputPort;
import android.media.midi.MidiManager;
import android.media.midi.MidiOutputPort;
import android.media.midi.MidiReceiver;

import org.json.JSONObject;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.function.Consumer;

import static ime.eevee.ExternalPorts.*;

/** Android MIDI 1.0 channel voice only. MIDI port directions are named from the device's perspective. */
@SuppressWarnings("deprecation")
final class ExternalMidi extends ExternalPorts.Port {
    private static final ExecutorService IO=Executors.newSingleThreadExecutor();
    private MidiManager manager;
    private MidiManager.DeviceCallback changes;
    private MidiDevice device;
    private MidiOutputPort fromDevice;
    private MidiInputPort toDevice;
    private int deviceId=-1;
    private final boolean[] keys=new boolean[16*128];
    private final boolean[] pedal=new boolean[16];
    private volatile boolean cancelled;

    ExternalMidi(ExternalPorts host) { super(host,"midi"); }

    @Override void open() {
        manager=ui.getSystemService(MidiManager.class);
        if (manager==null) { stop("设备不支持 MIDI"); return; }
        ArrayList<String> names=new ArrayList<>();
        ArrayList<MidiDeviceInfo> choices=new ArrayList<>();
        for (MidiDeviceInfo info:manager.getDevices()) {
            int input=info.getInputPortCount(), output=info.getOutputPortCount();
            if (input==0 && output==0) continue;
            String name=label(info.getProperties().getString(MidiDeviceInfo.PROPERTY_NAME),"MIDI 乐器");
            names.add(name+" · "+(input==0?"接收":output==0?"发送":"双向"));
            choices.add(info);
        }
        if (names.isEmpty()) { stop("请连接 MIDI 乐器后重试"); return; }
        choose("选择 MIDI 设备",names.toArray(new String[0]),i->{
            MidiDeviceInfo info=choices.get(i);
            int ports=Math.max(info.getInputPortCount(),info.getOutputPortCount());
            if (ports==1) confirm(info,names.get(i),0);
            else {
                String[] labels=new String[Math.min(64,ports)];
                for (int p=0;p<labels.length;p++) labels[p]="端口 "+(p+1)+
                        (p>=info.getInputPortCount()?" · 仅接收":p>=info.getOutputPortCount()?" · 仅发送":" · 双向");
                choose("选择端口",labels,p->confirm(info,names.get(i),p));
            }
        });
    }

    private void confirm(MidiDeviceInfo info,String name,int port) {
        String mode=port>=info.getInputPortCount()?"读取演奏":port>=info.getOutputPortCount()?"向乐器发送演奏指令":"读取演奏并向乐器发送演奏指令";
        approve("连接 MIDI 乐器？",name+"，端口 "+(port+1)+"。允许作品"+mode+"，请先调低音量。","连接",()->{
            deviceId=info.getId();
            changes=new MidiManager.DeviceCallback() {
                @Override public void onDeviceRemoved(MidiDeviceInfo removed) {
                    if (removed.getId()==deviceId) stop("MIDI 乐器已断开");
                }
            };
            manager.registerDeviceCallback(changes,main);
            manager.openDevice(info,opened->{
                if (!current()) { closePort(opened); return; }
                if (opened==null) { stop("无法打开 MIDI 设备"); return; }
                device=opened;
                safe(()->bind(info,port));
            },main);
        });
    }

    private void bind(MidiDeviceInfo info,int port) {
        if (port<info.getOutputPortCount()) {
            fromDevice=device.openOutputPort(port);
            if (fromDevice!=null) fromDevice.connect(new MidiReceiver() {
                final Parser parser=new Parser();
                @Override public synchronized void onSend(byte[] data,int offset,int count,long time) {
                    parser.consume(data,offset,count,packet->{
                        if (acceptEvent(250)) post(()->emit(object("event","data","bytes",numbers(packet))));
                    });
                }
            });
        }
        if (port<info.getInputPortCount()) toDevice=device.openInputPort(port);
        if (fromDevice==null && toDevice==null) { stop("MIDI 端口被占用"); return; }
        connected(object("connected",true,"read",fromDevice!=null,"write",toDevice!=null));
    }

    static int length(int status) {
        if (status<0x80 || status>=0xf0) return 0;
        return (status&0xe0)==0xc0 ? 2 : 3;
    }

    // Wire packets can span several callbacks and can use running status.
    static final class Parser {
        private final byte[] buffer=new byte[3];
        private int cursor,needed;
        void consume(byte[] bytes,int start,int count,Consumer<byte[]> emit) {
            for (int i=start;i<start+count;i++) {
                int b=bytes[i]&255;
                if (b>=0xf8) continue;
                if (b>=0x80) {
                    needed=length(b);
                    buffer[0]=bytes[i];
                    cursor=1;
                } else if (needed>0) {
                    buffer[cursor++]=bytes[i];
                    if (cursor==needed) {
                        emit.accept(Arrays.copyOf(buffer,cursor));
                        cursor=1;
                    }
                }
            }
        }
    }

    static boolean valid(byte[] packet) {
        if (packet.length<2 || length(packet[0]&255)!=packet.length) return false;
        for (int i=1;i<packet.length;i++) if (packet[i]<0) return false;
        return true;
    }

    @Override void run(String action,JSONObject args) {
        if (!"write".equals(action) || toDevice==null) { reject("当前 MIDI 端口无法发送"); return; }
        byte[] data=bytes(args,3);
        if (!valid(data)) { reject("请传入一条完整的 MIDI 通道消息"); return; }
        IO.execute(()->{
            if (cancelled) return;
            try {
                toDevice.send(data,0,data.length);
                int channel=data[0]&15;
                if ((data[0]&0xe0)==0x80) {
                    int key=channel*128+data[1];
                    keys[key]=(data[0]&0xf0)==0x90 && data[2]>0;
                } else if ((data[0]&0xf0)==0xb0 && data[1]==64) pedal[channel]=data[2]>=64;
                post(()->finish(true));
            } catch (IOException | RuntimeException failed) { post(()->stop("MIDI 写入失败")); }
        });
    }

    private static void closePort(AutoCloseable port) {
        if (port!=null) try { port.close(); } catch (Exception ignored) { }
    }

    @Override void release() {
        cancelled=true;
        IO.execute(()->{
            closePort(fromDevice);
            if (toDevice!=null) try {
                // Release only this work's notes and pedals.
                for (int c=0;c<pedal.length;c++) if (pedal[c])
                    toDevice.send(new byte[]{(byte)(0xb0|c),64,0},0,3);
                for (int i=0;i<keys.length;i++) if (keys[i])
                    toDevice.send(new byte[]{(byte)(0x80|(i/128)),(byte)(i%128),0},0,3);
            } catch (IOException | RuntimeException ignored) { }
            closePort(toDevice);
            closePort(device);
        });
        if (changes!=null) manager.unregisterDeviceCallback(changes);
    }
}
