# EEVEE 输入法 · macOS 预览版

在文本编辑里打 `nihaosj`，按空格得到「你好世界」。输入 `<`，写下「给我三个简短的会议标题」，再按 `>`，就能像选词一样选一个标题填入原来的输入框。

支持 **macOS 13 及以上**，同一个应用包含 Apple 芯片和 Intel 两种架构。使用系统原生 InputMethodKit。普通拼音完全离线，不需要模型、账号或额外下载词库。

## 安装

1. 登录 GitHub，进入 [macos-preview 分支的构建记录](https://github.com/epuir/EEVEE-IME/actions?query=branch%3Amacos-preview)。打开带绿色对勾的 **EEVEE macOS preview**，在 **Artifacts** 区域下载 `EEVEE-2.95.2-macOS-universal.zip`。预览产物保留 14 天，过期后可从源码构建。
2. 完整解压，在包含 `EEVEE.app` 和 `install.sh` 的文件夹中打开终端，运行 `bash install.sh`。仅为当前用户安装，无需 sudo。升级会把旧应用备份到 `~/Library/Application Support/EEVEE/Backups`。
3. 安装程序会向系统注册 EEVEE、请求启用，并重新检查已启用列表。出现系统提示时请核对后确认。看到「已启用」后，从菜单栏切换到 EEVEE。在「文本编辑」输入 `nihao`，按空格应得到「你好」。

若提示「仍待启用」，请在 **系统设置 → 键盘 → 文本输入 → 编辑** 中点 **＋**，在「简体中文」下添加 EEVEE。若找不到，请保存工作，退出登录并重新登录。可参考 [Apple 输入法设置指南](https://support.apple.com/zh-cn/guide/chinese-input-method/cim6023ab944/mac)。下面的命令仅检查是否已启用，不改变所选键盘。

```sh
"$HOME/Library/Input Methods/EEVEE.app/Contents/MacOS/EEVEE" --check-input-source
```

预览包仅使用本地临时签名，未经 Apple 公证。若系统阻止打开，建议在 Mac 上按下文从源码构建。请保留系统自带的输入法，以便随时切回。

## 怎么输入

| 要做的事 | 操作 |
| --- | --- |
| 全拼、简拼、混拼 | 输入 `nihao`、`nh`、`nihaosj`。需要分词时用英文撇号，如 `xi'an` |
| 选词 | 空格确认高亮词，数字 1–5 或鼠标点击本页候选。回车保留原始拼音 |
| 切换和翻页 | ↑ ↓ 切换候选，`-` 和 `=` 或 PageUp / PageDown 翻页 |
| 写 AI 指令 | 在没有拼音待选时输入 `<`。用拼音选字或 ⌘V 粘贴，左右键移动光标。按 `>` 提交，最长 8,000 个 UTF-16 单元 |
| 修改或取消 | 生成中或看到结果时按 Esc 回到草稿。草稿有待选拼音时先取消拼音，再按 Esc 退出 |
| 填入答案 | 先检查候选，再按空格、回车、数字键或点候选。只插入文字，不会替你发送或执行 |
| 英文和符号 | 输入法菜单中可选「英文直通」和「中文标点」。中英文模式都能用 `<`，要输入字面上的小于号可连按两次 `<` |
| 外观 | 从输入法菜单的「外观」选九套皮肤之一，明暗跟随系统 |

在指令框内输入英文时，可按回车保留拼写，或粘贴整句。关闭输入会话会取消未完成的请求。首次使用可在「文本编辑」新建空白文档测试。

## 模型和隐私

- 默认使用 Mac 上已用 ChatGPT 登录的 Codex CLI。也可以从输入法菜单选择「设置兼容 API」，填写完整 HTTPS Chat Completions 地址、模型和密钥。密钥保存在登录钥匙串。详见 [模型设置](https://github.com/epuir/EEVEE-IME/blob/macos-preview/macos/Model/README.md)。
- 只有提交 AI 指令才会发送指令文字和应用名给所选服务。不会附带截图、窗口正文、文件、项目或聊天记录。模型返回格式异常时可能自动重试一次，仍会产生用量。
- 「记住本机选词」默认关闭。启用后最多保留 256 条普通拼音和所选词的对应关系，保存在当前用户偏好中。可在菜单中清空。AI 草稿和答案不参与选词学习。
- Mac 预览版先覆盖系统输入与文字指令。Windows 的截屏识别、自动补全、项目资料、跨应用记忆、聊天窗、终端任务中心等还未移植。

## 从源码构建和测试

Mac 上需要 Xcode 或 Command Line Tools，以及 Python 3.9 或以上。以下命令从独立预览分支构建。

```sh
git clone --branch macos-preview --single-branch https://github.com/epuir/EEVEE-IME.git
cd EEVEE-IME
bash macos/build.sh
bash macos/test.sh
bash macos/install.sh
```

输出在 `outputs/macos/`。词库由 [离线拼音引擎](https://github.com/epuir/EEVEE-IME/tree/macos-preview/portable/pinyin) 和仓库内数据生成，许可证随应用打包。九套外观取自同版本的 Windows 图形资源，维护者可在 Windows 运行 `macos/export-theme.ps1` 更新。

本地测试覆盖拼音排序、原生候选窗、输入服务启动、菜单、AppKit 文本控件、离线模型通信、取消过期结果和临时目录安装。它不会替你在系统输入源里添加 EEVEE，也不会调用真实模型。

GitHub 在临时的 Apple 芯片和 Intel Mac 上分别测试，还会检查系统注册结果。若测试机没有在当前登录会话内启用新输入源，工作流会提示系统切换仍待验证。请在自己的 Mac 上按安装步骤重新登录并手动添加，确认切换输入法后能在文本编辑里打出「你好」，再试其他应用和跨屏定位。

## 卸载

若启用了 API，先从输入法菜单「移除 API 配置」删除密钥。可同时选择「清空选词记录」。切回其他输入法，在系统设置移除 EEVEE，再将 `~/Library/Input Methods/EEVEE.app` 移入废纸篓。按需保留或移除备份。
