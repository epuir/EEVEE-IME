# 伊布终端 · 系统控制

在「伊布终端 → 工具 → 系统控制 → 试用系统遥控台」点「预览」，无需 AI 服务、ADB 或 Root。[遥控台源码](app/src/main/assets/code/examples/system-controls.html)可在终端修改。要放到控制中心，请先点「保存运行」，再到「遥控与磁贴」绑定。

## 直接交给终端的需求

- 做一个阅读控制台，按环境光改变屏幕亮度，保留手动滑块、暂停跟随和恢复按钮。
- 做一个专注面板，把媒体音量降到 20%，启用伊布勿扰，提供 25 分钟系统计时器和结束专注按钮。
- 做一个应用用量排行榜，支持今天和最近七天切换，给我一个下拉控制中心的快捷入口。

在「任务」中输入自己的需求。程序可以组合下方接口与[设备联动](DEVICE_LINKS.md)。系统时钟独立计时，作品不会收到计时结束的保证通知。结束专注时请用作品的恢复按钮或打开终端任务管理。

## 授权和恢复

1. 先在作品主窗口点按按钮，按需允许。应用使用统计、写入系统亮度和勿扰各有系统授权页。从设置返回后若提示再点一次，请确认目标值后操作。
2. 预览授权随预览结束清除。已保存的同一版作品可以在可见的桌面和窗口使用已授权的调节或统计。请勿依赖锁屏、离开作品或应用被系统停止后继续执行代码。
3. 离开作品不会自动还原已调的系统设置。到「伊布终端 → 任务管理 → 系统控制 → 停止」，选择「停止并恢复」，会撤销各作品的亮度、音量和勿扰控制，并尝试还原伊布的修改。系统值已另行调整或音频输出已切换时会跳过相应项。
4. 若只想取消某项授权，到「工具 → 系统控制 → 作品授权」点作品。撤销权限与恢复设置分开处理。已设置的闹钟、计时器由系统时钟管理。磁贴可单独解绑，在系统快捷设置内编辑移除。

## Runtime 编程接口

在独立 HTML 的 head 中加入 `<meta name="eevee-runtime" content="1">`。这些接口和 `ee.runtime.call` 通过同一个设备通道执行。用 `ee.system.has(op)` 检查当前窗口是否支持接口。用 `await ee.system.status(op, stream)` 查询设备支持与系统授权，调节及统计接口还返回作品授权状态 `authorized`。操作返回 Promise，请处理取消、未授权和设备不支持。

| 能力 | 调用 | 行为 |
| --- | --- | --- |
| 应用使用统计 | `ee.usage.query(days)` | 含今天的 1～7 个自然日，最多 50 个可启动应用。返回 `apps` 中的名称 `label`、前台毫秒 `foregroundMs` 和估算打开次数 `opens`。至少间隔 2 秒。早期记录可能不完整。 |
| 勿扰 | `ee.system.dnd(true)` 或 `ee.system.dnd(false)` | 只启停伊布的优先通知规则。其他规则照常生效。至少间隔 1.5 秒。 |
| 音量 | `ee.audio.volume(20, 'music')` | 0～100，按系统档位调整。媒体 `music`、铃声 `ring`、闹钟 `alarm` 分别授权，受静音模式和设备限制。 |
| 亮度 | `ee.system.brightness(45)` | 1～100。需要手动亮度模式。亮度及各路音量的写入间隔至少 400 毫秒。 |
| 快捷磁贴 | `ee.tiles.bind('专注', 1)`、`ee.tiles.status()`、`ee.tiles.unbind()` | 三个固定位置，位置可省略。默认打开作品。声明了磁贴事件的作品可用 `ee.tiles.bind('专注', undefined, 'trigger')` 申请直接触发自己的[自动化](AUTOMATION.md)。也可以在「控制中心磁贴」手动选择普通滤镜开关。若系统没弹出添加提示，在快捷设置编辑页手动添加。 |
| 系统时钟 | `ee.alarm.set(7, 30, '起床')`、`ee.alarm.timer(1500, '专注')` | 24 小时制，计时 1～86400 秒。成功表示已交给时钟应用，实际创建结果请到时钟确认。 |
| 红外遥控 | `ee.infrared.nec(address, command)`、`ee.infrared.raw(carrierHz, pattern)` | 需要手机开放红外发射器及正确的遥控码。NEC 地址与指令各 0～255。原始载波 20～60 kHz，2～512 段交替发射与间隔，单位为微秒，总计不超过 0.5 秒。发射成功无法判断电器是否响应。 |

磁贴绑定和解绑、时钟和红外发送均需在主窗口点按确认。调节与统计可用 `ee.system.connect(op, stream)` 申请授权，用 `ee.system.disconnect(op, stream)` 撤销。恢复单项用 `ee.system.restore(op, stream)`，其中 `op` 取 `brightness`、`volume` 或 `dnd`。恢复以伊布记录的系统设置为准，多份作品修改同一项时共用恢复记录。

## 示例 · 根据充电状态显示当前用量

下方代码放在 Runtime 页面的按钮和输出元素后。只在用户点击时查询用量，后续电源事件仅更新显示。

```html
<button id="load">读取今天的用量</button>
<output id="summary"></output>
<script>
const result = document.querySelector('#summary')
let topApp = ''
function render(state) {
  result.textContent = (state.charging ? '充电中' : '使用电池') + ' · ' + topApp
}
ee.events.on('system', state => { if (topApp) render(state) })
document.querySelector('#load').onclick = async () => {
  try {
    const {apps} = await ee.usage.query(1)
    topApp = apps.length ? apps[0].label + ' 约 ' + Math.round(apps[0].foregroundMs / 60000) + ' 分钟' : '暂无记录'
    render(await ee.events.watch())
  } catch (error) {
    result.textContent = error.message || String(error)
  }
}
</script>
```

不再需要电量、充电、时间和省电事件时，调用 `await ee.events.stop()`。
