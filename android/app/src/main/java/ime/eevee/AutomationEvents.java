package ime.eevee;

import android.app.KeyguardManager;
import android.content.*;
import android.hardware.*;
import android.net.*;
import android.net.wifi.*;
import android.os.*;

import org.json.JSONObject;
import java.util.Calendar;
import java.util.Set;
import java.util.function.Consumer;

/** Shared subscriptions. Inputs that need a sensor or network identity are opt-in. */
final class AutomationEvents implements SensorEventListener, AutoCloseable {
    private final Context app;
    private final Consumer<String> trigger;
    private final Handler main=new Handler(Looper.getMainLooper());
    private final SensorManager sensors;
    private final ConnectivityManager network;
    private Set<String> wanted=java.util.Collections.emptySet();
    private boolean observing,online;
    private Intent battery;
    private Boolean plugged;
    private long shaken,lit;
    private double lux=-1,lastLux=-1;

    AutomationEvents(Context context,Consumer<String> trigger) {
        app=context;this.trigger=trigger;
        sensors=app.getSystemService(SensorManager.class);
        network=app.getSystemService(ConnectivityManager.class);
    }
    private final BroadcastReceiver changes=new BroadcastReceiver(){
        @Override public void onReceive(Context c,Intent intent) {
            if (intent.getAction()==null) return;
            switch (intent.getAction()) {
                case Intent.ACTION_POWER_CONNECTED, Intent.ACTION_POWER_DISCONNECTED -> {
                    plugged=Intent.ACTION_POWER_CONNECTED.equals(intent.getAction());
                    trigger.accept("power");
                }
                case Intent.ACTION_BATTERY_CHANGED -> {
                    int level=ScenePorts.percentage(intent);
                    if(intent.hasExtra(BatteryManager.EXTRA_PLUGGED)) plugged=intent.getIntExtra(BatteryManager.EXTRA_PLUGGED,0)!=0;
                    if (battery!=null && (ScenePorts.percentage(battery)!=level
                            || battery.getIntExtra(BatteryManager.EXTRA_STATUS,-1)!=intent.getIntExtra(BatteryManager.EXTRA_STATUS,-1)))
                        trigger.accept("battery");
                    battery=intent;
                }
                case PowerManager.ACTION_POWER_SAVE_MODE_CHANGED -> trigger.accept("battery");
                case Intent.ACTION_SCREEN_ON, Intent.ACTION_SCREEN_OFF, Intent.ACTION_USER_PRESENT -> {
                    watchSensors();scheduleNetwork();trigger.accept("screen");
                }
                case WifiManager.NETWORK_STATE_CHANGED_ACTION -> scheduleNetwork();
                default -> trigger.accept("minute");
            }
        }
    };
    private final Runnable changed=this::networkChange;
    private String lastNetwork;
    private String identity() {
        Network active=network.getActiveNetwork();
        NetworkCapabilities caps=active==null?null:network.getNetworkCapabilities(active);
        boolean wifi=caps!=null && caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI);
        return active+"/"+wifi+"/"+(wifi && wanted.contains("wifi")?ssid():"");
    }
    private void networkChange(){
        if(!online)return;
        String key=identity();
        if(key.equals(lastNetwork))return;
        lastNetwork=key;
        trigger.accept("network");
    }
    private void scheduleNetwork() {
        main.removeCallbacks(changed);
        if(online)main.postDelayed(changed,700);
    }
    private final ConnectivityManager.NetworkCallback callback=new ConnectivityManager.NetworkCallback(){
        @Override public void onAvailable(Network net) { scheduleNetwork(); }
        @Override public void onLost(Network net) { scheduleNetwork(); }
        @Override public void onCapabilitiesChanged(Network net,NetworkCapabilities caps) { scheduleNetwork(); }
    };
    @SuppressWarnings("deprecation")
    void update(Set<String> events) {
        if (wanted.equals(events)) return;
        boolean changeName=wanted.contains("wifi")!=events.contains("wifi");
        wanted=events;
        if (!observing && !events.isEmpty()) {
            IntentFilter f=new IntentFilter();
            for(String action:new String[]{Intent.ACTION_POWER_CONNECTED,Intent.ACTION_POWER_DISCONNECTED,
                    Intent.ACTION_BATTERY_CHANGED,Intent.ACTION_SCREEN_ON,Intent.ACTION_SCREEN_OFF,Intent.ACTION_USER_PRESENT,
                    Intent.ACTION_TIME_TICK,Intent.ACTION_TIME_CHANGED,Intent.ACTION_TIMEZONE_CHANGED,
                    PowerManager.ACTION_POWER_SAVE_MODE_CHANGED,WifiManager.NETWORK_STATE_CHANGED_ACTION}) f.addAction(action);
            Intent sticky=Build.VERSION.SDK_INT>=33?app.registerReceiver(changes,f,Context.RECEIVER_NOT_EXPORTED)
                    :app.registerReceiver(changes,f);
            if (sticky!=null && Intent.ACTION_BATTERY_CHANGED.equals(sticky.getAction()))battery=sticky;
            observing=true;
        }
        if (events.isEmpty() && observing) {
            app.unregisterReceiver(changes);observing=false;battery=null;plugged=null;
        }
        boolean monitor=events.contains("network") || events.contains("wifi");
        if (monitor && network!=null && (!online || changeName)) lastNetwork=identity();
        if (network!=null && online!=monitor) {
            try {
                if (monitor) network.registerDefaultNetworkCallback(callback,main);
                else network.unregisterNetworkCallback(callback);
                online=monitor;
            } catch (RuntimeException ignored) { online=false; }
        }
        watchSensors();
    }
    private boolean awake() {
        return app.getSystemService(PowerManager.class).isInteractive()
                && !app.getSystemService(KeyguardManager.class).isKeyguardLocked();
    }
    private void watchSensors() {
        if (sensors==null) return;
        sensors.unregisterListener(this);
        if (!awake() || !wanted.contains("light")) lastLux=lux=-1;
        if (!awake()) return;
        if (wanted.contains("light")) sensors.registerListener(this,sensors.getDefaultSensor(Sensor.TYPE_LIGHT),SensorManager.SENSOR_DELAY_NORMAL);
        if (wanted.contains("shake")) sensors.registerListener(this,sensors.getDefaultSensor(Sensor.TYPE_ACCELEROMETER),SensorManager.SENSOR_DELAY_UI);
    }
    @Override public void onAccuracyChanged(Sensor sensor,int accuracy) {}
    @Override public void onSensorChanged(SensorEvent e) {
        long now=SystemClock.elapsedRealtime();
        float[] v=e.values;
        if (e.sensor.getType()==Sensor.TYPE_LIGHT) {
            if (!Float.isFinite(v[0])) return;
            lux=v[0];
            if (lastLux<0 || now-lit>=1500 && Math.abs(lux-lastLux)>Math.max(2,lastLux*.12)) {
                lit=now;lastLux=lux;trigger.accept("light");
            }
        } else if (now-shaken>1800 && v.length>=3 && v[0]*v[0]+v[1]*v[1]+v[2]*v[2]>23*23) {
            shaken=now;trigger.accept("shake");
        }
    }
    @SuppressWarnings("deprecation")
    private String ssid() {
        try {
            WifiManager wifi=app.getApplicationContext().getSystemService(WifiManager.class);
            String name=wifi.getConnectionInfo().getSSID();
            if (name==null || WifiManager.UNKNOWN_SSID.equals(name)) return null;
            return name.startsWith("\"") && name.endsWith("\"") && name.length()>1?name.substring(1,name.length()-1):name;
        } catch (RuntimeException ignored) { return null; }
    }
    JSONObject snapshot(AutomationSpec spec,String type,Object data) throws Exception {
        Calendar now=Calendar.getInstance();
        JSONObject event=ScenePorts.snapshot(app,type,battery).put("type",type).put("value",data==null?JSONObject.NULL:data)
                .put("hour",now.get(Calendar.HOUR_OF_DAY)).put("minute",now.get(Calendar.MINUTE))
                .put("weekday",now.get(Calendar.DAY_OF_WEEK)-1).put("unlocked",awake())
                .put("screen",app.getSystemService(PowerManager.class).isInteractive());
        if(plugged!=null)event.put("plugged",plugged);
        if (spec.events.contains("light")) event.put("lux",lux<0?JSONObject.NULL:lux);
        if (spec.events.contains("wifi") || spec.events.contains("network")) {
            NetworkCapabilities caps=network==null?null:network.getNetworkCapabilities(network.getActiveNetwork());
            boolean wifi=caps!=null && caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI);
            event.put("wifi",wifi).put("connected",caps!=null);
            if (spec.events.contains("wifi")) {
                String name=wifi?ssid():null;
                event.put("ssid",name==null?JSONObject.NULL:name);
            }
        }
        return event;
    }
    @Override public void close() { update(java.util.Collections.emptySet());main.removeCallbacksAndMessages(null); }
}
