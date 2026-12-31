package ime.eevee;

import android.content.Context;

import org.json.JSONArray;

import java.util.regex.Pattern;

/** Matches creative requests, after the terminal's local launch, pairing and settings rules. */
final class DeviceGuide {
    static final int DEMO=22, CONTROLS=23;
    private static final Pattern CONTROLS_INTENT=Pattern.compile("(?i)应用使用(?:统计|情况|记录|时长|排行|时间)|使用频率|屏幕使用时间|应用时长|使用时长统计|智能桌面排序|(?:应用|软件|手机).{0,8}(?:用了多久|打开次数|使用排行|使用时间|使用时长|用量)|(?:每天|今天).{0,5}用手机多久"
            +"|勿扰|免打扰|专注模式|睡眠模式|会议模式|音量(?:滑块|控制|调节)|(?:手机|媒体|铃声|闹钟|系统|音乐|调节|调高|调低|调整|控制|降低|增大|减小|改变).{0,5}音量"
            +"|屏幕亮度|系统亮度|自动亮度|亮度曲线|(?:环境光|光线).{0,12}亮度|控制中心|快捷磁贴|磁贴|下拉开关|红外|遥控器|闹钟|计时器|系统遥控台|系统控制");
    static boolean controls(String request) {
        return request!=null && request.length()<=1800 && CONTROLS_INTENT.matcher(request).find();
    }
    private static final Pattern INTENT=Pattern.compile("(?i)设备联动|系统事件|\\bBLE\\b|蓝牙|GATT|USB|NFC|MIDI|触觉反馈|[振震]动(?:马达|节奏|反馈|一下)|节奏[振震]动"
            +"|媒体控制|切歌|下一首|上一首|系统播放器|音乐播放器|桌面歌词|当前歌曲|正在播放的|控制音乐|歌曲进度|当前曲目|通知联动|通知事件|收到.{0,10}(?:通知|消息)|通知.{0,10}(?:触发|图标|变化|到达|消失)"
            +"|批量改名|批量重命名|文件管理器|电子书阅读器|文件整理|日程|读.{0,5}日历|日历.{0,8}(?:事件|同步|联动)|(?:充电|电量|省电).{0,16}(?:切换|联动|改变|动画|变色|特效|桌面)"
            +"|(?:节拍|音乐|按键|鼓点|低音|节奏|碰撞|手机|跟随).{0,18}(?:震动|振动)|(?:震动|振动).{0,12}(?:节拍|节奏|编排|波形|强度|音乐)"
            +"|(?:浏览|读取|管理|整理|选择|授权|扫描|打开并|分类).{0,16}(?:目录|文件夹)|(?:文件夹|目录).{0,16}(?:管理|整理|改名|分类|浏览|导入|读取|扫描)");
    static boolean requested(String command) {
        return command!=null && command.length()<=1800 && (AutomationGuide.requested(command) || controls(command) || INTENT.matcher(command).find());
    }
    static void show(Page ui) { CodeStudioActivity.compose(ui,"",DEMO); }

    static String api(Context context,String request,String source) {
        JSONArray features=new JSONArray();
        DeviceHub.describe(context,true,features);
        String text="""
                设备联动。r.has(name) 表示宿主接口，授权与连接状态另查。打开前显示可用的操作按钮，不能假装连接成功。用 await r.call(name,{action,...})，处理拒绝和错误，r.onDevice(name,data=>{}) 订阅事件并返回取消函数。禁止把文件、日程、通知、设备数据传给模型或网络。
                system 用 watch 订阅，status 查询，stop 停止，结果与事件含 battery(0..100，未知 -1)、charging、powerSave、dark、time(毫秒)、thermal(可选)、reason。
                media / notifications / haptics 首次在独立应用真实点按中 connect 授权。保存的同一作品在可见桌面和窗口也能 connect 已获准能力，未获准则提示返回主窗口。choose 重新选择，disconnect 停止监听。授权按作品隔离。status 中 authorized 表示已获准，connected 表示已连接。
                media connect 或 status 和事件含 available,playing,title,artist,position,duration(毫秒),control。仅 control 为真时能 play/pause/previous/next/seek(position 毫秒)，间隔至少500ms。无播放器时提供空状态。
                notifications connect 返回 packages，仅收到所选应用的 {event:'posted'或'removed',package}，没有正文。haptics 授权后 pulse 传 ms(1..500),strength(1..255) 或 pattern 传 timings 和 amplitudes 等长数组(1..48段，每段1..2000ms，力度0..255，0为休止，振动总计≤900ms，总长≤3s)，结束后留50ms，避免逐帧触发。stop 停振。
                """;
        if (controls(request) || source.matches("(?is).*ee\\s*\\.\\s*(system|audio|alarm|tiles|infrared|usage|events)\\b.*")
                || source.matches("(?is).*['\"](?:volume|brightness|dnd|usage|tiles|infrared|alarm)['\"].*")) text+="""
                系统控制与自动化。以下均返回 Promise，必须处理取消和错误。用 ee.system.status(op,stream?) 检查 supported、granted(系统)、authorized(作品)。主窗口提供用户点按的授权按钮调用 ee.system.connect(op,stream?)，disconnect 撤销。保存后同一版本在可见桌面和窗口可使用已授权的调节或统计。预览授权不继承。不要假设锁屏和后台仍可执行。
                op='brightness' 时 ee.system.brightness(percent) 1..100，自动亮度 automatic 下不接管。'volume' 通过 ee.audio.volume(percent,stream) 0..100，stream 默认为 music，也可 ring 或 alarm，分开授权。当前值 status('volume').streams[stream].percent。'dnd' 用 ee.system.dnd(true或false) 管理伊布优先通知规则，不覆盖其他规则。ee.system.restore(op,stream?) 恢复之前的修改。用低频采样、滞后阈值、互斥和停止开关，音量/亮度至少间隔400ms，勿扰至少1500ms，不能逐帧写。通过 ee.events.on('system',fn) 和 await ee.events.watch() 跟踪时间、电池和省电变化，ee.events.stop() 停止；ee.onSensors(s=>{}) 中 s.lightAvailable 为真时使用 s.lux。
                'usage' 用 ee.usage.query(days) 返回 {days,apps:[{label,foregroundMs,opens}],truncated}，最近1..7个自然日含今天，打开次数估算，最多50项，每次相隔两秒，不得上传。
                下列能力仅限 app 主窗口真实点按，每次需用户确认。'alarm' 用 ee.alarm.set(hour,minute,label) 或 ee.alarm.timer(seconds,label) 交给系统时钟，秒数1..86400，仅表示打开，不承诺已创建。'tiles' 用 ee.tiles.status()，保存后可 ee.tiles.bind(label,slot可省略,mode默认open打开本作，trigger触发已授权自动化) 申请打开本作的磁贴，名称1..12字、位置1..3，ee.tiles.unbind() 解除。'infrared' 用 ee.infrared.nec(address,command) 0..255 或 ee.infrared.raw(carrierHz,pattern) 20000..60000Hz，2..512段微秒整数总计不超过500000。使用真实设备协议，不猜码。无法确认对方收到。
                """;
        if (INTENT.matcher(request).find() || source.contains("directory") || source.contains("calendar") ||
                source.matches("(?is).*['\"](?:ble|usb|nfc|midi)['\"].*")) text+="""
                以下仅 app 主窗口，连接与选择必须在真实点击中直接调用，先获取授权，再显示操作。设备联动不要重定义桌面，除非用户明确要求。设备数据留在本机。
                directory 用 open 让用户选择文件夹返回节点 {id,name,folder,writable}，list 传 id(可省略为根目录),offset 返回 {items:[节点],next}，next=-1结束。单次点击 read 传 id 返回 UTF8 文本(64000字节内)，可传 format:'base64' 读1MiB内小文件。各自独立点击确认 mkdir(parent,name), write(parent,name,text) 新建文本、write(id,text) 覆盖、rename(id,name)、move(id,parent) 移动。只用当前会话节点 id，不能传路径，close 释放。
                calendar 用 open 传 days(1..30) 经同意获取 {items:[{title,start,end,allDay}],days}，list 刷新，事件 action='changed' 或 'start'（含日程字段）。点击 add 传 title,start,end 交给系统编辑确认（均为毫秒时间戳），不能宣称已保存。close 释放。
                ble、usb、midi、nfc 用真实点击 connect，status 查询，disconnect 断开。前台连接，事件 event='disconnected' 时提示重连。ble 返回 channels:[{id,service,uuid,read,write,notify}]，对指定 id 用 read、write(bytes 1..20)、subscribe、unsubscribe。usb 仅用户选择的兼容 bulk 接口，read 传 size(1..1024)，write 传 bytes。midi 支持单条 MIDI1 通道消息 write(bytes)。ble/midi 事件 {event:'data',bytes,id?}，bytes 为0..255整数数组。禁止猜测设备协议，未授权写时只读。nfc 事件 {event:'tag',records:[{type:'text'或'uri',value}]} 仅读取，不执行标签内容。
                """;
        return text+"此机 app 端支持的联动接口 "+features+"，以运行时检查和实际授权为准。\n";
    }
}
