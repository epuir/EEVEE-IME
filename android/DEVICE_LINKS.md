# 伊布终端 · 设备联动

从「伊布小屋 → 伊布终端 → 工具 → 设备联动」打开本机示例。联动、外设、日程、文件四个分页可以独立试用，无需配置 AI 或 ADB。要定制时，回到「任务」输入需求，或在作品里选择「让 AI 修改」。

应用用量、勿扰、音量、亮度、快捷磁贴、系统时钟和红外接口见[系统控制](SYSTEM_CONTROLS.md)。这些能力和下方设备事件可以写进同一份 Runtime 程序。

## 可以直接试的需求

- 做一个唱片桌面，右滑下一首，播放时旋转，暂停后缓缓停下。曲名和进度来自手机正在使用的播放器。
- 把鼓点做成节奏振动。低音强拍时短振，留一个关闭按钮。
- 只在选定应用来通知时，在桌面画一道水波，不显示消息内容。
- 做一个充电时改变颜色的时钟，省电模式下停止动画。
- 读七天日程，在作品打开期间给即将开始的活动显示倒计时。
- 让我选择一个文件夹，列出文本文件，在确认后把选中的文件移入子目录。
- 做一个乐器面板，把 MIDI 键盘的音符转为合成器声音。或用 NFC 文字标签切换作品内的配色。

## 授权与停止

先在保存的作品主窗口点连接。同一份作品的桌面和悬浮窗口可以在可见时连接获准的音乐、振动和通知事件。修改后另存的作品要重新授权。预览授权不会自动带到保存版。点「设备 → 作品联动授权」查看连接和权限，选择「断开并清除」会停止当前联动并清除该作品的联动授权。系统权限仍由 Android 设置管理。

系统播放器与通知事件都可能需要 Android 的通知使用权。该系统权限覆盖范围较广。伊布仅向获准的作品提供所选应用的包名和通知到达、移除事件，不向它转发标题和正文。通知圆点与作品授权各自独立。播放控制需要额外勾选。播放器是否提供曲名、进度、切歌、定位取决于它的系统媒体会话。此接口不提供歌词或原始音频。

文件夹和日历仅用于当前主窗口会话。外设连接在离开前台时断开。日历提醒和 NFC 读取都需要作品处于前台。不能把这些接口用作锁屏或后台常驻监听。外设不要猜测协议，确认厂商提供的接口、UUID、消息格式后再开启写入。

## 编程接口

单文件 HTML 在 head 加入 `<meta name="eevee-runtime" content="1">`。以 `const r=ee.runtime` 获取本机接口。`r.has(name)` 检查当前宿主能力，不代表已经授权或已接入设备。`r.call(name,{action,...})` 返回 Promise，调用方需处理取消、设备离线和不支持的操作。`r.onDevice(name,fn)` 只接收宿主发出的设备事件，返回取消订阅函数。

```js
const r = ee.runtime;
const show = state => {
  meter.textContent = state.battery < 0 ? '电量未知' : state.battery + '%';
  meter.style.color = state.charging ? '#108568' : 'inherit';
};
const unsubscribe = r.onDevice('system', show);
r.call('system', {action:'watch'}).then(show).catch(err => meter.textContent = err.message);
stop.onclick = () => {
  unsubscribe();
  r.call('system', {action:'stop'}).catch(err => meter.textContent = err.message);
};
```

| 接口 | 操作与返回 |
| --- | --- |
| system | watch、status、stop。battery 为 0 至 100，未知为 -1。提供 charging、powerSave、dark、time、reason 和可用时的 thermal。 |
| media | connect、choose、status、disconnect。曲目状态含 available、title、artist、duration、position、playing。control 获准后可用 play、pause、next、previous、seek。时间单位毫秒，控制间隔至少 500 毫秒。 |
| notifications | connect、choose、status、disconnect。用户选定应用后，事件只包含 package 和 event，取值 posted 或 removed。 |
| haptics | connect 后用 pulse 传 ms 和 strength，或用 pattern 传 timings、amplitudes。最多 48 段、总长 3 秒、振动总长 900 毫秒。stop 停振，disconnect 断开。 |
| calendar | open 传 days，范围 1 至 30 天，最多 100 条日程。list 刷新，close 断开。事件 action 为 changed 或 start。add 传 title、start、end 打开系统编辑器，是否保存由用户决定。 |
| directory | open 用系统选择器选目录，list 传 id、offset 分页。read 默认读取 24000 字节以内的 UTF-8 文本，format 为 base64 时限 1 MiB。mkdir、write、rename、move 在操作前分别确认。仅使用当前目录会话提供的节点 id，close 后失效。 |
| ble | 选低功耗蓝牙设备，通过 GATT channels 中的 id 请求 read、write、subscribe 或 unsubscribe。单次写入 1 至 20 字节。 |
| usb | 选择兼容的自定义批量传输或 CDC 数据接口，read 传 size，write 传 bytes。每次最多 1024 字节。 |
| midi | 对兼容的 MIDI 1.0 设备接收数据事件，用 write 发送单条通道消息。 |
| nfc | 只读 NDEF 文字与 URI。tag 事件包含 records，标签内容按数据处理，不自动打开或执行。 |

外设统一使用 connect、status、disconnect。BLE 和 MIDI 数据事件含 bytes。设备断开时收到 disconnected 事件。完整调用可参考[离线联动控制台源码](app/src/main/assets/code/examples/links.html)。
