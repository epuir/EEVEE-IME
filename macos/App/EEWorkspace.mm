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
    NSSegmentedControl *_scope, *_kind, *_date;
    NSTextField *_keyword;
    NSPopUpButton *_selection;
    NSButton *_settings, *_go, *_detail;
    NSProgressIndicator *_progress;
    NSScrollView *_scroll;
    NSTextView *_output;
    EETasks *_request;
    EEWork *_work;
    NSArray<NSDictionary *> *_rows;
    NSUInteger _generation;
    BOOL _busy;
}

- (BOOL)isFlipped { return YES; }
- (instancetype)initWithFrame:(NSRect)frame {
    if (!(self = [super initWithFrame:frame])) return nil;
    self.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable;
    _caption = [NSTextField labelWithString:@"外部任务"];
    _caption.font = [NSFont systemFontOfSize:16 weight:NSFontWeightSemibold];
    _settings = [NSButton buttonWithTitle:@"外部连接…" target:self action:@selector(openSettings:)];
    _privacy = [NSTextField labelWithString:@"手动查询只访问任务系统。支持搜索的工具会收到关键词，姓名和日期在本机筛选。"];
    _personTitle = [NSTextField labelWithString:@"负责人"];
    _kindTitle = [NSTextField labelWithString:@"事项类型"];
    _scope = [NSSegmentedControl segmentedControlWithLabels:@[@"本人",@"指定姓名",@"不限"]
        trackingMode:NSSegmentSwitchTrackingSelectOne target:self action:@selector(change:)];
    _scope.selectedSegment = 2;
    [_scope setAccessibilityLabel:_personTitle.stringValue];
    _person = [NSTextField textFieldWithString:@""];
    _person.placeholderString = @"任务系统中的完整姓名";
    _person.enabled = NO;
    _person.delegate = self;
    [_person setAccessibilityLabel:_person.placeholderString];
    _kind = [NSSegmentedControl segmentedControlWithLabels:@[@"任务",@"需求",@"Bug",@"迭代"]
        trackingMode:NSSegmentSwitchTrackingSelectOne target:self action:@selector(change:)];
    _kind.selectedSegment = 0;
    [_kind setAccessibilityLabel:_kindTitle.stringValue];
    _keyword=[NSTextField textFieldWithString:@""];
    _keyword.placeholderString=@"关键词、我的任务或本周到期的任务";
    _keyword.delegate=self;
    [_keyword setAccessibilityLabel:@"任务关键词"];
    _date=[NSSegmentedControl segmentedControlWithLabels:@[@"不限",@"今天",@"本周",@"已过期"]
        trackingMode:NSSegmentSwitchTrackingSelectOne target:self action:@selector(change:)];
    _date.selectedSegment=0;
    [_date setAccessibilityLabel:@"截止日期"];
    _selection=[[NSPopUpButton alloc] initWithFrame:NSZeroRect pullsDown:NO];
    _selection.target=self;
    _selection.action=@selector(selectResult:);
    [_selection setAccessibilityLabel:@"选择查询结果"];
    _selection.enabled=NO;
    _detail=[NSButton buttonWithTitle:@"读取详情" target:self action:@selector(detail:)];
    _detail.hidden=YES;
    _go = [NSButton buttonWithTitle:@"查询" target:self action:@selector(query:)];
    _go.bezelColor = NSColor.controlAccentColor;
    _progress = [NSProgressIndicator new];
    _progress.style = NSProgressIndicatorStyleSpinning;
    _progress.controlSize = NSControlSizeSmall;
    _progress.displayedWhenStopped = NO;
    _hint = [NSTextField labelWithString:initialHint];
    _empty = [NSTextField labelWithString:@"查看需求、Bug 和迭代。离开本页后清除结果。"];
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
                        _go,_scroll,_empty,_progress,_hint,_keyword,_date,_selection,_detail]) [self addSubview:v];
    return self;
}

- (void)layout {
    [super layout];
    CGFloat w = self.bounds.size.width, h = self.bounds.size.height;
    _caption.frame = NSMakeRect(0,3,w-140,24);
    _settings.frame = NSMakeRect(w-115,0,115,28);
    _privacy.frame = NSMakeRect(0,33,w,20);
    _personTitle.frame = NSMakeRect(0,58,128,19);
    _kindTitle.frame = NSMakeRect(w-224,58,160,19);
    _scope.frame = NSMakeRect(0,79,182,28);
    _person.frame = NSMakeRect(188,80,w-422,25);
    _kind.frame = NSMakeRect(w-227,79,227,28);
    _keyword.frame = NSMakeRect(0,117,w-315,25);
    _date.frame = NSMakeRect(w-308,115,224,28);
    _go.frame = NSMakeRect(w-78,115,78,29);
    _selection.frame = NSMakeRect(0,152,w-112,28);
    _detail.frame = NSMakeRect(w-107,152,107,28);
    _scroll.frame = NSMakeRect(0,187,w,MAX(64,h-235));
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
    _kind.enabled = _date.enabled = _keyword.enabled = !busy;
    _scope.enabled = !busy && _kind.selectedSegment!=3;
    _person.enabled = _scope.enabled && _scope.selectedSegment==1;
    _selection.enabled = !busy && _rows.count;
    _detail.enabled = !busy;
    if (busy) [_progress startAnimation:nil];
    else [_progress stopAnimation:nil];
    self.needsLayout = YES;
}
- (void)reset {
    ++_generation;
    [_request cancel];
    _request = nil;
    _rows=nil;
    _work=nil;
    [_selection removeAllItems];
    _detail.hidden=YES;
    [self busy:NO];
    _output.string = @"";
    _empty.hidden = NO;
    _empty.stringValue = @"查看需求、Bug 和迭代。离开本页后清除结果。";
    [self hint:initialHint error:NO];
}
- (void)change:(id)sender {
    if (sender==_kind) _keyword.stringValue=@"";
    [self reset];
    if (sender == _scope && _person.enabled) [self.window makeFirstResponder:_person];
}
- (void)controlTextDidChange:(NSNotification *)notification {
    if (notification.object == _person || notification.object == _keyword) [self reset];
}
- (void)openSettings:(id)sender {
    [self reset];
    for (NSInteger i=0;i<_kind.segmentCount;i++) [_kind setEnabled:YES forSegment:i];
    _kind.selectedSegment=0;
    [self busy:NO];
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
- (BOOL)checkResponse:(NSUInteger)ticket {
    if (ticket!=_generation) return NO;
    if (![self visiblePage]) { [self reset]; return NO; }
    if (!_work.connected) {
        [self reset];
        [self finish:changedHint error:YES];
        return NO;
    }
    return YES;
}
- (NSDictionary *)selectedRow {
    NSInteger index=_selection.indexOfSelectedItem-1;
    return index>=0 && (NSUInteger)index<_rows.count ? _rows[index] : nil;
}
- (void)selectResult:(id)sender {
    if (!_work.connected) { [self reset]; [self finish:changedHint error:YES]; return; }
    NSDictionary *row=[self selectedRow];
    _detail.hidden=![row[@"identifier"] length];
    if (row) {
        [self finish:[NSString stringWithFormat:@"%@\n\n%@",row[@"summary"],row[@"body"]] error:NO];
        return;
    }
    [self finish:_rows.count ? [[_rows valueForKey:@"summary"] componentsJoinedByString:@"\n\n"] :
        @"本次返回的记录中没有匹配项。" error:NO];
    [self hint:@"仅筛选本次返回的记录，可能存在分页或同名。选择单条查看详情。" error:NO];
}
- (void)detail:(id)sender {
    NSDictionary *row=[self selectedRow];
    if (_busy || ![row[@"identifier"] length]) return;
    NSUInteger ticket=++_generation;
    if (![self checkResponse:ticket]) return;
    _request=[_work localClient];
    if (!_request) { [self reset]; [self finish:changedHint error:YES]; return; }
    [self busy:YES];
    [self hint:@"正在读取所选事项详情…" error:NO];
    __weak EEWorkspaceView *weak=self;
    EEWork *work=_work;
    [_request detail:row valid:^BOOL {
        return [weak current:ticket] && work.connected;
    } completion:^(NSString *body, NSString *error) {
        EEWorkspaceView *owner=weak;
        if (![owner checkResponse:ticket]) return;
        [owner finish:error.length ? error : body error:error.length>0];
    }];
}
- (void)query:(id)sender {
    BOOL cancel = _busy;
    [self reset];
    if (cancel) { [self hint:@"已取消查询。" error:NO]; return; }
    NSUInteger ticket = _generation;
    if (![self current:ticket]) return;
    NSInteger type=_kind.selectedSegment;
    NSString *keyword=[_keyword.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (keyword.length>256 || [keyword rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location!=NSNotFound) {
        [self hint:@"请输入 256 字以内的单行关键词。" error:YES]; return;
    }
    NSString *question=[keyword stringByReplacingOccurrencesOfString:@" " withString:@""];
    if (type!=3 && question.length &&
        [question rangeOfString:@"^(?:我的?|本人)?(?:今天|今日|本周|这周|已过期|已过截止日|逾期)?(?:到期|截止)?(?:有哪些|有什么|的)?(?:任务|需求|Bug|工单|单子)[？?]?$"
                         options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound &&
        [question rangeOfString:@"我|本人|今天|今日|本周|这周|已过|逾期" options:NSRegularExpressionSearch].location!=NSNotFound) {
        if ([question hasPrefix:@"我"] || [question hasPrefix:@"本人"]) _scope.selectedSegment=0;
        if ([question containsString:@"今"]) _date.selectedSegment=EETaskToday;
        else if ([question containsString:@"周"]) _date.selectedSegment=EETaskWeek;
        else if ([question containsString:@"过"] || [question containsString:@"逾期"]) _date.selectedSegment=EETaskOverdue;
        if (!type && [question containsString:@"需求"] && [_kind isEnabledForSegment:1]) type=_kind.selectedSegment=1;
        if (!type && [question.lowercaseString containsString:@"bug"] && [_kind isEnabledForSegment:2]) type=_kind.selectedSegment=2;
        keyword=@"";
        _keyword.stringValue=@"";
    }
    NSString *person=nil;
    if (type!=3 && _scope.selectedSegment==0) person=@"";
    if (type!=3 && _scope.selectedSegment==1) {
        person=[_person.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet];
        if (!person.length || person.length>64 || [person rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location!=NSNotFound ||
            [person rangeOfCharacterFromSet:NSCharacterSet.newlineCharacterSet].location!=NSNotFound) {
            [self hint:@"请填写一位负责人在任务系统中的完整姓名，最多 64 个字符。" error:YES];
            [self.window makeFirstResponder:_person];
            return;
        }
    }
    [self busy:YES];
    _empty.stringValue = @"正在读取列表…";
    [self hint:@"正在读取已连接的任务系统…" error:NO];
    EEWork *work=[self connection];
    if (![self current:ticket]) {
        if (ticket==_generation) [self reset];
        return;
    }
    if (!work.connected) {
        [self finish:work ? @"请先在「外部连接」中测试并保存只读连接。" : @"无法读取连接，请检查本机登录钥匙串。" error:YES];
        return;
    }
    NSArray *available=work.localKinds;
    NSMutableArray *kinds=[NSMutableArray array];
    for (NSInteger i=1;i<=3;i++) {
        NSString *kind=[_kind labelForSegment:i];
        BOOL enabled=[available containsObject:kind];
        [_kind setEnabled:enabled forSegment:i];
        if (enabled && (type==i || (type==0 && i!=3))) [kinds addObject:kind];
    }
    if (!type && [available containsObject:@"任务"]) [kinds addObject:@"任务"];
    if (!type && !kinds.count && [available containsObject:@"迭代"]) {
        _kind.selectedSegment=3;
        [kinds addObject:@"迭代"];
        person=nil;
    }
    if (!kinds.count) {
        _kind.selectedSegment=0;
        [self finish:@"连接没有提供所选类型的只读列表，请切换类型或重新测试连接。" error:YES];
        return;
    }
    _work=work;
    _request=[work localClient];
    if (!_request) { [self finish:changedHint error:YES]; return; }
    __weak EEWorkspaceView *weak=self;
    [_request browse:kinds person:person keyword:keyword date:(EETaskDate)_date.selectedSegment valid:^BOOL {
        return [weak current:ticket] && work.connected;
    } completion:^(NSArray<NSDictionary *> *rows, NSString *error) {
        EEWorkspaceView *owner=weak;
        if (![owner checkResponse:ticket]) return;
        if (error.length) { [owner finish:error error:YES]; return; }
        owner->_rows=rows;
        [owner->_selection addItemWithTitle:[NSString stringWithFormat:@"全部结果（%lu）",(unsigned long)rows.count]];
        NSUInteger index=0;
        for (NSDictionary *row in rows)
            [owner->_selection addItemWithTitle:[NSString stringWithFormat:@"%lu. %@",(unsigned long)++index,row[@"title"]]];
        [owner->_selection selectItemAtIndex:rows.count==1 ? 1 : 0];
        [owner selectResult:nil];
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
