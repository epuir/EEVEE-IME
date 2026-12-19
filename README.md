# EEVEE输入法

Windows 中文输入法，支持首字母、全拼、整句补全和翻译。按 `Win + 空格` 切到 EEVEE，输入 `jtwsyqcfm`，就能从候选里选出“今天晚上一起吃饭吗？”。

[构建 2.2 系统输入法](#从源码构建) · [使用说明](src/guide.txt) · [2.0 独立面板下载](https://github.com/epuir/EEVEE-IME/releases/tag/v2.0.0)

| 拼音补全 | 划词翻译 |
| --- | --- |
| ![首字母与上文生成中文候选](docs/input.png) | ![中文会议通知译成英文](docs/translation.png) |

截图展示独立面板和本机 Qwen3-8B。安装包内含拼音快选模型，大语言模型可通过 API 接入或另行下载。

## 2.2 系统输入法

1. 在 Windows 10 或 11 x64 上运行 `EEVEE-Setup-2.2.1.exe`，确认管理员弹窗。安装程序会把 32 位和 64 位文本服务注册到系统，为当前用户添加简体中文输入法，保留现有输入法。
2. 在支持 Windows 文本服务框架（TSF）的文本框里按 `Win + 空格`，切到「EEVEE输入法」。输入 `nh` 后按空格，直接写入“你好”。候选条靠近插入点，确认文字时不使用剪贴板。
3. 从开始菜单打开「EEVEE输入法」，或右键托盘图标，管理个人词库及模型。在「系统输入法」中可以分别开关前文和本机千问自动补全。这里的选项立即保存。

在“这只股票的”后打 gj，首选是“股价”。在“出国旅游你最想去哪个”后打 gj，首选是“国家”。以下功能默认启用。

- 获取当前文本框光标前最多 144 个字符，排除选区和后面的文字，并参考同一个输入框内最近上屏的最多 120 个字符。重叠内容会合并，合计最多 200 个字符。切换输入框或两分钟未上屏后，不再沿用上屏记忆。上下文只在内存中处理。部分软件不提供光标前的文字。
- 先显示本地拼音候选，停止输入约 0.4 秒后用本机千问补全。有前文时从 2 个字母开始，无前文时从 3 个开始。继续输入、改选或按 Esc 会放弃旧结果。未装本地大模型时保留快选，不会自动改用云端。
- 系统候选条只在按 Ctrl + G 时使用配置的服务，会发送当前拼音、参考候选及启用的前文，云端可能计费。Ctrl + T 在本机翻译所选候选。独立面板中的自动补全和翻译有单独的设置。
- 2.1 可以直接升级。若已打开的应用仍在使用旧版输入法，保存工作并重新打开该应用。

| 系统输入法按键 | 功能 |
| --- | --- |
| 空格、数字 1 至 3、鼠标单击 | 确认当前候选或指定候选 |
| 方向键、退格、Esc | 移动选项、修改拼音、取消本次输入 |
| 回车 | 输入原始拼音字母 |
| 输入中按 Tab | 在首字母和全拼之间切换 |
| Shift + 空格 | 在中文和英文直输之间切换 |
| 候选条中按 Ctrl + G | 按首字母或全拼补全整句 |
| 候选条中按 Ctrl + T | 本机千问中英互译，先预览再确认 |

系统标记为密码、私密或禁止输入的控件会跳过处理。部分特殊编辑器可能不支持 TSF。在管理员窗口等受限环境里只能使用内置词库。首次运行会尝试沿用当前用户的简语 AI 模型配置，并关闭独立面板迁移配置的自动补全和短期记忆。卸载时在 Windows「设置 → 应用 → 已安装的应用」中选择 EEVEE输入法。配置、个人词库和本地模型保留，已占用的组件将在重启后删除。

## 独立面板

1. 从 [Releases](https://github.com/epuir/EEVEE-IME/releases) 下载 `EEVEE-IME-v2.0.0-Windows-x64.zip`，完整解压，打开 `EEVEE-IME.exe`。建议使用 Windows 10 或 11 x64 和 .NET Framework 4.8。
2. 选择 OpenAI、DeepSeek 或兼容 Chat Completions 的服务。填入自己的密钥，点击「测试连接」，再点「保存并启用」。也可以先返回输入页，直接使用本地快选。
3. 在要输入的应用里点一下文本框，按 `Ctrl + Alt + J` 唤起输入窗。输入首字母或全拼后，按 `Ctrl + G` 生成整句，用方向键选词，再按空格确认。直接打开主窗口时，确认会复制候选。

2.2 也保留了独立面板。以下为面板的快捷键，回填前请核对目标应用和候选，程序不会替你按发送键。

| 快捷键 | 功能 |
| --- | --- |
| `Ctrl + Alt + J` | 在当前应用中唤起输入窗 |
| `Ctrl + Alt + T` | 翻译其他应用中选中的文字 |
| `Ctrl + G` | 交给大模型补全当前输入 |
| `Ctrl + T` | 翻译选中的候选 |
| `Ctrl + M` | 切换首字母和全拼 |
| `Ctrl + E` | 修改候选并保存到个人词库 |
| `Esc` | 返回或隐藏到托盘 |

若热键被占用，以窗口底部显示的按键为准。部分应用不提供选区或不接受回填，可直接粘贴原文并复制译文。

## 模型与数据

- 快速候选来自本机的拼音模型和词库。简拼、专有名词及错别字可能造成误判，建议核对再确认。
- 使用云端服务时，补全请求包含当前输入、一条参考候选、手动填写的上文及启用的短期记忆。翻译请求仅发送待译文字和翻译指令。自动补全默认关闭，启用后可能产生多次 API 费用。
- API 密钥使用 Windows 当前用户的 DPAPI 加密。配置和个人词库存放在 `%LOCALAPPDATA%\EEVEE-IME`。词库使用明文，请勿保存敏感信息。
- 本机千问模式通过仅监听本机回环地址的 llama.cpp 服务推理，首次使用时加载模型。短期记忆可在模型设置中关闭或清空。

## 从源码构建

在 Windows x64 上安装 Visual Studio 2022 的 .NET 桌面和 C++ 桌面开发组件、.NET Framework 4.8 和 Python 3.11 x64。在仓库根目录用 PowerShell 运行以下命令。

```powershell
python .\src\prepare.py
.\native\package.ps1
.\outputs\EEVEE-Setup-2.2.1.exe
```

初次构建会下载拼音模型、推理依赖和指定版本的 Windows SDK 组件，缓存位于 `tmp`。脚本只打包指定的 27 个文件，编译后检查安装包。安装使用管理员权限注册 TSF 组件，输入法后台服务在普通用户权限下运行。若只需要独立面板，可用 `src/build.ps1` 构建到 `outputs/EEVEE-IME`。运行已构建的程序无需 Python。

### 可选的本机大模型

系统输入法会在 `%LOCALAPPDATA%\EEVEE-IME\llm` 查找模型和服务程序。把下面生成的整个 `llm` 文件夹放到该位置后，从托盘退出并重新打开 EEVEE。

在仓库根目录运行 `python .\src\prepare_llm.py`。脚本会校验模型和推理引擎压缩包的 SHA-256，并将文件放入 `outputs/EEVEE-IME/llm`。模型约 5 GB，下载及组装时建议预留 11 GB 空间。使用免安装包时，可把整个 `llm` 目录放在可执行文件旁边。重新打开程序，选择「本机千问」。

### 测试

```powershell
.\src\build.ps1 -Check
$env:EEVEE_CHECK_DIR = (Resolve-Path .\tmp\eevee-build).Path
& .\tmp\eevee-build\test\EeveeImeCheck.exe
```

常规测试使用临时词库和模拟 API，不需要真实密钥。已经准备好本机模型时，运行测试前设置 `$env:EEVEE_REAL = '1'` 即可加入真实模型的补全与翻译测试。

### 系统输入法测试

安装后执行下列命令，验证系统注册和两种架构的上屏。在运行 `--live` 时保持桌面空闲。每个测试会短暂打开自己的窗口，在该进程中激活 EEVEE，通过系统按键管理器向内存文档输入测试内容。

```powershell
.\native\build.ps1 -CheckOnly
foreach ($arch in 'x64', 'x86') {
    & ".\tmp\tsf\$arch\Check.exe" --installed
    if ($LASTEXITCODE) { throw "Registration check failed ($arch)" }
    & ".\tmp\tsf\$arch\Check.exe" --live
    if ($LASTEXITCODE) { throw "Input test failed ($arch)" }
}
```

## 相关组件

拼音快选使用 [MSIME 拼音模型](https://huggingface.co/msime/pinyin-ime-keystroke-reranker-25M)、[ONNX Runtime](https://github.com/microsoft/onnxruntime) 和 [pypinyin](https://github.com/mozillazg/python-pinyin)。可选本机推理使用 [Qwen3-8B GGUF](https://huggingface.co/Qwen/Qwen3-8B-GGUF) 和 [llama.cpp](https://github.com/ggml-org/llama.cpp)。发行包及下载脚本保留相应的许可文件、模型元数据与署名。
