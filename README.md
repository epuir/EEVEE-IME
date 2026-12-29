<h1 align="center">EEVEE 输入法 · Windows 开发分支</h1>

<p align="center">上个时代的输入法，把读音变成文字。<br><strong>AI 时代的输入法，把你的意图变成可以直接填入的内容。</strong></p>

> **非商业用途可免费使用、学习和修改。商用必须事先取得作者 [epuir](https://github.com/epuir) 的书面同意。**
>
> 个人用 EEVEE 办公、编程或创作并获得收入，无需另行授权。销售、商业集成和企业统一部署须先获授权。欢迎分享官方下载链接，公开分发安装包或独立发布修改版也须事先取得书面同意。[查看完整授权协议](LICENSE.md)

**Windows**　[使用手册](docs/guide.md) · [从源码构建](docs/guide.md#从源码构建) · [控制中心与 AI 服务](src/) · [系统输入组件与安装程序](native/)

## 选择系统

| 系统 | 源码分支 | 安装与使用 |
| --- | --- | --- |
| Windows | [windows](https://github.com/epuir/EEVEE-IME/tree/windows) | [下载安装包 2.99.10](https://github.com/epuir/EEVEE-IME/releases/download/v2.99.10/EEVEE-Setup-2.99.10.exe) · [更新说明与校验值](https://github.com/epuir/EEVEE-IME/releases/tag/v2.99.10) · [使用手册](https://github.com/epuir/EEVEE-IME/blob/windows/docs/guide.md) |
| macOS | [macos](https://github.com/epuir/EEVEE-IME/tree/macos) | [Apple 芯片和 Intel Mac 安装指南](https://github.com/epuir/EEVEE-IME/blob/macos/macos/README.md) · [预览版构建记录](https://github.com/epuir/EEVEE-IME/actions?query=branch%3Amacos) |
| Android | [android](https://github.com/epuir/EEVEE-IME/tree/android) | [伊布小屋、键盘和终端任务](https://github.com/epuir/EEVEE-IME/blob/android/android/README.md) · [从源码构建 APK](https://github.com/epuir/EEVEE-IME/blob/android/android/README.md#从源码构建) |

默认分支 `main` 用于项目首页和版本汇总。查看最新代码或参与开发，请选择对应系统的分支。

## Windows 功能与演示

<p align="center">
  <picture>
    <source media="(prefers-reduced-motion: reduce)" srcset="docs/field-still.webp">
    <img src="docs/field-demo.webp" width="100%" alt="EEVEE AI 输入法。输入「我想要屏幕下雨」，PowerShell 里得到桌面雨幕命令，浏览器地址栏里得到雨景网站。">
  </picture>
</p>

同一句 `<我想要屏幕下雨>`，在 **PowerShell** 里可以得到桌面雨幕命令，在**浏览器地址栏**里可以得到[雨景网站](https://www.killyourtime.com/tools/rain-on-glass-effect/)的网址。EEVEE 会参考当前应用、输入框用途和你允许使用的资料。先看候选，再决定填哪一个。

**Windows 2.99.10 更新**　首次安装、升级和重装时都可以离线阅读[完整授权协议](LICENSE.md)。勾选同意后才能继续安装，取消不会更改已有安装。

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

[第一次使用](#第一次使用) · [不同输入框](#换个输入框试试) · [工作空间](#工作空间) · [终端任务中心](#终端任务中心) · [九套皮肤](#日常输入与伊布小屋) · [从源码构建](#从源码构建)

## 第一次使用

1. **切换输入法。** 在 Windows 10 / 11 x64 上运行安装包，阅读并勾选同意授权协议，点击「继续安装」，再确认管理员提示。安装包暂未签名。按 <kbd>Win</kbd> + <kbd>空格</kbd> 选择「EEVEE输入法」。
2. **先试拼音。** 全拼、简拼可以混着打。输入 `woxiangquly`，用空格选「我想去旅游」。本地候选无需登录。按 <kbd>Ctrl</kbd> + <kbd>空格</kbd> 切换中英文。
3. **再试 AI 指令。** 在 Windows 版 Codex 登录 ChatGPT，点进一个空白文本框。按 <kbd>Shift</kbd> + <kbd>逗号</kbd> 输入 `<`，写下「给周末徒步群起个名字」，再按 <kbd>Shift</kbd> + <kbd>句号</kbd> 输入 `>`。单击喜欢的名字即可填入，也可以用方向键看简介，按回车确认。

<p align="center">
  <a href="docs/mixed.png"><img src="docs/mixed.png" width="48%" alt="全拼和简拼混打，woxiangquly 的首选是我想去旅游"></a>
  <a href="docs/choices.png"><img src="docs/choices.png" width="48%" alt="给徒步群起名，选中山野漫游社时显示推荐理由"></a>
</p>

> [!IMPORTANT]
> 全新安装默认启用 Codex 停顿补全和指令附图，会消耗账号额度。打字停顿时，输入和相关前文可能发给 OpenAI。提交指令时还可能附上当前应用的整窗截图。可在「AI 能力 → 系统补全与指令」分别关闭这两项。终端文本读取需单独设为「不读取」。[查看发送范围](docs/guide.md#指令截图)

## 换个输入框试试

试着把同一个问题放进两个地方。实际候选会随输入框、上下文和模型变化。

| 光标放在哪 | 你输入 | 候选示例 |
| --- | --- | --- |
| 浏览器地址栏 | `<想找本好看的太空科幻小说>` | 豆瓣读书的网址 |
| 豆瓣读书搜索框 | `<想找本好看的太空科幻小说>` | 书名「海伯利安」 |
| Steam 商店搜索框 | `<搜个能和朋友一起开餐厅的游戏>` | 游戏名 `PlateUp!` |
| Unity 颜色框 | `<想要夏天晚霞那种温柔的橘粉色>` | 色值 `#FFAB91` |
| Unity 层级搜索框 | `<我想找场景里的相机>` | 搜索条件 `t:Camera` |

**只想填入色值？** 输入 `<推荐几个适合晚霞的橘粉色，给我十六进制色值>`。如果候选里有 `#FFAB91`，单击它就只填入 `#FFAB91`。只有一个答案或需要生成长文时，仍可先预览完整结果。

**想看第 6 个方案？** AI 指令、终端脚本和 Cocos Console 的候选每页最多 5 项。用滚轮或 <kbd>PgDn</kbd> 翻到下一页，按 `1` 选择第 6 项。翻页不会重新请求模型，也不会执行命令。

**想把网址放在一起？** 勾选 2 到 5 个网址，点「拼接原网页」并排浏览。要把资料整理成一篇带引用的文章，点「AI 生成网页」。[查看两种网页工具的区别](docs/guide.md#地址栏与官网记忆)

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

**Windows 版支持只读查询外部任务。** 按 `Ctrl + Alt + M`，在「外部连接」填写自己的 HTTPS MCP 地址和只读令牌。连接配置在本机加密保存，手动查询结果只在本机显示。单独授权并明确提问后，才会向所选模型服务发送匹配项的编号、标题、状态、优先级和日期。识别单聊对象还需要开启指令截图，会发送窗口顶部的裁剪图。查询结果不写入 EEVEE 任务记忆。[查看连接方法和权限说明](docs/guide.md#外部连接)

假设你接手了「夏日庆典」的商店入口。配置已经改了，客户端还缺哪一步？谁参与过上一次改动？

1. **把资料放到同一个子任务下。** 按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>M</kbd> 打开项目资料库，添加代码目录和配置表。在项目下新建或关联子任务，绑定任务单网址。
2. **把长讨论整理成任务概览。** 打开绑定页，点「读取正文和图片」，删去无关文字，勾选需要的图片后保存。选择总结后，可以看到需求、进展、相关人员、待确认事项和建议行动。
3. **回到正在用的软件。** 在资源搜索框输入 `<夏日庆典>`，所选模型可以优先找与商店跳转有关的组件。在联系人搜索框输入 `<之前谁改过夏日庆典的商店入口>`，可以从任务单和同项目的 Git 历史中找人，用简介核对提交日期和记录。

<p align="center">
  <a href="docs/workspace.png"><img src="docs/workspace.png" width="48%" alt="子任务下分别绑定网页快照、文件和文件夹"></a>
  <a href="docs/task-brief.png"><img src="docs/task-brief.png" width="48%" alt="夏日庆典商店入口的任务概览，列出进展、相关人员和建议行动"></a>
</p>

**资料由你授权。** 快照可以只加密保存在本机。选择总结会把正文和勾选的图片发给所选服务。开启项目查询后，在允许的软件中使用 AI 指令时，项目名和子任务名可能发给所选服务 用于匹配。首次自动读取子任务资料时会请你确认。历史提交只说明参与过，当前负责人仍需核实。

**想接着上次的对话做？** 在「工作空间」开启默认关闭的[跨软件任务记忆](docs/guide.md#跨软件对话任务)，选择允许的软件。也可以在「AI 能力 → [Codex 联通](docs/guide.md#codex-联通)」手动关联本机 Codex 对话，默认不关联。回传任务摘要前可编辑并确认，内容会进入该对话的后续上下文。

[绑定资料](docs/guide.md#绑定项目文件) · [管理权限](docs/guide.md#项目查询范围与权限) · [保存图文快照](docs/guide.md#保存图文快照) · [查找资源和相关人员](docs/guide.md#查找资源和相关人员)

## 终端任务中心

按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>T</kbd> 进入控制中心的任务列表。可以从六个内置示例开始，也可以用自己的话生成任务。

| 你想做什么 | 怎么做 |
| --- | --- |
| 离线试试 | 在「当前」选「窗沿接雨」，预览脚本并确认运行。调高风力，观察雨滴的方向。已有任务时点「使用示例」 |
| 接着改效果 | 在 PowerShell 里输入 `<我想要屏幕下雪>`，核对候选，填入后在终端按回车执行。再输入 `<让刚才的雪在屏幕底部堆起来>`，核对并执行新命令 |
| 留下原版 | 从「当前」「最近」或「收藏」选择任务，点「讨论」提出修改要求。预览满意后点「另存到最近」，再自行运行或收藏新版 |
| 停止效果 | 在「当前」点「关闭任务」或「关闭全部任务」。关闭控制中心后，任务仍在独立后台运行 |

<p align="center">
  <a href="docs/terminal-inline.png"><img src="docs/terminal-inline.png" width="48%" alt="在控制中心实时调整星光的速度、密度和风力"></a>
  <a href="docs/terminal-discussion-inline.png"><img src="docs/terminal-discussion-inline.png" width="48%" alt="在同一个控制中心讨论如何让星星更亮，保持原有速度"></a>
</p>

离开讨论后，点「继续讨论」可以找回草稿。发送讨论消息会把选中任务的完整脚本或配置和本轮讨论发给当前模型。请先检查脚本里是否有密钥、路径等敏感内容。

从 2.91.0 起，重启输入法时，独立后台会继续托管任务。升级时，任务后台会等现有任务结束再切换版本。

[六个桌面示例](docs/guide.md#桌面特效示例) · [讨论和另存](docs/guide.md#讨论和另存新版) · [命令检查与修复](docs/guide.md#在-cmd-和-powershell-生成命令) · [多智能体协作](docs/guide.md#终端多智能体协作) · [收藏与开机自启](docs/guide.md#让终端任务开机自启)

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

## 从源码构建

在 Windows x64 上准备 Visual Studio 2022 的 .NET 和 C++ 桌面开发组件、.NET Framework 4.8 和 Python 3.11 x64。首次构建会下载拼音模型和依赖。

[构建与测试步骤](docs/guide.md#从源码构建) · [相关组件](docs/guide.md#相关组件) · [全部发行版](https://github.com/epuir/EEVEE-IME/releases)

**[下一个输入框，你来选](https://github.com/epuir/EEVEE-IME/issues/new?template=field.yml)**　告诉我们你用的软件、光标所在的位置，以及你想说的那句话。反馈会公开，请用虚构数据。
