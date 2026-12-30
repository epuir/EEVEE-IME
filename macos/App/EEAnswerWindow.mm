#import "EEAnswerWindow.h"
#import "EEComposer.h"
#import "EEComposerChoices.h"
#import "EEChat.h"
#import "EEModel.h"
#import "EEWork.h"
#import "EEVault.h"

static NSMutableSet<EEAnswerWindow *> *windows;
static NSArray<NSValue *> *EEAnswerPages(NSString *item) {
    NSMutableArray *ranges=[NSMutableArray array];
    for (NSUInteger start=0;start<item.length;) {
        NSUInteger end=MIN(item.length,start+12000);
        if (end<item.length) {
            NSRange line=[item rangeOfString:@"\n" options:NSBackwardsSearch range:NSMakeRange(end-1200,1200)];
            if (line.location!=NSNotFound) end=NSMaxRange(line);
            end=NSMaxRange([item rangeOfComposedCharacterSequenceAtIndex:end-1]);
        }
        [ranges addObject:[NSValue valueWithRange:NSMakeRange(start,end-start)]];
        start=end;
    }
    return ranges.copy;
}

@implementation EEAnswerWindow {
    NSString *_question,*_service,*_bundle;
    NSRunningApplication *_origin;
    NSPopUpButton *_choose;
    NSTextView *_text;
    NSButton *_copy,*_follow,*_back;
    NSButton *_previous,*_next;
    NSTextField *_location;
    NSString *_whole;
    NSArray<NSValue *> *_pages;
    NSUInteger _page;
    NSArray<NSString *> *_items;
    EEModel *_running;
    NSTimer *_timeout;
    BOOL _closed;
}
- (instancetype)initWithQuestion:(NSString *)question bundle:(NSString *)bundle {
    if ((self=[super initWithWindow:nil])) {
        _question=question.copy;
        _service=EERecipient();
        _bundle=bundle.copy;
        if (!EEVaultOffline()) _origin=NSWorkspace.sharedWorkspace.frontmostApplication;
    }
    return self;
}
- (void)select:(id)sender {
    NSInteger i=_choose.indexOfSelectedItem;
    if (i<0 || (NSUInteger)i>=_items.count) return;
    _whole=_items[i];
    _pages=EEAnswerPages(_whole);
    _page=0;
    [self displayPage:nil];
    _follow.enabled=[EEChat canContinueQuestion:_question answer:_whole recipient:_service];
}
- (void)displayPage:(id)sender {
    if (!_pages.count || _closed) return;
    if (sender==_next && _page+1<_pages.count) ++_page;
    if (sender==_previous && _page) --_page;
    NSRange range=_pages[_page].rangeValue;
    _text.string=[_whole substringWithRange:range];
    [_text scrollRangeToVisible:NSMakeRange(0,0)];
    _previous.enabled=_page>0;
    _next.enabled=_page+1<_pages.count;
    _location.stringValue=[NSString stringWithFormat:@"第 %lu / %lu 页  ·  %lu–%lu / %lu",
        (unsigned long)_page+1,(unsigned long)_pages.count,(unsigned long)range.location+1,
        (unsigned long)NSMaxRange(range),(unsigned long)_whole.length];
}
- (void)copySelection:(id)sender {
    if (_closed || !_items.count || !_text.selectedRange.length) { NSBeep(); return; }
    [_text copy:sender];
}
- (void)copyAll:(id)sender {
    if (_closed || !_items.count) return;
    NSPasteboard *board=NSPasteboard.generalPasteboard;
    [board clearContents];
    if (![board setString:_whole forType:NSPasteboardTypeString]) NSBeep();
}
- (void)follow:(id)sender {
    if (!_closed && _items.count && [_service isEqual:EERecipient()])
        [EEChat continueQuestion:_question answer:_whole recipient:_service];
}
- (void)back:(id)sender {
    if (_closed || _origin.terminated || ![_origin.bundleIdentifier isEqual:_bundle] ||
        ![_origin activateWithOptions:0]) NSBeep();
}
- (BOOL)detachModel:(EEModel *)model choices:(NSArray<NSString *> *)choices selected:(NSUInteger)selected {
    if (_closed || _detached || windows.count>=8 || ![_service isEqual:EERecipient()] ||
        (!EEVaultOffline() && (_origin.terminated || ![_origin.bundleIdentifier isEqual:_bundle] ||
            _origin.processIdentifier!=NSWorkspace.sharedWorkspace.frontmostApplication.processIdentifier))) return NO;
    if (!windows) windows=[NSMutableSet set];
    [windows addObject:self];
    _detached=YES;
    _running=model;
    NSPanel *p=[[NSPanel alloc] initWithContentRect:NSMakeRect(0,0,540,338)
        styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskResizable|NSWindowStyleMaskMiniaturizable
        backing:NSBackingStoreBuffered defer:NO];
    p.releasedWhenClosed=NO;
    p.hidesOnDeactivate=NO;
    p.restorable=NO;
    p.sharingType=NSWindowSharingNone;
    p.delegate=self;
    p.contentMinSize=NSMakeSize(460,270);
    p.title=@"EEVEE · 独立预览 · 生成中，关闭即停止";
    self.window=p;
    _choose=[[NSPopUpButton alloc] initWithFrame:NSMakeRect(12,293,160,30) pullsDown:NO];
    _choose.target=self; _choose.action=@selector(select:);
    _choose.autoresizingMask=NSViewMinYMargin;
    _choose.enabled=NO;
    [p.contentView addSubview:_choose];
    NSTextField *hint=[NSTextField labelWithString:@"保留 15 分钟 · 切回原应用后请手动粘贴"];
    hint.frame=NSMakeRect(185,298,340,20);
    hint.autoresizingMask=NSViewMinYMargin|NSViewWidthSizable;
    [p.contentView addSubview:hint];
    _previous=[NSButton buttonWithTitle:@"上一页" target:self action:@selector(displayPage:)];
    _next=[NSButton buttonWithTitle:@"下一页" target:self action:@selector(displayPage:)];
    _location=[NSTextField labelWithString:@"等待完整回答…"];
    _previous.frame=NSMakeRect(12,48,80,28);
    _next.frame=NSMakeRect(92,48,80,28);
    _location.frame=NSMakeRect(184,52,340,20);
    _location.autoresizingMask=NSViewWidthSizable;
    _previous.enabled=_next.enabled=NO;
    [p.contentView addSubview:_previous];
    [p.contentView addSubview:_next];
    [p.contentView addSubview:_location];
    NSScrollView *scroll=[[NSScrollView alloc] initWithFrame:NSMakeRect(14,82,512,202)];
    scroll.autoresizingMask=NSViewWidthSizable|NSViewHeightSizable;
    scroll.hasVerticalScroller=YES;
    _text=[[NSTextView alloc] initWithFrame:scroll.contentView.bounds];
    _text.editable=NO; _text.selectable=YES; _text.richText=NO;
    _text.textContainerInset=NSMakeSize(9,9);
    _text.textContainer.widthTracksTextView=YES;
    _text.autoresizingMask=NSViewWidthSizable;
    _text.font=[NSFont systemFontOfSize:14];
    _text.string=_question;
    scroll.documentView=_text;
    [p.contentView addSubview:scroll];
    _copy=[NSButton buttonWithTitle:@"复制全文" target:self action:@selector(copyAll:)];
    _follow=[NSButton buttonWithTitle:@"转聊天" target:self action:@selector(follow:)];
    _back=[NSButton buttonWithTitle:@"切回原应用" target:self action:@selector(back:)];
    _copy.enabled=NO; _follow.enabled=NO; _back.enabled=_origin!=nil;
    CGFloat x=12;
    NSButton *selection=[NSButton buttonWithTitle:@"复制选中" target:self action:@selector(copySelection:)];
    for (NSButton *b in @[_copy,selection,_follow,_back]) {
        b.frame=NSMakeRect(x,12,108,32);
        [p.contentView addSubview:b];
        x+=109;
    }
    [p center];
    if (!EEVaultOffline()) [p orderFrontRegardless];
    __weak EEAnswerWindow *weak=self;
    _timeout=[NSTimer timerWithTimeInterval:900 repeats:NO block:^(NSTimer *timer) {
        (void)timer; [weak close];
    }];
    [NSRunLoop.mainRunLoop addTimer:_timeout forMode:NSRunLoopCommonModes];
    if (choices.count) {
        [self receive:choices error:nil];
        [_choose selectItemAtIndex:MIN(selected,choices.count-1)];
        [self select:nil];
    }
    return YES;
}
- (void)receive:(NSArray<NSString *> *)choices error:(NSString *)message {
    if (_closed || !_detached || ![_service isEqual:EERecipient()]) return;
    _running=nil;
    _items=EEComposerValues(choices,_question,_bundle,nil).copy;
    choices=_items;
    self.window.title=choices.count ? @"EEVEE · 独立预览" : @"EEVEE · 没有生成结果";
    [_choose removeAllItems];
    for (NSUInteger i=0;i<choices.count;++i)
        [_choose addItemWithTitle:[NSString stringWithFormat:@"方案 %lu / %lu",(unsigned long)i+1,(unsigned long)choices.count]];
    _copy.enabled=choices.count>0;
    _choose.enabled=choices.count>1;
    if (choices.count) [self select:nil];
    else {
        _location.stringValue=@"未收到完整回答";
        _text.string=message.length ? message : @"本次生成未完成";
    }
}
- (void)windowWillClose:(NSNotification *)note {
    _closed=YES;
    [_timeout invalidate]; _timeout=nil;
    [_running cancel]; _running=nil;
    _items=nil; _question=nil; _text.string=@"";
    _whole=nil; _pages=nil;
    [windows removeObject:self];
}
+ (void)closeAll {
    for (EEAnswerWindow *w in windows.copy) [w close];
}
@end

BOOL EETestAnswerWindow(void) {
    if (!EEVaultOffline() || ![EEComposer testParkedSessions]) return NO;
    NSString *longItem=[[@"" stringByPaddingToLength:11999 withString:@"字" startingAtIndex:0] stringByAppendingString:@"🌕尾部"];
    NSArray<NSValue *> *pages=EEAnswerPages(longItem);
    if (pages.count!=2 || ![[longItem substringWithRange:pages[1].rangeValue] isEqual:@"尾部"] ||
        NSMaxRange(pages[0].rangeValue)!=pages[1].rangeValue.location) return NO;
    EEAnswerWindow *w=[[EEAnswerWindow alloc] initWithQuestion:@"本地问题" bundle:@"org.example.Editor"];
    if (![w detachModel:nil choices:@[@"第一项",@"第二项"] selected:1] || !w.detached || ![windows containsObject:w]) return NO;
    NSTextView *text=[w valueForKey:@"text"];
    if (![text.string isEqual:@"第二项"]) return NO;
    [w close];
    [w receive:@[@"迟到结果"] error:nil];
    return ![windows containsObject:w] && !text.string.length;
}
