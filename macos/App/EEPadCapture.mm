#import "EEPadCapture.h"
#import "EEPadTarget.h"
#import "EECapture.h"
#import "EECrop.h"
#import "EEModel.h"
#import "EEModelRouting.h"
#import "EEWork.h"
#import "EEVault.h"
#include <initializer_list>

namespace {
NSString *const changed=@"窗口、输入位置、服务或权限已变，任务已停止。已经提交的部分可能计费。";
enum class Stage { Idle, Switching, Capturing, Reviewing, Sending };

bool retainRequest(Stage stage,bool attached,bool permitted,bool exact,bool front,bool panel) {
    if (stage==Stage::Idle || !attached || !permitted) return false;
    if (stage==Stage::Switching && panel) return true;
    return front && exact;
}
bool reviewed(Stage stage,NSArray<NSData *> *images) {
    // nil cancels. An empty array comes only from the crop tool's explicit
    // text-only button, never from a failed or missing screenshot.
    if (stage!=Stage::Reviewing || !images || images.count>4) return false;
    for (NSData *image in images) if (!image.length || image.length>2000000) return false;
    return true;
}
}

@interface EEPadProgress : NSPanel
@end
@implementation EEPadProgress
- (BOOL)canBecomeKeyWindow { return NO; }
- (BOOL)canBecomeMainWindow { return NO; }
@end

@implementation EEPadCapture {
    EEPadTarget *_target;
    Stage _stage;
    BOOL (^_valid)(void);
    void (^_failed)(NSString *);
    void (^_ready)(NSArray<NSData *> *);
    NSString *_prompt;
    BOOL _mayReview;
    EECrop *_crop;
    EEPadProgress *_progress;
    NSTimer *_timer;
    NSTimeInterval _deadline;
}
- (BOOL)active { return _stage!=Stage::Idle; }
- (BOOL)current {
    if (![self active] || EEVaultOffline()) return NO;
    BOOL attached=_valid && _valid() && NSProcessInfo.processInfo.systemUptime<=_deadline;
    BOOL allowed=attached && _target.canCapture && [EECapture authorized];
    BOOL panel=[NSWorkspace.sharedWorkspace.frontmostApplication isEqual:NSRunningApplication.currentApplication];
    BOOL front=[_target isCaptureOrigin];
    return retainRequest(_stage,attached,allowed,allowed && front && [_target matchesCaptureOrigin],front,panel);
}
- (void)close {
    _stage=Stage::Idle;
    [_timer invalidate];
    _timer=nil;
    [_crop close];
    _crop=nil;
    [_progress close];
    _progress=nil;
    if (!EEVaultOffline()) [NSWorkspace.sharedWorkspace.notificationCenter removeObserver:self];
    _valid=nil;
    _ready=nil;
    _failed=nil;
    _prompt=nil;
    _target=nil;
}
- (void)returnToPanel {
    BOOL restore=[self active] && [_target isCaptureOrigin] && [_target matchesCaptureOrigin];
    [self close];
    if (restore) [NSApp activateIgnoringOtherApps:YES];
}
- (void)fail:(NSString *)message {
    void (^report)(NSString *)=_failed;
    if (!report) return;
    [self returnToPanel];
    report(message);
}
- (void)cancel:(id)sender {
    [self fail:_stage==Stage::Sending ? @"已停止等待。已经提交的请求可能计费。" : @"已取消，未发送截图。"];
}
- (void)switched:(NSNotification *)note {
    if ([note.name isEqual:NSWorkspaceDidActivateApplicationNotification] && [_target isCaptureOrigin] &&
        [note.userInfo[NSWorkspaceApplicationKey] isEqual:NSWorkspace.sharedWorkspace.frontmostApplication]) return;
    // A third app or a locked session must never be brought back by us.
    void (^report)(NSString *)=_failed;
    [self close];
    if (report) report(changed);
}
- (void)showProgress {
    _progress=[[EEPadProgress alloc] initWithContentRect:NSMakeRect(0,0,340,58)
        styleMask:NSWindowStyleMaskNonactivatingPanel|NSWindowStyleMaskBorderless
        backing:NSBackingStoreBuffered defer:NO];
    _progress.releasedWhenClosed=NO;
    _progress.hidesOnDeactivate=NO;
    _progress.sharingType=NSWindowSharingNone;
    _progress.level=NSStatusWindowLevel+1;
    _progress.hasShadow=YES;
    _progress.collectionBehavior=NSWindowCollectionBehaviorCanJoinAllSpaces|NSWindowCollectionBehaviorFullScreenAuxiliary;
    NSTextField *label=[NSTextField labelWithString:@"正在生成，请保持原窗口在前台…"];
    label.frame=NSMakeRect(14,18,225,21);
    [_progress.contentView addSubview:label];
    NSButton *stop=[NSButton buttonWithTitle:@"取消" target:self action:@selector(cancel:)];
    stop.frame=NSMakeRect(242,12,86,33);
    [_progress.contentView addSubview:stop];
    [_progress center];
    [_progress orderFrontRegardless];
}
- (void)capture {
    _stage=Stage::Capturing;
    _deadline=NSProcessInfo.processInfo.systemUptime+30;
    __weak EEPadCapture *weak=self;
    BOOL (^valid)(void)=^BOOL { return [weak current]; };
    NSRect focus=[_target focusArea];
    [EECapture captureApplication:_target.bundle headerOnly:NO valid:valid completion:^(NSData *image,NSString *error) {
        EEPadCapture *owner=weak;
        if (!owner || owner->_stage!=Stage::Capturing) return;
        if (![owner current] || !image.length) {
            [owner fail:error.length ? error : @"原窗口截图失败，未发送指令。"];
            return;
        }
        owner->_stage=Stage::Reviewing;
        owner->_deadline=NSProcessInfo.processInfo.systemUptime+180;
        owner->_crop=[EECrop new];
        if (NSEqualRects(focus,[owner->_target focusArea])) owner->_crop.focusArea=focus;
        NSString *destination=EERouting::cropRecipients(owner->_mayReview);
        [owner->_crop preview:image details:owner->_prompt recipient:destination headerOnly:NO singleImage:NO valid:valid
            reply:^(NSArray<NSData *> *images) {
                EEPadCapture *session=weak;
                if (!session || session->_stage!=Stage::Reviewing) return;
                session->_crop=nil;
                if (!reviewed(session->_stage,images) || ![session current]) {
                    [session fail:@"已取消或原窗口已变化，未发送指令。"];
                    return;
                }
                session->_stage=Stage::Sending;
                session->_deadline=NSProcessInfo.processInfo.systemUptime+300;
                [session showProgress];
                void (^send)(NSArray<NSData *> *)=session->_ready;
                session->_ready=nil;
                if ([session current] && send) send(images);
                else [session fail:changed];
            }];
    }];
}
- (void)check {
    if (![self active]) return;
    // Capture and crop already watch the exact window. The additional timer
    // bounds the activation wait and cancels the model on a later switch.
    if (_stage==Stage::Capturing || _stage==Stage::Reviewing) return;
    if (![self current]) { [self fail:changed]; return; }
    if (_stage==Stage::Switching && [_target isCaptureOrigin]) {
        [self capture];
        _timer.fireDate=[NSDate dateWithTimeIntervalSinceNow:.4];
    }
}
- (void)begin:(EEPadTarget *)target prompt:(NSString *)prompt mayReview:(BOOL)mayReview valid:(BOOL (^)(void))valid
        ready:(void (^)(NSArray<NSData *> *))ready failed:(void (^)(NSString *))failed {
    if (!NSThread.isMainThread || EEVaultOffline() || !target.canCapture || !prompt.length ||
        !valid || !ready || !failed || !valid() || [self active]) {
        if (failed) failed(changed);
        return;
    }
    _target=target;
    _prompt=prompt.copy;
    _mayReview=mayReview;
    _valid=[valid copy];
    _ready=[ready copy];
    _failed=[failed copy];
    _stage=Stage::Switching;
    _deadline=NSProcessInfo.processInfo.systemUptime+1.6;
    for (NSNotificationName name in @[NSWorkspaceDidActivateApplicationNotification,
        NSWorkspaceSessionDidResignActiveNotification,NSWorkspaceScreensDidSleepNotification,NSWorkspaceWillSleepNotification])
        [NSWorkspace.sharedWorkspace.notificationCenter addObserver:self selector:@selector(switched:) name:name object:nil];
    if (![target activateCaptureOrigin]) { [self fail:changed]; return; }
    if (![self active]) return;
    __weak EEPadCapture *weak=self;
    _timer=[NSTimer timerWithTimeInterval:.4 repeats:YES block:^(NSTimer *timer) {
        EEPadCapture *session=weak;
        if (!session || !session.active) { [timer invalidate]; return; }
        [session check];
    }];
    _timer.fireDate=[NSDate dateWithTimeIntervalSinceNow:.12];
    [NSRunLoop.mainRunLoop addTimer:_timer forMode:NSRunLoopCommonModes];
}
- (void)dealloc { [_timer invalidate]; }
@end

BOOL EETestPadCapture(void) {
    if (!EEVaultOffline() || !NSThread.isMainThread) return NO;
    if (!retainRequest(Stage::Switching,true,true,false,false,true)) return NO;
    for (Stage stage : {Stage::Capturing,Stage::Reviewing,Stage::Sending}) {
        if (!retainRequest(stage,true,true,true,true,false) || retainRequest(stage,false,true,true,true,false) ||
            retainRequest(stage,true,false,true,true,false) || retainRequest(stage,true,true,false,true,false) ||
            retainRequest(stage,true,true,true,false,true)) return NO;
    }
    NSData *sample=[@"synthetic" dataUsingEncoding:NSUTF8StringEncoding];
    if (reviewed(Stage::Capturing,@[sample]) || reviewed(Stage::Reviewing,nil) ||
        reviewed(Stage::Reviewing,@[NSData.data]) || !reviewed(Stage::Reviewing,@[]) ||
        !reviewed(Stage::Reviewing,@[sample])) return NO;
    EEPadCapture *session=[EEPadCapture new];
    __block BOOL sent=NO, stopped=NO;
    [session begin:[EEPadTarget fromShortcut:nil] prompt:@"离线检查" mayReview:NO valid:^BOOL { return YES; }
        ready:^(NSArray *images){ (void)images; sent=YES; } failed:^(NSString *reason){ stopped=reason.length>0; }];
    return !sent && stopped && !session.active && ![session current];
}
