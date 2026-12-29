# 发布安装包

[下载首页](https://github.com/epuir/EEVEE-IME#readme) · [版本列表](https://github.com/epuir/EEVEE-IME/releases) · [自动发布记录](https://github.com/epuir/EEVEE-IME/actions/workflows/release.yml)

## 从平台分支发布

把更新后的版本号和代码推送到对应分支。平台测试成功后，`main` 上的发布流程读取本次测试的安装包，核对提交、检查项目、文件名与 SHA-256。只有新版本会发布。无需手动创建标签。

| 分支 | 版本来源 | 发布前的主要检查 | 安装包 |
| --- | --- | --- | --- |
| [windows](https://github.com/epuir/EEVEE-IME/tree/windows) | 安装程序与应用的程序集版本一致，第四段为 0 | 32 位和 64 位输入模块、安装包内容、授权对话框、离线测试 | x64 EXE |
| [macos](https://github.com/epuir/EEVEE-IME/tree/macos) | `macos/Info.plist` 中的 `CFBundleShortVersionString` | Apple 芯片和 Intel 原生测试、输入法注册、ZIP 中的两个架构 | 通用 ZIP 预览版 |
| [android](https://github.com/epuir/EEVEE-IME/tree/android) | `android/app/build.gradle` 中的 `versionName` 与 `versionCode` | 两个 ABI、Lint、资源和签名、模拟器 DeviceChecks、重新签名后的文件内容 | 通用 APK 预览版 |

Windows 和 macOS 使用三段数字版本号。Android 使用 `X.Y.Z-preview`，版本代码也必须递增。首个公开 APK 为本机构建，版本代码 32。仓库中较早的安卓源码不会覆盖它。预览版不会替换 Windows 正式版的 Latest 标记。

## 只发布本机构建的 APK

维护者可保留开发中的源码在本机。用固定的预览版证书签好 APK 后，在 `main` 工作树运行以下命令。需要 Python 3.11 或更高版本、JDK 17、Android Build Tools 35.0.0，以及当前进程中的 `JAVA_HOME`、`ANDROID_HOME` 和具有仓库内容与 Actions 写权限的 `GH_TOKEN`。勿将凭据、证书私钥或本机配置放进仓库。

```sh
python .github/eevee/apk.py stage path/to/EEVEE-Android-X.Y.Z-preview.apk
```

脚本检查包名、正式预览证书、版本、调试标记和资源，只把 APK 与校验文件传至草稿，并触发[签名 APK 测试](https://github.com/epuir/EEVEE-IME/actions/workflows/android-apk.yml)。临时 Android 35 模拟器安装同一份 APK，启用并选中键盘，检查应用启动和进程稳定性。独立发布任务再次比对摘要，通过后才公开草稿。标签指向公开的流程提交，不包含本地未提交源码。这个流程不替代真机和完整功能测试。

## 下载链接和重试

- 发布完成后，先匿名读取安装包，再更新 `main`、`windows`、`macos` 和 `android` 分支首页。其他平台链接及历史版本记录保持原样。
- 已发布文件不覆盖。修正安装包需要递增版本。若只有部分首页写入失败，可重跑原任务补齐。
- 对平台构建，可在 [Publish tested EEVEE installers](https://github.com/epuir/EEVEE-IME/actions/workflows/release.yml) 选择 `main`，输入平台和成功构建的运行编号。默认仅检查，取消 `verify_only` 才允许发布。构建产物保留 14 天。
- 对仅有 APK 的版本，重试时使用草稿编号 `release_id`。默认仅测试，选择 `publish` 才会发布。请保留原始签名备份，换证书会影响覆盖升级。
- 源码构建的安卓包在 `main` 限定的 `eevee-android-preview` 环境使用 `EEVEE_ANDROID_KEYSTORE` 签名。构建分支、模拟器和 APK 专用流程均无需私钥。安装包中的个人配置与第三方授权仍需在发布前自行检查。
