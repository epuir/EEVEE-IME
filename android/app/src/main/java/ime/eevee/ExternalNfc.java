package ime.eevee;

import android.net.Uri;
import android.nfc.NdefMessage;
import android.nfc.NdefRecord;
import android.nfc.NfcAdapter;
import android.nfc.tech.Ndef;

import org.json.JSONArray;

import java.nio.charset.StandardCharsets;

import static ime.eevee.ExternalPorts.object;

/** NDEF reader mode only. Never relay tag UIDs, binary payloads or active commands. */
final class ExternalNfc extends ExternalPorts.Port {
    private NfcAdapter adapter;
    private boolean liveReader;

    ExternalNfc(ExternalPorts host) { super(host,"nfc"); }

    @Override void open() {
        adapter=NfcAdapter.getDefaultAdapter(ui);
        if (adapter==null) { stop("设备不支持 NFC"); return; }
        if (!adapter.isEnabled()) { stop("请打开系统 NFC"); return; }
        approve("读取 NFC 标签？","靠近标签时，作品将收到其中的文字和网页地址。不会打开网页或改写标签。","开始读取",()->{
            adapter.enableReaderMode(ui,tag->{
                if (!acceptEvent(4)) return;
                JSONArray records=new JSONArray();
                try {
                    Ndef tech=Ndef.get(tag);
                    if (tech!=null) read(tech.getCachedNdefMessage(),records);
                } catch (RuntimeException ignored) { }
                post(()->emit(object("event","tag","records",records)));
            }, NfcAdapter.FLAG_READER_NFC_A | NfcAdapter.FLAG_READER_NFC_B |
               NfcAdapter.FLAG_READER_NFC_F | NfcAdapter.FLAG_READER_NFC_V, null);
            liveReader=true;
            connected(object("connected",true));
        });
    }

    static void read(NdefMessage message,JSONArray result) {
        if (message==null) return;
        int count=0;
        for (NdefRecord record:message.getRecords()) {
            if (++count>16 || result.length()>=8) break;
            byte[] payload=record.getPayload();
            if (payload.length<2 || payload.length>2048) continue;
            if (record.getTnf()==NdefRecord.TNF_WELL_KNOWN &&
                    java.util.Arrays.equals(record.getType(),NdefRecord.RTD_TEXT)) {
                int start=1+(payload[0]&0x3f);
                if (start>=payload.length) continue;
                String text=new String(payload,start,payload.length-start,
                        (payload[0]&128)==0 ? StandardCharsets.UTF_8 : StandardCharsets.UTF_16);
                result.put(object("type","text","value",text));
            } else {
                Uri uri=record.toUri();
                if (uri!=null && ("https".equals(uri.getScheme()) || "http".equals(uri.getScheme()))
                        && uri.getHost()!=null && uri.getUserInfo()==null && uri.toString().length()<=2048)
                    result.put(object("type","uri","value",uri.toString()));
            }
        }
    }

    @Override void release() {
        if (adapter!=null && liveReader) adapter.disableReaderMode(ui);
    }
}
