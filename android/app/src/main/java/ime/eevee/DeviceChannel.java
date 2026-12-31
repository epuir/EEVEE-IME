package ime.eevee;

import android.content.Intent;

import org.json.JSONObject;

/** One local work's connection. All calls and lifecycle callbacks arrive on the UI thread. */
interface DeviceChannel extends AutoCloseable {
    interface Result { void finish(Object value, String error); }
    interface Events { void emit(String topic, JSONObject data); }
    void request(String op, JSONObject args, boolean tapped, Result reply) throws Exception;
    default boolean permission(int code, String[] permissions, int[] results) { return false; }
    default boolean result(int request, int result, Intent data) { return false; }
    default boolean picking() { return false; }
    default void resume() {}
    void pause();
    @Override void close();
}
