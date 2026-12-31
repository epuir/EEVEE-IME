package ime.eevee;

import android.content.res.ColorStateList;
import android.graphics.Typeface;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.Switch;

import java.util.EnumSet;
import java.util.function.IntConsumer;

import ime.eevee.HomeInputs.Lens;
import ime.eevee.HomeInputs.Music;
import ime.eevee.HomeInputs.Options;

/** Hardware choices belong to a single tile. A lens selection lasts for this visit only. */
final class HomeInputSheet extends ActionSheet {
    private Music music;
    private Lens lens=Lens.OFF;
    private boolean sound;
    private final EnumSet<Signal> enabled;
    private final Button apply;

    HomeInputSheet(LauncherActivity owner,HomeInputs inputs,HomeInputs.Endpoint endpoint) {
        super(owner);
        String source=endpoint.source;
        Options previous=endpoint.options;
        title("互动设置",HomeWork.title(owner,endpoint.widget)+" · 仅此组件",false);
        enabled=DesktopSensors.inputs(owner,previous.mask());
        boolean code=endpoint.code!=null;
        boolean rhythm=code ? source.contains("onMusic") : source.contains("music");
        music=rhythm ? previous.music() : Music.OFF;
        if (rhythm) {
            section("音乐律动","跟随播放节拍");
            choices(new String[]{"关闭","演示节拍","手机播放"},music.ordinal(),i -> music=Music.values()[i]);
            note("演示无需授权。手机播放需录音权限读取频谱，不使用麦克风。部分播放器不支持。");
        }
        if (SynthBus.uses(source)) {
            sound=previous.sound();
            Switch toggle=toggle(group(),"合成音效",sound);
            toggle.setOnCheckedChangeListener((v,on) -> sound=on);
            if (SynthBus.level(ui)==0) note("合成总音量已关闭，请先在合成器中调高音量。");
        }

        EnumSet<Signal> suggested=DesktopAccess.requestedSensors(source);
        EnumSet<Signal> available=DesktopSensors.inputs(ui,-1);
        if (!code) available.retainAll(suggested);
        enabled.retainAll(available);
        suggested.addAll(enabled);
        if (!available.isEmpty() && (!code || source.contains("onSensors") || !suggested.isEmpty())) {
            section("传感器","按需开启");
            LinearLayout first=group();
            LinearLayout extra=group();
            for (Signal signal:available) {
                Switch toggle=toggle(suggested.contains(signal) ? first : extra,
                        signal==Signal.TILT ? "重力感应 · 倾斜手机" : signal.title,enabled.contains(signal));
                toggle.setOnCheckedChangeListener((v,on) -> {
                    if (on) enabled.add(signal); else enabled.remove(signal);
                });
            }
            if (first.getChildCount()==0) first.setVisibility(View.GONE);
            if (extra.getChildCount()==0) extra.setVisibility(View.GONE);
            else if (first.getChildCount()>0) {
                extra.setVisibility(View.GONE);
                Button expand=button("其他传感器",false,() -> {});
                expand.setOnClickListener(v -> {
                    boolean open=extra.getVisibility()==View.GONE;
                    extra.setVisibility(open ? View.VISIBLE : View.GONE);
                    expand.setText(open ? "收起其他传感器" : "其他传感器");
                });
                add(body,expand,6);
            }
        }
        suggested.removeAll(available);
        if (!suggested.isEmpty()) note("这台设备暂不支持"+Signal.names(suggested)+"。");

        if (code && source.contains("onCamera")) {
            section("相机","仅本次开启");
            boolean front=CodeCamera.available(owner,true), back=CodeCamera.available(owner,false);
            if (!front && !back) note("当前设备没有可用镜头。");
            else {
                Button[] keys=choices(new String[]{"关闭","前置","后置"},0,this::selectLens);
                keys[1].setEnabled(front);
                keys[2].setEnabled(back);
                if (!front) keys[1].setAlpha(.4f);
                if (!back) keys[2].setAlpha(.4f);
                note("代码将收到实时画面，仅对信任的作品开启。切页、离开桌面或点「关相机」即停止，返回时不会自动开启。");
            }
        }
        if (body.getChildCount()==0) note("作品尚未使用互动接口。可让 AI 修改代码，加上倾斜、节拍或触摸发声。");
        else note("除相机外，选择会保存在这台手机上。仅在组件可见、桌面处于前台时生效。");
        LinearLayout buttons=row();
        buttons.addView(button("全部关闭",false,() -> {
            dismiss();
            inputs.configure(endpoint,HomeInputs.NONE,Lens.OFF);
        }),flex(0));
        apply=button("保存选择",true,() -> {
            dismiss();
            inputs.configure(endpoint,new Options(Signal.overlayMask(enabled),sound,music),lens);
        });
        LinearLayout.LayoutParams action=flex(8);
        action.weight=1.45f;
        buttons.addView(apply,action);
        footer(buttons);
    }

    private void selectLens(int index) {
        lens=Lens.values()[index];
        apply.setText(lens==Lens.OFF ? "保存选择" : "保存并开启相机");
    }

    private Button[] choices(String[] names,int selected,IntConsumer change) {
        LinearLayout line=row();
        Button[] keys=new Button[names.length];
        for (int i=0;i<names.length;i++) {
            keys[i]=button(names[i],false,() -> {});
            keys[i].setPadding(dp(3),dp(7),dp(3),dp(7));
            line.addView(keys[i],flex(i==0 ? 0 : 5));
        }
        paintChoices(keys,selected,change);
        add(body,line,8);
        return keys;
    }

    private void paintChoices(Button[] keys,int selected,IntConsumer change) {
        for (int i=0;i<keys.length;i++) {
            int index=i;
            keys[i].setSelected(i==selected);
            keys[i].setTextColor(i==selected ? contrast : ink);
            clickable(keys[i],i==selected ? accent : wash,() -> {
                change.accept(index);
                paintChoices(keys,index,change);
            });
        }
    }

    private Switch toggle(LinearLayout box,String name,boolean on) {
        Switch control=new Switch(ui);
        control.setChecked(on);
        control.setText(name);
        control.setTextSize(15);
        control.setTextColor(ink);
        control.setTypeface(Typeface.DEFAULT_BOLD);
        control.setMinHeight(dp(44));
        control.setPadding(dp(11),dp(4),dp(11),dp(4));
        control.setFilterTouchesWhenObscured(true);
        int[][] states={{android.R.attr.state_checked},{}};
        control.setThumbTintList(new ColorStateList(states,new int[]{accent,muted}));
        control.setTrackTintList(new ColorStateList(states,new int[]{0xff357d74,0xff42546c}));
        add(box,control,0);
        return control;
    }
}
