#import "EEAnswerWindow.h"
#import "EEChat.h"
#import "EEModel.h"
#import "EEWork.h"
#import "EEVault.h"

static NSMutableSet<EEAnswerWindow *> *windows;

@implementation EEAnswerWindow {
    NSString *_question,*_service,*_bundle;
    NSRunningApplication *_origin;
    NSPopUpButton *_choose;
    NSTextView *_text;
    NSButton *_copy,*_follow,*_back;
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
    _text.string=_items[i];
    [_text scrollRangeToVisible:NSMakeRange(0,0)];
    _follow.enabled=[EEChat canContinueQuestion:_question answer:_text.string recipient:_service];
}
- (void)copyAll:(id)sender {
    if (_closed || !_items.count) return;
    NSPasteboard *board=NSPasteboard.generalPasteboard;
    [board clearContents];
    if (![board setString:_text.string forType:NSPasteboardTypeString]) NSBeep();
}
- (void)follow:(id)sender {
    if (!_closed && _items.count && [_service isEqual:EERecipient()])
        [EEChat continueQuestion:_question answer:_text.string recipient:_service];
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
    NSScrollView *scroll=[[NSScrollView alloc] initWithFrame:NSMakeRect(14,55,512,229)];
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
    for (NSButton *b in @[_copy,_follow,_back]) {
        b.frame=NSMakeRect(x,12,115,32);
        [p.contentView addSubview:b];
        x+=117;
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
    _items=choices.copy;
    self.window.title=choices.count ? @"EEVEE · 独立预览" : @"EEVEE · 没有生成结果";
    [_choose removeAllItems];
    for (NSUInteger i=0;i<choices.count;++i)
        [_choose addItemWithTitle:[NSString stringWithFormat:@"方案 %lu / %lu",(unsigned long)i+1,(unsigned long)choices.count]];
    _copy.enabled=choices.count>0;
    _choose.enabled=choices.count>1;
    if (choices.count) [self select:nil];
    else _text.string=message.length ? message : @"本次生成未完成";
}
- (void)windowWillClose:(NSNotification *)note {
    _closed=YES;
    [_timeout invalidate]; _timeout=nil;
    [_running cancel]; _running=nil;
    _items=nil; _question=nil; _text.string=@"";
    [windows removeObject:self];
}
+ (void)closeAll {
    for (EEAnswerWindow *w in windows.copy) [w close];
}
@end

BOOL EETestAnswerWindow(void) {
    if (!EEVaultOffline()) return NO;
    EEAnswerWindow *w=[[EEAnswerWindow alloc] initWithQuestion:@"本地问题" bundle:@"org.example.Editor"];
    if (![w detachModel:nil choices:@[@"第一项",@"第二项"] selected:1] || !w.detached || ![windows containsObject:w]) return NO;
    NSTextView *text=[w valueForKey:@"text"];
    if (![text.string isEqual:@"第二项"]) return NO;
    [w close];
    [w receive:@[@"迟到结果"] error:nil];
    return ![windows containsObject:w] && !text.string.length;
}
