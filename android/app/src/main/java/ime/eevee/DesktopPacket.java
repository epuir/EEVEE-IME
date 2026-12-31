package ime.eevee;

import org.json.JSONException;
import org.json.JSONObject;

/** Reusable decoder for the trusted host's compact icon rows. Never accepts direct guest messages. */
final class DesktopPacket {
    private final float[] values = new float[8];
    private String text, metadata;
    private JSONObject options;
    private int cursor, remaining;
    boolean scene, absolute;

    int start(String packet,int targets) throws JSONException {
        return start(packet,0,targets);
    }
    int start(String packet,int offset,int targets) throws JSONException {
        if (offset<0 || offset>packet.length()-2) throw malformed();
        char mode=packet.charAt(offset);
        scene=mode=='#';
        absolute=scene || mode=='@';
        if (!absolute && mode!='%') throw malformed();
        remaining=packet.charAt(offset+1)-256;
        if (remaining<0 || remaining>(scene?56:256) || remaining!=targets && (scene || remaining!=0))
            throw malformed();
        text=packet;
        cursor=offset+2;
        return remaining;
    }

    int next() throws JSONException {
        if (remaining--<=0 || cursor>=text.length()) throw malformed();
        int fields=text.charAt(cursor++)-64;
        if (fields<4 || fields>(scene?8:4) || cursor+fields*3>text.length()) throw malformed();
        for (int i=0;i<fields;i++) {
            int lo=text.charAt(cursor++)-256, mid=text.charAt(cursor++)-256, hi=text.charAt(cursor++)-256;
            if ((lo|mid|hi)<0 || lo>=2048 || mid>=2048 || hi>=1024) throw malformed();
            float n=Float.intBitsToFloat(lo | mid<<11 | hi<<22);
            if (!Float.isFinite(n)) throw malformed();
            values[i]=n;
        }
        return fields;
    }
    float get(int i,float factor,float lo,float hi) {
        return Math.max(lo,Math.min(hi,values[i]*factor));
    }
    JSONObject finish() throws JSONException {
        if (remaining!=0 || (!scene && cursor!=text.length())) throw malformed();
        if (!scene) return null;
        if (metadata==null || metadata.length()!=text.length()-cursor || !text.startsWith(metadata,cursor)) {
            if (text.length()-cursor>2048) throw malformed();
            String tail=text.substring(cursor);
            options=new JSONObject(tail);
            metadata=tail;
        }
        return options;
    }

    private static JSONException malformed() { return new JSONException("invalid desktop transforms"); }
}
