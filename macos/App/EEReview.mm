#import "EEReview.h"
#import "EEVault.h"
#import <AppKit/AppKit.h>
#include <mach/mach_time.h>

static double now() {
    mach_timebase_info_data_t timebase;
    mach_timebase_info(&timebase);
    return mach_continuous_time()*(double)timebase.numer/timebase.denom/1e9;
}

// This panel cannot take keyboard focus from the IMK client. Only a click on
// the explicit action can accept. Changing clients or closing cancels the turn.
@interface EEReviewPanel : NSPanel
@end
@implementation EEReviewPanel
- (BOOL)canBecomeKeyWindow { return NO; }
- (BOOL)canBecomeMainWindow { return NO; }
@end
@interface EEReviewButton : NSButton
@end
@implementation EEReviewButton
- (BOOL)acceptsFirstMouse:(NSEvent *)event { return YES; }
@end
@interface EEReviewConsent : NSObject
- (void)show:(NSString *)title text:(NSString *)text action:(NSString *)action valid:(BOOL (^)(void))valid
    reply:(void (^)(BOOL))reply;
@end
static EEReviewConsent *consent;
@implementation EEReviewConsent {
    EEReviewPanel *_window;
    NSTimer *_timer;
    BOOL (^_valid)(void);
    void (^_reply)(BOOL);
}
- (void)close:(NSButton *)sender {
    if (consent!=self) return;
    BOOL agreed = sender && sender.tag==1 && _valid();
    void (^reply)(BOOL) = _reply;
    [_timer invalidate];
    [_window orderOut:nil];
    _valid = nil;
    _reply = nil;
    _window = nil;
    consent = nil;
    if (reply) reply(agreed);
}
- (void)show:(NSString *)title text:(NSString *)text action:(NSString *)action valid:(BOOL (^)(void))valid
    reply:(void (^)(BOOL))reply {
    _valid = [valid copy];
    _reply = [reply copy];
    _window = [[EEReviewPanel alloc] initWithContentRect:NSMakeRect(0,0,580,355)
        styleMask:NSWindowStyleMaskBorderless|NSWindowStyleMaskNonactivatingPanel backing:NSBackingStoreBuffered defer:NO];
    _window.sharingType = NSWindowSharingNone;
    _window.level = NSStatusWindowLevel+1;
    _window.hidesOnDeactivate = NO;
    _window.restorable = NO;
    _window.releasedWhenClosed = NO;
    _window.collectionBehavior = NSWindowCollectionBehaviorFullScreenAuxiliary|NSWindowCollectionBehaviorCanJoinAllSpaces;
    NSTextField *label = [NSTextField wrappingLabelWithString:title];
    label.font = [NSFont boldSystemFontOfSize:14];
    label.frame = NSMakeRect(18,288,544,51);
    [_window.contentView addSubview:label];
    NSScrollView *scroll = [[NSScrollView alloc] initWithFrame:NSMakeRect(18,64,544,217)];
    scroll.hasVerticalScroller = YES;
    scroll.borderType = NSBezelBorder;
    NSTextView *preview = [[NSTextView alloc] initWithFrame:scroll.contentView.bounds];
    preview.editable = NO;
    preview.selectable = NO;
    preview.autoresizingMask = NSViewWidthSizable;
    preview.textContainer.widthTracksTextView = YES;
    preview.textContainerInset = NSMakeSize(7,7);
    preview.font = [NSFont systemFontOfSize:13];
    preview.string = text;
    scroll.documentView = preview;
    [_window.contentView addSubview:scroll];
    NSArray *buttons = action ? @[@"取消",action] : @[@"关闭"];
    for (NSUInteger i=0; i<buttons.count; ++i) {
        EEReviewButton *b = [[EEReviewButton alloc] initWithFrame:NSMakeRect(410-152*(buttons.count-i-1),15,154,32)];
        b.title = buttons[i];
        b.bezelStyle = NSBezelStyleRounded;
        b.tag = i;
        b.target = self;
        b.action = @selector(close:);
        [_window.contentView addSubview:b];
    }
    [_window center];
    [_window orderFrontRegardless];
    double stop = now()+(action ? 60 : 12);
    __weak EEReviewConsent *weak = self;
    _timer = [NSTimer timerWithTimeInterval:0.5 repeats:YES block:^(NSTimer *timer) {
        EEReviewConsent *owner = weak;
        if (!owner || owner->_timer!=timer) { [timer invalidate]; return; }
        if (now()>=stop || !owner->_valid()) [owner close:nil];
    }];
    [NSRunLoop.mainRunLoop addTimer:_timer forMode:NSRunLoopCommonModes];
}
@end

BOOL EEReviewVisible(void) { return consent!=nil; }
void EEReview(NSString *title, NSString *text, NSString *action, BOOL (^valid)(void), void (^reply)(BOOL)) {
    if (consent || EEVaultOffline() || !valid()) { if (reply) reply(NO); return; }
    consent = [EEReviewConsent new];
    [consent show:title text:text action:action valid:valid reply:reply];
}
