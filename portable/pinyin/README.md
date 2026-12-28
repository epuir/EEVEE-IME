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

`prepare.py` 读取仓库中的 `src/words.tsv.gz`、`src/everyday.txt`、`src/phrases.tsv` 和本目录中的两份读音表。修改常用短语后重新运行它即可。读音表以 `readings.tsv` 中的首个读音作为默认值，用 `pronunciations.tsv` 标明多音词例外。

仅在维护读音源数据时，使用已按 Windows 构建流程生成的 `outputs/EEVEE-IME/model/keys.tsv`、原始许可文件和 pypinyin 0.55.0，在仓库根目录运行 `python -B portable/pinyin/refresh_sources.py`，检查生成的两份读音表及许可文件。来源和修改记录见 [SOURCES.txt](licenses/SOURCES.txt)。
