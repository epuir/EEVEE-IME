# 伊布输入法 · Android 预览版

一个 APK 包含拼音键盘、AI 指令编辑器和本机终端。Android 8.0 起，支持 ARM64 和 x86_64。离线打字和运行脚本无需登录、电脑、Root 或 Termux。AI 请求需要网络和自己的服务密钥。

## 首次使用

1. 安装 `EEVEE-Android-0.1.0-preview.apk`，打开「伊布输入法」。如果只想使用终端，点「本机终端」即可，无需启用键盘。
2. 点「打开键盘设置」，在系统设置中启用「伊布输入法」。返回伊布，点「选择输入法」并选中伊布。建议保留原来的系统键盘以便切换。
3. 在试打框输入 `nihaosj`，点「你好世界」或按空格。点拼音本身可以输入字母。候选栏可横向滑动。点「中」切换英文，点「123」打开数字和符号，点「切换」选择其他输入法。

<p><img src="keyboard.png" alt="伊布键盘输入 nihaosj 时的拼音候选" width="320"></p>

## 本机终端

首页和键盘工具栏都能打开终端。切换 Shell 和 Python 可分别编辑脚本。点「预览并运行」，检查完整脚本后再点「确认运行」。运行中可以停止。单次最多 30 秒，离开并关闭终端会停止任务。每次运行使用新的隔离环境，变量不会跨任务保留。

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

## AI 指令

打开首页「AI 指令」，选择 OpenAI Responses、DeepSeek 或兼容 Chat Completions 的 HTTPS 服务，核对模型并填写 API 密钥。兼容服务的地址示例为 `https://example.com/v1`。只保存当前服务的配置，密钥由 Android Keystore 中的密钥加密。更换服务地址须重新填写。可在该页删除配置。

- 点键盘「AI 指令」，编写需求后点「生成」。检查回复后点「插入结果」。不会自动提交聊天消息。密码框和要求禁止个性化学习的输入框不显示 AI 入口。
- 在终端点「AI 写脚本」，提交需求后先预览草稿，再自行决定是否替换编辑区内容。生成和执行需要分别确认。
- 普通拼音选词离线完成。AI 只发送主动提交的指令、必要的运行环境说明和模型参数，不附带输入框前文、截图、标准输入或终端输出。请求按所选服务计费。本版暂未接入 ChatGPT 订阅登录。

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
adb install -r app/build/outputs/apk/preview/app-preview.apk
adb install -r app/build/outputs/apk/androidTest/debug/app-debug-androidTest.apk
adb shell am instrument -w ime.eevee.test/ime.eevee.DeviceChecks
Set-Location shell
go test -cover commands.go commands_test.go
go vet commands.go commands_test.go
```

设备检查输出应包含 `PASS`。覆盖词库、密码框分类、AI 请求与回复解析、Shell 管道和退出码、Python 模块与异常、中文、输出限制、取消重跑和应用私有文件隔离。
