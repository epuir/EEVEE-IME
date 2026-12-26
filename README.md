<p align="center">
  <img src="docs/cover.png" width="100%" alt="EEVEE 输入法 · Windows 智能拼音，全拼简拼混着打，用尖括号唤起 AI 指令">
</p>

<p align="center">
  <strong><a href="https://github.com/epuir/EEVEE-IME/releases/download/v2.83.25/EEVEE-Setup-2.83.25.exe">↓ 下载 Windows 安装包 · 2.83.25</a></strong>
  &nbsp; · &nbsp; <a href="https://github.com/epuir/EEVEE-IME/releases/tag/v2.83.25">更新说明与校验值</a>
  &nbsp; · &nbsp; <a href="docs/guide.md">使用手册</a>
  &nbsp; · &nbsp; <a href="#从源码构建">从源码构建</a>
</p>

<p align="center">
  上一代输入法，把读音变成文字。<br>
  <strong>AI 时代的输入法，把意图变成结果。</strong>
</p>

**EEVEE 是一款 Windows 中文输入法。** 想好怎么说了，就打拼音，全拼和简拼可以混着用。只知道要做什么，就在当前输入框里用 `<指令>` 告诉伊布。

同一句 `<帮我起个名字>`，在周末徒步群的群名栏里，可以得到「山野漫游社」。在 Cocos Creator 里给组队邀请弹窗命名，可以得到 `TeamInvitePopup`。EEVEE 会参考当前应用、输入框用途和你允许使用的上下文，**由你选中并确认填入**。

<p align="center">
  <img src="docs/mixed.png" width="48%" alt="混拼输入 woxiangquly，首选为我想去旅游">
  <img src="docs/choices.png" width="48%" alt="AI 指令提供三个徒步群名，选中山野漫游社后显示简介">
</p>

## 第一次使用

1. 在 **Windows 10 / 11 x64** 上运行安装包，确认管理员提示。按 <kbd>Win</kbd> + <kbd>空格</kbd> 选择「EEVEE输入法」。
2. 输入 `woxiangquly`，按空格选「我想去旅游」。本地快选离线可用。按 <kbd>Ctrl</kbd> + <kbd>空格</kbd> 切换中英文。
3. 要使用默认的 AI 服务，在 Windows 版 Codex 登录 ChatGPT。输入 `<给周末徒步群起个名字>`，用 ↑ ↓ 浏览候选和简介，回车填入。都不合适就按 `0` 补充要求。

> [!IMPORTANT]
> 全新安装默认使用 Codex，开启停顿补全和指令附图，会消耗登录账号的额度。普通打字停顿时可能向 OpenAI 发送输入和相关前文，不自动截图。提交 AI 指令时可能附上当前应用的完整窗口截图，已识别的浏览器地址栏只发文字。可在「AI 能力 → 系统补全与指令」分别关闭，或在提交前切到「仅文字」。升级保留已有设置。

## 2.83.25 · 一键打开终端任务中心

EEVEE 运行时，按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>T</kbd> 打开或唤回「终端任务中心」。原窗口会保留当前页面，快捷键不会执行命令。可在「输入设置 → 快捷键 → 全局快捷键」修改组合。

## 2.83.24 · 中英文切换遵循快捷键设置

普通输入和 AI 指令草稿共用「输入设置 → 快捷键 → 切换中英文」，默认按 <kbd>Ctrl</kbd> + <kbd>空格</kbd>。保存新组合后，原组合不再切换。单按左右 Shift 均不会切换中英文。Windows 优先处理 Ctrl + 空格时，EEVEE 也能响应，无需改动系统热键。草稿内的切换不改变外面输入框的模式。

## 2.83.21 · 让喜欢的终端任务随登录启动

在 **终端任务中心 → 收藏** 选中「窗沿接雨」等任务，勾选「开机自启」，核对原命令后点「确认开启」。下次登录 Windows 就能看到效果。每项默认关闭，取消勾选或取消收藏就能停止自启。只关闭当前任务不会改动下次登录的设置。

## 2.83.20 · 试试视频里的六个桌面特效

安装后打开 **伊布小屋 → 终端任务中心 → 当前**。空闲时直接显示示例，已有任务时点「使用示例」。无需登录模型服务。

<p align="center">
  <img src="docs/terminal-samples.png" width="660" alt="终端任务中心里的六个桌面特效示例">
</p>

- 先试 **窗沿接雨**。点卡片预览脚本，点「运行」并确认。拖动「风力」和「积水厚度」，观察雨水如何沿窗口滴落。
- 再试 **鼠标光影、彩虹粒子、像素滤镜、猩猩双人舞、鼠标扫雪**。预览时也能只收藏，稍后在「收藏」里启动。
- 要停止效果，在「当前」选中它并点「关闭任务」。关闭任务中心后效果仍会继续。像素滤镜会在本机读取屏幕像素，录屏或共享时可能显示原画面。[使用说明](docs/guide.md#桌面特效示例)

## 伊布小屋

单击托盘伊布，回到新版控制中心。首页能看到最近在做的事，点任务就能检查伊布记住了什么。只想打字时，在目标输入框按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>J</kbd> 直接打开独立输入面板。

<p align="center">
  <img src="docs/control-center.png" width="760" alt="伊布小屋首页显示活动联调任务、最近使用的三个应用、记忆和输入面板入口">
</p>

### 换个软件，接着刚才的事

假设你在 VS Code 查了活动入口，又在 Excel 核对奖励表。切到钉钉输入 `<帮我跟测试说一下>`，伊布就能参考同一任务的近期记录，给出一条可编辑的消息。

> 麻烦重点验证一下活动入口、奖励配置和领取流程。

在「工作空间」开启[跨软件任务记忆](docs/guide.md#跨软件对话任务)并选择允许的软件后，才能这样接着问。这个功能默认关闭。短期记录保留 30 分钟，可以在「伊布记忆」逐条查看、纠正或删除。「AI 对话」可以继续当前任务允许共享的问答。

<p align="center">
  <a href="docs/chat.png"><img src="docs/chat.png" width="48%" alt="AI 对话展示同一任务在钉钉、Cocos Creator、Excel 和 VS Code 中的四次问答"></a>
  <a href="docs/memory.png"><img src="docs/memory.png" width="48%" alt="伊布记忆集中管理短期工作、个人偏好、常用选词和网页记忆"></a>
</p>

<details>
<summary>查看工作空间和九套伊布皮肤</summary>

<p align="center">
  <a href="docs/workspace.png"><img src="docs/workspace.png" width="48%" alt="工作空间中的任务与项目、自动话题、使用范围和项目资料"></a>
  <a href="docs/skins.png"><img src="docs/skins.png" width="48%" alt="外观中的九套皮肤，当前选中月亮伊布"></a>
</p>

在「外观」里点选皮肤，候选框、指令、聊天和面板一起换装。普通伊布会眨眼、抖耳朵，打字越快尾巴摇得越快。八种进化形态各有静态插画和专属配色。

</details>

*截图使用演示任务和示例设置。*

## 在不同的输入框里试试

| 在哪里 | 输入什么 | 接下来 |
| --- | --- | --- |
| 邮件正文 | `<把“行程改到周日”翻成英文>` | 预览译文，确认后填入邮件 |
| 浏览器地址栏 | `<找几个适合自学英语的网站>` | 直接选网址，或勾选至少两个网站，点「拼接原网页」分栏浏览 |
| 浏览器地址栏 | `<对比这几种英语学习方法>` | 点「AI 生成网页」，在本机保存带来源的资料页 |
| Cocos Creator | `<这个按钮引用了哪张图？>` | [绑定项目](docs/guide.md#绑定项目文件)后，查找资源路径，在聊天窗查看依据 |
| PowerShell | `<列出本周改过的文件，按时间倒序>` | 先检查命令并预览，确认后只填入，由你决定是否执行 |

[网页工具](docs/guide.md#地址栏与官网记忆) · [长消息和代码附件](docs/guide.md#长消息和代码附件) · [终端命令](docs/guide.md#在-cmd-和-powershell-生成命令) · [系统输入法快捷键](docs/guide.md#系统输入法快捷键)

## 模型与数据

- **本地快选**随安装包提供，不会自动下载千问。候选框里按 <kbd>Ctrl</kbd> + <kbd>,</kbd> 打开「AI 能力」，关闭停顿补全后仍可用 <kbd>Ctrl</kbd> + <kbd>G</kbd> 手动补全。
- **Codex** 支持补全、指令和独立聊天。开启任务整理或绑定项目后，相关选词、指令、文件片段和 Git 记录可能发给 OpenAI。查看[使用范围与任务记忆](docs/guide.md#跨软件对话任务)。
- **其他模型**可选 OpenAI API、DeepSeek 和兼容服务做文字补全。尖括号指令使用 Codex 或[另行安装的本机千问](docs/guide.md#可选的本机大模型)。

## 从源码构建

需要 Windows x64、Visual Studio 2022 的 .NET 和 C++ 桌面开发组件、.NET Framework 4.8 和 Python 3.11 x64。首次构建会下载拼音模型和依赖。

[构建与测试步骤](docs/guide.md#从源码构建) · [模型与数据](docs/guide.md#模型与数据) · [相关组件](docs/guide.md#相关组件) · [全部发行版](https://github.com/epuir/EEVEE-IME/releases)
