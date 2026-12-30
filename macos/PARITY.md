# Mac 版功能对照与验收

## 2.99.22 增量验收

对照 [Windows 2.99.36](https://github.com/epuir/EEVEE-IME/blob/0d282ff/CHANGELOG.md)。发布前在两种芯片上检查离线示例、导出包结构和本机数据隔离。实机复核请分别试用以下操作。

- 在指令中心切换自动、自由编程与系统命令，收起专注模式，使用示例调节速度并导出 ZIP 和 EXE。在各目标系统打开后点击运行和停止。普通 zsh 脚本不转换成 Windows 程序。
- 在普通窗口搜索表情并收藏，核对选词搜索、截图授权与拒绝流程。独立聊天用合成文本核对脱敏、断开历史写入和单窗口查证授权。
- 核对精简导航的各入口、原终端单行预览回填和 WPS 新工作簿。原位读写受 WPS 公开的辅助功能属性限制，需在目标版本验证公式及底色。

对照 [Windows 2.99.9 使用手册](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md) 和同次提交的实现。以用户实际操作为准。每批随 `macos` 分支提交，查看[两种芯片的原生测试](https://github.com/epuir/EEVEE-IME/actions?query=branch%3Amacos)。自动测试只用合成资料和临时数据。

本次补齐以 [Windows 2.99.22](https://github.com/epuir/EEVEE-IME/blob/a46b03d/CHANGELOG.md) 的操作流程为基准，并同步 Windows 2.99.25 开发中的学习中心、桌面指令标签与并发队列。Mac 端独立使用 AppKit、钥匙串和本机 Codex CLI，见[模型连接与协作](Model/README.md)。

## 系统输入与候选

| 行为 | Mac 已提供 | 待核对或补齐 |
| --- | --- | --- |
| 安装、激活、升级、卸载 | InputMethodKit，通用包、双击安装和非商业协议确认，按用户安装、备份、移出与回退，注册检查 | 重新登录后实际选中输入源、跨应用按键路由需真机 |
| 中英文与翻译 | 英文直通、草稿独立中英文、翻译、中文标点、15 项可改快捷键和冲突检查 | 不同键盘布局的大小写与系统保留键需真机 |
| 拼音 | 全拼、简拼、混拼、音节分隔、手动简拼、常用词和个人词库、翻页、近期缓存、可选前文排序、常用拼音纠错和长简拼语法排序、末页异步扩搜和去重 | 不同词表的排序和罕见读音需试打 |
| 候选 | 表格和配色提取、候选说明、拒选后补充要求、逐字锁定、区间锁定、固定答案连续填入、九套明暗皮肤、长候选悬停、滚轮翻页、独立预览、跨窗口保留与恢复、草稿鼠标编辑 | 恢复时需要核对原控件与选区，部分场景仅能复制 |
| 陪伴与记忆 | 称呼、语气、学习与管理长期偏好、文字互动开关、应用内选词排序、操作反馈、减少动态效果 | 实际多窗口位置、功耗和辅助功能偏好 |
| 输入位置 | 系统光标定位、安全输入检查、按需启用的输入框用途提示 | 不同控件的辅助功能适配需真机 |
| 独立面板 | 选词、补全、面板指令和多图粘贴拖放、逐次确认追问、选择本次思考、预览、复制、按快捷键绑定原控件并确认回填，可选首轮原窗预览、兼容输入 | 辅助功能授权和不同编辑器的回填需真机 |
| AI 补全 | 手动与停顿补全、前文授权与手动长前文、截图预览与同帧焦点放大、Flash 和 Pro 两阶段 | 真机录屏权限和所用服务接收图像的能力 |
| 学习中心 | 三步离线体验、九节课程、进度和提示、本机教程检索、确认后请 AI 详解 | 需要试用不同字号和辅助功能 |

## AI 指令、聊天与工作空间

| 行为 | Mac 已提供 | 待核对或补齐 |
| --- | --- | --- |
| 模型设置 | Codex、OpenAI、DeepSeek、兼容 API、AIOA，自动和手动刷新目录、手填能力、兼容接口本机地址、Codex 账号更换和联通摘要编辑及二次确认写回、分场景思考、钥匙串、按任务授权读取、暂停与解除 Codex 联通 | 实际账号的目录、档位和服务兼容性 |
| AIOA 独立聊天 | 文字及手动图片流式正文、可折叠的服务端摘要，同一授权下主动文字追问可继续调用连接器和专家 | 实际服务的事件格式、授权和调用结果 |
| 多模型协作 | 仅当前模型、独立授权识图、草稿复核、团队开发，按主连接保存，带图草稿单独授权，切换凭据后复查接收方 | 跨服务实测、团队代码授权和调用费用需按实际账号核对 |
| 草稿与生成 | 尖括号、五层子指令、草稿选区改写、连续追问、复制、候选确认、同框续问、主动转到独立预览或聊天 | 仅纯文字可转独立预览，同框续问需辅助功能权限 |
| 附件与截图 | 当前窗口截图、单聊标题裁剪、手动多图、长文和代码附件、按需调阅、发送前移除、局部框选复核和聊天副本编辑 | 真实多图模型、Retina 屏与系统拖放验证 |
| 独立聊天 | 多窗口、置顶、未读提示、取消、恢复草稿、手动重试、复制、用图和原文追问、结果接续、窗口思考设置、可选表格和编号选项、固定任务切换检查、联网查证与结果带回、最多三次纯文字续写 | 实际服务截断信号、费用和返回格式 |
| 任务系统 | 自动识别六类只读工具、手动映射、筛选与详情，按授权查本人、具名用户和单聊对象 | 真实服务的权限和字段兼容需在本机验证 |
| 跨应用任务 | 应用授权、固定任务、摘要和近期记录、自动话题归类、应用排除、项目关联、加密任务问答、恢复上一轮、可选扩展历史及长文节选 | 跨来源引用及长回答原文需分别授权，撤销后检查清理效果 |
| 项目资料库 | 项目和子任务、笔记、文档、公开刷新、临时登录、框选与图文摘要、跨项目授权检索、资源与联系人、单聊标题核对和 Git 作者匹配、本机提交历史、按需查证和图片复核 | 实际 Cocos、Spine、Office 文件兼容和非标准仓库 |
| 地址栏与网页 | 地址栏识别、公开搜索和官网记忆、逐次确认的 10 分钟网页记忆及跨应用推荐 | 需逐一验证浏览器辅助功能与隐私窗口识别 |
| 实时公开问题 | 手动补词、按次同意必应或 Codex 检索、查看结果、AI 整理和核对引用编号 | 真实索引、来源和日期需核对。Codex 需 CLI 支持专用搜索模式 |
| 网站管理器 | 收藏与搜索、分栏、来源生成、PDF 与 HTML、转发记录、旧网页来源导入与短期记忆填入 | 跨版本实际文档的导入效果 |

## 脚本、终端和桌面

| 行为 | Mac 已提供 | 待核对或补齐 |
| --- | --- | --- |
| 编辑与软件操作 | 原选区校验、单行删除或替换预览和点击确认 | 控件需支持指定范围写入，不模拟按键 |
| Blender 和 Cocos Creator | Python 语法树和 JavaScriptCore 语法检查、按报错修订、限时版本、预览后复制，Blender 和可识别的 Cocos Console 可确认填入 | Python 需本机解释器。不能识别 Blender 编辑器时仅复制，Cocos 也须能核对原控制台，均不自动执行 |
| Excel、WPS 和 Numbers | 表格、公式平移与填充、像素预览、逐格复制、TSV、新建 XLSX 与静态填色，Excel 选区读写与像素填色，WPS 辅助功能选区读写 | Excel 需验证本机自动化权限及应用版本。WPS 需确认 AX 表格能力，受限时与 Numbers 一样可复制或导出 |
| 终端 | 同窗任务列表与 AI 指令、20 个标签和 3 路生成队列、特效调节、zsh 草稿、脚本参数、收藏命名、独立后台、运行确认、输出、进程控制、收藏与登录自启、命令审阅、手动协作和自动分工、讨论和版本另存 | 原终端输出预览与单行填回需要可验证的分屏和光标，需人工核对 zsh 命令及工作目录 |
| 桌面 AI 指令 | 双全局快捷键、多条指令切换、可选空白桌面入口、原窗运行、停止、退出码、报错修复和效果反馈 | 需真机核对快捷键冲突、访达辅助功能和桌面焦点 |
| 特效 | 原有六种效果、鼠标光影、彩虹粒子、双人舞、窗沿接雨、鼠标扫雪、实时调节与收藏 | 涉及指针和窗口需逐次确认，不能登录自动采集 |
| 像素与声音 | 2.99.11 增加本机像素滤镜、音乐播放器与响度联动 | 真机多屏、录制权限、系统音源及收藏重播 |

## 对照依据与实机验收步骤

链接指向 Windows 基准手册的对应段落。Windows 源码默认在 `src/*.cs`，Mac 源码默认在 `macos/App/*.mm`。模型代码在 `macos/Model`，测试入口是 `macos/test.sh` 和 `macos/App/SelfTest.mm`。右栏是在测试电脑上用样例数据复核的事项，不能以构建成功代替。

| 手册 | Windows 源码 | Mac 实现或测试 | 实机复核 |
| --- | --- | --- | --- |
| [安装和控制中心](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L19-L69) | native/Setup.cs、ControlCenter | EEActivation、EEControlCenter、Tests/InputSource.m | 新登录后能添加、选中、切出输入法，验证升级、备份与恢复 |
| [地址栏和网站](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L70-L117) | AddressSearch、SiteMemory、WebsiteLibrary | EEAddress、EEAddressSearch、EESites | 在普通、隐私窗口和页面正文间切换，确认不向其他页面回填 |
| [快捷键和快选](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L118-L185) | Shortcuts、OwnerMemory、FieldHint、MixedPinyin | EEShortcuts、EECompanion、EEFieldHint、EEQuick | 切皮肤和键盘布局后用中英文、长简拼、错拼与翻译试打 |
| [网页、任务和会话](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L186-L277) | RecentPages、TaskBrief、CodexBindings、ExternalMcp | EEAddressRecent、EEMemory、EEProfilesIntent、EEWork | 按授权检查单聊对象同名、无权限、令牌失效和服务切换 |
| [项目查证](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L278-L352) | ProjectAgent、ProjectGit、CocosAssets、TaskWebCrop | EEProjects、EEProjectResearch、EEProjectGit、EEPageCapture | 选取小型测试项目，核对资源、人员、提交、截图和被排除目录 |
| [材料和聊天](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L353-L404) | DraftPictures、LongText、DiscussionWindow | EEAttachments、EEChat、Tests/Chat.mm | 检查大文件拖入、多轮图片、断网取消及恢复草稿 |
| [Blender 和表格](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L405-L436) | BlenderPython、SheetGrid、SheetArt | EEScript、EESheets、EESheetsWorkbook.h | 在目标软件中确认语法提示、静态填色和工作簿单元格范围 |
| [终端和桌面](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L437-L562) | TerminalTeam、TerminalLogin、TaskParticles、TaskAudio | EETerminalTeam、EELogin、EEEffectsCanvas、EEPixelFilter、EEAudio | 试用临时目录命令、退出登录和重新登录，逐次检查屏幕及音频权限 |
| [Cocos、编辑和截图](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L563-L598) | CocosConsole、FieldEdit、WindowShot | EEScript、EETextEdit、EECapture、EECrop | 检查原选区变更时拒绝写入，核对高分屏预览和实际发送区域 |
| [指令、追问和联网](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L599-L664) | NestedCommand、FieldThreads、PublicSearch | EEDraftFrame、EEContinuity、EEPublicLookup | 同一窗口两个输入框间切换，确认追问不混用，检索失败不引用旧结果 |
| [选词、补全和更新](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L665-L750) | Grammar、Paging、ModelReadings、native/Tip.cpp | EEComposer、EEPaging、EECompletion、Tests/Quick.cpp | 选择后撤销、删字和移动光标，核对锁字、扩搜及长前文的失效范围 |
| [面板、模型和构建](https://github.com/epuir/EEVEE-IME/blob/0a1eef6/docs/guide.md#L751-L817) | PanelPictures、ModelProfile、ApiConversation | EEPadCapture、EEPadTarget、EEModel.m、ModelTests.m | 核对原窗口、选择服务、切换账号和接收方后取消过期请求 |

Windows 的 TSF、COM、CMD 和 PowerShell 集成在 Mac 上分别由 InputMethodKit、辅助功能和文件导出、zsh 任务中心承担。更新时保留旧应用，建议保存工作后重新登录。不承诺把运行中的系统输入法热替换。Windows 的动态 C# 特效脚本不会在 Mac 上执行，可从内置场景定制。脚本须人工粘贴，表格只能新建文件或复制数据。模型请求、浏览器及应用支持范围请参照随包说明。

## 验收记录

- [2.99.10 · 第 25 次构建](https://github.com/epuir/EEVEE-IME/actions/runs/52444321083) 的 arm64 和 x86_64 任务均通过。两台测试机已注册输入源，当前登录会话均未自动启用键盘。模拟服务通过不能证明特定账号或实际应用已经可用。
- [2.99.12 · 第 28 次构建](https://github.com/epuir/EEVEE-IME/actions/runs/52447515203) 在 Apple 芯片和 Intel 上均通过，覆盖 2.99.11 的功能。已校验下载包摘要、两种架构和安装脚本权限。两台测试机均已注册，但登录会话未启用键盘，仍需实机切换验证。
- [2.99.13 · 第 29 次构建](https://github.com/epuir/EEVEE-IME/actions/runs/52448692055) 两架构均通过，已校验通用包。覆盖面板回填、附件、聊天和网页短期记忆的离线测试。两台测试机注册后键盘仍需实机启用。
- [2.99.14 · 第 30 次构建](https://github.com/epuir/EEVEE-IME/actions/runs/52449886318) 两种芯片均通过。已校验下载包。增加五层草稿及选区、追问隔离、模型配置和会话读取、项目文档及 Git 解析、终端协作和修改建议的离线验证。对浏览器提交和切换安全输入时的检查也增加了回归测试。
- [2.99.15 · 第 32 次构建](https://github.com/epuir/EEVEE-IME/actions/runs/52451603041) 两种芯片均通过，已校验通用包。与第 30 次相同，注册后需要手动启用。修正第 31 次的回调类型。增加末页扩搜、独立预览、同框与任务问答隔离、局部截图、应用适配、项目多轮查证、对话接续及特效交互测试。
- [2.99.16 · 第 33 次构建](https://github.com/epuir/EEVEE-IME/actions/runs/52452115136) 初次编译未通过，截图回调已在 2.99.17 修复。增加原窗截图授权、公开检索的隐私与引用、脚本历史、XLSX 写出和应用备份恢复检查。
- 2.99.17 增加手动长前文的边界、失效与单次请求检查。第 34 次构建沿用了旧截图回调，已修复。[第 35 次构建](https://github.com/epuir/EEVEE-IME/actions/runs/52453022504) 编译通过后发现黑白像素回贴错误，现对九种方块及可选样式字符做回归测试。最终状态以当前提交对应的两台测试机记录为准。
- 本批新增测试从 `macos/test.sh` 调用。地址栏测试不得访问真实搜索服务，图像测试使用合成图，音频测试使用合成电平。真实权限测试只在愿意授权的 Mac 上进行。
