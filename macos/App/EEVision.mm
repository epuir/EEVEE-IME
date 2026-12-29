#import "EEVision.h"

@interface EEVisionPanel : NSPanel
@end
@implementation EEVisionPanel
- (BOOL)canBecomeKeyWindow { return NO; }
- (BOOL)canBecomeMainWindow { return NO; }
@end

@interface EEVisionButton : NSButton
@end
@implementation EEVisionButton
- (BOOL)acceptsFirstMouse:(NSEvent *)event { return YES; }
@end

@implementation EEVision {
    NSPanel *_window;
    NSTimer *_timer;
    NSTimeInterval _deadline;
    BOOL (^_valid)(void);
    void (^_reply)(BOOL, EEWritingMode);
}
- (void)dealloc { [_timer invalidate]; [_window orderOut:nil]; }
- (void)close {
    [_timer invalidate];
    _timer = nil;
    [_window orderOut:nil];
    _window = nil;
    _reply = nil;
    _valid = nil;
}
- (BOOL)current {
    return _valid && NSProcessInfo.processInfo.systemUptime < _deadline && _valid();
}
- (void)click:(NSButton *)button {
    void (^action)(BOOL, EEWritingMode) = _reply;
    BOOL send = button && button.tag >= 0 && [self current];
    [self close];
    if (action) action(send, (EEWritingMode)button.tag);
}
- (void)preview:(NSData *)jpeg details:(NSString *)details recipient:(NSString *)recipient
      deepSeek:(BOOL)deepSeek valid:(BOOL (^)(void))valid
         reply:(void (^)(BOOL, EEWritingMode))reply {
    [self close];
    NSImage *image = [[NSImage alloc] initWithData:jpeg];
    if (!image || !valid()) { reply(NO, EEWritingSelected); return; }
    _valid = [valid copy];
    _reply = [reply copy];
    _deadline = NSProcessInfo.processInfo.systemUptime + 30;
    CGFloat width = 700, height = MIN(598.0, NSHeight(NSScreen.mainScreen.visibleFrame)-18);
    _window = [[EEVisionPanel alloc] initWithContentRect:NSMakeRect(0,0,width,height)
        styleMask:NSWindowStyleMaskBorderless | NSWindowStyleMaskNonactivatingPanel
        backing:NSBackingStoreBuffered defer:NO];
    _window.level = NSStatusWindowLevel + 1;
    _window.hidesOnDeactivate = NO;
    _window.releasedWhenClosed = NO;
    _window.sharingType = NSWindowSharingNone;
    _window.restorable = NO;
    _window.collectionBehavior = NSWindowCollectionBehaviorFullScreenAuxiliary | NSWindowCollectionBehaviorCanJoinAllSpaces;
    _window.backgroundColor = NSColor.windowBackgroundColor;
    NSView *root = _window.contentView;
    NSTextField *title = [NSTextField labelWithString:
        [@"截图补全   ·   " stringByAppendingString:recipient]];
    title.font = [NSFont boldSystemFontOfSize:15];
    title.frame = NSMakeRect(16,height-35,width-32,23);
    title.lineBreakMode = NSLineBreakByTruncatingMiddle;
    title.toolTip = recipient;
    [root addSubview:title];
    NSImageView *view = [NSImageView imageViewWithImage:image];
    view.frame = NSMakeRect(16,193,width-32,MAX(20,height-237));
    view.imageScaling = NSImageScaleProportionallyUpOrDown;
    [root addSubview:view];
    NSScrollView *scroll = [[NSScrollView alloc] initWithFrame:NSMakeRect(16,105,width-32,80)];
    scroll.hasVerticalScroller = YES;
    NSTextView *note = [[NSTextView alloc] initWithFrame:NSMakeRect(0,0,scroll.contentSize.width,80)];
    note.editable = NO;
    note.selectable = NO;
    note.verticallyResizable = YES;
    note.textContainer.widthTracksTextView = YES;
    note.font = [NSFont systemFontOfSize:13];
    note.string = details;
    scroll.documentView = note;
    [root addSubview:scroll];
    NSTextField *tip = [NSTextField wrappingLabelWithString:deepSeek ?
        @"选「仅 Flash」直接发送图文。选 Pro 会调用两次，Flash 看图，Pro 只读摘要和上方文字。\n请检查画面中的隐私信息。按 Esc、切换窗口或等待 30 秒取消。" :
        @"确认后将此图和上方文字发给当前服务，模型需支持图片。\n请检查画面中的隐私信息。按 Esc、切换窗口或等待 30 秒取消。"];
    tip.frame = NSMakeRect(16,57,width-32,40);
    [root addSubview:tip];
    NSArray *options = deepSeek ? @[@"取消",@"仅 Flash",@"Pro 不思考",@"Pro 轻量",@"Pro 深度",@"Pro Max"] :
        @[@"取消",@"确认发送图文"];
    CGFloat w = deepSeek ? 110 : 160;
    for (NSUInteger i=0; i<options.count; ++i) {
        EEVisionButton *b = [[EEVisionButton alloc] initWithFrame:NSMakeRect(width-16-w*(options.count-i),14,w,32)];
        b.bezelStyle = NSBezelStyleRounded;
        b.title = options[i];
        b.tag = !i ? -1 : deepSeek ? (NSInteger)i : EEWritingSelected;
        b.target = self;
        b.action = @selector(click:);
        [root addSubview:b];
    }
    [_window center];
    [_window orderFrontRegardless];
    __weak EEVision *weak = self;
    _timer = [NSTimer timerWithTimeInterval:0.3 repeats:YES block:^(NSTimer *timer) {
        EEVision *preview = weak;
        if (!preview || timer != preview->_timer) { [timer invalidate]; return; }
        if (![preview current]) [preview click:nil];
    }];
    [NSRunLoop.mainRunLoop addTimer:_timer forMode:NSRunLoopCommonModes];
}
@end
