# EEVEE Windows 安装包 · 免费签名申请清单

项目采用 [EEVEE 非商业授权协议](../../LICENSE.md)。签名流程仍处于准备阶段，尚未申请 SignPath Foundation 证书或授权 GitHub 应用。本流程仅处理 Windows 安装程序，不会替换已有 Release。

## 先判断是否可以申请

按照 [SignPath Foundation 的项目条件](https://signpath.org/terms) 核对。免费签名由基金会审核，获批后的证书发布者是 SignPath Foundation。Windows 仍会要求确认管理员权限，[SmartScreen 也可能对新文件提示信誉不足](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation)。

- [x] 有[公开仓库](https://github.com/epuir/EEVEE-IME)、Windows 源码、安装包、[使用手册](../../docs/guide.md)和卸载说明。卸载入口在 Windows「设置 → 应用 → 已安装的应用」。
- [ ] **项目授权**。现行协议限制商业使用。申请前需核实基金会的授权条件，并核对词库、模型、第三方库、图标、角色形象和其他素材的来源、修改及分发权限。依赖自带的许可证不能代替项目授权。更改项目授权须由权利人另行决定。
- [ ] **项目信誉**。整理可公开验证的用户反馈、独立介绍、维护历史和发行记录。项目较新，基金会可能要求更多外部证据。不要把下载次数写成独立用户数。
- [ ] **隐私和安装**。列清本机拼音、停顿补全、指令截图、终端与外部连接的数据流、接收方、保留方式及关闭入口。新装默认启用 Codex 停顿补全和指令附图。安装程序已有提示，但未提供逐项关闭入口。根据基金会对未经用户指定的数据接收方的规定，核对并补齐安装时的隐私展示和停用选项，或在首次主动选择服务前停用相应传输。检查第三方服务的隐私政策链接。
- [ ] **人员和审批**。确认维护者拥有源码仓库控制权，列出提交者、审查者和发版批准人。参与者在 GitHub 和 SignPath 使用多因素认证。外部贡献经过审查，每次正式签名由指定人员人工批准。
- [ ] **Code signing policy**。按基金会条款在项目首页和下载页提供同名入口，注明角色、成员、隐私政策和基金会要求的署名。获批前只说明申请状态，不宣称已获签。
- [ ] **可验证构建**。在 GitHub 托管的 Windows 运行器上从源码构建，保留运行链接、提交号和文件清单。提交申请前复核包内依赖和构建脚本。仅向基金会提交本项目构建的安装程序。

## 申请材料草稿

以下内容供维护者核实后填入[正式申请页面](https://signpath.org/apply)。个人姓名和联系方式直接在申请页面填写。无需在仓库或聊天里提供密码、私钥、令牌或验证码。

| 材料 | 当前内容 |
| --- | --- |
| 项目 | EEVEE-IME，Windows 10 / 11 x64 中文输入法 |
| 源码 | [windows 分支](https://github.com/epuir/EEVEE-IME/tree/windows) |
| 现有发行版 | [GitHub Releases](https://github.com/epuir/EEVEE-IME/releases)，申请时填写实际核验的 Windows 版本和签名状态 |
| 签名目标 | 单个 EEVEE-Setup-x.y.z.exe 安装程序，注册 32 位和 64 位 Windows 文本服务 |
| 仍需核实或补充 | 许可证、素材权属、隐私政策、人员与 MFA、公开信誉证据、GitHub 构建记录 |

英文项目简介草稿

> EEVEE-IME is a Chinese input method for Windows 10 and 11. It supports offline pinyin input and configurable AI services. AI features can send input context and screenshots to the selected provider. The installer requests administrator approval to register 32-bit and 64-bit Windows text services. We plan to build the installer from the public Windows branch on GitHub-hosted runners and request manual approval for each production signature.

## 启用流程

1. 审核并提交 [Windows 工作流](../../.github/workflows/windows-signing.yml) 和 Windows 构建改动。按 [GitHub 手动工作流说明](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)，默认分支 main 也需要有同名工作流文件。实际构建只选 windows 分支。
2. 在 Actions 里运行「Windows installer · SignPath」，首次保持签名开关关闭。构建任务执行资源准备、打包和元数据检查，只生成带 unsigned 前缀的 ZIP。核对构建提交、安装包和输出摘要。
3. 获批后按 [SignPath 的 GitHub 集成说明](https://docs.signpath.io/trusted-build-systems/github) 为该仓库配置受信任的构建来源、签名审批和必要的 GitHub 应用权限。将 [installer.xml](installer.xml) 作为签名文件配置，限定产品名、公司名、版本及文件名。签名策略应限定为此仓库的 windows 分支和此工作流。
4. 在 GitHub 配置 [环境](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments) `signpath-production`，限制仅 windows 分支可部署。将仅有提交请求权限的 `SIGNPATH_API_TOKEN` 存为环境机密。以下四项填写基金会配置中的实际值，作为环境变量。

   - `SIGNPATH_ORGANIZATION_ID`
   - `SIGNPATH_PROJECT_SLUG`
   - `SIGNPATH_SIGNING_POLICY_SLUG`
   - `SIGNPATH_ARTIFACT_CONFIGURATION_SLUG`

5. 选择 windows 分支，勾选 `request_signature`。审批前核对源码提交和构建来源。只提交本次构建的产物，等待人工批准。签名任务会检查版本、Windows Authenticode 信任状态、发布者、时间戳和安装包自检。检查失败时不生成 signed 产物。
6. 下载 signed 产物并解压，在 Windows 上独立复验。以下命令在仓库根目录执行，将路径和版本换成实际值。

```powershell
.\native\signpath\Test-Installer.ps1 -Path '.\signed\EEVEE-Setup-x.y.z.exe' -ExpectedVersion 'x.y.z'
```

7. 在测试机上核对管理员确认框的发布者、升级和卸载。用签名后文件的 SHA-256 更新发布说明。建议使用新版本号发布，保留旧安装包和原校验值。工作流没有上传 Release 的写权限。
