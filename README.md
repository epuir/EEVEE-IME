<p align="center">
  <img src="docs/cover.png" width="100%" alt="EEVEE 输入法 · Windows 智能拼音，全拼简拼混着打，用尖括号唤起 AI 指令">
</p>

<p align="center">
  <strong><a href="https://github.com/epuir/EEVEE-IME/releases/download/v2.67.0/EEVEE-Setup-2.67.0.exe">↓ 下载 Windows 安装包 · 2.67.0</a></strong>
  &nbsp; · &nbsp; <a href="https://github.com/epuir/EEVEE-IME/releases">版本记录</a>
  &nbsp; · &nbsp; <a href="docs/guide.md">使用手册</a>
  &nbsp; · &nbsp; <a href="#从源码构建">从源码构建</a>
</p>

<p align="center">
  上一代输入法，把读音变成文字。<br>
  <strong>AI 时代的输入法，把意图变成结果。</strong>
</p>

同一句 `<帮我起个名字>`，在周末徒步群的群名栏里，候选可以是「山野漫游社」。在 Cocos Creator 里给组队邀请弹窗命名，候选可以是 `TeamInvitePopup`。

**EEVEE 是一款 Windows 中文输入法。** 平时打字，全拼简拼可以混着用，本地先出词，Codex 结合前文补全整句。还没想好怎么写，就用 `<指令>` 说出你想做的事。EEVEE 会结合当前应用、输入框用途和可用的上下文给出候选，由你决定填入哪一项。

<p align="center">
  <img src="docs/mixed.png" width="48%" alt="混拼实测，输入 woxiangquly，首选是我想去旅游">
  <img src="docs/choices.png" width="48%" alt="AI 指令示例，三个徒步群名中选中山野漫游社，下方显示选项简介">
</p>

## 第一次使用

1. **安装**　在 Windows 10 / 11 x64 运行安装包，确认管理员提示。按 <kbd>Win</kbd> + <kbd>空格</kbd> 选「EEVEE输入法」。
2. **试试混拼**　输入 `woxiangquly`，「我想去」打全拼，「旅游」只打 `ly`。按空格选「我想去旅游」。按 <kbd>Ctrl</kbd> + <kbd>空格</kbd> 切换中英文。
3. **试试 AI**　在 Windows 版 Codex 登录 ChatGPT，再到候选框的「设置」里选「Codex · ChatGPT」并保存。输入 `<给周末徒步群起个名字>`。有多个答案时，按 ↑ ↓ 看简介，回车填入，按 `0` 补充要求。

## 换一只伊布陪你打字

[2.67.0](https://github.com/epuir/EEVEE-IME/releases/tag/v2.67.0) 内置九套皮肤。从候选框进入「设置 → 皮肤」，或右击托盘伊布选择「切换皮肤」。点选后立即生效，重启后保留选择。

<details>
<summary>查看九套皮肤</summary>

<p align="center"><img src="docs/skins.png" width="530" alt="九套皮肤的选择页，当前选中仙子伊布"></p>

普通伊布会眨眼、抖耳朵，打字越快尾巴摇得越快。八种进化形态各有静态插画和专属配色，候选框、AI 指令、聊天窗和面板一起换装。

</details>

## 在输入框里用 Codex

| 在哪里 | 输入什么 | 可以得到什么 |
| --- | --- | --- |
| 聊天框 | `<委婉地提醒大家明早九点集合>` | 可编辑的消息，确认后填入 |
| 邮件正文 | `<把“行程改到周日”翻成英文>` | 可直接写进邮件的英文译文 |
| 浏览器地址栏 | `<找几个适合自学英语的网站>` | 联网核对网址，填入后再按回车打开 |
| Cocos Creator | `<这个按钮引用了哪张图？>` | 绑定项目后，查找资源路径并解释依据 |

**想接着问？** 点「追问」继续，也可以转到独立聊天窗。开启[跨软件任务记忆](docs/guide.md#跨软件对话任务)后，同一个话题可以从浏览器带到聊天软件。需要查代码、配表或 Git 时，可为任务[绑定项目资料](docs/guide.md#绑定项目文件)。相关文件片段和提交记录可能发给 OpenAI。

## 本地和云端怎么选

- **本地快选**　离线也能打拼音，安装时不会自动下载千问。
- **使用 Codex**　补全和指令消耗登录账号的额度。普通打字不截图。已识别的地址栏指令只发文字。关闭停顿补全后，仍能按 <kbd>Ctrl</kbd> + <kbd>G</kbd> 手动补全。
- **其他模型**　OpenAI API、DeepSeek 和兼容服务可用于文字补全。尖括号指令使用 Codex 或[另行安装的本机千问](docs/guide.md#可选的本机大模型)。

> [!IMPORTANT]
> **2.67.0 全新安装**默认选用 Codex，开启停顿补全和指令附图。停顿时可能向 OpenAI 发送输入和相关前文，提交指令时可能附上当前应用的完整窗口截图。可在「设置 → 系统输入法」分别关闭。临时切到「仅文字」只关闭本次附图。升级保留已有设置。

## 从源码构建

需要 Windows x64、Visual Studio 2022 的 .NET 和 C++ 桌面开发组件、.NET Framework 4.8 和 Python 3.11 x64。首次构建会下载拼音模型和依赖。

[构建与测试步骤](docs/guide.md#从源码构建) · [系统输入法快捷键](docs/guide.md#系统输入法快捷键) · [模型与数据](docs/guide.md#模型与数据) · [相关组件](docs/guide.md#相关组件)
