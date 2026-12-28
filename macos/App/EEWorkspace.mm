#import "EEWorkspace.h"
#import "EEWork.h"
#import "EETasks.h"

namespace {
NSString *const initialHint = @"点击「查询」时读取本机钥匙串。首次使用请先配置「外部连接」。";
NSString *const changedHint = @"连接已变化，请重新查询。";
}

// The manual view owns its request. It never creates an AI session or writes
// a result into the composing client, history, defaults or the clipboard.
@interface EEWorkspaceView : NSView <NSTextFieldDelegate>
@end

@implementation EEWorkspaceView {
    NSTextField *_caption, *_privacy, *_hint, *_person, *_personTitle, *_kindTitle, *_empty;
    NSSegmentedControl *_scope, *_kind;
    NSButton *_settings, *_go;
    NSProgressIndicator *_progress;
    NSScrollView *_scroll;
    NSTextView *_output;
    EETasks *_request;
    NSUInteger _generation;
    BOOL _busy;
}

- (BOOL)isFlipped { return YES; }
- (instancetype)initWithFrame:(NSRect)frame {
    if (!(self = [super initWithFrame:frame])) return nil;
    self.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable;
    _caption = [NSTextField labelWithString:@"未完成事项"];
    _caption.font = [NSFont systemFontOfSize:16 weight:NSFontWeightSemibold];
    _settings = [NSButton buttonWithTitle:@"外部连接…" target:self action:@selector(openSettings:)];
    _privacy = [NSTextField labelWithString:@"手动查单只访问任务系统，无需开启 AI 查询。姓名在本机匹配，结果不会发给模型。"];
    _personTitle = [NSTextField labelWithString:@"负责人"];
    _kindTitle = [NSTextField labelWithString:@"事项类型"];
    _scope = [NSSegmentedControl segmentedControlWithLabels:@[@"本人",@"指定姓名"]
        trackingMode:NSSegmentSwitchTrackingSelectOne target:self action:@selector(change:)];
    _scope.selectedSegment = 0;
    [_scope setAccessibilityLabel:_personTitle.stringValue];
    _person = [NSTextField textFieldWithString:@""];
    _person.placeholderString = @"任务系统中的完整姓名";
    _person.enabled = NO;
    _person.delegate = self;
    [_person setAccessibilityLabel:_person.placeholderString];
    _kind = [NSSegmentedControl segmentedControlWithLabels:@[@"全部",@"需求",@"Bug"]
        trackingMode:NSSegmentSwitchTrackingSelectOne target:self action:@selector(change:)];
    _kind.selectedSegment = 0;
    [_kind setAccessibilityLabel:_kindTitle.stringValue];
    _go = [NSButton buttonWithTitle:@"查询" target:self action:@selector(query:)];
    _go.bezelColor = NSColor.controlAccentColor;
    _progress = [NSProgressIndicator new];
    _progress.style = NSProgressIndicatorStyleSpinning;
    _progress.controlSize = NSControlSizeSmall;
    _progress.displayedWhenStopped = NO;
    _hint = [NSTextField labelWithString:initialHint];
    _empty = [NSTextField labelWithString:@"按负责人查看需求和 Bug，离开本页后清除结果。"];
    _empty.alignment = NSTextAlignmentCenter;
    for (NSTextField *label in @[_personTitle,_kindTitle,_privacy,_hint,_empty]) {
        label.font = [NSFont systemFontOfSize:12];
        label.textColor = NSColor.secondaryLabelColor;
        label.lineBreakMode = NSLineBreakByTruncatingTail;
    }
    _scroll = [NSScrollView new];
    _scroll.hasVerticalScroller = YES;
    _scroll.autohidesScrollers = YES;
    _scroll.borderType = NSBezelBorder;
    _output = [[NSTextView alloc] initWithFrame:NSMakeRect(0,0,frame.size.width,160)];
    _output.autoresizingMask = NSViewWidthSizable;
    _output.maxSize = NSMakeSize(CGFLOAT_MAX,CGFLOAT_MAX);
    _output.verticallyResizable = YES;
    _output.horizontallyResizable = NO;
    _output.textContainer.widthTracksTextView = YES;
    _output.textContainerInset = NSMakeSize(13,11);
    _output.richText = NO;
    _output.editable = NO;
    _output.selectable = YES;
    _output.allowsUndo = NO;
    _output.automaticTextCompletionEnabled = NO;
    _output.automaticTextReplacementEnabled = NO;
    _output.automaticLinkDetectionEnabled = NO;
    _output.automaticDataDetectionEnabled = NO;
    _output.continuousSpellCheckingEnabled = NO;
    _output.font = [NSFont systemFontOfSize:14];
    _output.textColor = NSColor.labelColor;
    [_output setAccessibilityLabel:@"查询结果"];
    _scroll.documentView = _output;
    for (NSView *v in @[_caption,_settings,_privacy,_personTitle,_kindTitle,_scope,_person,_kind,
                        _go,_scroll,_empty,_progress,_hint]) [self addSubview:v];
    return self;
}

- (void)layout {
    [super layout];
    CGFloat w = self.bounds.size.width, h = self.bounds.size.height;
    _caption.frame = NSMakeRect(0,3,w-140,24);
    _settings.frame = NSMakeRect(w-115,0,115,28);
    _privacy.frame = NSMakeRect(0,33,w,20);
    _personTitle.frame = NSMakeRect(0,67,128,19);
    _kindTitle.frame = NSMakeRect(w-251,67,160,19);
    _scope.frame = NSMakeRect(0,88,136,28);
    _person.frame = NSMakeRect(145,90,w-410,25);
    _kind.frame = NSMakeRect(w-254,88,166,28);
    _go.frame = NSMakeRect(w-78,88,78,29);
    _scroll.frame = NSMakeRect(0,132,w,MAX(64,h-180));
    _output.minSize = _scroll.contentSize;
    _empty.frame = NSMakeRect(10,NSMidY(_scroll.frame)-10,w-20,20);
    _progress.frame = NSMakeRect(0,h-34,16,16);
    _hint.frame = NSMakeRect(_busy ? 24 : 0,h-36,w-(_busy ? 24 : 0),21);
}

- (void)hint:(NSString *)message error:(BOOL)error {
    _hint.stringValue = message;
    _hint.textColor = error ? NSColor.systemRedColor : NSColor.secondaryLabelColor;
}
- (void)busy:(BOOL)busy {
    _busy = busy;
    _go.title = busy ? @"取消" : @"查询";
    _scope.enabled = _kind.enabled = !busy;
    _person.enabled = !busy && _scope.selectedSegment==1;
    if (busy) [_progress startAnimation:nil];
    else [_progress stopAnimation:nil];
    self.needsLayout = YES;
}
- (void)reset {
    ++_generation;
    [_request cancel];
    _request = nil;
    [self busy:NO];
    _output.string = @"";
    _empty.hidden = NO;
    _empty.stringValue = @"按负责人查看需求和 Bug，离开本页后清除结果。";
    [self hint:initialHint error:NO];
}
- (void)change:(id)sender {
    [self reset];
    if (sender == _scope && _person.enabled) [self.window makeFirstResponder:_person];
}
- (void)controlTextDidChange:(NSNotification *)notification {
    if (notification.object == _person) [self reset];
}
- (void)openSettings:(id)sender {
    [self reset];
    [EEWork settings];
}
- (EEWork *)connection { return [EEWork loadConnection]; }
- (BOOL)visiblePage {
    return self.window.isVisible && !self.window.isMiniaturized && self.superview != nil && !self.isHiddenOrHasHiddenAncestor;
}
- (BOOL)current:(NSUInteger)generation {
    return generation==_generation && [self visiblePage];
}
- (void)finish:(NSString *)text error:(BOOL)error {
    [self busy:NO];
    _request = nil;
    _output.string = text;
    [_output scrollRangeToVisible:NSMakeRange(0,0)];
    _empty.hidden = text.length>0;
    [self hint:error ? @"未取得清单，请核对查询条件和外部连接。" : @"结果仅在本页显示。离开工作空间后自动清除。"
         error:error];
}
- (void)query:(id)sender {
    BOOL cancel = _busy;
    [self reset];
    if (cancel) { [self hint:@"已取消查询。" error:NO]; return; }
    NSUInteger ticket = _generation;
    if (![self current:ticket]) return;
    BOOL mine = _scope.selectedSegment==0;
    NSString *person = mine ? @"" : [_person.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet];
    if (!mine && (!person.length || person.length>64 ||
        [person rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location!=NSNotFound ||
        [person rangeOfCharacterFromSet:NSCharacterSet.newlineCharacterSet].location!=NSNotFound)) {
        [self hint:@"请填写一位负责人在任务系统中的完整姓名，最多 64 个字符。" error:YES];
        [self.window makeFirstResponder:_person];
        return;
    }
    NSInteger type = _kind.selectedSegment;
    [self busy:YES];
    _empty.stringValue = @"正在查询未完成事项…";
    [self hint:@"正在读取已连接的任务系统…" error:NO];
    // Keychain access can show a system dialog. Recheck the page afterwards.
    EEWork *work = [self connection];
    if (![self current:ticket]) {
        if (ticket == _generation) [self reset];
        return;
    }
    if (!work || !work.connected) {
        [self finish:work ? @"请先在「外部连接」中测试并保存只读连接。" : @"无法读取连接，请检查本机登录钥匙串。"
               error:YES];
        return;
    }
    BOOL req = type!=2 && work.requirements, bugs = type!=1 && work.bugs;
    if (!req && !bugs) {
        [self finish:@"连接没有提供所选类型的只读列表，请切换类型或重新测试连接。" error:YES];
        return;
    }
    _request = [work localClient];
    if (!_request) { [self finish:changedHint error:YES]; return; }
    __weak EEWorkspaceView *weak = self;
    [_request queryPerson:person requirements:req bugs:bugs valid:^BOOL {
        return [weak current:ticket] && work.connected;
    } completion:^(NSString *local, NSString *json) {
        EEWorkspaceView *owner = weak;
        if (!owner || ticket != owner->_generation) return;
        if (![owner current:ticket]) { [owner reset]; return; }
        if (!work.connected) { [owner finish:changedHint error:YES]; return; }
        if (type==0 && (!req || !bugs))
            local = [NSString stringWithFormat:@"此连接仅提供%@列表。\n\n%@",req ? @"需求" : @"Bug",local];
        [owner finish:local error:!json.length && ![local containsString:@"未找到符合条件"]];
    }];
}

- (void)viewWillMoveToWindow:(NSWindow *)window {
    if (self.window && self.window!=window) {
        [NSNotificationCenter.defaultCenter removeObserver:self name:NSWindowWillCloseNotification object:self.window];
        [NSNotificationCenter.defaultCenter removeObserver:self name:NSWindowDidMiniaturizeNotification object:self.window];
        [self reset];
    }
    [super viewWillMoveToWindow:window];
}
- (void)viewDidMoveToWindow {
    [super viewDidMoveToWindow];
    if (self.window) {
        for (NSNotificationName name in @[NSWindowWillCloseNotification,NSWindowDidMiniaturizeNotification])
            [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(closing:) name:name object:self.window];
    }
}
- (void)closing:(NSNotification *)notification { [self reset]; }
- (void)viewDidHide { [super viewDidHide]; [self reset]; }
- (void)dealloc { [_request cancel]; }
@end

NSView *EEWorkspacePage(NSRect frame) { return [[EEWorkspaceView alloc] initWithFrame:frame]; }
