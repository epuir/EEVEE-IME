<p align="center">
  <picture>
    <source media="(max-width: 720px)" srcset="docs/home/eevee-mobile.png">
    <img src="docs/home/eevee.png" width="100%" alt="EEVEE AI 输入法。在输入框里说出想法，像选词一样选答案。输入「给周末徒步群起个名字」，点选「山野漫游社」就能填入。">
  </picture>
</p>

<p align="center">
  <a href="https://github.com/epuir/EEVEE-IME/releases/download/v2.99.39/EEVEE-Setup-2.99.39.exe"><picture><source media="(max-width: 720px)" srcset="docs/home/windows-mobile.svg"><img src="docs/home/windows.svg" width="32%" alt="下载 Windows 2.99.39 安装包 · x64"></picture></a>
  <a href="https://github.com/epuir/EEVEE-IME/releases/download/macos-v2.99.22/EEVEE-2.99.22-macOS-universal.zip"><picture><source media="(max-width: 720px)" srcset="docs/home/macos-mobile.svg"><img src="docs/home/macos.svg" width="32%" alt="下载 macOS 2.99.22 通用预览版 ZIP"></picture></a>
  <a href="https://github.com/epuir/EEVEE-IME/releases/download/android-v0.73.0-preview/EEVEE-Android-0.73.0-preview.apk"><picture><source media="(max-width: 720px)" srcset="docs/home/android-mobile.svg"><img src="docs/home/android.svg" width="32%" alt="下载 Android 0.73.0-preview 预览版 APK"></picture></a>
</p>

<p align="center">
  <a href="https://github.com/epuir/EEVEE-IME/releases/tag/v2.99.39">Windows 2.99.39</a> · <a href="https://github.com/epuir/EEVEE-IME/releases/tag/macos-v2.99.22">macOS 2.99.22</a> · <a href="https://github.com/epuir/EEVEE-IME/releases/tag/android-v0.73.0-preview">Android 0.73.0-preview</a>
</p>

<!-- android-version-code: 92 -->
<p align="center">
  <a href="macos/README.md">使用手册</a> · <a href="LICENSE.md">授权协议</a>
</p>

<p align="center">
  非商业使用免费，<strong>商用须经作者书面同意。</strong>
</p>

## 在 Mac 上试试 EEVEE

支持 **macOS 13 及以上**，Apple 芯片和 Intel Mac 共用一个预览包。普通拼音在本机处理，无需登录。想试试 AI 选词，可以在「文本编辑」里输入 `<给周末徒步群起三个名字>`，点中喜欢的名字就能填回原处。

<p align="center">
  <img src="macos/Resources/Skin0.png" width="9%" alt="">
  <img src="macos/Resources/Skin1.png" width="9%" alt="">
  <img src="macos/Resources/Skin2.png" width="9%" alt="">
  <img src="macos/Resources/Skin3.png" width="9%" alt="">
  <img src="macos/Resources/Skin4.png" width="9%" alt="">
  <img src="macos/Resources/Skin5.png" width="9%" alt="">
  <img src="macos/Resources/Skin6.png" width="9%" alt="">
  <img src="macos/Resources/Skin7.png" width="9%" alt="">
  <img src="macos/Resources/Skin8.png" width="9%" alt="">
</p>

点菜单栏的伊布，在「控制中心 → 外观」里选一套皮肤，深浅配色可跟随系统。

## 第一次使用

1. **获取预览包。** 点击上方 macOS 按钮直接下载通用 ZIP 包，无需登录 GitHub。
2. **安装并启用。** 完整解压，在包含 `EEVEE.app` 和 `install.sh` 的目录打开终端，运行 `bash install.sh`。按提示启用后，从菜单栏切换到 EEVEE。
3. **试打拼音。** 在「文本编辑」里输入 `nihaosj`，按空格选「你好世界」。用方向键切换候选，按数字键或点选确认。

预览包使用本地临时签名，未经 Apple 公证。若系统阻止打开，可以[从源码构建](macos/README.md#从源码构建和测试)。[安装与启用说明](macos/README.md#安装) · [回退与卸载](macos/README.md#回退与卸载)

## 从拼音到 AI 指令

- **选多个答案。** 在候选窗点「固定」，填入一个答案后继续打字、移动光标，再选下一个。按 <kbd>Esc</kbd> 收起。
- **让模型补全。** 有拼音待选时按 <kbd>Control</kbd> + <kbd>G</kbd>，原来的本地候选仍可用。需要参考当前窗口时，加按 <kbd>Shift</kbd>，先在本机预览截图，再决定是否发送。
- **打开独立面板。** 按 <kbd>Control</kbd> + <kbd>Option</kbd> + <kbd>J</kbd>，编辑好文字，再确认填回原输入框。

AI 功能默认使用 Mac 上已登录的 Codex CLI，也可以在「AI 能力」切换模型。发送前请核对前文和截图范围。[模型和隐私](macos/README.md#模型和隐私)

<details>
<summary>查看常用快捷键和更多功能</summary>

| 默认按键 | 功能 |
| --- | --- |
| `Control + ,` | [打开控制中心](macos/README.md#控制中心与智能补全) |
| `Control + ;` | [切换中英文](macos/README.md#快捷键输入提示和个人偏好) |
| `Control + Option + W` | [打开网站管理器](macos/README.md#网站管理器) |
| `Control + Option + R` | [查看跨应用记忆](macos/README.md#跨应用记忆) |

[输入与翻页](macos/README.md#怎么输入) · [表格和脚本](macos/README.md#表格和脚本) · [终端任务中心](macos/README.md#终端任务中心) · [桌面特效](macos/README.md#桌面特效)

</details>

## 开发与测试

[macOS 源码](macos/) · [构建与测试步骤](macos/README.md#从源码构建和测试) · [功能对照与验收](macos/PARITY.md)

[项目首页](https://github.com/epuir/EEVEE-IME) · [Windows 分支](https://github.com/epuir/EEVEE-IME/tree/windows) · [macOS 分支](https://github.com/epuir/EEVEE-IME/tree/macos) · [Android 分支](https://github.com/epuir/EEVEE-IME/tree/android)

## 授权协议

**非商业用途可免费使用、学习和修改。商用必须事先取得作者 [epuir](https://github.com/epuir) 的书面同意。**

个人使用 EEVEE 办公、编程或创作并获得收入，无需另行授权。销售、商业集成和企业统一部署须先获授权。欢迎分享官方下载链接。公开分发安装包或独立发布修改版也须事先取得书面同意。[查看完整授权协议](LICENSE.md)
