# EEVEE 离线拼音

在仓库根目录运行以下命令。构建只需要 Python 3.9+ 标准库和 C++17 编译器。

```sh
build="$(mktemp -d)"
python3 portable/pinyin/prepare.py "$build/pinyin"
c++ -std=c++17 -O2 portable/pinyin/Engine.cpp portable/pinyin/Tests.cpp -o "$build/test"
"$build/test" "$build/pinyin"
```

应用编译时只加入 `Engine.cpp`。分发时将生成的 `pinyin` 目录连同其中的 `licenses` 放入资源目录，运行时无需 Python。用 UTF-8 路径调用 `Engine::load`，返回 `true` 后即可查询。加载失败时保留已加载的词库。

`lookup` 支持全拼、首字母、混拼、多词连写、撇号分音节和末音节前缀，接受最多 128 字节。默认返回最多 60 条去重后的可直接上屏文本，可用第二个参数指定所需数量。候选按快捷短语、词频、拼写完整度排序。词频来自静态词库，无需下载模型。

## 数据维护

`prepare.py` 读取仓库中的 `src/words.tsv.gz`、`src/everyday.txt`、`src/phrases.tsv` 和本目录中的两份读音表。读音表以 `readings.tsv` 中的首个读音作为默认值，用 `pronunciations.tsv` 标明多音词例外。

Windows、Android 和 macOS 在各自分支使用同一份聊天词表。新增日常短语时编辑 `typing/words.txt`，同音词按出现顺序排列。新增连续联想时编辑 `typing/next.txt`，每行首词为前文，后面依次列出希望出现的候选。两份词表都用空格分隔，行首的 `#` 表示注释。只同步公共词条，个人选词和联想记录留在各自设备。

`chat_lexicon.py` 在准备词典时合并公共词条、解析多音词，并用高频词拆分长短语，补充可连续选择的后续词。生成结果用 UTF-8 编码，无 BOM，列之间用制表符分隔。

- `dictionary.tsv` 供 C++ 拼音引擎加载，含读音、权重、词条和快捷短语。
- `chat.tsv` 供 Android 的键盘使用，保留纠错索引及 `@` 快捷短语、`+` 同音词、`>` 联想、`=` 反向读音。
- `SharedChat.tsv` 供桌面端加载。`W` 行依次为标记、优先词条、空格分隔的拼音。`R` 行格式相同，补充仅用于联想和前文排序的词条读音。`N` 行依次为标记、前文和一个或多个后续候选。只需桌面索引时可运行 `python -B portable/pinyin/prepare.py --shared-only tmp/pinyin`。Windows 构建已自动生成并嵌入此资源。

三端独立检出时，将变更的源文件同步至各系统分支的相同路径。下面的检查在临时目录重新生成三份词典，验证读音、顺序、联想词、词条覆盖和文件一致性。省略两个路径时只检查当前分支。

```sh
python -B portable/pinyin/check_shared.py ../EEVEE-IME-android ../EEVEE-IME-macos
```

仅在维护读音源数据时，使用已按 Windows 构建流程生成的 `outputs/EEVEE-IME/model/keys.tsv`、原始许可文件和 pypinyin 0.55.0，在仓库根目录运行 `python -B portable/pinyin/refresh_sources.py`，检查生成的两份读音表及许可文件。来源和修改记录见 [SOURCES.txt](licenses/SOURCES.txt)。
