<p align="center">
  <picture>
    <source media="(max-width: 720px)" srcset="docs/home/eevee-mobile.png">
    <img src="docs/home/eevee.png" width="100%" alt="EEVEE AI 输入法。在输入框里说出想法，像选词一样选答案。输入「给周末徒步群起个名字」，点选「山野漫游社」就能填入。">
  </picture>
</p>

<p align="center">
  <a href="https://github.com/epuir/EEVEE-IME/releases/download/v2.99.22/EEVEE-Setup-2.99.22.exe"><picture><source media="(max-width: 720px)" srcset="docs/home/windows-mobile.svg"><img src="docs/home/windows.svg" width="32%" alt="下载 Windows 2.99.22 安装包 · x64"></picture></a>
  <a href="https://github.com/epuir/EEVEE-IME/releases/download/macos-v2.99.20/EEVEE-2.99.20-macOS-universal.zip"><picture><source media="(max-width: 720px)" srcset="docs/home/macos-mobile.svg"><img src="docs/home/macos.svg" width="32%" alt="下载 macOS 2.99.20 通用预览版 ZIP"></picture></a>
  <a href="https://github.com/epuir/EEVEE-IME/releases/download/android-v0.48.0-preview/EEVEE-Android-0.48.0-preview.apk"><picture><source media="(max-width: 720px)" srcset="docs/home/android-mobile.svg"><img src="docs/home/android.svg" width="32%" alt="下载 Android 0.48.0-preview 预览版 APK"></picture></a>
</p>

<p align="center">
  <a href="https://github.com/epuir/EEVEE-IME/releases/tag/v2.99.22">Windows 2.99.22</a> · <a href="https://github.com/epuir/EEVEE-IME/releases/tag/macos-v2.99.20">macOS 2.99.20</a> · <a href="https://github.com/epuir/EEVEE-IME/releases/tag/android-v0.48.0-preview">Android 0.48.0-preview</a>
</p>

<!-- android-version-code: 62 -->
<p align="center">
  <a href="android/README.md">使用手册</a> · <a href="LICENSE.md">授权协议</a>
</p>

<p align="center">
  非商业使用免费，<strong>商用须经作者书面同意。</strong>
</p>

## 在 Android 上试试 EEVEE

支持 **Android 8.0 及以上** 的 ARM64 和 x86_64 设备。拼音键盘、伊布小屋和终端任务中心都在同一个 APK 里。普通拼音和内置特效可以离线使用。

<p align="center">
  <a href="android/home.png"><img src="android/home.png" width="30%" alt="伊布小屋的键盘与任务入口"></a>
  <a href="android/keyboard.png"><img src="android/keyboard.png" width="30%" alt="输入 nihaosj 时的拼音候选"></a>
  <a href="android/rain.png"><img src="android/rain.png" width="30%" alt="在终端任务中心拖动木槽接雨"></a>
</p>

## 第一次使用

1. **下载并安装。** 点上方 Android 按钮下载预览版 APK，安装后打开「伊布输入法」。本机调试版和公开预览版签名不同，请先备份数据。首个公开 APK 来自本机构建，本分支暂未同步这一版的全部源码。
2. **启用键盘。** 在小屋点「输入设置」，进入系统设置启用「伊布输入法」。回到小屋，点「选用伊布键盘」，选择伊布。
3. **试打拼音。** 在试打框输入 `nihaosj`，轻点「你好世界」或按空格。左右滑动查看更多候选，点「中」切换英文。

想先看看效果，可以跳过键盘设置，直接在小屋打开「终端任务中心」，选择「窗沿接雨」，确认「应用内运行」后拖动木槽接雨。

## 用键盘写一句话

在小屋的「AI 能力」配置 OpenAI、DeepSeek 或兼容 API。打开键盘上的「AI 指令」，写下「给周末徒步群起三个名字」，点「生成」。核对后点「插入结果」，由你决定何时发送。

AI 请求可能产生 API 费用。预览版需要配置 API 密钥，暂不支持 ChatGPT 订阅登录。[模型配置和数据发送范围](android/README.md#ai-能力)

<details>
<summary>看看九种主题、终端任务和主屏特效</summary>

<p align="center">
  <a href="android/appearance.png"><img src="android/appearance.png" width="30%" alt="伊布小屋的九种主题"></a>
  <a href="android/terminal.png"><img src="android/terminal.png" width="30%" alt="终端任务中心的内置示例"></a>
  <a href="android/effect-home.png"><img src="android/effect-home.png" width="30%" alt="主屏上的窗沿接雨特效"></a>
</p>

- **换个主题。** 点小屋右上角的「外观」，小屋、键盘和对话会一起换色。
- **调节特效。** 在任务中心选择「窗沿接雨」或「指尖扫雪」，调整速度、密度和风力，收藏时会保留参数。
- **试试脚本。** 从「名单计数」或「数字统计」开始。Shell 和 Python 都可以离线运行，请先检查完整脚本。

[终端任务中心](android/README.md#终端任务中心) · [主屏跟手与跨应用反馈](android/README.md#主屏跟手与跨应用反馈) · [脚本运行环境](android/README.md#脚本与运行环境)

</details>

## 开发与测试

[Android 源码](android/) · [构建 APK](android/README.md#从源码构建) · [回归测试](android/README.md#回归测试)

[项目首页](https://github.com/epuir/EEVEE-IME) · [Windows 分支](https://github.com/epuir/EEVEE-IME/tree/windows) · [macOS 分支](https://github.com/epuir/EEVEE-IME/tree/macos) · [Android 分支](https://github.com/epuir/EEVEE-IME/tree/android)

## 授权协议

**非商业用途可免费使用、学习和修改。商用必须事先取得作者 [epuir](https://github.com/epuir) 的书面同意。**

个人使用 EEVEE 办公、编程或创作并获得收入，无需另行授权。销售、商业集成和企业统一部署须先获授权。欢迎分享官方下载链接。公开分发安装包或独立发布修改版也须事先取得书面同意。[查看完整授权协议](LICENSE.md)
