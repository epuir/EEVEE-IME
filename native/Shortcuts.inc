// Keep the same VK + modifiers in native input and the WPF settings editor.
// Scope bits: 01 host, 02 spelling, 04 lock, 08 draft, 10 draft spelling, 20 preview,
// 40 panel, 80 panel answers, 100 dictionary, 200 reserved, 400 other pages,
// 800 chat editor, 1000 chat outside editor. Global hotkeys intersect all scopes.
// Stable ID, active scopes, original dispatch code, factory binding, group, title

EEVEE_KEY(Language, 0x81F, 0x420, 0x220) // 中英文与指令|切换中英文
EEVEE_KEY(Command, 0x69, 0x4BC, 0x4BC) // 中英文与指令|打开指令或在草稿中打开子指令
EEVEE_KEY(Generate, 0x98, 0x4BE, 0x4BE) // 中英文与指令|生成指令
EEVEE_KEY(DraftEnter, 0xA8, 0x0D, 0x0D) // 中英文与指令|提交指令或确认答案
EEVEE_KEY(Literal, 0xB8, 0x20D, 0x20D) // 中英文与指令|保留指令原文或继续追问
EEVEE_KEY(Paste, 0x18, 0x256, 0x256) // 中英文与指令|粘贴到指令框
EEVEE_KEY(Reject, 0x10A0, 0x30, 0x30) // 中英文与指令|都不是我想要的

EEVEE_KEY(Settings, 0x06, 0x2BC, 0x2BC) // 拼音与补全|打开设置
EEVEE_KEY(Complete, 0x1E, 0x247, 0x247) // 拼音与补全|AI 补全
EEVEE_KEY(Shot, 0x06, 0x647, 0x647) // 拼音与补全|截图补全
EEVEE_KEY(Spelling, 0x1E, 0x09, 0x09) // 拼音与补全|切换混拼和简拼
EEVEE_KEY(Separator, 0x16, 0xDE, 0xDE) // 拼音与补全|拼音分隔符
EEVEE_KEY(LockWord, 0x16, 0x71, 0x71) // 拼音与补全|锁定选字
EEVEE_KEY(Unlock, 0x16, 0x72, 0x72) // 拼音与补全|解除全部锁定
EEVEE_KEY(ExtendLeft, 0x14, 0x425, 0x425) // 拼音与补全|向左扩大选区
EEVEE_KEY(ExtendRight, 0x14, 0x427, 0x427) // 拼音与补全|向右扩大选区

EEVEE_KEY(Confirm, 0x16, 0x20, 0x20) // 候选与编辑|确认候选
EEVEE_KEY(Raw, 0x16, 0x0D, 0x0D) // 候选与编辑|保留拼音原文
EEVEE_KEY(Comma, 0x16, 0xBC, 0xBC) // 候选与编辑|选词并输入逗号
EEVEE_KEY(Period, 0x16, 0xBE, 0xBE) // 候选与编辑|选词并输入句号
EEVEE_KEY(Backspace, 0x3E, 0x08, 0x08) // 候选与编辑|删除一字或修改指令
EEVEE_KEY(Cancel, 0xBE, 0x1B, 0x1B) // 候选与编辑|取消输入或返回
EEVEE_KEY(Up, 0xBE, 0x26, 0x26) // 候选与编辑|上一个选项或向上滚动
EEVEE_KEY(Down, 0xBE, 0x28, 0x28) // 候选与编辑|下一个选项或向下滚动
EEVEE_KEY(Left, 0x16, 0x25, 0x25) // 候选与编辑|上一个候选或向左移动
EEVEE_KEY(Right, 0x16, 0x27, 0x27) // 候选与编辑|下一个候选或向右移动
EEVEE_KEY(PreviousPage, 0xBE, 0x21, 0x21) // 候选与编辑|上一页
EEVEE_KEY(NextPage, 0xBE, 0x22, 0x22) // 候选与编辑|下一页
EEVEE_KEY(PreviousAlt, 0x16, 0xBD, 0xBD) // 候选与编辑|上一页 · 备用
EEVEE_KEY(NextAlt, 0x16, 0xBB, 0xBB) // 候选与编辑|下一页 · 备用
EEVEE_KEY(Pick1, 0x10B6, 0x31, 0x31) // 候选与编辑|选择第1项
EEVEE_KEY(Pick2, 0x10B6, 0x32, 0x32) // 候选与编辑|选择第2项
EEVEE_KEY(Pick3, 0x10B6, 0x33, 0x33) // 候选与编辑|选择第3项
EEVEE_KEY(Pick4, 0x10B6, 0x34, 0x34) // 候选与编辑|选择第4项
EEVEE_KEY(Pick5, 0x10B6, 0x35, 0x35) // 候选与编辑|选择第5项
EEVEE_KEY(Pick6, 0x16, 0x36, 0x36) // 候选与编辑|选择第6项
EEVEE_KEY(Pick7, 0x16, 0x37, 0x37) // 候选与编辑|选择第7项

EEVEE_KEY(Panel, 0x1FFF, 0x34A, 0x34A) // 全局快捷键|显示或隐藏面板
EEVEE_KEY(Tasks, 0x1FFF, 0x34D, 0x34D) // 全局快捷键|打开工作空间（对话任务）
EEVEE_KEY(Terminal, 0x1FFF, 0x354, 0x354) // 全局快捷键|打开指令中心的当前任务
EEVEE_KEY(DesktopCommand, 0x1FFF, 0x34B, 0x34B) // 全局快捷键|打开桌面 AI 指令

EEVEE_KEY(PanelCancel, 0x740, 0x1B, 0x1B) // 独立面板|返回或收起面板
EEVEE_KEY(Help, 0x7C0, 0x70, 0x70) // 独立面板|查看帮助
EEVEE_KEY(DictionarySave, 0x100, 0x20D, 0x20D) // 独立面板|保存词条
EEVEE_KEY(PanelRaw, 0x40, 0x20D, 0x20D) // 独立面板|保留原文
EEVEE_KEY(PanelComplete, 0x40, 0x247, 0x247) // 独立面板|AI 补全
EEVEE_KEY(PanelMode, 0x40, 0x24D, 0x24D) // 独立面板|切换拼音模式
EEVEE_KEY(PanelLearn, 0x40, 0x245, 0x245) // 独立面板|修改并记住
EEVEE_KEY(PanelPrevious, 0x40, 0x21, 0x21) // 独立面板|上一页
EEVEE_KEY(PanelNext, 0x40, 0x22, 0x22) // 独立面板|下一页
EEVEE_KEY(PanelUp, 0x40, 0x26, 0x26) // 独立面板|上一个候选
EEVEE_KEY(PanelDown, 0x40, 0x28, 0x28) // 独立面板|下一个候选
EEVEE_KEY(PanelPrevTab, 0x40, 0x409, 0x409) // 独立面板|上一个候选 · 备用
EEVEE_KEY(PanelTab, 0x40, 0x09, 0x09) // 独立面板|下一个候选 · 备用
EEVEE_KEY(PanelEnter, 0x40, 0x0D, 0x0D) // 独立面板|确认候选
EEVEE_KEY(PanelSpace, 0x40, 0x20, 0x20) // 独立面板|确认候选 · 备用
EEVEE_KEY(PanelSeparate, 0x40, 0x420, 0x420) // 独立面板|插入分隔空格
EEVEE_KEY(PanelPick1, 0x40, 0x131, 0x131) // 独立面板|选择第1项
EEVEE_KEY(PanelPick2, 0x40, 0x132, 0x132) // 独立面板|选择第2项
EEVEE_KEY(PanelPick3, 0x40, 0x133, 0x133) // 独立面板|选择第3项
EEVEE_KEY(PanelPick4, 0x40, 0x134, 0x134) // 独立面板|选择第4项
EEVEE_KEY(PanelPick5, 0x40, 0x135, 0x135) // 独立面板|选择第5项
EEVEE_KEY(PanelPick6, 0x40, 0x136, 0x136) // 独立面板|选择第6项
EEVEE_KEY(PanelPick7, 0x40, 0x137, 0x137) // 独立面板|选择第7项

EEVEE_KEY(ChatSend, 0x800, 0x0D, 0x0D) // 聊天窗|发送消息
EEVEE_KEY(ChatNewline, 0x800, 0x40D, 0x40D) // 聊天窗|输入换行
EEVEE_KEY(ChatCancel, 0x1800, 0x1B, 0x1B) // 聊天窗|停止回答
EEVEE_KEY(ChatReject, 0x1800, 0x130, 0x130) // 聊天窗|补充要求
EEVEE_KEY(ChatPick1, 0x1800, 0x131, 0x131) // 聊天窗|选择第1项
EEVEE_KEY(ChatPick2, 0x1800, 0x132, 0x132) // 聊天窗|选择第2项
EEVEE_KEY(ChatPick3, 0x1800, 0x133, 0x133) // 聊天窗|选择第3项
EEVEE_KEY(ChatPick4, 0x1800, 0x134, 0x134) // 聊天窗|选择第4项
EEVEE_KEY(ChatPick5, 0x1800, 0x135, 0x135) // 聊天窗|选择第5项
