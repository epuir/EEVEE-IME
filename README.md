<p align="center">
  <picture>
    <source media="(max-width: 720px)" srcset="docs/home/eevee-mobile.png">
    <img src="docs/home/eevee.png" width="100%" alt="EEVEE AI 输入法。在输入框里说出想法，像选词一样选答案。输入「给周末徒步群起个名字」，点选「山野漫游社」就能填入。">
  </picture>
</p>

<p align="center">
  <a href="https://github.com/epuir/EEVEE-IME/releases/download/v2.99.39/EEVEE-Setup-2.99.39.exe"><picture><source media="(max-width: 720px)" srcset="docs/home/windows-mobile.svg"><img src="docs/home/windows.svg" width="32%" alt="下载 Windows 2.99.39 安装包 · x64"></picture></a>
  <a href="https://github.com/epuir/EEVEE-IME/releases/download/macos-v2.99.22/EEVEE-2.99.22-macOS-universal.zip"><picture><source media="(max-width: 720px)" srcset="docs/home/macos-mobile.svg"><img src="docs/home/macos.svg" width="32%" alt="下载 macOS 2.99.22 通用预览版 ZIP"></picture></a>
  <a href="https://github.com/epuir/EEVEE-IME/releases/download/android-v0.71.0-preview/EEVEE-Android-0.71.0-preview.apk"><picture><source media="(max-width: 720px)" srcset="docs/home/android-mobile.svg"><img src="docs/home/android.svg" width="32%" alt="下载 Android 0.71.0-preview 预览版 APK"></picture></a>
</p>

<p align="center">
  <a href="https://github.com/epuir/EEVEE-IME/releases/tag/v2.99.39">Windows 2.99.39</a> · <a href="https://github.com/epuir/EEVEE-IME/releases/tag/macos-v2.99.22">macOS 2.99.22</a> · <a href="https://github.com/epuir/EEVEE-IME/releases/tag/android-v0.71.0-preview">Android 0.71.0-preview</a>
</p>

<!-- android-version-code: 90 -->
<p align="center">
  <a href="#第一次使用">快速上手</a> · <a href="#版本记录">三端更新日志</a> · <a href="docs/guide.md">使用手册</a> · <a href="LICENSE.md">授权协议</a>
</p>

<p align="center">
  非商业使用免费，<strong>商用须经作者书面同意。</strong>
</p>

## 试试连续联想

用拼音打出「明天」，接着点「早上」和「几点」。想换句话说，直接输入下一段拼音就行。Windows、macOS 和 Android 共用内置词库，个人选词记录留在各自设备。

<details>
<summary>调整联想和选词习惯</summary>

| 系统 | 关闭连续联想 | 忘记学到的词 |
| --- | --- | --- |
| Windows | 输入设置 → 输入辅助 → 选词上屏后显示连续联想 | 右键点候选序号，选择「忘记」 |
| macOS | 输入法菜单 → 上屏后连续联想 | 右键点候选序号，选择「忘记这条本机选词」 |
| Android | 伊布小屋 → 伊布键盘 → 打字与手感 → 上屏联想 | 长按学到的候选 |

Windows 需要开启「参考前文」。Mac 需要辅助功能权限来确认输入框和光标位置。忘记选词习惯后，内置词仍然可选。

</details>

## 一句话，两种结果

在 **PowerShell** 输入 `<我想要屏幕下雨>`，你会得到桌面雨幕命令。在**浏览器地址栏**输入同一句话，你会得到[雨景网站](https://www.killyourtime.com/tools/rain-on-glass-effect/)的网址。点选只填入内容，按回车才会执行命令或打开网页。

<p align="center">
  <picture>
    <source media="(prefers-reduced-motion: reduce)" srcset="docs/field-still.webp">
    <img src="docs/field-demo.webp" width="100%" alt="EEVEE AI 输入法。输入「我想要屏幕下雨」，PowerShell 里得到桌面雨幕命令，浏览器地址栏里得到雨景网站。">
  </picture>
</p>

## 第一次使用

**macOS 预览版**　适用于 macOS 13 及以上的 Apple 芯片和 Intel Mac。点击上方 macOS 按钮，完整解压 ZIP 后在解压目录运行 `bash install.sh`，再在键盘设置中添加 EEVEE。预览包未经 Apple 公证。[安装与验证](https://github.com/epuir/EEVEE-IME/blob/macos/macos/README.md#安装)

**Android 预览版**　支持 Android 8.0 及以上的 ARM64 和 x86_64 设备。点击上方 Android 按钮下载 APK，安装后在系统键盘设置中启用伊布输入法。本机调试版与公开预览版签名不同，切换版本前请先备份数据。[使用指南与源码](https://github.com/epuir/EEVEE-IME/blob/android/android/README.md)

### Windows

1. **安装 Windows 版。** 在 Windows 10 / 11 x64 上运行[安装包 2.99.39](https://github.com/epuir/EEVEE-IME/releases/download/v2.99.39/EEVEE-Setup-2.99.39.exe)，阅读并勾选同意授权协议，点击「继续安装」，再确认管理员提示。安装包暂未签名。
2. **试试本地拼音。** 按 <kbd>Win</kbd> + <kbd>空格</kbd> 切到 EEVEE，输入 `woxiangquly`，按空格选「我想去旅游」。全拼、简拼可以混着打，无需登录。
3. **试试 AI 指令。** 登录 Windows 版 Codex，或在「AI 能力」配置 DeepSeek、AIOA、OpenAI API 或兼容服务。输入 `<给周末徒步群起个名字>`，选中喜欢的名字填回原处。想连续选几个，先点「固定」。

<p align="center">
  <a href="docs/mixed.png"><img src="docs/mixed.png" width="48%" alt="全拼和简拼混打，woxiangquly 的首选是我想去旅游"></a>
  <a href="docs/choices.png"><img src="docs/choices.png" width="48%" alt="给徒步群起名，选中山野漫游社时显示推荐理由"></a>
</p>

> [!IMPORTANT]
> 新用户默认开启 Codex 停顿补全和指令附图，输入、相关前文或当前窗口截图可能发送到 OpenAI，并消耗账号额度。可在「AI 能力 → 系统补全与指令」分别关闭。终端文本读取需单独设为「不读取」。[查看发送范围](docs/guide.md#指令截图)

## 换个输入框试试

| 在哪里输入 | 试着输入 | 可能得到的候选 |
| --- | --- | --- |
| 浏览器地址栏 | `<想找本好看的太空科幻小说>` | 豆瓣读书的网址 |
| 豆瓣读书搜索框 | `<想找本好看的太空科幻小说>` | 海伯利安 |
| Steam 商店 | `<搜个能和朋友一起开餐厅的游戏>` | `PlateUp!` |
| Unity 颜色框 | `<想要夏天晚霞那种温柔的橘粉色>` | `#FFAB91` |
| Unity 层级搜索框 | `<我想找场景里的相机>` | `t:Camera` |

<details>
<summary>只填色值、翻到下一页，或把多个网页拼在一起</summary>

**只想填入色值？** 输入 `<推荐几个适合晚霞的橘粉色，给我十六进制色值>`。如果候选里有 `#FFAB91`，单击它就只填入 `#FFAB91`。只有一个答案或需要生成长文时，仍可先预览完整结果。

**想看第 6 个方案？** AI 指令、终端脚本和 Cocos Console 的候选每页最多 5 项。用滚轮或 <kbd>PgDn</kbd> 翻到下一页，按 `1` 选择第 6 项。翻页不会重新请求模型，也不会执行命令。

**想把网址放在一起？** 勾选 2 到 5 个网址，点「拼接原网页」并排浏览。要把资料整理成一篇带引用的文章，点「AI 生成网页」。[查看两种网页工具的区别](docs/guide.md#地址栏与官网记忆)

</details>

<details>
<summary>看图示例 · 在 Excel 里画，在 Blender 里建模</summary>

<p align="center">
  <a href="docs/excel.webp"><img src="docs/excel.webp" width="48%" alt="Excel 像素画预览，用 31 行 30 列彩色方块画出睡着的伊布"></a>
  <a href="docs/blender.webp"><img src="docs/blender.webp" width="48%" alt="在 Blender 里运行生成的 Python 脚本后，立体的伊布坐在圆形底座上"></a>
</p>

- **[Excel / WPS 表格](docs/guide.md#在-excel-和-wps-表格中生成填充与修改)** 选中空白区域的起始单元格，输入 `<帮我生成一个伊布的像素画>`。挑好方案，核对范围后点「写入表格」。也可以生成公式或填充选区。
- **[Blender 文本编辑器](docs/guide.md#ai-判断输入类型与-blender-脚本)** 输入 `<我想要生成一只可爱的伊布>`，预览 Python 建模脚本。检查后点「上屏到 Blender」，再由你在 Blender 里运行。

</details>

## 工作空间

按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>M</kbd>，把任务单、项目代码和配置表放在一起。下次输入 `<之前谁改过夏日庆典的商店入口>`，就能从已授权的资料中找线索。

<p align="center">
  <a href="docs/workspace.png"><img src="docs/workspace.png" width="48%" alt="子任务下分别绑定网页快照、文件和文件夹"></a>
  <a href="docs/task-brief.png"><img src="docs/task-brief.png" width="48%" alt="夏日庆典商店入口的任务概览，列出进展、相关人员和建议行动"></a>
</p>

<details>
<summary>查看项目绑定步骤、外部连接和数据发送范围</summary>

**Windows 版支持只读查询外部任务。** 按 `Ctrl + Alt + M`，在「外部连接」填写自己的 HTTPS MCP 地址和只读令牌。连接配置在本机加密保存，手动查询结果只在本机显示。单独授权并明确提问后，才会向所选模型服务发送匹配项的编号、标题、状态、优先级和日期。识别单聊对象还需要开启指令截图，会发送窗口顶部的裁剪图。查询结果不写入 EEVEE 任务记忆。[查看连接方法和权限说明](docs/guide.md#外部连接)

假设你接手了「夏日庆典」的商店入口。配置已经改了，客户端还缺哪一步？谁参与过上一次改动？

1. **把资料放到同一个子任务下。** 按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>M</kbd> 打开项目资料库，添加代码目录和配置表。在项目下新建或关联子任务，绑定任务单网址。
2. **把长讨论整理成任务概览。** 打开绑定页，点「读取正文和图片」，删去无关文字，勾选需要的图片后保存。选择总结后，可以看到需求、进展、相关人员、待确认事项和建议行动。
3. **回到正在用的软件。** 在资源搜索框输入 `<夏日庆典>`，所选模型可以优先找与商店跳转有关的组件。在联系人搜索框输入 `<之前谁改过夏日庆典的商店入口>`，可以从任务单和同项目的 Git 历史中找人，用简介核对提交日期和记录。

**资料由你授权。** 快照可以只加密保存在本机。选择总结会把正文和勾选的图片发给所选服务。开启项目查询后，在允许的软件中使用 AI 指令时，项目名和子任务名可能发给所选服务用于匹配。首次自动读取子任务资料时会请你确认。历史提交只说明参与过，当前负责人仍需核实。

**想接着上次的对话做？** 在「工作空间」开启默认关闭的[跨软件任务记忆](docs/guide.md#跨软件对话任务)，选择允许的软件。也可以在「AI 能力 → [Codex 联通](docs/guide.md#codex-联通)」手动关联本机 Codex 对话，默认不关联。回传任务摘要前可编辑并确认，内容会进入该对话的后续上下文。

[绑定资料](docs/guide.md#绑定项目文件) · [管理权限](docs/guide.md#项目查询范围与权限) · [保存图文快照](docs/guide.md#保存图文快照) · [查找资源和相关人员](docs/guide.md#查找资源和相关人员)

</details>

## Windows 指令中心

按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>K</kbd> 写下「让桌面飘雪，可以调节雪花的速度和密度」。先选方案，确认后运行。新建标签就能同时准备其他指令。

按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>T</kbd> 管理任务、调整参数或收藏效果。自由编程作品可导出为 Windows EXE 和 Mac 应用，接收方无需安装 EEVEE。[查看导出说明](https://github.com/epuir/EEVEE-IME/blob/windows/docs/windows-scenes.md)

<p align="center">
  <a href="docs/terminal-inline.png"><img src="docs/terminal-inline.png" width="48%" alt="在控制中心实时调整星光的速度、密度和风力"></a>
  <a href="docs/terminal-discussion-inline.png"><img src="docs/terminal-discussion-inline.png" width="48%" alt="在同一个控制中心讨论如何让星星更亮，保持原有速度"></a>
</p>

<details>
<summary>查看运行、修改、收藏和停止任务的方法</summary>

按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>T</kbd> 进入控制中心的任务列表。可以从六个内置示例开始，也可以用自己的话生成任务。

| 你想做什么 | 怎么做 |
| --- | --- |
| 离线试试 | 在「当前」选「窗沿接雨」，预览脚本并确认运行。调高风力，观察雨滴的方向。已有任务时点「使用示例」 |
| 接着改效果 | 在 PowerShell 里输入 `<我想要屏幕下雪>`，核对候选，填入后在终端按回车执行。再输入 `<让刚才的雪在屏幕底部堆起来>`，核对并执行新命令 |
| 留下原版 | 从「当前」「最近」或「收藏」选择任务，点「讨论」提出修改要求。预览满意后点「另存到最近」，再自行运行或收藏新版 |
| 停止效果 | 在「当前」点「关闭任务」或「关闭全部任务」。关闭控制中心后，任务仍在独立后台运行 |

离开讨论后，点「继续讨论」可以找回草稿。发送讨论消息会把选中任务的完整脚本或配置和本轮讨论发给当前模型。请先检查脚本里是否有密钥、路径等敏感内容。

从 2.91.0 起，重启输入法时，独立后台会继续托管任务。升级时，任务后台会等现有任务结束再切换版本。

[示例与讨论](docs/guide.md#终端任务中心) · [生成与检查命令](docs/guide.md#在-cmd-和-powershell-生成命令) · [多智能体协作](docs/guide.md#终端多智能体协作) · [收藏与开机自启](docs/guide.md#让终端任务开机自启)

</details>

## 日常输入与伊布小屋

单击托盘伊布打开控制中心。到「伊布记忆」查看近期任务和个人偏好，在「输入设置」里调整快捷键，或在「外观」里给九套皮肤切换日间和黑夜配色。换肤会保留当前的明暗模式。

<p align="center">
  <a href="docs/skins.png"><img src="docs/skins.png" width="48%" alt="九套皮肤的日间配色"></a>
  <a href="docs/skins-dark.png"><img src="docs/skins-dark.png" width="48%" alt="同一组皮肤切换到黑夜模式"></a>
</p>

<details>
<summary>常用快捷键与模型选择</summary>

| 默认按键 | 用途 |
| --- | --- |
| `Win + 空格` | 在 Windows 中选择输入法 |
| `Ctrl + 空格` | 切换 EEVEE 中文和英文输入 |
| `Shift + 逗号` / `Shift + 句号` | 输入 `<` 开始指令，输入 `>` 提交 |
| `Ctrl + ,` | 候选框显示时打开「AI 能力」 |
| `Ctrl + G` | 手动补全 |
| `Ctrl + Alt + J` | 打开独立输入面板 |
| `Ctrl + Alt + M` | 打开工作空间 |
| `Ctrl + Alt + T` | 打开终端任务中心 |

本地拼音快选随安装包提供。在「AI 能力」选择 Codex、DeepSeek、OpenAI API 或兼容服务，点「保存并启用」。手动补全、停顿补全、指令草稿补全和纯文字 `<指令>` 都使用你保存的模型。使用 API 时，系统停顿补全需单独开启，可能产生费用。「Codex 联通」和 Codex 推理档位仅在选择 Codex 时可用。

[系统输入法快捷键](docs/guide.md#系统输入法快捷键) · [模型与数据](docs/guide.md#模型与数据) · [伊布记忆](docs/memory.png)

</details>

## 版本记录

| 系统 | 本轮更新 | 详细记录 |
| --- | --- | --- |
| Windows | 指令中心多标签、跨平台导出、学习中心与聊天脱敏 | [Windows 更新日志](https://github.com/epuir/EEVEE-IME/blob/windows/CHANGELOG.md) |
| macOS | 自由绘图与跨平台导出、表情包、聊天脱敏与自动查证、控制中心和 WPS 增强 | [macOS 更新日志](https://github.com/epuir/EEVEE-IME/blob/macos/macos/CHANGELOG.md) |
| Android | 本机词库、离线听写、网页中心、桌面特效和独立 APK 导出 | [Android 更新日志](https://github.com/epuir/EEVEE-IME/blob/android/android/CHANGELOG.md) |

[全部发行版与 SHA-256 校验文件](https://github.com/epuir/EEVEE-IME/releases)

从 [Windows 2.99.10](https://github.com/epuir/EEVEE-IME/releases/tag/v2.99.10) 起，首次安装、升级和重装都需要勾选同意授权协议。取消不会更改已有安装。

<details>
<summary>展开 2.95.2 至 2.99.9 的功能与更新记录</summary>

**Windows 2.99.9 更新**　系统 AI 指令的多选项卡片可以「固定」。首次填入后保留列表和页码，能在原输入框打字、移动光标，再单击其他候选继续填入。

**2.99.8 源码版**　[网站管理器](docs/guide.md#网站管理器)转发时可以选 PDF。AI 生成页可离线排版成 A4 文档，拼接页可以导出公开正文摘录或网址清单，原 HTML 仍会保留。

**2.99.7 源码版**　控制中心和托盘菜单新增[网站管理器](docs/guide.md#网站管理器)。可以收藏网址、查看最近用过的网页、重新打开拼接分栏，或复制链接和 HTML 文件去聊天里转发。

**2.99.6 源码版**　已开启外部连接查询和指令截图时，在钉钉等单聊窗口用 AI 指令问「他现在还有什么任务」，EEVEE 会先发送窗口顶部截图识别对方，再查询未完成的需求和 Bug。群聊或无法确认姓名时会请你补充姓名。

**2.99.5 源码版**　可在「工作空间 → 外部连接」为当前 AI 服务开启按需查询。直接问「我目前有哪些需求和 Bug」或「查一下张三的 Bug」，就能在聊天中查看未完成清单和摘要。默认关闭。

**2.99.4 源码版**　「工作空间 → 外部连接」支持自动识别需求、Bug 和迭代的只读查询工具。测试连接后直接保存，同一个连接就能切换查询类型。

**2.99.3 源码版**　DeepSeek Pro 指令和聊天支持最高思考（Max），可在「AI 能力 → 系统补全与指令」调整。所有模型新生成的桌面特效默认透明背景，生成启动命令前会检查窗口显示、背景和倒计时逻辑。

修复了终端指令在生成前被误报为格式无效的问题。生成期间可切换窗口。失败原因保留在原指令框，更新会等本次指令处理完毕。所有模型均支持在终端指令框生成多个特效脚本。单击选项填入对应的启动命令，按回车运行。缺少必要参数时在原框追问。生成网页时优先读取勾选的公开网页，单篇读取失败就改用已有检索摘要或跳过该篇。终端候选逐条校验，自动补名、去重并尝试修复，保留可用方案。AI 指令采集完原窗口内容后，切换窗口仍会继续生成和补充选项。Codex、DeepSeek、OpenAI API 和兼容 API 都能用于聊天、指令、任务整理和项目查询。用 API 时，在「AI 能力」勾选「允许当前模型使用任务、项目及应用上下文」，点击「保存并启用」，再为需要的功能授权。各服务的工作空间按接口分开保存。

四种服务都支持[地址栏网址查证](docs/guide.md#地址栏与官网记忆)。在浏览器地址栏输入 `<找几个新疆旅游攻略网页>`，单击一项只填入该网址。核对域名后，在浏览器里按回车才会访问。

Codex 使用内置网页搜索。选择其他服务时，所选模型先提取公开关键词，EEVEE 用必应检索，再由同一模型筛选结果，通常调用模型两次。地址栏指令不附截图。API 的网址查证和网页摘要依据公开搜索索引，不能保证页面仍在线或已读取全文。

四种服务都支持[单击候选填入](docs/guide.md#尖括号-ai-指令)。普通指令有多种合适答案时，单击喜欢的一项即可填回原输入框，标签和说明不会写入。

文字补全和纯文字指令使用已保存的模型。各服务的[指令自动截图](docs/guide.md#指令截图)分别设置。DeepSeek 处理自动截图和手动图片附件时，由 Flash 识图、Pro 回答，分别计费。OpenAI API 和兼容服务需要所选模型支持图片。

**2.95.2 更新**　小游戏或内嵌网页里只打出字母？点「兼容输入」或按 `Ctrl + Alt + J`，在面板里用拼音或 AI 指令选词，确认后填回原框。AI 指令的聊天回复格式异常时，EEVEE 会先在本机修复，仍无法显示时再请 Codex 重答一次。

</details>

## 从源码构建

默认分支 `main` 用于项目首页和版本汇总。开发和构建请选择对应平台的分支。

- **Windows**　[源码](https://github.com/epuir/EEVEE-IME/tree/windows) · [构建与测试](docs/guide.md#从源码构建) · [相关组件](docs/guide.md#相关组件)
- **macOS**　[源码](https://github.com/epuir/EEVEE-IME/tree/macos) · [Apple 芯片和 Intel Mac 安装指南](https://github.com/epuir/EEVEE-IME/blob/macos/macos/README.md) · [预览版构建记录](https://github.com/epuir/EEVEE-IME/actions?query=branch%3Amacos)
- **Android**　[源码](https://github.com/epuir/EEVEE-IME/tree/android) · [伊布小屋、键盘和终端任务](https://github.com/epuir/EEVEE-IME/blob/android/android/README.md) · [从源码构建 APK](https://github.com/epuir/EEVEE-IME/blob/android/android/README.md#从源码构建)

在 Windows x64 上准备 Visual Studio 2022 的 .NET 和 C++ 桌面开发组件、.NET Framework 4.8 和 Python 3.11 x64。首次构建会下载拼音模型和依赖。

[全部发行版](https://github.com/epuir/EEVEE-IME/releases) · [反馈使用场景](https://github.com/epuir/EEVEE-IME/issues/new?template=field.yml)　反馈会公开，请使用虚构数据。

## 授权协议

**非商业用途可免费使用、学习和修改。商用必须事先取得作者 [epuir](https://github.com/epuir) 的书面同意。**

个人使用 EEVEE 办公、编程或创作并获得收入，无需另行授权。销售、商业集成和企业统一部署须先获授权。欢迎分享官方下载链接。公开分发安装包或独立发布修改版也须事先取得书面同意。[查看完整授权协议](LICENSE.md)
