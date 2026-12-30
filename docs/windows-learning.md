# Windows 学习中心

从控制中心右上角「？ → 学习中心」或托盘「设置与帮助 → 学习中心」进入。首次安装可试做三个离线练习，旧版升级不会重放欢迎页。中途离开后，点「继续入门」回到上次的步骤。可以跳过任意练习，之后再从课程卡片补做。

「全部课程」支持拼音、AI 指令、桌面助手、图片、网页、表格、创作、记忆与项目、模型管理。完成练习或答对课程题会点亮卡片。打开「问伊布」可先查本机操作步骤，点「请 AI 详解」再确认后才调用当前模型。关闭或重置「首次提示」不会清空课程进度。

## 添加普通课程

1. 在 [GuideCatalog.cs](../src/GuideCatalog.cs) 的 `Lessons` 中追加一个 `Lesson(...)`，使用唯一且稳定的英文 ID。填写标题、简介、代表问题、目标按钮及页面、短提示、一题两选项、用竖线分隔的关键词和 3 到 5 个步骤。以 `~` 开头的关键词只用于宽泛匹配。快捷键通过 `Key`、`Binding`、`Alternate` 按当前设置生成。
2. 目录会自动显示卡片，课程步骤也用于本机检索和用户确认后的模型详解。答题、完成状态、计数、滚动和皮肤由公共界面处理。优先使用已有的导航目标。新增目的地时，在 [LearningCenter.cs](../src/LearningCenter.cs) 的 `Navigate` 和 [GuideCatalogChecks.cs](../src/GuideCatalogChecks.cs) 的目标列表里同步登记。不要把用户输入或模型输出解释成导航命令。
3. 如需首次提示，在 [GuideTips.cs](../src/GuideTips.cs) 的 `hints` 注册页面、默认可见的锚点、课程 ID 和可选文案。用 `null` 沿用课程短提示。一个页面保留一处提示。使用独立 DockPanel 预览窗口时可调用 `learning?.HintPreview`。提示统一使用当前皮肤，不抢焦点。
4. 需要交互练习时，在 [GuidePractice.cs](../src/GuidePractice.cs) 中增加本地练习和完成回调，在 `starter` 及欢迎页文案中登记入门步骤。停止计时器并清理隐藏的控件。练习不接入真实任务、系统回填或网络。新增版本介绍可以在 [GuideLessons.cs](../src/GuideLessons.cs) 的 `News` 增加一项 `Feature`。
5. 在 [GuideCatalogChecks.cs](../src/GuideCatalogChecks.cs) 加入自然语言检索样例。增加交互时同步更新 [GuidePracticeChecks.cs](../src/GuidePracticeChecks.cs) 和 [LearningChecks.cs](../src/LearningChecks.cs)。

## 数据和验证

[GuideProgress.cs](../src/GuideProgress.cs) 在当前用户的 `Software\EEVEE-IME` 下保存以 `Guide` 开头的进度与提示状态。只保存标识、版本和开关。原生候选卡片共用 `GuideTipsOff` 和 `GuidePinSeen`。测试环境采用内存状态和单独的注册表测试配置。

在仓库根目录使用独立 PowerShell 进程运行以下命令。截图和测试数据保存在新建的临时目录。

```powershell
& .\src\build.ps1 -Check
$env:EEVEE_REAL = '0'
$env:EEVEE_UI = 'learning'
$env:EEVEE_CHECK_DIR = (New-Item -ItemType Directory -Force -Path (Join-Path .\tmp ([guid]::NewGuid().ToString('N')))).FullName
& .\tmp\eevee-build\test\EeveeImeCheck.exe
```

[原生构建](../native/build.ps1) 在构建 32 位和 64 位内核时也会检查候选提示、点击区域、日夜配色及提示开关。
