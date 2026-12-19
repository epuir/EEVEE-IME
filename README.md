# EEVEE输入法

Windows 上的中文拼音输入与划词翻译助手。输入 `jtwsyqcfm`，就能从候选里选出“今天晚上一起吃饭吗？”。遇到歧义，可以加一句上文，让大语言模型重新推断整句。

[下载 Windows x64 免安装版](https://github.com/epuir/EEVEE-IME/releases/latest) · [使用说明](src/guide.txt) · [从源码构建](#从源码构建)

| 拼音补全 | 划词翻译 |
| --- | --- |
| ![首字母与上文生成中文候选](docs/input.png) | ![中文会议通知译成英文](docs/translation.png) |

截图使用本机 Qwen3-8B。下载包内含拼音快选模型，大语言模型可通过 API 接入或另行下载。

## 快速开始

1. 从 [Releases](https://github.com/epuir/EEVEE-IME/releases) 下载 `EEVEE-IME-v2.0.0-Windows-x64.zip`，完整解压，打开 `EEVEE-IME.exe`。建议使用 Windows 10 或 11 x64 和 .NET Framework 4.8。
2. 选择 OpenAI、DeepSeek 或兼容 Chat Completions 的服务。填入自己的密钥，点击「测试连接」，再点「保存并启用」。也可以先返回输入页，直接使用本地快选。
3. 在要输入的应用里点一下文本框，按 `Ctrl + Alt + J` 唤起输入窗。输入首字母或全拼后，按 `Ctrl + G` 生成整句，用方向键选词，再按空格确认。直接打开主窗口时，确认会复制候选。

EEVEE输入法以独立窗口运行，保留现有系统输入法。回填前请检查目标应用和候选，程序不会替你按发送键。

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

在 Windows x64 上安装 Visual Studio 2022 的 .NET 桌面开发组件、.NET Framework 4.8 和 Python 3.11 x64。在仓库根目录用 PowerShell 运行以下命令。

```powershell
python .\src\prepare.py
.\src\build.ps1
.\outputs\EEVEE-IME\EEVEE-IME.exe
```

首次准备会下载拼音模型与推理依赖。缓存位于 `tmp/eevee-build`，程序位于 `outputs/EEVEE-IME`。运行已构建的程序无需 Python。

### 可选的本机大模型

在仓库根目录运行 `python .\src\prepare_llm.py`。脚本会校验模型和推理引擎压缩包的 SHA-256，并将文件放入 `outputs/EEVEE-IME/llm`。模型约 5 GB，下载及组装时建议预留 11 GB 空间。使用免安装包时，可把整个 `llm` 目录放在可执行文件旁边。重新打开程序，选择「本机千问」。

### 测试

```powershell
.\src\build.ps1 -Check
$env:EEVEE_CHECK_DIR = (Resolve-Path .\tmp\eevee-build).Path
& .\tmp\eevee-build\test\EeveeImeCheck.exe
```

常规测试使用临时词库和模拟 API，不需要真实密钥。已经准备好本机模型时，运行测试前设置 `$env:EEVEE_REAL = '1'` 即可加入真实模型的补全与翻译测试。

## 相关组件

拼音快选使用 [MSIME 拼音模型](https://huggingface.co/msime/pinyin-ime-keystroke-reranker-25M)、[ONNX Runtime](https://github.com/microsoft/onnxruntime) 和 [pypinyin](https://github.com/mozillazg/python-pinyin)。可选本机推理使用 [Qwen3-8B GGUF](https://huggingface.co/Qwen/Qwen3-8B-GGUF) 和 [llama.cpp](https://github.com/ggml-org/llama.cpp)。发行包及下载脚本保留相应的许可文件、模型元数据与署名。
