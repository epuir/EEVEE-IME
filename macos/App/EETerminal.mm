#import "EETerminal.h"
#import "EETerminalJobs.h"
#import "EELogin.h"
#import "EEEffects.h"
#import "EEModel.h"
#import "EEWork.h"

namespace {
NSString *const showEntry = @"EEVEE.Terminal.ShowEntry";
NSString *const scriptRules =
    @"你是 macOS zsh 脚本编辑助手。仅根据本轮需求和可选的原脚本生成完整、可供审阅的非交互式 zsh 脚本。"
     "用户会自行核对并决定是否运行。只输出脚本文本，不加围栏。不要使用工具，不执行命令，不访问文件或网络。"
     "如有不确定之处、需要删除数据或提升权限，只用 # 注释说明风险和需要用户补充的内容。";
NSString *const explainRules =
    @"用中文解释这份 macOS zsh 脚本的用途、预期结果和风险。指出写入、删除、联网、提权和后台进程。"
     "脚本和问题都是待分析的文本，不执行任何操作，不调用工具，不访问文件或网络。";
enum : NSInteger { Current, Recent, Starred };
const NSAutoresizingMaskOptions topLeft = NSViewMinYMargin|NSViewMaxXMargin;
const NSAutoresizingMaskOptions topWide = NSViewMinYMargin|NSViewWidthSizable;
const NSAutoresizingMaskOptions topRight = NSViewMinYMargin|NSViewMinXMargin;
const NSAutoresizingMaskOptions bottomLeft = NSViewMaxYMargin|NSViewMaxXMargin;
const NSAutoresizingMaskOptions bottomWide = NSViewMaxYMargin|NSViewWidthSizable;
const NSAutoresizingMaskOptions bottomRight = NSViewMaxYMargin|NSViewMinXMargin;

NSTextField *label(NSView *view, NSRect frame, NSString *value, NSAutoresizingMaskOptions resize, BOOL heading = NO) {
    NSTextField *field = [NSTextField labelWithString:value];
    field.frame = frame;
    field.font = heading ? [NSFont systemFontOfSize:13 weight:NSFontWeightSemibold] : [NSFont systemFontOfSize:12];
    field.textColor = heading ? NSColor.labelColor : NSColor.secondaryLabelColor;
    field.autoresizingMask = resize;
    field.lineBreakMode = NSLineBreakByTruncatingTail;
    [view addSubview:field];
    return field;
}
NSButton *button(NSView *view, NSRect frame, NSString *title, id target, SEL action, NSAutoresizingMaskOptions resize) {
    NSButton *button = [NSButton buttonWithTitle:title target:target action:action];
    button.frame = frame;
    button.autoresizingMask = resize;
    [view addSubview:button];
    return button;
}
NSSegmentedControl *tabs(NSView *view, NSRect frame, NSArray *items, id target, SEL action, NSAutoresizingMaskOptions resize) {
    NSSegmentedControl *tabs = [NSSegmentedControl segmentedControlWithLabels:items
        trackingMode:NSSegmentSwitchTrackingSelectOne target:target action:action];
    tabs.frame = frame;
    tabs.autoresizingMask = resize;
    tabs.selectedSegment = 0;
    [view addSubview:tabs];
    return tabs;
}
NSTextView *textArea(NSView *view, NSRect frame, NSAutoresizingMaskOptions resize, BOOL editable) {
    NSScrollView *scroll = [[NSScrollView alloc] initWithFrame:frame];
    scroll.autoresizingMask = resize;
    scroll.hasVerticalScroller = YES;
    scroll.borderType = NSBezelBorder;
    NSSize s = scroll.contentSize;
    NSTextView *text = [[NSTextView alloc] initWithFrame:NSMakeRect(0,0,s.width,s.height)];
    text.autoresizingMask = NSViewWidthSizable;
    text.minSize = NSZeroSize;
    text.maxSize = NSMakeSize(CGFLOAT_MAX,CGFLOAT_MAX);
    text.verticallyResizable = YES;
    text.horizontallyResizable = NO;
    text.textContainer.widthTracksTextView = YES;
    text.textContainerInset = NSMakeSize(7,7);
    text.font = [NSFont monospacedSystemFontOfSize:12 weight:NSFontWeightRegular];
    text.richText = NO;
    text.editable = editable;
    text.selectable = YES;
    text.allowsUndo = editable;
    text.automaticQuoteSubstitutionEnabled = NO;
    text.automaticDashSubstitutionEnabled = NO;
    text.automaticTextReplacementEnabled = NO;
    text.automaticSpellingCorrectionEnabled = NO;
    text.continuousSpellCheckingEnabled = NO;
    text.automaticLinkDetectionEnabled = NO;
    text.smartInsertDeleteEnabled = NO;
    scroll.documentView = text;
    [view addSubview:scroll];
    return text;
}
NSAlert *alert(NSString *title, NSString *detail, NSString *action) {
    NSAlert *a = [NSAlert new];
    a.messageText = title;
    a.informativeText = detail;
    if (action) [a addButtonWithTitle:@"取消"];
    [a addButtonWithTitle:action ?: @"好"];
    a.window.sharingType = NSWindowSharingNone;
    return a;
}
void issue(NSString *message) {
    [alert(@"终端任务",message.length ? message : @"未完成操作，请重新选择任务。",nil) runModal];
}
BOOL approve(NSString *title, NSString *detail, NSString *action, NSString *heading, NSString *first,
             NSString *secondHeading, NSString *second) {
    NSAlert *a = alert(title,detail,action);
    NSView *v = [[NSView alloc] initWithFrame:NSMakeRect(0,0,496,296)];
    label(v,NSMakeRect(0,274,492,20),heading,topWide,YES);
    textArea(v,NSMakeRect(0,204,496,68),topWide,NO).string = first;
    label(v,NSMakeRect(0,176,492,20),secondHeading,topWide,YES);
    textArea(v,NSMakeRect(0,0,496,174),bottomWide,NO).string = second;
    a.accessoryView = v;
    return [a runModal] == NSAlertSecondButtonReturn;
}

// The only UI entry point to start a command. Bind the preview and launch to
// the same immutable snapshot, including reruns and model-generated drafts.
BOOL record(NSString *source, NSString *path, NSString *title, BOOL run) {
    NSString *command = [source copy], *directory = [path copy], *name = [title copy];
    NSString *error = EETerminalProblem(command,directory);
    if (error) { issue(error); return NO; }
    if (name.length && !EETerminalName(name)) { issue(@"请使用 1 至 32 个字符的任务名。"); return NO; }
    if (run && !approve(@"确认在这台 Mac 上运行？",
        @"将以当前用户权限执行完整命令，可读写文件、联网。命令行可能对本机其他进程可见，切勿写入密码或密钥。"
         "命令与目录会保存到本机最近记录，退出输入法时停止任务组。",
        @"确认运行",@"工作目录",directory,@"完整命令  ·  /bin/zsh -f  ·  无交互输入",command)) return NO;
    EETerminalDesk *desk = EETerminalDesk.shared;
    if (![desk record:command directory:directory name:name confirmedRun:run]) { issue(desk.problem); return NO; }
    [NSNotificationCenter.defaultCenter postNotificationName:showEntry object:@(run ? Current : Recent)];
    return YES;
}
}

@interface EETerminalEditor : NSWindowController <NSWindowDelegate>
+ (void)open:(NSDictionary *)entry request:(NSString *)request;
@end

static NSMutableSet<EETerminalEditor *> *editors;

@implementation EETerminalEditor {
    NSTextField *_name, *_folder, *_status;
    NSTextView *_command, *_request, *_response;
    NSSegmentedControl *_mode;
    NSButton *_adopt, *_send, *_cancel;
    EEModel *_model;
    NSUInteger _serial;
}
+ (void)open:(NSDictionary *)entry request:(NSString *)request {
    if (!editors) editors = [NSMutableSet set];
    EETerminalEditor *room = [[self alloc] initWithEntry:entry request:request];
    [editors addObject:room];
    [room.window center];
    [NSApp activateIgnoringOtherApps:YES];
    [room showWindow:nil];
    [room.window makeKeyAndOrderFront:nil];
}
- (instancetype)initWithEntry:(NSDictionary *)entry request:(NSString *)request {
    NSWindow *w = [[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,690,598)
        styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskResizable|NSWindowStyleMaskMiniaturizable
        backing:NSBackingStoreBuffered defer:NO];
    if (!(self = [super initWithWindow:w])) return nil;
    w.title = @"EEVEE  ·  终端任务编辑器";
    w.contentMinSize = NSMakeSize(624,530);
    w.restorable = NO;
    w.sharingType = NSWindowSharingNone;
    w.releasedWhenClosed = NO;
    w.delegate = self;
    NSView *v = w.contentView;
    label(v,NSMakeRect(18,557,60,22),@"任务名",topLeft,YES);
    _name = [NSTextField textFieldWithString:entry[@"name"] ?: @""];
    _name.placeholderString = @"可选，最多 32 个字符";
    _name.frame = NSMakeRect(80,556,592,24);
    _name.autoresizingMask = topWide;
    [v addSubview:_name];
    button(v,NSMakeRect(12,515,114,32),@"工作目录…",self,@selector(directory:),topLeft);
    _folder = label(v,NSMakeRect(130,520,542,20),entry[@"directory"] ?: NSHomeDirectory(),topWide);
    _folder.toolTip = _folder.stringValue;
    _folder.lineBreakMode = NSLineBreakByTruncatingMiddle;
    _folder.selectable = YES;
    label(v,NSMakeRect(18,490,428,21),@"完整命令  ·  本机 zsh  ·  可直接编辑",topWide,YES);
    button(v,NSMakeRect(566,486,112,29),@"填入示例",self,@selector(example:),topRight);
    _command = textArea(v,NSMakeRect(18,310,654,174),NSViewWidthSizable|NSViewHeightSizable,YES);
    _command.string = entry[@"command"] ?: @"";
    _mode = tabs(v,NSMakeRect(16,274,204,28),@[@"生成或修改",@"解释脚本"],self,@selector(mode:),bottomLeft);
    _cancel = button(v,NSMakeRect(477,272,66,32),@"停止",self,@selector(cancel:),bottomRight);
    _send = button(v,NSMakeRect(544,272,134,32),@"预览并发送…",self,@selector(send:),bottomRight);
    label(v,NSMakeRect(229,276,240,20),@"在下方输入需求或问题",bottomWide);
    _request = textArea(v,NSMakeRect(18,207,654,62),bottomWide,YES);
    _request.string = request ?: @"";
    label(v,NSMakeRect(18,177,474,20),@"模型回复  ·  不会自动改动上方命令",bottomWide,YES);
    _adopt = button(v,NSMakeRect(547,174,131,30),@"放入编辑区",self,@selector(adopt:),bottomRight);
    _response = textArea(v,NSMakeRect(18,72,654,100),bottomWide,NO);
    _status = label(v,NSMakeRect(18,46,650,20),@"只在确认发送后提交当前需求和脚本。每次运行需单独确认。",bottomWide);
    button(v,NSMakeRect(12,8,104,32),@"关闭",self,@selector(closeEditor:),bottomLeft);
    button(v,NSMakeRect(413,8,130,32),@"另存到最近",self,@selector(save:),bottomRight);
    button(v,NSMakeRect(545,8,133,32),@"预览并运行…",self,@selector(run:),bottomRight);
    _cancel.enabled = _adopt.enabled = NO;
    w.initialFirstResponder = request.length ? _request : _command;
    return self;
}
- (void)windowWillClose:(NSNotification *)note {
    [self cancel:nil];
    [editors removeObject:self];
}
- (void)closeEditor:(id)sender { [self close]; }
- (void)notice:(NSString *)message { _status.stringValue = message; _status.toolTip = message; }
- (void)directory:(id)sender {
    NSOpenPanel *panel = [NSOpenPanel openPanel];
    panel.canChooseFiles = NO;
    panel.canChooseDirectories = YES;
    panel.allowsMultipleSelection = NO;
    panel.prompt = @"设为工作目录";
    panel.directoryURL = [NSURL fileURLWithPath:_folder.stringValue isDirectory:YES];
    if ([panel runModal] == NSModalResponseOK && panel.URL.isFileURL)
        _folder.toolTip = _folder.stringValue = panel.URL.path;
}
- (void)replace:(NSString *)script {
    if (_command.string.length && [alert(@"替换编辑区里的命令？",@"仅改动这份草稿。已保存和运行中的任务将保持原样。",
        @"替换") runModal] != NSAlertSecondButtonReturn) return;
    _command.string = script;
    [_command scrollRangeToVisible:NSMakeRange(0,0)];
    [self notice:@"已放入编辑区，请核对完整命令和工作目录。"];
}
- (void)example:(id)sender { [self replace:@"printf '你好，EEVEE\\n'\npwd"]; }
- (void)adopt:(id)sender { if (_adopt.enabled) [self replace:_response.string]; }
- (void)mode:(id)sender { [self notice:@"每次只发送上方脚本和当前需求，不附加历史回复、目录字段或截图。"]; }
- (void)run:(id)sender {
    if (record(_command.string,_folder.stringValue,_name.stringValue,YES))
        [self notice:@"已启动，输出和状态可在终端任务中心的「当前」查看。"];
}
- (void)save:(id)sender {
    if (record(_command.string,_folder.stringValue,_name.stringValue,NO))
        [self notice:@"已将编辑区命令另存到「最近」，原任务保持不变。"];
}
- (void)busy:(BOOL)busy {
    _send.enabled = _mode.enabled = !busy;
    _cancel.enabled = busy;
}
- (void)cancel:(id)sender {
    ++_serial;
    [_model cancel];
    [self busy:NO];
    [self notice:@"已停止请求。"];
}
- (void)send:(id)sender {
    if (!_send.enabled) return;
    NSString *command = [_command.string copy], *question = [_request.string copy];
    BOOL explain = _mode.selectedSegment == 1;
    if (explain && !command.length) { [self notice:@"请先在编辑区填入要解释的命令。"]; return; }
    if (!explain && !question.length) { [self notice:@"请填写生成或修改要求。"]; return; }
    if (question.length && (question.length > 8192 || EETerminalProblem(question,@"/"))) {
        [self notice:@"需求最多 8192 个字符，请检查空白和控制字符。"]; return;
    }
    NSString *problem = command.length ? EETerminalProblem(command,@"/") : nil;
    if (problem) { [self notice:problem]; return; }
    NSString *recipient = EERecipient();
    NSString *rules = explain ? explainRules : scriptRules;
    NSString *prompt = [NSString stringWithFormat:@"本轮需求或问题\n%@\n\n当前脚本\n%@",question,command];
    NSString *details = [NSString stringWithFormat:@"接收服务为 %@。仅发送下列两段文字，可能产生费用。"
        "脚本中的路径和凭据也会发送，请先移除敏感内容。",EEProviderLabel()];
    if (!approve(@"确认将这些文字发送给模型？",details,@"确认发送",@"处理要求",rules,@"本次完整内容",prompt)) return;
    if (![recipient isEqual:EERecipient()]) { [self notice:@"模型已更换，请重新预览。"]; return; }
    if (!_model) _model = [EEModel new];
    [self busy:YES];
    _adopt.enabled = NO;
    _response.string = @"";
    [self notice:@"正在等待模型回复…"];
    NSUInteger ticket = ++_serial;
    __weak EETerminalEditor *weak = self;
    [_model chat:prompt instructions:rules jpeg:nil valid:^BOOL{
        EETerminalEditor *editor = weak;
        return editor && ticket == editor->_serial && [recipient isEqual:EERecipient()];
    } completion:^(NSString *answer, NSString *message) {
        EETerminalEditor *editor = weak;
        if (!editor || ticket != editor->_serial) return;
        [editor busy:NO];
        if (!answer.length || ![recipient isEqual:EERecipient()]) {
            [editor notice:message.length ? message : @"模型已更换，请重新预览。"];
            return;
        }
        if (answer.length > 65536) { [editor notice:@"回复过长，请缩短需求。"]; return; }
        editor->_response.string = answer;
        [editor->_response scrollRangeToVisible:NSMakeRange(0,0)];
        BOOL fence = [answer rangeOfString:@"(?m)^[ \\t]*(?:```|~~~)" options:NSRegularExpressionSearch].location != NSNotFound;
        editor->_adopt.enabled = !explain && !fence && !EETerminalProblem(answer,@"/");
        if (explain) [editor notice:@"解释仅供参考，请自行核对风险。"];
        else if (!editor->_adopt.enabled) [editor notice:@"回复格式或长度不适合直接使用，请自行核对和编辑。"];
        else [editor notice:@"请先审阅回复。可放入编辑区，修改后另存或预览。"];
    }];
}
@end

void EETerminalDraft(NSString *request) { [EETerminalEditor open:nil request:request]; }
void EETerminalShutdown(void) {
    for (EETerminalEditor *room in editors.allObjects) [room close];
    [EETerminalDesk shutdownShared];
}

@interface EETerminalView : NSView <NSTableViewDataSource,NSTableViewDelegate>
@end

@implementation EETerminalView {
    EETerminalDesk *_desk;
    NSSegmentedControl *_scope, *_detail;
    NSTableView *_table;
    NSTextView *_content;
    NSTextField *_count, *_title, *_info, *_path, *_hint, *_note;
    NSButton *_pause, *_stop, *_run, *_edit, *_clear, *_remove, *_star, *_rename, *_login, *_settings;
    NSArray<NSDictionary *> *_items;
    NSDictionary *_chosen;
    BOOL _updating;
}
- (instancetype)initWithFrame:(NSRect)frame {
    if (!(self = [super initWithFrame:frame])) return nil;
    _desk = EETerminalDesk.shared;
    CGFloat w = NSWidth(self.bounds), h = NSHeight(self.bounds);
    _scope = tabs(self,NSMakeRect(0,h-34,236,30),@[@"当前",@"最近",@"收藏"],self,@selector(scope:),topLeft);
    _count = label(self,NSMakeRect(244,h-30,w-466,20),@"",topWide);
    button(self,NSMakeRect(w-222,h-36,105,34),@"桌面特效…",self,@selector(effects:),topRight);
    button(self,NSMakeRect(w-116,h-36,116,34),@"新建任务…",self,@selector(create:),topRight);
    NSScrollView *scroll = [[NSScrollView alloc] initWithFrame:NSMakeRect(0,84,187,h-130)];
    scroll.autoresizingMask = NSViewHeightSizable|NSViewMaxXMargin;
    scroll.hasVerticalScroller = YES;
    scroll.borderType = NSBezelBorder;
    _table = [[NSTableView alloc] initWithFrame:NSMakeRect(0,0,scroll.contentSize.width,scroll.contentSize.height)];
    _table.headerView = nil;
    _table.style = NSTableViewStylePlain;
    _table.rowHeight = 46;
    _table.columnAutoresizingStyle = NSTableViewLastColumnOnlyAutoresizingStyle;
    _table.allowsMultipleSelection = NO;
    NSTableColumn *column = [[NSTableColumn alloc] initWithIdentifier:@"tasks"];
    column.width = scroll.contentSize.width;
    column.resizingMask = NSTableColumnAutoresizingMask;
    [_table addTableColumn:column];
    _table.delegate = self;
    _table.dataSource = self;
    _table.target = self;
    _table.doubleAction = @selector(edit:);
    scroll.documentView = _table;
    [self addSubview:scroll];
    _title = label(self,NSMakeRect(202,h-69,w-206,22),@"",topWide,YES);
    _title.font = [NSFont systemFontOfSize:15 weight:NSFontWeightSemibold];
    _info = label(self,NSMakeRect(202,h-92,w-206,20),@"",topWide);
    _path = label(self,NSMakeRect(202,h-115,w-206,20),@"",topWide);
    _path.selectable = YES;
    _path.lineBreakMode = NSLineBreakByTruncatingMiddle;
    _detail = tabs(self,NSMakeRect(200,h-150,180,29),@[@"运行输出",@"完整命令"],self,@selector(detail:),topLeft);
    _hint = label(self,NSMakeRect(385,h-147,w-387,20),@"",topWide);
    _hint.alignment = NSTextAlignmentRight;
    _content = textArea(self,NSMakeRect(202,84,w-202,h-240),NSViewWidthSizable|NSViewHeightSizable,NO);
    _clear = button(self,NSMakeRect(0,44,100,32),@"清理完成",self,@selector(clear:),bottomLeft);
    _settings = button(self,NSMakeRect(0,44,137,32),@"系统登录项…",self,@selector(loginSettings:),bottomLeft);
    _remove = button(self,NSMakeRect(100,44,90,32),@"删除选中",self,@selector(remove:),bottomLeft);
    _pause = button(self,NSMakeRect(197,44,65,32),@"暂停",self,@selector(pause:),bottomLeft);
    _stop = button(self,NSMakeRect(261,44,65,32),@"停止",self,@selector(stop:),bottomLeft);
    _edit = button(self,NSMakeRect(w-246,44,118,32),@"编辑与讨论…",self,@selector(edit:),bottomRight);
    _run = button(self,NSMakeRect(w-128,44,128,32),@"预览并重跑…",self,@selector(run:),bottomRight);
    _note = label(self,NSMakeRect(0,7,w-324,20),@"",bottomWide);
    _login = [NSButton checkboxWithTitle:@"登录时自启" target:self action:@selector(toggleLogin:)];
    _login.frame = NSMakeRect(w-319,5,116,23);
    _login.autoresizingMask = bottomRight;
    [self addSubview:_login];
    _star = button(self,NSMakeRect(w-199,0,112,32),@"☆ 收藏",self,@selector(star:),bottomRight);
    _rename = button(self,NSMakeRect(w-87,0,87,32),@"改名…",self,@selector(rename:),bottomRight);
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    [center addObserver:self selector:@selector(update:) name:EETerminalChanged object:nil];
    [center addObserver:self selector:@selector(created:) name:showEntry object:nil];
    _scope.selectedSegment = _desk.jobs.count || !_desk.recent.count ? Current : Recent;
    [self scope:nil];
    return self;
}
- (NSInteger)numberOfRowsInTableView:(NSTableView *)tableView { return (NSInteger)_items.count; }
- (NSString *)displayName:(NSDictionary *)entry {
    return [_desk favoriteForEntry:entry][@"name"] ?: entry[@"name"];
}
- (NSString *)state:(NSDictionary *)entry {
    EETerminalJob *job = [_desk jobForEntry:entry];
    return job.status ?: ([entry[@"run"] boolValue] ? @"运行记录" : @"已另存");
}
- (NSString *)date:(NSDictionary *)entry {
    return [NSDateFormatter localizedStringFromDate:[NSDate dateWithTimeIntervalSince1970:[entry[@"time"] doubleValue]]
        dateStyle:NSDateFormatterShortStyle timeStyle:NSDateFormatterShortStyle];
}
- (NSView *)tableView:(NSTableView *)tableView viewForTableColumn:(NSTableColumn *)column row:(NSInteger)row {
    NSDictionary *item = _items[(NSUInteger)row];
    CGFloat width = column.width;
    NSView *cell = [[NSView alloc] initWithFrame:NSMakeRect(0,0,width,46)];
    NSString *name = [self displayName:item];
    NSDictionary *favorite = [_desk favoriteForEntry:item];
    if (favorite) name = [@"★  " stringByAppendingString:name];
    label(cell,NSMakeRect(7,22,width-14,20),name,topWide,YES);
    NSString *detail = _scope.selectedSegment == Current ? [self state:item] : [self date:item];
    if (favorite[@"login"]) detail = [@"自启 · " stringByAppendingString:detail];
    label(cell,NSMakeRect(7,3,width-14,18),detail,bottomWide);
    return cell;
}
- (void)tableViewSelectionDidChange:(NSNotification *)note {
    if (!_updating) [self select];
}
- (void)select {
    NSInteger row = _table.selectedRow;
    NSDictionary *entry = row >= 0 && row < (NSInteger)_items.count ? _items[(NSUInteger)row] : nil;
    EETerminalJob *job = [_desk jobForEntry:entry];
    if (![_chosen[@"id"] isEqual:entry[@"id"]]) _detail.selectedSegment = job && _scope.selectedSegment == Current ? 0 : 1;
    _chosen = entry;
    NSDictionary *favorite = [_desk favoriteForEntry:entry];
    _title.stringValue = entry ? [self displayName:entry] : @[@"还没有任务",@"最近记录为空",@"还没有收藏"][_scope.selectedSegment];
    _info.stringValue = entry ? [NSString stringWithFormat:@"%@   ·   %@",[self state:entry],[self date:entry]] :
        @"从「新建任务」开始，输入脚本或填写需求。";
    _path.toolTip = _path.stringValue = entry[@"directory"] ?: @"";
    _detail.enabled = entry != nil;
    [_detail setEnabled:job != nil forSegment:0];
    if (!job) _detail.selectedSegment = 1;
    _run.enabled = _edit.enabled = _star.enabled = entry != nil;
    _run.title = [entry[@"run"] boolValue] ? @"预览并重跑…" : @"预览并运行…";
    _pause.enabled = _stop.enabled = job.active && !job.stopping;
    _pause.title = job.paused ? @"继续" : @"暂停";
    _pause.hidden = _stop.hidden = _scope.selectedSegment != Current;
    _rename.enabled = favorite != nil;
    _login.enabled = favorite != nil;
    _login.state = favorite[@"login"] ? NSControlStateValueOn : NSControlStateValueOff;
    _login.toolTip = favorite ? @"仅在系统登录时自动运行这一份收藏，取消收藏会同时移除自启。" : @"请先收藏任务。";
    _settings.hidden = _scope.selectedSegment != Starred;
    _star.title = favorite ? @"★ 取消收藏" : @"☆ 收藏";
    _remove.hidden = _scope.selectedSegment != Recent;
    _remove.enabled = entry != nil;
    _clear.hidden = _scope.selectedSegment == Starred;
    _clear.enabled = _scope.selectedSegment == Current ? _desk.jobs.count > _desk.running : _desk.recent.count > 0;
    _clear.title = _scope.selectedSegment == Current ? @"清理已结束" : @"清空最近";
    [self detail:nil];
}
- (void)display:(BOOL)streaming {
    EETerminalJob *job = [_desk jobForEntry:_chosen];
    BOOL output = job && !_detail.selectedSegment;
    if (streaming && (!output || !self.window.visible)) return;
    NSString *value = _chosen[@"command"] ?: @"";
    if (output) {
        value = job.output;
        if (!value.length) value = job.active ? @"等待输出…" : @"本次运行没有输出。";
    }
    if (!streaming && !_chosen)
        value = @"可新建脚本或打开桌面特效。收藏脚本后，可单独核对并开启登录自启。\n\n切换页面、关闭控制中心后，任务会继续运行。退出输入法会停止任务组。";
    _hint.stringValue = !_chosen ? @"" : (output ? @"仅本机 · 末尾 64 KiB" : @"只读预览 · 双击列表编辑");
    if (streaming && [_content.string isEqual:value]) return;
    NSScrollView *scroll = _content.enclosingScrollView;
    NSPoint origin = scroll.contentView.bounds.origin;
    NSRange selection = _content.selectedRange;
    BOOL follow = !streaming || (!selection.length && NSMaxY(scroll.documentVisibleRect) >= NSHeight(_content.bounds)-4);
    _content.string = value;
    if (output && follow) [_content scrollRangeToVisible:NSMakeRange(value.length,0)];
    else if (!streaming) [_content scrollRangeToVisible:NSMakeRange(0,0)];
    else {
        if (NSMaxRange(selection) <= value.length) _content.selectedRange = selection;
        [scroll.contentView scrollToPoint:origin];
    }
}
- (void)detail:(id)sender { [self display:NO]; }
- (void)scope:(id)sender {
    _chosen = nil;
    [self update:nil];
}
- (void)created:(NSNotification *)note {
    _scope.selectedSegment = [note.object integerValue];
    [self scope:nil];
}
- (void)update:(NSNotification *)note {
    if (note.object == _desk) { [self display:YES]; return; }
    _updating = YES;
    NSInteger scope = _scope.selectedSegment;
    if (scope == Current) {
        NSMutableArray *jobs = [NSMutableArray array];
        for (EETerminalJob *job in _desk.jobs) [jobs addObject:job.entry];
        _items = jobs;
    } else _items = scope == Recent ? _desk.recent : _desk.favorites;
    _count.stringValue = [NSString stringWithFormat:@"活动 %lu / 4",(unsigned long)_desk.running];
    _note.toolTip = _note.stringValue = _desk.problem.length ? _desk.problem :
        @[@"关窗后继续，退出输入法时停止。",@"最近 20 条保存在本机。",@"收藏后可逐条确认登录自启。"][scope];
    if (!_desk.problem.length && scope==Starred) {
        NSUInteger count = 0;
        for (NSDictionary *item in _desk.favorites) if (item[@"login"]) ++count;
        if (count) _note.toolTip = _note.stringValue = [NSString stringWithFormat:@"自启 %lu / 4 · %@",
            (unsigned long)count,EELoginEnabled() ? @"已获系统允许" : @"请在系统登录项中允许 EEVEE"];
    }
    [_table reloadData];
    NSInteger selected = 0;
    for (NSUInteger i=0; i<_items.count; ++i)
        if ([_items[i][@"id"] isEqual:_chosen[@"id"]]) { selected = (NSInteger)i; break; }
    if (_items.count) {
        [_table selectRowIndexes:[NSIndexSet indexSetWithIndex:(NSUInteger)selected] byExtendingSelection:NO];
        [_table scrollRowToVisible:selected];
    } else [_table deselectAll:nil];
    _updating = NO;
    [self select];
}
- (void)create:(id)sender { EETerminalDraft(@""); }
- (void)effects:(id)sender { EEOpenEffects(@""); }
- (void)loginSettings:(id)sender { EELoginSettings(); }
- (void)toggleLogin:(id)sender {
    NSDictionary *entry = [_desk favoriteForEntry:_chosen];
    BOOL enable = _login.state==NSControlStateValueOn;
    _login.state = entry[@"login"] ? NSControlStateValueOn : NSControlStateValueOff;
    if (!entry) return;
    if (enable && !approve(@"每次登录 Mac 后自动运行这条收藏？",
        @"EEVEE 将登记为当前账户的登录项。从下次登录起，以下脚本以你的权限执行，可读写文件和联网，不再逐次询问。"
         "外部脚本或工具的内容可能变化。请只授权可信命令，可随时在收藏中关闭。",
        @"确认开启",@"工作目录",entry[@"directory"],@"完整命令  ·  /bin/zsh -f",entry[@"command"])) return;
    if (![_desk setLogin:enable forFavorite:entry]) { issue(_desk.problem); return; }
    if (enable && !EELoginEnabled() && [alert(@"还需要系统允许",
        @"已保存这条授权。请在系统设置的登录项中允许 EEVEE，未获允许时不会自动运行。",@"打开系统设置") runModal]
        == NSAlertSecondButtonReturn) EELoginSettings();
}
- (void)edit:(id)sender {
    if (!_chosen || (sender == _table && _table.clickedRow < 0)) return;
    NSMutableDictionary *entry = [_chosen mutableCopy];
    entry[@"name"] = [self displayName:_chosen];
    [EETerminalEditor open:entry request:@""];
}
- (void)run:(id)sender {
    if (_chosen) record(_chosen[@"command"],_chosen[@"directory"],[self displayName:_chosen],YES);
}
- (void)pause:(id)sender {
    if (![[_desk jobForEntry:_chosen] togglePause]) issue(@"无法切换状态，任务可能已经结束。");
}
- (void)stop:(id)sender {
    EETerminalJob *job = [_desk jobForEntry:_chosen];
    if (!job.active) return;
    if ([alert(@"停止选中的任务？",@"会同时停止本次任务组内的子进程，未保存的内容可能丢失。",@"停止任务") runModal]
        == NSAlertSecondButtonReturn && job.active && ![job stop]) issue(@"无法停止任务，请检查状态。");
}
- (void)star:(id)sender {
    if (!_chosen) return;
    NSDictionary *entry = _chosen, *favorite = [_desk favoriteForEntry:entry];
    if (favorite[@"login"] && [alert(@"取消收藏并关闭登录自启？",
        @"不影响已经启动的任务。",@"取消收藏") runModal] != NSAlertSecondButtonReturn) return;
    if (![_desk favorite:entry name:favorite ? @"" : entry[@"name"]]) issue(_desk.problem);
}
- (void)rename:(id)sender {
    NSDictionary *entry = [_desk favoriteForEntry:_chosen];
    if (!entry) return;
    NSAlert *a = alert(@"更改收藏名",@"仅修改本机收藏名，不改变命令或工作目录。",@"保存");
    NSTextField *field = [NSTextField textFieldWithString:entry[@"name"]];
    field.frame = NSMakeRect(0,0,312,24);
    a.accessoryView = field;
    a.window.initialFirstResponder = field;
    if ([a runModal] != NSAlertSecondButtonReturn) return;
    NSString *name = EETerminalName(field.stringValue);
    if (!name) { issue(@"请填写 1 至 32 个字符的收藏名。"); return; }
    if (![_desk favorite:entry name:name]) issue(_desk.problem);
}
- (void)remove:(id)sender {
    NSDictionary *entry = _chosen;
    if (entry && [alert(@"删除选中的最近记录？",@"当前任务和收藏会保留。",@"删除") runModal]
        == NSAlertSecondButtonReturn && ![_desk removeRecent:entry]) issue(_desk.problem);
}
- (void)clear:(id)sender {
    if (_scope.selectedSegment == Current) { [_desk clearFinished]; return; }
    if (_scope.selectedSegment == Recent && [alert(@"清空本机最近记录？",@"当前任务和收藏会保留。",@"清空最近") runModal]
        == NSAlertSecondButtonReturn && ![_desk removeRecent:nil]) issue(_desk.problem);
}
@end

NSView *EETerminalPage(NSRect frame) { return [[EETerminalView alloc] initWithFrame:frame]; }
