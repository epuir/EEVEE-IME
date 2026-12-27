<p align="center">
  <picture>
    <source media="(prefers-reduced-motion: reduce)" srcset="docs/field-still.webp">
    <img src="docs/field-demo.webp" width="100%" alt="EEVEE AI 输入法。输入「我想要屏幕下雨」，PowerShell 里得到桌面雨幕命令，浏览器地址栏里得到雨景网站。">
  </picture>
</p>

<p align="center">
  <strong><a href="https://github.com/epuir/EEVEE-IME/releases/download/v2.83.25/EEVEE-Setup-2.83.25.exe">↓ 下载 Windows 安装包 · 2.83.25</a></strong>
  &nbsp; · &nbsp; <a href="https://github.com/epuir/EEVEE-IME/releases/tag/v2.83.25">更新说明与校验值</a>
  &nbsp; · &nbsp; <a href="docs/guide.md">使用手册</a>
  &nbsp; · &nbsp; <a href="#从源码构建">从源码构建</a>
</p>

**先选输入框，再说你想做什么。** EEVEE 是一款为 Windows 设计的下一代 AI 输入法。它会结合当前应用、输入框的用途和你允许使用的上下文，预测这里该填什么。

试试在两个地方输入同一句 `<我想要屏幕下雨>`。

- **在 PowerShell 里**，你会看到一条桌面雨幕命令。检查预览，确认填入，再在终端按回车，雨就落在桌面上。
- **在浏览器地址栏里**，你会看到几个雨景网站。选好网址再打开，就能隔着玻璃看雨。动图右侧来自 [Rain on Glass](https://www.killyourtime.com/tools/rain-on-glass-effect/)。

## 第一次使用

1. 在 **Windows 10 / 11 x64** 上运行安装包，确认管理员提示。安装包暂未签名。按 <kbd>Win</kbd> + <kbd>空格</kbd> 选择「EEVEE输入法」。
2. **离线体验**。按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>T</kbd> 打开终端任务中心。内置六个示例，预览脚本后确认运行，无需登录。
3. **自己写指令**。先在 Windows 版 Codex 登录 ChatGPT。点进目标输入框，按 <kbd>Shift</kbd> + <kbd>,</kbd> 输入 `<`，打出想法，再按 <kbd>Shift</kbd> + <kbd>.</kbd> 输入 `>` 开始生成。有多个答案时用 ↑ ↓ 切换，按回车确认，或按 `0` 补充要求。

> [!IMPORTANT]
> 全新安装默认启用 Codex 停顿补全和指令附图，会消耗账号额度。普通输入停顿时可能向 OpenAI 发送输入和相关前文，不会自动截图。提交 AI 指令时可能附上当前应用的完整窗口截图，已识别的浏览器地址栏只发文字。可在「AI 能力 → 系统补全与指令」分别关闭，也可从指令框右上角的「设置」进入。[查看数据使用说明](docs/guide.md#指令截图)

## 终端任务中心

按 **Ctrl + Alt + T**，或从首页、侧栏、输入面板和托盘进入控制中心的任务列表。在任务详情里点 **讨论** 即可提出修改要求，返回列表后点 **继续讨论** 可以找回草稿。

从 2.91.0 起，终端任务由独立后台运行。重启或升级输入法时，正在运行的任务和调节值会保留。退出输入法后，若仍有任务运行，点托盘里的任务中心图标可以重新打开 EEVEE 并进入该页。任务后台有更新时会等任务全部结束后再切换。

**让雨落在窗沿上。** 在「当前」里点 **窗沿接雨**，预览脚本后点「运行」并确认。拖动「风力」，看看雨滴往哪边飘。再调高「积水厚度」，看看窗沿能接住多少水。已有任务时，点「使用示例」就能找到它。

<p align="center">
  <a href="docs/terminal-examples-inline.png"><img src="docs/terminal-examples-inline.png" width="48%" alt="六个内置示例，窗沿接雨、鼠标光影、彩虹粒子、像素滤镜、猩猩双人舞和鼠标扫雪"></a>
  <a href="docs/terminal-inline.png"><img src="docs/terminal-inline.png" width="48%" alt="控制中心里的星光任务，可调整速度、密度、风力和颜色"></a>
</p>

**想改一版？** 在「当前」「最近」或「收藏」里选中任务，点 **讨论**。发送时只带这项任务的完整脚本或配置和本轮讨论。预览满意后点 **另存到最近**，再自行运行或收藏，原版继续保留。

**想换成雪？** 在 PowerShell 或 CMD 里用 Codex 依次试下面三句。每次都先检查命令，确认填入并在终端按回车，看到效果后再发下一句。

| 输入 | 观察桌面 |
| --- | --- |
| `<我想要屏幕下雪>` | 雪花飘过正在用的窗口 |
| `<让刚才的雪在屏幕底部堆起来>` | 雪落到底部，慢慢积成一层 |
| `<把风调大一点，让雪往右飘>` | 飘落的雪花开始向右倾斜 |

**想每天都看到它？** 点 ☆ 收藏当前效果。下次在「收藏」里就能直接运行，也可以勾选「开机自启」。每项默认关闭，开启后会在登录 Windows 时自动执行原命令，请只给信任的任务开启。

要停下效果，在「当前」选中它，点 **关闭任务**。关闭控制中心后，效果会继续运行。

[六个桌面特效](docs/guide.md#桌面特效示例) · [生成命令与修复报错](docs/guide.md#在-cmd-和-powershell-生成命令) · [多智能体协作](docs/guide.md#终端多智能体协作) · [收藏与开机自启](docs/guide.md#让终端任务开机自启)

## 换个输入框试试

**[下一个输入框，你来选](https://github.com/epuir/EEVEE-IME/issues/new?template=field.yml)**　告诉我软件名、光标放在哪儿，以及你会说的那句话。没安装也可以提。反馈会公开，请用虚构数据。

只记得游戏的玩法，或者只知道想要什么感觉，也可以直接说。下面是演示中的结果，实际候选会随输入框、上下文和模型变化。

| 光标放在哪 | 输入 | 得到什么 |
| --- | --- | --- |
| Edge 地址栏 | `<想找本好看的太空科幻小说>` | 豆瓣读书的网址 |
| 豆瓣读书搜索框 | `<想找本好看的太空科幻小说>` | 可直接搜索的书名「海伯利安」 |
| Steam 商店搜索框 | `<搜个能和朋友一起开餐厅的游戏>` | 游戏名 `PlateUp!`（速速上菜！） |
| Unity 颜色框 | `<想要夏天晚霞那种温柔的橘粉色>` | 色值 `#FFAB91` |
| Unity 层级搜索框 | `<我想找场景里的相机>` | 搜索条件 `t:Camera` |
| Unity 相机视野角度 | `<我想让镜头看得更广一点>` | 建议值 `75`，原来是 60° |

### 地址栏里的两种网页工具

想同时看几种雨景，勾选 2 到 5 个网址，点 **拼接原网页**，就能在同一个窗口里并排操作各个网站。拼接在本机完成，无需调用 AI。

想研究雨滴效果怎么做，选好参考网址，点 **AI 生成网页**。Codex 会核对资料，整理成一张带来源的本地网页。点击引用编号就能回到原文。[查看网页工具用法](docs/guide.md#地址栏与官网记忆)

### 在 Excel 里画，在 Blender 里建模

<p align="center">
  <a href="docs/excel.webp"><img src="docs/excel.webp" width="48%" alt="Excel 像素画预览，用 31 行 30 列彩色方块画出睡着的伊布"></a>
  <a href="docs/blender.webp"><img src="docs/blender.webp" width="48%" alt="在 Blender 里运行生成的 Python 脚本后，立体的伊布坐在圆形底座上"></a>
</p>

- **[Excel / WPS 表格](docs/guide.md#在-excel-和-wps-表格中生成填充与修改)** 选中空白区域的起始单元格，输入 `<帮我生成一个伊布的像素画>`。挑好方案，核对范围后点「写入表格」。也可以生成公式或填充选区。
- **[Blender 文本编辑器](docs/guide.md#ai-判断输入类型与-blender-脚本)** 输入 `<我想要生成一只可爱的伊布>`，预览 Python 建模脚本。检查后点「上屏到 Blender」，再由你在 Blender 里运行。

## 日常输入与伊布小屋

全拼、简拼可以混着打。试试 `woxiangquly`，按空格选「我想去旅游」。默认按 <kbd>Ctrl</kbd> + <kbd>空格</kbd> 切换中英文，单按 Shift 不切换。按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>J</kbd> 打开独立输入面板。这两个组合都可以在「输入设置 → 快捷键」里查看和调整。

<details>
<summary>查看拼音和 AI 候选</summary>

<p align="center">
  <img src="docs/mixed.png" width="48%" alt="混拼输入 woxiangquly，首选为我想去旅游">
  <img src="docs/choices.png" width="48%" alt="同一条指令提供三个徒步群名，选中山野漫游社后显示简介">
</p>

</details>

<details>
<summary>跨软件接着做同一件事，管理记忆和外观</summary>

在 **AI 能力 → [Codex 联通](docs/guide.md#codex-联通)** 里，为 EEVEE 任务手动选择本机 Codex 对话。默认不关联。提交 AI 指令时可按需参考近期问答，也可以预览、编辑并确认将任务摘要写回指定对话。原有项目资料库独立保留。

2.95.0 源码支持独立[项目资料库](docs/guide.md#绑定项目文件)。按 Ctrl + Alt + M，在同一页查看所有项目、绑定资料和子任务，直接新建或关联已有任务。每个子任务可单独绑定文件、文件夹和网站。在内置浏览器里预览正文、勾选图片，确认后生成本机加密快照。

首次保存时，可选择仅存本机、只总结这次，或为该项目下的子任务开启自动总结。总结会把正文和勾选的图片发给 OpenAI。打开「任务概览」就能看到需求、进展、相关人员、待确认事项和建议行动。摘要加密保存在本机，再次打开不消耗额度。

AI 指令、终端脚本和 Cocos Console 的候选都支持翻页，每页显示 5 项。Codex 根据需求决定给几个方案，也可以指定数量。用滚轮、PgUp / PgDn 或翻页按钮浏览，数字键选择本页对应项。翻页不会重新调用模型或执行脚本。

AI 指令可以自动匹配子任务，首次读取需确认，可随时撤销授权。在资源搜索框只说活动名时，Codex 可根据匹配子任务的目标和进展，把最可能要改的组件排在前面，简介说明理由。明确指定页面时按指定对象查找。查找相关人员时，除了任务单上的参与者，还可追溯同项目的 Git 历史。未确认中文名的作者显示 Git 账号，简介可核对提交日期和提交号。即使没有固定任务，也能在允许的软件中查询代码、配表和 Git 记录，或明确要求对比多个项目。可在「工作空间」单独关闭项目查询。

单击托盘伊布打开「伊布小屋」。在「工作空间」开启[跨软件任务记忆](docs/guide.md#跨软件对话任务)，选择允许的软件。这个功能默认关闭。

例如，在 VS Code 查过活动入口，又在 Excel 核对了奖励表。切到钉钉，输入 `<帮我跟测试说一下>`，伊布可以参考同一任务的近期记录，给出一条可编辑的消息。

> 麻烦重点验证一下活动入口、奖励配置和领取流程。

短期记录保留 30 分钟，可以在「伊布记忆」逐条查看、纠正或删除。在「外观」里挑选[九套伊布皮肤](docs/guide.md#切换皮肤)，每套都有日间和黑夜配色。开启「黑夜模式」后，换肤也会保留深色显示。

<p align="center">
  <a href="docs/control-center.png"><img src="docs/control-center.png" width="48%" alt="伊布小屋的最近任务和应用"></a>
  <a href="docs/memory.png"><img src="docs/memory.png" width="48%" alt="伊布记忆中的近期任务和偏好"></a>
</p>

[AI 对话](docs/chat.png) · [工作空间](docs/workspace.png) · [绑定项目文件](docs/guide.md#绑定项目文件) · [长消息和代码附件](docs/guide.md#长消息和代码附件)

</details>

<details>
<summary>离线输入、模型选择与数据使用</summary>

- **本地快选**随安装包提供，离线可用。候选框里按 <kbd>Ctrl</kbd> + <kbd>,</kbd> 打开「AI 能力」。关闭停顿补全后，仍可用 <kbd>Ctrl</kbd> + <kbd>G</kbd> 手动补全。
- **Codex** 支持补全、指令和独立聊天。开启任务整理或绑定项目后，相关选词、指令、文件片段和 Git 记录可能发给 OpenAI。[查看使用范围](docs/guide.md#跨软件对话任务)
- **其他模型**可选 OpenAI API、DeepSeek 和兼容服务做文字补全。尖括号指令使用 Codex 或[另行安装的本机千问](docs/guide.md#可选的本机大模型)。

</details>

## 从源码构建

需要 Windows x64、Visual Studio 2022 的 .NET 和 C++ 桌面开发组件、.NET Framework 4.8 和 Python 3.11 x64。首次构建会下载拼音模型和依赖。

[构建与测试步骤](docs/guide.md#从源码构建) · [模型与数据](docs/guide.md#模型与数据) · [相关组件](docs/guide.md#相关组件) · [全部发行版](https://github.com/epuir/EEVEE-IME/releases)
