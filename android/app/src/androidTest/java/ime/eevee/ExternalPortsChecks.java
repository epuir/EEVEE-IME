package ime.eevee;

import android.hardware.usb.UsbConstants;
import android.nfc.NdefMessage;
import android.nfc.NdefRecord;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.UUID;

import static ime.eevee.ExternalPorts.*;

/** Pure byte, protocol and filtering checks. Never scans or opens hardware. */
final class ExternalPortsChecks {
    private static void check(boolean ok,String why) { if (!ok) throw new AssertionError("external: "+why); }

    static void run() throws Exception {
        byte[] binary={0,1,127,(byte)128,(byte)255};
        check(Arrays.equals(bytes(object("bytes",numbers(binary)),5),binary),"unsigned packet");
        for (String input:new String[]{"[]","[-1]","[256]","[2.5]","[1,2,3]","[\"2\"]","[null]"}) {
            try { bytes(new JSONObject().put("bytes",new JSONArray(input)),2); throw new AssertionError(input); }
            catch (IllegalArgumentException expected) { }
        }
        check(ExternalUsb.bulkAllowed(UsbConstants.USB_CLASS_CDC_DATA,0) &&
                ExternalUsb.bulkAllowed(UsbConstants.USB_CLASS_VENDOR_SPEC,1) &&
                !ExternalUsb.bulkAllowed(UsbConstants.USB_CLASS_VENDOR_SPEC,0x42) &&
                !ExternalUsb.bulkAllowed(UsbConstants.USB_CLASS_HID,1) &&
                !ExternalUsb.bulkAllowed(UsbConstants.USB_CLASS_MASS_STORAGE,6),"USB interface filter");
        check(!ExternalBle.allowedService(UUID.fromString("0000180a-0000-1000-8000-00805f9b34fb")) &&
                !ExternalBle.allowedService(UUID.fromString("00001812-0000-1000-8000-00805f9b34fb")) &&
                ExternalBle.allowedService(UUID.fromString("0000180f-0000-1000-8000-00805f9b34fb")),"GATT service filter");
        ArrayList<byte[]> packets=new ArrayList<>();
        ExternalMidi.Parser parser=new ExternalMidi.Parser();
        parser.consume(new byte[]{0,(byte)0x90,42},1,2,packets::add);
        byte[] burst={(byte)0xf8,123,42,0,(byte)0xf0,43,11,(byte)0xf7,0,11,(byte)0xc2,5};
        parser.consume(burst,0,burst.length,packets::add);
        check(packets.size()==3 && Arrays.equals(packets.get(0),new byte[]{(byte)0x90,42,123}) &&
                Arrays.equals(packets.get(1),new byte[]{(byte)0x90,42,0}) &&
                Arrays.equals(packets.get(2),new byte[]{(byte)0xc2,5}),"fragmented MIDI and running status");
        check(ExternalMidi.valid(packets.get(0)) && ExternalMidi.valid(packets.get(2)) &&
                !ExternalMidi.valid(new byte[]{(byte)0xf0,0,(byte)0xf7}) &&
                !ExternalMidi.valid(new byte[]{(byte)0x80,1}) &&
                !ExternalMidi.valid(new byte[]{(byte)0xc0,(byte)0x80}),"MIDI validation");
        NdefMessage message=new NdefMessage(NdefRecord.createTextRecord("zh","伊布"),
                NdefRecord.createUri("https://example.org/test"),NdefRecord.createUri("file:///private"),
                NdefRecord.createUri("https://account@example.org/"),NdefRecord.createMime("image/jpeg",binary));
        JSONArray records=new JSONArray();
        ExternalNfc.read(message,records);
        check(records.length()==2 && "伊布".equals(records.getJSONObject(0).getString("value")) &&
                "https://example.org/test".equals(records.getJSONObject(1).getString("value")),"NDEF text and safe URL only");
    }
}
