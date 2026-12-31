# 伊布终端 · 可编程自动化

## 在手机上试用

1. 打开「伊布终端 → 灵感广场 → 自动化 → 专注节拍」。点「保存 → 保存运行」，再点上方「自动化」或作品内的「开启自动化」。核对事件和动作，确认并允许通知。
2. 选「1 分钟」，点「开始专注」。点「绑定磁贴」，确认加入快捷设置。返回主屏，从下拉控制中心点「专注节拍」可以结束本轮，再点开始。等一轮自然结束则会提醒。若系统没有弹出添加界面，在控制中心的编辑页找到对应的「伊布作品」磁贴。
3. 同样保存并开启「充电手记」。退出两个页面，插拔电源。在「伊布终端 → 任务」分别管理两个作品。暂停其中一份，另一份继续运行。点任务的管理选项，进入「管理自动化与磁贴 → 触发条件与日志」查看最近 12 条记录。旧版提醒也能同时开启。
4. 要调整绑定，到「工具 → 系统控制 → 控制中心磁贴」。三个位置各自可以打开作品、直接触发已开启的自动化，或切换一份已保存的普通全局滤镜。直接触发需要程序声明 `tile` 事件。已停用或暂停时会打开作品让你管理。解锁后才执行。滤镜开关不接管已运行的其他滤镜，不支持 ADB 调色。

旧的打开作品磁贴保留原行为，可手动改绑。停止后台自动化后，作品和存档仍在「我的作品」里。设备权限、磁贴绑定和开启后台执行是不同的操作。

## 用自然语言创作

在终端的同一个输入框中描述时间、条件、触发动作和恢复方式。例如

> 帮我做个夜读自动化。晚上十点到次日七点，接着电源时把媒体音量调到 20%，拔电或早上七点时恢复。控制中心磁贴可以切换是否启用，作品里能看到当前状态。只在状态切换时调一次。

系统先生成可审阅的单文件作品。保存后才能启用后台程序。若觉得功能超出预期，取消开启并让 AI 修改源码。仅使用本机的示例无需 AI 服务。

## 手写规则

同一份 Runtime HTML 中放一段后台脚本，声明实际需要的事件和动作。下面的例子只调节媒体音量。保存前可预览界面，开启和绑定使用作品顶部原生按钮。

```html
<!doctype html>
<html lang="zh-CN">
<head>
  <meta name="eevee-runtime" content="1">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>夜读音量</title>
</head>
<body>
  <button id="manage">管理自动化</button>
  <p id="status">请先保存作品</p>
  <script type="application/eevee-automation"
          data-events="start,tile,power,minute" data-actions="volume,tile">
    if (event.type === 'tile') state.disabled = !state.disabled;
    const night = event.hour >= 22 || event.hour < 7;
    const quiet = !state.disabled && event.plugged && night;
    if (quiet && !state.quiet) ee.volume(20);
    if (!quiet && state.quiet) ee.restore('volume');
    if (event.type === 'start' || event.type === 'tile' || state.quiet !== quiet)
      ee.tile(!state.disabled, state.disabled ? '已关闭' : quiet ? '夜读中' : '等待夜读');
    state.quiet = quiet;
  </script>
  <script>
    const output = document.getElementById('status');
    const show = info => {
      output.textContent = !info.saved ? '请先保存' : !info.running ? '请开启自动化'
        : info.paused ? '已暂停' : info.state.disabled ? '已关闭'
        : info.state.quiet ? '夜读中' : '等待夜读';
    };
    ee.automation.on(show);
    ee.automation.status().then(show);
    document.getElementById('manage').onclick = () =>
      ee.automation.manage().catch(error => output.textContent = error.message);
  </script>
</body>
</html>
```

## 接口

脚本体是每次事件调用的同步 JavaScript。直接组合函数、数组、条件和数值计算。每次调用使用新环境，在 `state` 对象里保留可序列化数据。不会把前台窗口和 WebView 留在后台运行。完整范例见[专注节拍](app/src/main/assets/code/examples/auto-focus.html)与[充电手记](app/src/main/assets/code/examples/auto-power.html)。

| data-events | 含义 |
| --- | --- |
| `start`、`manual`、`tile`、`message` | 启动、手动执行、点磁贴、同一作品发消息。磁贴编号或消息在 `event.value` |
| `minute`、`interval` | 分钟变化及系统时间调整、周期检查。周期另设 `data-interval="60"`，10 至 86400 秒 |
| `power`、`battery`、`screen` | 插拔电源、电量或省电模式变化、亮屏熄屏或解锁 |
| `network`、`wifi` | 默认网络发生变化。前者只含联网状态和 Wi-Fi 标志，后者还可读网络名。两者一起声明时合并成 wifi 事件 |
| `shake`、`light` | 摇动、环境光有明显变化。仅亮屏解锁时采集，取决于硬件 |

每次有 `event.type`、`time`（毫秒）、`hour`、`minute`、`weekday`（周日为 0）、`battery`（未知为 −1）、`plugged`、`charging`、`powerSave`、`dark`、`screen` 和 `unlocked`。订阅对应事件后还有 `connected`、`wifi`、`ssid` 和 `lux`。默认网络不保证互联网可达。SSID 需要精确位置授权和系统定位开启，伊布不读取坐标。名称或照度不可用时值为 null。名称未知时请跳过依赖该名称的动作。程序不能强制手机加入某个网络。

| data-actions | 后台调用 |
| --- | --- |
| `speak` | `ee.speak('充电已完成',{voice:20,speed:1.1})` 在本机播报。每次事件最多 1 句、120 字，两次间隔至少 3 秒。自动化开启后锁屏时也可能出声，见[语音合成](SPEECH.md)。 |
| `tile`、`notify`、`vibrate`、`emit` | `ee.tile(true,'进行中')`、`ee.notify('已完成')`、`ee.vibrate(100)`（1 至 500 毫秒）、`ee.emit(data)` |
| `brightness`、`volume`、`dnd` | `ee.brightness(25)`（手动亮度 1 至 100）、`ee.volume(20)`（媒体 0 至 100）、`ee.dnd(true)`（伊布勿扰规则）。恢复用 `ee.restore('volume')` 等，须声明对应调节项 |
| `media` | `ee.media('play')`、`pause`、`next`、`previous`，需要通知使用权和可操作的播放器 |
| `filter`、`effect` | `ee.filter(true)`、`ee.effect(false)`，继续或暂停已运行的普通滤镜或特效 |

主窗口用 `ee.automation.status()` 查询 `saved, running, paused, hits, last, state`。用 `on(fn)` 和 `onData(fn)` 订阅状态或后台发来的数据，`send(value)` 发送消息。真实按钮点按时可调用 `manage()`、`run()`，或通过 `ee.tiles.bind('夜读', undefined, 'trigger')` 请求绑定自身。重新打开界面时先查状态，不依赖页面关闭期间的消息。

## 运行边界

- 多个任务共享可见的前台服务和设备监听。每个任务有单独队列和存档，按顺序轮流执行。没有任意命令、网络、文件、浏览器或系统对象。脚本运行在隔离的 QuickJS 进程中。设备动作在主程序中逐项检查声明、参数、授权与频率。某一步执行失败时，此前已执行的动作可能保留。
- 每份后台代码最多 32768 字符，存档最多 8192 字符，每次最多 12 个动作。连续三次失败会暂停该任务。暂停会丢弃排队中的事件，继续时重设计时间隔。屏幕关闭后，系统休眠、后台限制和省电策略可能延迟事件。系统结束进程或手机重启后必须手动开启。定时功能不能替代精确闹钟。
- 多个作品调节同一系统设置会互相影响。停止任务不会自动撤回已经改过的系统设置。可以从「工具 → 系统控制 → 停止联动并恢复设置」停止相关调节并尝试恢复，保留用户后续手动修改。编程自动化依赖伊布宿主，暂不支持导出为独立应用。
- 构建通过 `automationjs.py` 校验并编译 QuickJS 源码，只包含引擎，不编译命令行和系统访问模块。首次构建需下载源码包，缓存可用 `EEVEE_QUICKJS_CACHE` 指定。许可证位于 APK 的 `assets/licenses/quickjs.txt`。
