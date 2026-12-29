#import "EEPixelFilter.h"
#import "EEPixelKernel.h"
#import "EEVault.h"
#import <Carbon/Carbon.h>
#import <CoreMedia/CoreMedia.h>
#import <CoreVideo/CoreVideo.h>
#import <QuartzCore/QuartzCore.h>
#import <ScreenCaptureKit/ScreenCaptureKit.h>
#include <atomic>

namespace {
void notify(NSString *message) {
    [NSNotificationCenter.defaultCenter postNotificationName:@"EEPixelStateChanged" object:nil
        userInfo:@{@"message":message}];
}

// The display stream must neither include EEVEE nor be reused by AI capture.
// The pixel buffer stays on the stream's serial queue. Only a processed image
// crosses to AppKit, and each display can have at most one pending image.
CGImageRef processed(CVPixelBufferRef buffer, EEPixel::Size size) {
    if (!buffer || CVPixelBufferGetPixelFormatType(buffer)!=kCVPixelFormatType_32BGRA ||
        CVPixelBufferGetWidth(buffer)!=size.width || CVPixelBufferGetHeight(buffer)!=size.height ||
        !size.width || !size.height || size.width*size.height>EEPixel::limit) return nullptr;
    size_t row=size.width*4;
    NSMutableData *pixels = [NSMutableData dataWithLength:row*size.height];
    if (!pixels || CVPixelBufferLockBaseAddress(buffer,kCVPixelBufferLock_ReadOnly)!=kCVReturnSuccess) return nullptr;
    bool ok = EEPixel::render(static_cast<const uint8_t *>(CVPixelBufferGetBaseAddress(buffer)),
        CVPixelBufferGetBytesPerRow(buffer),size.width,size.height,static_cast<uint32_t *>(pixels.mutableBytes));
    CVPixelBufferUnlockBaseAddress(buffer,kCVPixelBufferLock_ReadOnly);
    if (!ok) return nullptr;
    CGDataProviderRef provider = CGDataProviderCreateWithCFData((__bridge CFDataRef)pixels);
    CGColorSpaceRef rgb = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    CGImageRef image = provider && rgb ? CGImageCreate(size.width,size.height,8,32,row,rgb,
        kCGBitmapByteOrder32Little | (CGBitmapInfo)kCGImageAlphaPremultipliedFirst,provider,nullptr,false,
        kCGRenderingIntentDefault) : nullptr;
    if (rgb) CGColorSpaceRelease(rgb);
    if (provider) CGDataProviderRelease(provider);
    return image;
}

constexpr UInt32 signature=0x45455058; // EEPX
UInt32 keySerial;
OSStatus stopKey(EventHandlerCallRef, EventRef event, void *) {
    EventHotKeyID key{};
    if (GetEventParameter(event,kEventParamDirectObject,typeEventHotKeyID,nullptr,sizeof(key),nullptr,&key)!=noErr ||
        key.signature!=signature || key.id!=keySerial) return eventNotHandledErr;
    dispatch_async(dispatch_get_main_queue(),^{ if (key.id==keySerial) EEStopPixelFilter(); });
    return noErr;
}
}

@interface EEPixelPanel : NSPanel
@property(readonly) CALayer *surface;
- (instancetype)initOnScreen:(NSScreen *)screen;
- (BOOL)updateOpenings;
@end

@implementation EEPixelPanel {
    NSArray<NSValue *> *_openings;
}
- (instancetype)initOnScreen:(NSScreen *)screen {
    if (!(self=[super initWithContentRect:screen.frame
        styleMask:NSWindowStyleMaskBorderless|NSWindowStyleMaskNonactivatingPanel backing:NSBackingStoreBuffered defer:NO])) return nil;
    self.opaque = NO;
    self.backgroundColor = NSColor.clearColor;
    self.hasShadow = NO;
    self.ignoresMouseEvents = YES;
    self.hidesOnDeactivate = NO;
    self.releasedWhenClosed = NO;
    self.restorable = NO;
    self.sharingType = NSWindowSharingNone;
    self.level = NSNormalWindowLevel+1; // below the particles and candidate panels
    self.animationBehavior = NSWindowAnimationBehaviorNone;
    self.collectionBehavior = NSWindowCollectionBehaviorCanJoinAllSpaces | NSWindowCollectionBehaviorStationary |
        NSWindowCollectionBehaviorFullScreenAuxiliary | NSWindowCollectionBehaviorIgnoresCycle;
    [self setFrame:screen.frame display:NO];
    self.contentView.wantsLayer = YES;
    _surface = [CALayer layer];
    _surface.frame = self.contentView.bounds;
    _surface.magnificationFilter = kCAFilterNearest;
    _surface.contentsGravity = kCAGravityResize;
    [self.contentView.layer addSublayer:_surface];
    return self;
}
- (BOOL)canBecomeKeyWindow { return NO; }
- (BOOL)canBecomeMainWindow { return NO; }

// The stream excludes the entire IME. Keep its normal-level windows (notably
// the stop button) visible and interactive by punching out their union.
- (BOOL)updateOpenings {
    NSMutableArray *holes = [NSMutableArray array];
    for (NSWindow *window in NSApp.windows) {
        if (![window isVisible] || [window isMiniaturized] || ![window isOnActiveSpace] || window.level>=self.level) continue;
        NSRect r = NSIntersectionRect(self.frame,NSInsetRect(window.frame,-3,-3));
        if (!NSIsEmptyRect(r)) [holes addObject:[NSValue valueWithRect:[self convertRectFromScreen:r]]];
    }
    if ([_openings isEqual:holes]) return YES;
    _openings = holes;
    if (!holes.count) { _surface.mask = nil; return YES; }
    NSSize s = self.contentView.bounds.size;
    size_t w = (size_t)ceil(s.width/4), h = (size_t)ceil(s.height/4);
    CGContextRef mask = CGBitmapContextCreate(nullptr,w,h,8,0,nullptr,kCGImageAlphaOnly);
    if (!mask) return NO;
    CGContextScaleCTM(mask,w/s.width,h/s.height);
    CGContextFillRect(mask,self.contentView.bounds);
    for (NSValue *hole in holes) CGContextClearRect(mask,hole.rectValue);
    CGImageRef image = CGBitmapContextCreateImage(mask);
    CGContextRelease(mask);
    if (!image) return NO;
    CALayer *layer = [CALayer layer];
    layer.frame = _surface.bounds;
    layer.contents = (__bridge id)image;
    CGImageRelease(image);
    _surface.mask = layer;
    return YES;
}
@end

@class EEPixelDisplay;
@interface EEPixelSession : NSObject
- (void)start:(int)block fps:(int)fps;
- (void)finish:(NSString *)message;
- (void)ready;
@end
static EEPixelSession *active;

@interface EEPixelDisplay : NSObject <SCStreamOutput,SCStreamDelegate>
@property(weak) EEPixelSession *owner;
@property(readonly) BOOL ready;
- (BOOL)start:(SCDisplay *)display screen:(NSScreen *)screen app:(SCRunningApplication *)app block:(int)block fps:(int)fps;
- (void)stop;
- (BOOL)check:(CFTimeInterval)now;
@end

@implementation EEPixelDisplay {
    EEPixelPanel *_panel;
    SCStream *_stream;
    EEPixel::Size _size;
    std::atomic_bool _stopped;
    CFTimeInterval _last, _latest;
    BOOL _ready, _pending;
    id _image;
}
- (BOOL)ready { return _ready; }
- (BOOL)start:(SCDisplay *)display screen:(NSScreen *)screen app:(SCRunningApplication *)app block:(int)block fps:(int)fps {
    _pending=false;
    _stopped=false;
    _last=CACurrentMediaTime();
    NSSize physical = [screen convertRectToBacking:screen.frame].size;
    _size=EEPixel::reduced((size_t)physical.width,(size_t)physical.height,block);
    if (!_size.width || !_size.height) return NO;
    _panel = [[EEPixelPanel alloc] initOnScreen:screen];
    if (!_panel) return NO;
    SCContentFilter *filter = [[SCContentFilter alloc] initWithDisplay:display excludingApplications:@[app] exceptingWindows:@[]];
    SCStreamConfiguration *config = [SCStreamConfiguration new];
    config.width = _size.width;
    config.height = _size.height;
    config.pixelFormat = kCVPixelFormatType_32BGRA;
    config.minimumFrameInterval = CMTimeMake(1,fps);
    config.queueDepth = 3;
    config.showsCursor = NO;
    config.capturesAudio = NO;
    _stream = [[SCStream alloc] initWithFilter:filter configuration:config delegate:self];
    dispatch_queue_t queue = dispatch_queue_create("eevee.pixel.frame",DISPATCH_QUEUE_SERIAL);
    if (![_stream addStreamOutput:self type:SCStreamOutputTypeScreen sampleHandlerQueue:queue error:nullptr]) return NO;
    SCStream *stream = _stream;
    [stream startCaptureWithCompletionHandler:^(NSError *error){
        dispatch_async(dispatch_get_main_queue(),^{
            if (self->_stopped) {
                if (!error) [stream stopCaptureWithCompletionHandler:nil];
            } else if (error) [self.owner finish:@"无法启动像素滤镜，请检查屏幕录制权限。"];
        });
    }];
    return YES;
}
- (void)stop {
    if (_stopped.exchange(true)) return;
    [_panel orderOut:nil];
    @synchronized (self) { _image=nil; }
    _panel.surface.contents = nil;
    _panel.surface.mask = nil;
    [_panel close];
    _panel = nil;
    [_stream removeStreamOutput:self type:SCStreamOutputTypeScreen error:nullptr];
    [_stream stopCaptureWithCompletionHandler:nil];
    _stream = nil;
}
- (BOOL)check:(CFTimeInterval)now {
    if (_stopped || now-_last>(_ready ? 3.0 : 9.0)) return NO;
    return !_ready || [_panel updateOpenings];
}
- (void)stream:(SCStream *)stream didStopWithError:(NSError *)error {
    [self interrupted];
}
- (void)interrupted {
    dispatch_async(dispatch_get_main_queue(),^{
        if (!self->_stopped) [self.owner finish:@"屏幕采集已中断，像素滤镜已关闭。"];
    });
}
- (void)present {
    id image;
    CFTimeInterval time;
    @synchronized (self) {
        _pending=NO;
        image=_image;
        _image=nil;
        time=_latest;
    }
    if (_stopped) return;
    if (_ready || image) _last=time;
    if (!image) return; // Idle heartbeat. Keep the last complete frame.
    if (CACurrentMediaTime()-time>1 || (!_ready && ![_panel updateOpenings])) {
        [self.owner finish:@"像素画面不可用，滤镜已关闭。"];
        return;
    }
    [CATransaction begin];
    [CATransaction setDisableActions:YES];
    _panel.surface.contents = image;
    if (!_ready) {
        _ready=YES;
        [_panel orderFrontRegardless];
        [self.owner ready];
    }
    [CATransaction commit];
}
- (void)stream:(SCStream *)stream didOutputSampleBuffer:(CMSampleBufferRef)sample ofType:(SCStreamOutputType)type {
    if (_stopped || type!=SCStreamOutputTypeScreen || !sample || !CMSampleBufferIsValid(sample)) return;
    @autoreleasepool {
        NSArray<NSDictionary *> *info = (__bridge NSArray *)CMSampleBufferGetSampleAttachmentsArray(sample,false);
        NSNumber *state = info.firstObject[SCStreamFrameInfoStatus];
        if (!state || state.integerValue==SCFrameStatusStarted) return;
        NSInteger status = state.integerValue;
        if (status!=SCFrameStatusComplete && status!=SCFrameStatusIdle) {
            [self interrupted];
            return;
        }
        id image=nil;
        if (status==SCFrameStatusComplete) {
            image=CFBridgingRelease(processed(CMSampleBufferGetImageBuffer(sample),_size));
            if (!image) { [self interrupted]; return; }
        }
        // Replace a queued frame with the newest one. Dropping the newer
        // frame could leave an old view when the desktop goes idle.
        @synchronized (self) {
            if (_stopped) return;
            _latest=CACurrentMediaTime();
            if (image) _image=image;
            if (_pending) return;
            _pending=YES;
        }
        dispatch_async(dispatch_get_main_queue(),^{ [self present]; });
    }
}
@end

@implementation EEPixelSession {
    EventHandlerRef _handler;
    EventHotKeyRef _key;
    NSTimer *_timer;
    NSArray<EEPixelDisplay *> *_displays;
    CFTimeInterval _started;
    BOOL _ready;
}
- (void)finish:(NSString *)message {
    if (active!=self) return;
    [_timer invalidate];
    _timer=nil;
    [NSNotificationCenter.defaultCenter removeObserver:self];
    [NSWorkspace.sharedWorkspace.notificationCenter removeObserver:self];
    [NSDistributedNotificationCenter.defaultCenter removeObserver:self];
    for (EEPixelDisplay *d in _displays) [d stop];
    if (_key) UnregisterEventHotKey(_key);
    if (_handler) RemoveEventHandler(_handler);
    active=nil;
    notify(message);
}
- (void)interrupt:(NSNotification *)note {
    if (NSThread.isMainThread) [self finish:@"屏幕或登录状态变化，像素滤镜已关闭。"];
    else dispatch_async(dispatch_get_main_queue(),^{ [self interrupt:note]; });
}
- (void)ready {
    if (_ready || active!=self) return;
    for (EEPixelDisplay *d in _displays) if (!d.ready) return;
    _ready=YES;
    notify(@"像素滤镜已开启。按 ⌃⌥Esc 立即关闭。");
}
- (void)watch:(NSTimer *)timer {
    if (active!=self) return;
    if (!CGPreflightScreenCaptureAccess()) {
        [self finish:@"屏幕录制权限已关闭，已停止像素滤镜。"];
        return;
    }
    CFTimeInterval now = CACurrentMediaTime();
    BOOL stale = !_displays.count && now-_started>9;
    for (EEPixelDisplay *d in _displays) if (![d check:now]) stale=YES;
    if (stale) [self finish:@"屏幕采集超时，已停止像素滤镜。"];
}
- (void)configure:(SCShareableContent *)content block:(int)block fps:(int)fps {
    if (active!=self) return;
    SCRunningApplication *own = nil;
    for (SCRunningApplication *candidate in content.applications)
        if (candidate.processID==NSProcessInfo.processInfo.processIdentifier) { own=candidate; break; }
    if (!own || !CGPreflightScreenCaptureAccess()) {
        [self finish:@"无法排除输入法自身画面，未启用滤镜。请检查录屏权限。"];
        return;
    }
    NSMutableArray *screens = [NSMutableArray array];
    _displays = screens;
    for (NSScreen *screen in NSScreen.screens) {
        CGDirectDisplayID identifier = [screen.deviceDescription[@"NSScreenNumber"] unsignedIntValue];
        SCDisplay *source = nil;
        for (SCDisplay *d in content.displays) if (d.displayID==identifier) { source=d; break; }
        if (!source) { [self finish:@"无法匹配当前显示器，已取消像素滤镜。"]; return; }
        EEPixelDisplay *display = [EEPixelDisplay new];
        display.owner=self;
        [screens addObject:display];
        if (![display start:source screen:screen app:own block:block fps:fps]) {
            [self finish:@"无法创建屏幕采集流，已取消像素滤镜。"];
            return;
        }
    }
    if (!_displays.count) [self finish:@"没有可用屏幕，未启动像素滤镜。"];
}
- (void)start:(int)block fps:(int)fps {
    EventTypeSpec keyEvent{kEventClassKeyboard,kEventHotKeyPressed};
    EventHotKeyID keyID{signature,++keySerial};
    if (InstallEventHandler(GetApplicationEventTarget(),stopKey,1,&keyEvent,nullptr,&_handler)!=noErr ||
        RegisterEventHotKey(kVK_Escape,controlKey|optionKey,keyID,GetApplicationEventTarget(),0,&_key)!=noErr) {
        [self finish:@"无法注册关闭快捷键 ⌃⌥Esc，未启动像素滤镜。"];
        return;
    }
    for (NSString *name in @[NSApplicationDidChangeScreenParametersNotification,NSApplicationWillTerminateNotification])
        [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(interrupt:) name:name object:nil];
    for (NSString *name in @[NSWorkspaceSessionDidResignActiveNotification,NSWorkspaceScreensDidSleepNotification,
                             NSWorkspaceWillSleepNotification,NSWorkspaceWillPowerOffNotification])
        [NSWorkspace.sharedWorkspace.notificationCenter addObserver:self selector:@selector(interrupt:) name:name object:nil];
    [NSDistributedNotificationCenter.defaultCenter addObserver:self selector:@selector(interrupt:)
        name:@"com.apple.screenIsLocked" object:nil suspensionBehavior:NSNotificationSuspensionBehaviorDeliverImmediately];
    _started = CACurrentMediaTime();
    _timer = [NSTimer timerWithTimeInterval:0.2 target:self selector:@selector(watch:) userInfo:nil repeats:YES];
    [NSRunLoop.mainRunLoop addTimer:_timer forMode:NSRunLoopCommonModes];
    notify(@"正在开启像素滤镜，按 ⌃⌥Esc 可取消。");
    if (active!=self) return;
    [SCShareableContent getShareableContentExcludingDesktopWindows:NO onScreenWindowsOnly:NO
        completionHandler:^(SCShareableContent *content,NSError *error) {
            dispatch_async(dispatch_get_main_queue(),^{
                [self configure:error ? nil : content block:block fps:fps];
            });
        }];
}
@end

BOOL EEPixelActive(void) { return active!=nil; }
void EEStopPixelFilter(void) { [active finish:@"像素滤镜已关闭。"]; }

void EETogglePixelFilter(void) {
    if (!NSThread.isMainThread || EEVaultOffline()) return;
    if (active) { EEStopPixelFilter(); return; }
    BOOL authorized = CGPreflightScreenCaptureAccess();
    NSAlert *a = [NSAlert new];
    a.messageText = authorized ? @"开启桌面像素滤镜？" : @"像素滤镜需要屏幕录制权限";
    a.informativeText = @"启用时持续读取所有显示器画面，在本机内存中处理。不采集声音，不保存或上传。运行时会增加耗电。"
        @"录屏、共享或受保护的窗口可能显示原画面，请勿用于遮挡隐私。\n\n按 Control + Option + Esc 随时关闭。锁屏、睡眠或更换屏幕后需重新开启。";
    [a addButtonWithTitle:@"取消"];
    [a addButtonWithTitle:authorized ? @"开启滤镜" : @"申请权限"];
    NSPopUpButton *size = [[NSPopUpButton alloc] initWithFrame:NSMakeRect(0,0,190,28) pullsDown:NO];
    [size addItemsWithTitles:@[@"自动颗粒（推荐）",@"大颗粒（4 倍）",@"特大颗粒（6 倍）"]];
    NSButton *slow = [NSButton checkboxWithTitle:@"省电 · 15 帧/秒" target:nil action:nullptr];
    if (authorized) {
        NSView *settings = [[NSView alloc] initWithFrame:NSMakeRect(0,0,345,32)];
        [settings addSubview:size];
        slow.frame = NSMakeRect(200,2,145,24);
        [settings addSubview:slow];
        a.accessoryView = settings;
    }
    if ([a runModal]!=NSAlertSecondButtonReturn || active || EEVaultOffline()) return;
    if (!authorized) {
        CGRequestScreenCaptureAccess();
        notify(@"请在系统设置中允许 EEVEE 录屏，再重新开启滤镜。");
        return;
    }
    if (!CGPreflightScreenCaptureAccess()) { notify(@"无屏幕录制权限，未开启滤镜。"); return; }
    int block = size.indexOfSelectedItem==2 ? 6 : size.indexOfSelectedItem==1 ? 4 : 0;
    active = [EEPixelSession new];
    [active start:block fps:slow.state==NSControlStateValueOn ? 15 : 30];
}

BOOL EETestPixelFilter(void) {
    if (!NSThread.isMainThread || !EEVaultOffline() || EEPixelActive() || !EEPixel::verify()) return NO;
    EETogglePixelFilter();
    if (EEPixelActive()) return NO;
    CVPixelBufferRef buffer = nullptr;
    if (CVPixelBufferCreate(kCFAllocatorDefault,7,5,kCVPixelFormatType_32BGRA,nullptr,&buffer)!=kCVReturnSuccess) return NO;
    if (CVPixelBufferLockBaseAddress(buffer,0)!=kCVReturnSuccess) { CVPixelBufferRelease(buffer); return NO; }
    uint8_t *p = static_cast<uint8_t *>(CVPixelBufferGetBaseAddress(buffer));
    for (size_t y=0; y<5; ++y)
        for (size_t x=0; x<7; ++x) {
            size_t offset = y*CVPixelBufferGetBytesPerRow(buffer)+4*x;
            p[offset]=p[offset+1]=p[offset+2]=0;
            p[offset+3]=255;
        }
    CVPixelBufferUnlockBaseAddress(buffer,0);
    CGImageRef image = processed(buffer,{7,5});
    CGImageRef invalid = processed(buffer,{6,5});
    CVPixelBufferRelease(buffer);
    CFDataRef data = image ? CGDataProviderCopyData(CGImageGetDataProvider(image)) : nullptr;
    BOOL ok = !invalid && data && CFDataGetLength(data)==7*5*4;
    if (ok) {
        const uint8_t *bytes = CFDataGetBytePtr(data);
        for (int i=0; i<7*5*4; i+=4)
            if (bytes[i]!=0x14 || bytes[i+1]!=0x0a || bytes[i+2]!=0x08 || bytes[i+3]!=255) ok=NO;
    }
    if (data) CFRelease(data);
    if (image) CGImageRelease(image);
    if (invalid) CGImageRelease(invalid);
    return ok && !EEPixelActive();
}
