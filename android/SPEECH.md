# 伊布离线朗读

## 在手机上试用

- 打开「伊布终端 → 灵感广场 → 伊布朗读室」，或在终端输入「伊布朗读室」。输入一段中文，选好音色，点「开始朗读」。首次点按时确认允许当前作品发声。读到一半可暂停、继续或停止。
- 在「和伊布聊聊」里点回复旁的「朗读」。勾选「本次对话自动朗读新回复」后，只在聊天页面位于前台时读新回答，跳过识别到的明文凭据。这个开关默认关闭，新建对话或更换模型后重置。请避免在公共场合自动朗读私人内容。
- 在「灵感广场 → 自动化」打开「随身播报」，点「保存 → 保存运行 → 开启自动化」。按「立即报时」试听，也可以添加控制中心磁贴。接通电源时会播报电量，晚上 10 点至早上 7 点静音，手动报时仍然可用。终端任务管理器可暂停或停止任务。
- 可以让终端 AI 制作「点一下桌宠，用 10 号音色报时。长按时用 20 号音色说晚安」，或「充电时电量第一次达到 80% 就播报，拔掉电源后重置」。

合成使用系统媒体输出和伊布合成器总音量，无需安卓系统语音引擎、麦克风、联网或模型密钥。只在选择「口述」时使用离线听写并询问麦克风权限。聊天和生成代码仍按配置调用 AI 服务。内置朗读室只保存音色等偏好，不保存输入正文或合成录音。其他作品可自行保存用户明确选择的数据。

## 作品接口

将 `<meta name="eevee-runtime" content="1">` 放入 HTML 的 head。独立界面、悬浮窗、伊布桌面和代码小组件都可以使用 `ee.speech`。请在作品中直接引用 `ee.speech` 或 `ee.speak`，让宿主识别需要的能力。首次启用在主窗口点「声音」，桌面功能和小组件分别在原生授权页和「互动设置」中开启。更改源码后需重新确认。

```html
<button id="greet">打个招呼</button>
<button id="stop">结束</button>
<output id="status"></output>
<script>
const speech = ee.speech
const status = document.getElementById('status')
const off = speech.on(s => {
  status.textContent = s.error || (s.position + ' / ' + s.length)
})
document.getElementById('greet').onclick = async () => {
  try {
    await speech.speak('你好，我是伊布。', {voice:20, speed:1.05})
    await speech.speak('今天想做点什么？', {voice:10, queue:'append'})
  } catch (error) {
    status.textContent = error.message
  }
}
document.getElementById('stop').onclick = () => speech.stop()
</script>
```

| 选项 | 默认值 | 支持范围 |
| --- | --- | --- |
| `voice` | 20 | 整数 0 至 173，可先试 20 和 10 |
| `speed` | 1 | 0.6 至 2 |
| `pitch` | 1 | 0.75 至 1.35，改变播放采样率，同时补偿合成语速 |
| `volume` | 1 | 0 至 1，叠加伊布总音量 |
| `queue` | `replace` | `replace` 替换本窗口的队列，`append` 在队尾追加 |

- `ee.speak(text, options)` 是 `ee.speech.speak` 的简写。Promise 完成表示已入队，播放结束看 `finished` 事件。每个窗口最多 6 条，每条 1 至 16000 个 UTF-16 代码单元。主窗口可在点击时通过 `await ee.runtime.call('readText')` 选择不超过 24000 字节的 UTF-8 文本。口述用 `await ee.runtime.call('dictate')`，需用户主动确认。
- `pause()`、`resume()`、`stop()` 和 `status()` 返回当前状态。状态有 `id`、`state`、`position`、`length`、`queued`、`error`、`language`、`offline` 和 `voices`。长文分句合成，进度按播放帧数估算。多个来源按句轮流播报。位置是原文的大致偏移。
- `on(fn)` 接收 `idle`、`queued`、`preparing`、`playing`、`paused`、`finished`、`stopped` 或 `error` 状态对象，返回取消订阅函数。离开宿主界面、撤销发声、音频焦点丢失时会停止当前朗读。合成器总静音会停止所有正在播放和排队的语音。

## 后台事件

在[可编程自动化](AUTOMATION.md)中声明 `speak`。启用任务时会单独列出允许的动作。后台脚本没有前台的 `ee.speech` 对象，只能用同步的 `ee.speak` 提交短句。下面这段放在同一份作品的 HTML 中。

```html
<script type="application/eevee-automation" data-events="start,power,battery" data-actions="speak">
if (!event.plugged) state.told = false
if (event.charging && event.battery >= 80 && !state.told) {
  state.told = true
  ee.speak('电量已经达到百分之' + event.battery + '。', {voice:20})
}
</script>
```

每个任务在一次事件中最多播报 1 句、120 字，两次间隔至少 3 秒。后台获准后锁屏时也可能出声。暂停或停止自动化会取消该任务的待播内容。省电策略可能延迟事件，系统结束进程后要重新开启。语音模块不常驻监听麦克风。

## 模型与构建

使用 [icefall VITS 普通话模型](https://huggingface.co/csukuangfj/icefall-tts-aishell3-vits-low-2024-04-06) 和 [sherpa-onnx 运行库](https://github.com/k2-fsa/sherpa-onnx)，训练语料为 [AISHELL-3](https://www.openslr.org/93/)。内置版本为 8 kHz 单声道，提供 174 个音色编号，适合中文短句和朗读。英文、少见字和特殊符号可能略过，多音字和数字读法可能有误。暂不支持声音克隆、生成歌曲人声或将语音模型导出到独立 APK。

构建脚本 `sensevoice.py` 校验模型包与模型的 SHA-256，复用 `EEVEE_SENSEVOICE_CACHE` 缓存。APK 中的来源说明为 `assets/licenses/vits-icefall-zh-aishell3.txt`。使用独立测试模拟器时可运行以下专项测试。

```sh
adb shell am instrument -w -e studioTest speech ime.eevee.test/ime.eevee.DeviceChecks
```
