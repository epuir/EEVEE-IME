# 伊布输入法 · Android 预览版

一个 APK 包含伊布小屋、拼音键盘、AI 对话和终端任务中心。支持 Android 8.0 及以上版本的 ARM64 和 x86_64 设备。拼音输入、内置示例、Shell 和 Python 脚本均可离线使用，无需登录、电脑、Root 或 Termux。

## 从伊布小屋开始

安装 `EEVEE-Android-0.4.0-preview.apk`，打开「伊布输入法」。已有相同签名的预览版可直接覆盖安装。小屋中的「最近在做」可以继续打开最近的任务。点右上角「外观」或角色图选择九种主题，键盘、小屋和对话同步换色。皮肤和任务只保存在这台设备上。

<p><img src="home.png" alt="伊布小屋" width="280"> <img src="appearance.png" alt="九种主题皮肤" width="280"></p>

- **试用终端**　无需启用键盘。点「终端任务中心」，选「窗沿接雨」，预览后点「应用内运行」再确认。手指拖动木槽即可接雨。也可以点「&lt;让屏幕下雨&gt;」填入示例，再点「生成」。
- **启用键盘**　点「输入设置」，在系统设置中启用「伊布输入法」。回到小屋，点「选用伊布键盘」并选中伊布。建议保留原来的系统键盘以便切换。
- **试试拼音**　在试打框输入 `nihaosj`，点「你好世界」或按空格。点拼音本身可以输入字母。候选栏可横向滑动。点「中」切换英文，点「123」打开数字和符号，点「切换」选择其他输入法。

## 终端任务中心

<p><img src="terminal.png" alt="当前任务和使用示例" width="280"> <img src="rain.png" alt="运行中的窗沿接雨" width="280"></p>

小屋和键盘工具栏都可以打开任务中心。「当前」可查看正在运行的脚本和特效。「最近」保留最近 24 个任务，「收藏」可单独保存 24 个任务。长按条目可移除，清空最近记录不影响收藏。

- **特效**　窗沿接雨、指尖光影、彩虹粒子、指尖扫雪都可以选「应用内运行」或「桌面运行」。前者允许手指操作，离开任务页后停止绘制。后者在伊布退到后台时播放，支持跟手壁纸与点按反馈。可调节速度、密度或亮度，雨雪和粒子还可调节风力。收藏会保留参数。
- **脚本任务**　点「名单计数」或「数字统计」先试用内置数据。也可以点右上角「写脚本」切换 Shell 和 Python，或在任务中心描述需求，让配置好的 AI 服务生成脚本。点「运行」检查完整脚本后再点「确认运行」。可以停止任务。脚本最多运行 30 秒，返回列表时仍可执行，每次使用独立环境。
- **讨论与修改**　打开任务点「讨论」。未配置 AI 时，特效支持点选「慢一点」「密一点」等建议后离线生成修改版。配置 AI 后可以追问或提出修改要求。点「另存新版」将其作为独立任务加入收藏，再次确认后才运行。
- **本机数据**　最近记录和收藏会保存任务名、脚本正文或特效参数。不要把密钥直接写入脚本。标准输入和输出不写入任务记录。最近一次脚本结果暂存在内存，启动下一段脚本、清除该记录或进程结束后失效。需要留存的结果请及时点「另存文本」。

## 主屏跟手与跨应用反馈

<p><img src="effect-options.png" alt="跟手壁纸与点按反馈开关" width="240"> <img src="effect-home.png" alt="在安卓主屏拖动木槽接雨" width="240"> <img src="effect-clock.png" alt="在时钟中点按，木槽附近溅起水花" width="240"></p>

1. **主屏跟手**　打开「终端任务中心 → 窗沿接雨 → 跟手壁纸」，在系统预览中点「设置壁纸」，选择「主屏幕」。原壁纸会换成伊布夜景。如果没有单独设置锁屏壁纸，锁屏背景可能随主屏变化。只设置动态壁纸无需悬浮窗权限。
2. **试试拖动**　在桌面空白处左右滑动，木槽跟随手指，松开后恢复自动移动。指尖光影、彩虹粒子和扫雪也支持触摸。桌面仍处理原有手势，部分启动器会减少或停止向壁纸发送触摸事件。通过「壁纸设置」可单独更换场景、暂停动画或打开系统壁纸选择器。
3. **跨应用显示**　在伊布的特效页点「桌面运行」。首次使用点「去设置」，在系统的「显示在其他应用上层」列表中选「伊布输入法」并开启权限，返回后再点「桌面运行」确认。Android 13 及以上可选择允许通知，方便在通知栏控制。也可从「终端任务中心 → 当前」暂停、继续和关闭。
4. **点按反馈**　开关默认关闭，开启后适用于所有桌面特效。试着在时钟里切换标签，木槽附近会溅起水花。其他场景会在特效所在位置闪光、绽放粒子或扬起雪花。悬浮窗仅使用系统提供的手势开始信号，不读坐标、不记录手势，也不截屏。它不获取焦点或拦截点击，无法跟随其他应用中的连续滑动。

动态壁纸可见时，伊布会移除悬浮窗以免重复显示。运行桌面任务时，壁纸同步显示该场景，关闭任务后保留静态夜景。壁纸选择由系统保留。悬浮窗锁屏时隐藏，进程结束或撤销权限后停止，重启手机后需要重新运行。持续绘制会增加耗电。部分系统界面和应用会隐藏悬浮窗、限制触摸或不提供点按反馈。

相关的 Android 接口说明包括[动态壁纸触摸事件](https://developer.android.com/reference/android/service/wallpaper/WallpaperService.Engine#setTouchEventsEnabled(boolean))、[窗口外按下信号](https://developer.android.com/reference/android/view/WindowManager.LayoutParams#FLAG_WATCH_OUTSIDE_TOUCH)、[触摸穿透](https://developer.android.com/reference/android/view/WindowManager.LayoutParams#FLAG_NOT_TOUCHABLE)和[隐藏悬浮窗](https://developer.android.com/reference/android/view/Window#setHideOverlayWindows(boolean))。

## 脚本与运行环境

**试试整理一份名单。** 在标准输入中每行填一个名字，也可以点「导入文本」选择 UTF-8 文本。运行以下 Shell 脚本，结果会按姓名分组计数。点「另存文本」后由系统选择输出位置。

```sh
sort | uniq -c
```

**试试 Python。** 标准输入中填入用空格或换行分隔的数字，运行以下代码。

```python
import statistics
import sys

values = [float(x) for x in sys.stdin.read().split()]
print("平均数", statistics.mean(values))
```

- Shell 基于 [mvdan/sh](https://github.com/mvdan/sh)，支持变量、循环、条件、管道及常见内建命令。输入 `help` 查看本版附带的文本工具。尚无交互式终端会话、系统程序启动、包管理器、Git 或 FFmpeg。
- [CPython 3.14.11](https://www.python.org/downloads/release/python-31411/) 随包提供，包含常用标准库。支持标准输入和文本输出，不提供 pip、第三方包、ctypes、SSL 或图形界面。
- 编辑区与标准输入各限 24,000 个 UTF-16 代码单元。Shell 合并输出上限 64 KiB，Python 上限 32,768 个字符。输出超限将截断或报错。
- 安卓隔离服务没有输入法进程的应用权限。终端仅接收脚本与标准输入文本。文件由主界面通过系统选择器导入或另存，不向脚本开放整个文件夹，也不授予脚本联网权限。请只运行可信脚本。

## AI 能力

在小屋点「AI 能力」，选择 OpenAI Responses、DeepSeek 或兼容 Chat Completions 的 HTTPS 服务，核对模型并填写 API 密钥。兼容服务的地址示例为 `https://example.com/v1`。只保存当前服务的配置，密钥由 Android Keystore 中的密钥加密，更换服务地址须重新填写。可在该页测试连接或删除配置。远程请求可能产生 API 费用。本版暂未接入 ChatGPT 订阅登录。

<p><img src="keyboard.png" alt="伊布键盘输入 nihaosj 时的拼音候选" width="280"></p>

- 点键盘「AI 指令」后单独编写指令，点「生成」并核对回复，再点「插入结果」。不会自动提交聊天消息。密码框和要求禁止个性化学习的输入框不显示 AI 入口。
- 小屋「和伊布聊聊」支持连续问答、停止和复制。页面在内存中保留最近 8 轮，勾选后发送最近最多 3 轮完整问答，合计上限 24,000 字符。退出该页后清空。
- 自定义脚本生成会发送任务需求和运行环境说明。在线任务讨论会附带原版脚本或特效参数和最近最多 3 轮讨论。不自动上传标准输入、运行结果、其他应用的文字或截图。对话、任务和设置不会与桌面版同步。

## 从源码构建

在 `android` 目录运行 Gradle Wrapper。需要 JDK 17、Android SDK Platform 35、Build Tools 34 和 35、NDK、Python 3.9+ 和 Go 1.26+。设置 `JAVA_HOME`、`ANDROID_HOME`，将 Go 和 Python 加入 PATH。默认 NDK 为 `$ANDROID_HOME/ndk/27.2.12479018`，也可以用 `ANDROID_NDK_HOME` 指定其他安装目录。可用环境变量 `PYTHON` 指定宿主解释器。

```powershell
.\gradlew.bat :app:assemblePreview :app:lintPreview
```

macOS 和 Linux 可使用 `./gradlew`。输出为 `app/build/outputs/apk/preview/app-preview.apk`。预览构建关闭调试，使用构建机的本地 Android 调试证书签名。不同签名的 APK 无法互相覆盖安装。正式发布需另配长期签名证书。仅构建 ARM64 时可附加 `-PeeveeAbis=arm64-v8a`。

首次构建会下载 Gradle、安卓插件、Go 依赖和 Python 官方安卓嵌入包。Gradle 发行包与 CPython 包均固定 SHA-256。离线时可将校验匹配的 CPython 压缩包放到 `EEVEE_PYTHON_CACHE` 指定目录，其他依赖需要事先缓存。构建脚本复用仓库 `portable/pinyin` 词库和引擎，随 APK 附带词库、CPython、Go 及 Shell 依赖的许可文本。

## 回归测试

下列步骤仅供开发者使用。测试 APK 只安装在测试设备上，用户只需安装预览 APK。测试不访问真实 AI 服务。

```powershell
.\gradlew.bat :app:assemblePreview :app:assembleDebugAndroidTest
adb devices
$device = "<测试设备序列号>"
adb -s $device install -r app/build/outputs/apk/preview/app-preview.apk
adb -s $device install -r app/build/outputs/apk/androidTest/debug/app-debug-androidTest.apk
adb -s $device shell am instrument -w ime.eevee.test/ime.eevee.DeviceChecks
Set-Location shell
go test -cover commands.go commands_test.go
go vet commands.go commands_test.go
```

设备检查输出应包含 `PASS`。覆盖词库、密码框分类、AI 请求与回复解析、任务匹配、版本隔离、历史与收藏、壁纸触摸与暂停、特效透明绘制、点按反馈开关与节流、窗口参数、内置示例、Shell 管道和退出码、Python 模块与异常、中文、输出限制、取消重跑和应用私有文件隔离。该测试不会授予悬浮窗权限。真机或模拟器还需按上面的步骤检查主屏拖动、跨应用点按反馈、操作下层应用、通知控制、熄屏和撤销权限。
