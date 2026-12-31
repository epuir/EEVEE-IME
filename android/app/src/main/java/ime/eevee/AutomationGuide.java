package ime.eevee;

import java.util.regex.Pattern;

/** The same prompt is used for creation and revisions via the terminal queue. */
final class AutomationGuide {
    private static final Pattern INTENT=Pattern.compile("(?i)自动化|(?:整点|每(?:个)?(?:半)?小时|每隔.{0,8}(?:分钟|小时)).{0,32}(?:报时|播报|语音提醒|朗读)|后台(?:播报|朗读|运行|任务|规则|执行|监听|提醒|联动)|多条件|事件触发|自动触发|一键(?:开启|进入|切换).{0,10}模式"
            +"|(?:下拉|控制中心|磁贴).{0,16}(?:触发|一键|执行|开关|切换|启动|动作|调节|报时|播报)|(?:回家|到家|离家|睡前|睡觉|休息|晚上|夜间|工作|早晨|早上|锁屏|熄屏|亮屏|解锁|摇动|摇一摇|拔掉|断电|插电|充电|电量|wi-?fi|无线网|每隔|每晚|每天|每分钟|定时).{0,65}(?:且|同时|并且|如果|那么|切换|启用|开启|降低|调低|关闭|勿扰|音量|亮度|自动播放|自动暂停|发通知|后就|朗读|播报|语音提醒|报时|说一句)"
            +"|(?:连接|断开).{0,12}(?:wi-?fi|无线网).{1,30}(?:就|时|后|自动)|ee\\.automation\\b");
    static boolean requested(String text) { return text!=null && text.length()<=1800 && INTENT.matcher(text).find(); }
    static String api(String request,String source) {
        if(!requested(request) && !AutomationSpec.marked(source))return "";
        return """
                用户需要可编程后台自动化。除非明确移除自动化，否则在同一份 EEVEE Runtime HTML 中包含可用界面和恰好一个以下类型的后台脚本。后台在用户保存后点击原生「自动化」确认开启，退出页面可继续，停止、进程结束或重启后由用户重新开启。不能承诺准点唤醒。
                <script type="application/eevee-automation" data-events="manual,tile,power,minute" data-actions="notify,tile,emit">
                if(event.type==='manual'||event.type==='tile'){state.enabled=!state.enabled;ee.tile(state.enabled,state.enabled?'开启':'暂停')}
                const night=event.hour>=22||event.hour<7;
                const next=!!state.enabled&&event.charging&&night;
                if(next&&!state.last)ee.notify('已进入夜间模式');
                state.last=next;ee.emit({night:next});
                </script>
                必须换成需求对应的真实触发条件和动作，删除未使用的权限。脚本体直接写同步 JS 函数体，不加额外监听注册。每次独立运行，无 DOM、网络、模块、计时器、Promise、Android 或前台 API。条件判断用 if/else、数学、数组、函数和跨午夜区间，直接修改 state 的字段持久化 JSON，限8192字符。同时订阅 network 和 wifi 时统一收到 wifi 事件。用状态比较防重复，每次最多12个动作，失败查看原生日志。
                data-events 用逗号隔开。start 开启，manual 手动，tile 磁贴点击，message 同作品界面传入，minute 每分钟，interval 必须另加 data-interval="60" 秒数10..86400，power 插拔电，battery 电量或省电变化，screen 熄亮屏或解锁，network 网络变化，wifi 含网络名称需位置权限，shake 摇动，light 光照变化，后两者仅亮屏解锁可用。
                event.type 为具体事件，event.value 为消息参数或磁贴编号。所有事件含 time 毫秒、hour 0..23、minute 0..59、weekday 周日0、battery 0..100未知-1、plugged 是否插电、charging 是否充电、powerSave、dark、screen、unlocked。声明 network 或 wifi 才有 connected、wifi 布尔，声明 wifi 才有 ssid，系统不提供时为 null，不能把未知当成在家。声明 light 才有 lux，可能为 null。
                data-actions 中按需声明下列方法名（不加 ee.）。后台只允许 ee.speak(短句,可选参数)、ee.notify('单行文字')、ee.vibrate(毫秒1..500)、ee.tile(布尔开关,'短副标题')、ee.emit(JSON数据)、ee.brightness(1..100整数，手动亮度)、ee.volume(0..100整数，媒体)、ee.dnd(布尔)、ee.media('play'|'pause'|'next'|'previous') 操作已有系统播放器、ee.filter(布尔) 和 ee.effect(布尔) 继续或暂停已运行的普通滤镜或特效。ee.restore('brightness'|'volume'|'dnd') 需在 data-actions 声明对应方法名。不要虚构额外设备或后台启动其他应用。不同任务共用系统设置。
                普通前台 <script> 中用 await ee.automation.status() 返回 {saved,running,paused,hits,state,last}，用 ee.automation.on(fn) 接收每次处理结果，ee.automation.onData(fn) 接收后台 ee.emit，ee.automation.send(value) 向本作发送 message。主窗口真实按钮点击中直接调用 ee.automation.manage() 打开原生授权管理，ee.automation.run() 触发 manual，ee.tiles.bind('短名',undefined,'trigger') 申请绑定。必须处理未保存、拒绝和错误。桌面分支使用同一作品的状态和事件做视觉联动，重新显示时重新查询。所有说明和控件用中文。
                """;
    }
}
