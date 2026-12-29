#import "EECapture.h"
#import <AppKit/AppKit.h>
#import <Carbon/Carbon.h>
#import <ImageIO/ImageIO.h>
#import <ScreenCaptureKit/ScreenCaptureKit.h>
#include <algorithm>
#include <cmath>
#include <dlfcn.h>

namespace {
NSString *const changed = @"应用、窗口或截图权限已变化，未发送截图。";
NSString *const unavailable = @"无法截取当前窗口，请确认窗口可见且允许截图。";
constexpr size_t maxBytes = 2000000;

struct Target {
    pid_t pid;
    CGWindowID window;
    CGRect frame;
};

// WindowServer returns front-to-back order. If the first ordinary window
// is protected, tiny, or belongs to another process, never try one behind it.
Target firstWindow(NSArray *windows, pid_t pid) {
    for (NSDictionary *row in windows) {
        if (![row[(__bridge NSString *)kCGWindowIsOnscreen] boolValue] ||
            ![row[(__bridge NSString *)kCGWindowLayer] isEqual:@0]) continue;
        CGWindowID window = [row[(__bridge NSString *)kCGWindowNumber] unsignedIntValue];
        NSDictionary *bounds = row[(__bridge NSString *)kCGWindowBounds];
        CGRect frame = {};
        if (!window || pid <= 0 || [row[(__bridge NSString *)kCGWindowOwnerPID] intValue] != pid ||
            [row[(__bridge NSString *)kCGWindowSharingState] integerValue] == kCGWindowSharingNone ||
            [row[(__bridge NSString *)kCGWindowAlpha] doubleValue] <= 0 ||
            !bounds || !CGRectMakeWithDictionaryRepresentation((__bridge CFDictionaryRef)bounds, &frame) ||
            !(frame.size.width >= 96 && frame.size.height >= 64 && frame.size.width <= 16384 &&
              frame.size.height <= 16384 && frame.size.width * frame.size.height <= 24000000)) return {};
        return {pid, window, frame};
    }
    return {};
}

Target front(NSString *bundleID) {
    if (IsSecureEventInputEnabled()) return {};
    NSRunningApplication *app = NSWorkspace.sharedWorkspace.frontmostApplication;
    if (!bundleID.length || app.terminated || ![app.bundleIdentifier isEqualToString:bundleID] ||
        app.processIdentifier == NSRunningApplication.currentApplication.processIdentifier) return {};
    NSArray *windows = CFBridgingRelease(CGWindowListCopyWindowInfo(
        kCGWindowListOptionOnScreenOnly | kCGWindowListExcludeDesktopElements, kCGNullWindowID));
    return firstWindow(windows, app.processIdentifier);
}

bool same(Target original, Target now) {
    return original.window && now.window == original.window && now.pid == original.pid &&
        CGRectEqualToRect(now.frame, original.frame);
}

NSData *jpeg(CGImageRef image, CGSize points, BOOL header) {
    if (!image || !(points.width > 0 && points.height > 0)) return nil;
    const size_t width = CGImageGetWidth(image), height = CGImageGetHeight(image);
    // Reject unexpected padding or a resize rather than guessing which
    // part is the title bar. CGImage crop coordinates start at the top.
    if (!width || !height || width > 16384 || height > 16384 || width * height > 24000000 ||
        std::abs(width * points.height - height * points.width) > points.width + points.height) return nil;
    const size_t rows = header ? (size_t)std::floor(height * std::min(0.25, 112.0 / points.height)) : height;
    if (!rows) return nil;
    CGImageRef crop = CGImageCreateWithImageInRect(image, CGRectMake(0, 0, width, rows));
    if (!crop) return nil;
    NSData *result = nil;
    double ratio = std::min(1.0, 2560.0 / std::max(width, rows));
    for (int pass = 0; pass < 3 && !result; ++pass, ratio *= 0.7) {
        size_t w = (size_t)(width * ratio), h = (size_t)(rows * ratio);
        if (!w || !h) break;
        CGColorSpaceRef color = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        CGContextRef bitmap = CGBitmapContextCreate(nullptr, w, h, 8, 0, color, kCGImageAlphaNoneSkipLast);
        CGColorSpaceRelease(color);
        if (!bitmap) break;
        CGContextSetInterpolationQuality(bitmap, kCGInterpolationHigh);
        CGContextDrawImage(bitmap, CGRectMake(0, 0, w, h), crop);
        CGImageRef resized = CGBitmapContextCreateImage(bitmap);
        CGContextRelease(bitmap);
        if (!resized) break;
        NSMutableData *data = [NSMutableData data];
        CGImageDestinationRef out = CGImageDestinationCreateWithData((__bridge CFMutableDataRef)data,
            CFSTR("public.jpeg"), 1, nullptr);
        if (out) {
            NSDictionary *options = @{(__bridge NSString *)kCGImageDestinationLossyCompressionQuality: @(pass ? 0.72 : 0.86)};
            CGImageDestinationAddImage(out, resized, (__bridge CFDictionaryRef)options);
            if (CGImageDestinationFinalize(out) && data.length && data.length <= maxBytes) result = data;
            CFRelease(out);
        }
        CGImageRelease(resized);
    }
    CGImageRelease(crop);
    return result;
}
}

#ifdef EE_CAPTURE_TESTS
NSData *EETestCaptureJPEG(CGImageRef image, CGSize size, BOOL header) { return jpeg(image, size, header); }
BOOL EETestCaptureTarget(NSArray *before, NSArray *after, pid_t pid) {
    return same(firstWindow(before, pid), firstWindow(after, pid));
}
#endif

@interface EECaptureRequest : NSObject
@property(copy) NSString *bundleID;
@property Target original;
@property BOOL header;
@property(copy) BOOL (^valid)(void);
@property(copy) void (^reply)(NSData *, NSString *);
@property(strong) id activationObserver;
- (void)start;
@end

@implementation EECaptureRequest
// All state, source validation, and delivery are serialized on the main queue.
- (void)finish:(NSData *)data message:(NSString *)message {
    void (^reply)(NSData *, NSString *) = self.reply;
    if (!reply) return;
    self.reply = nil;
    self.valid = nil;
    if (self.activationObserver) {
        [NSWorkspace.sharedWorkspace.notificationCenter removeObserver:self.activationObserver];
        self.activationObserver = nil;
    }
    reply(data, message);
}
- (BOOL)current {
    if (!self.reply) return NO;
    if (!self.valid() || ![EECapture authorized] || !same(self.original, front(self.bundleID))) {
        [self finish:nil message:changed];
        return NO;
    }
    return YES;
}
- (void)watchWindow {
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 150 * NSEC_PER_MSEC), dispatch_get_main_queue(), ^{
        if ([self current]) [self watchWindow];
    });
}
- (void)encode:(CGImageRef)frame {
    if (![self current]) return;
    if (!frame) { [self finish:nil message:unavailable]; return; }
    CGImageRef snapshot = CGImageRetain(frame);
    CGSize size = self.original.frame.size;
    BOOL header = self.header;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        @autoreleasepool {
            NSData *data = jpeg(snapshot, size, header);
            CGImageRelease(snapshot);
            dispatch_async(dispatch_get_main_queue(), ^{
                if ([self current]) [self finish:data message:data ? nil : unavailable];
            });
        }
    });
}
- (void)capture:(SCShareableContent *)content API_AVAILABLE(macos(14.0)) {
    if (![self current]) return;
    Target target = self.original;
    for (SCWindow *window in content.windows) {
        if (window.windowID != target.window || window.owningApplication.processID != target.pid ||
            ![window.owningApplication.bundleIdentifier isEqualToString:self.bundleID] ||
            !CGRectEqualToRect(target.frame, window.frame)) continue;
        SCContentFilter *filter = [[SCContentFilter alloc] initWithDesktopIndependentWindow:window];
        SCStreamConfiguration *config = [SCStreamConfiguration new];
        config.width = (size_t)target.frame.size.width;
        config.height = (size_t)target.frame.size.height;
        config.showsCursor = NO;
        config.ignoreShadowsSingleWindow = YES;
#if __MAC_OS_X_VERSION_MAX_ALLOWED >= 140200
        if (@available(macOS 14.2, *)) config.includeChildWindows = NO;
#endif
        [SCScreenshotManager captureImageWithFilter:filter configuration:config
            completionHandler:^(CGImageRef image, NSError *error) {
                CGImageRef frame = (!error && image) ? CGImageRetain(image) : nullptr;
                dispatch_async(dispatch_get_main_queue(), ^{
                    [self encode:frame];
                    if (frame) CGImageRelease(frame);
                });
            }];
        return;
    }
    [self finish:nil message:unavailable];
}
- (void)start {
    if (!self.valid || !self.valid()) { [self finish:nil message:changed]; return; }
    if (![EECapture authorized]) {
        [self finish:nil message:@"未获屏幕录制权限，请从 EEVEE 菜单手动授权后重试。"];
        return;
    }
    self.original = front(self.bundleID);
    if (!self.original.window) { [self finish:nil message:unavailable]; return; }
    // A switch away and back during asynchronous discovery still invalidates
    // the request. Also watch for another window within the same process.
    __weak EECaptureRequest *weakSelf = self;
    self.activationObserver = [NSWorkspace.sharedWorkspace.notificationCenter
        addObserverForName:NSWorkspaceDidActivateApplicationNotification object:nil queue:NSOperationQueue.mainQueue
        usingBlock:^(NSNotification *note) {
            EECaptureRequest *request = weakSelf;
            NSRunningApplication *app = note.userInfo[NSWorkspaceApplicationKey];
            if (request && app.processIdentifier != request.original.pid) [request finish:nil message:changed];
        }];
    [self watchWindow];
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 6 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        [self finish:nil message:@"截图超时，未发送图片。"];
    });
    if (@available(macOS 14.0, *)) {
        [SCShareableContent getShareableContentExcludingDesktopWindows:YES onScreenWindowsOnly:YES
            completionHandler:^(SCShareableContent *content, NSError *error) {
                dispatch_async(dispatch_get_main_queue(), ^{ [self capture:error ? nil : content]; });
            }];
    } else {
        // This public single-window API is unavailable to new SDKs. Resolve
        // it only on Ventura, without any fallback to desktop pixels.
        using Capture = CGImageRef (*)(CGRect, CGWindowListOption, CGWindowID, CGWindowImageOption);
        auto capture = reinterpret_cast<Capture>(dlsym(RTLD_DEFAULT, "CGWindowListCreateImage"));
        if (![self current]) return;
        CGImageRef image = capture ? capture(CGRectNull, kCGWindowListOptionIncludingWindow,
            self.original.window, kCGWindowImageBoundsIgnoreFraming | kCGWindowImageNominalResolution) : nullptr;
        [self encode:image];
        if (image) CGImageRelease(image);
    }
}
@end

@implementation EECapture
+ (NSData *)clipboardJPEG {
    NSImage *image = [[NSImage alloc] initWithPasteboard:NSPasteboard.generalPasteboard];
    CGImageRef frame = [image CGImageForProposedRect:nullptr context:nil hints:nil];
    return frame ? jpeg(frame, CGSizeMake(CGImageGetWidth(frame),CGImageGetHeight(frame)), NO) : nil;
}
+ (BOOL)authorized { return CGPreflightScreenCaptureAccess(); }
+ (BOOL (^)(void))windowGuard:(NSString *)bundleID {
    Target target = front(bundleID);
    return ^BOOL { return target.window && same(target,front(bundleID)); };
}
+ (void)requestAccess {
    if (NSThread.isMainThread && ![self authorized]) CGRequestScreenCaptureAccess();
}
+ (void)captureApplication:(NSString *)bundleID headerOnly:(BOOL)header valid:(BOOL (^)(void))valid
                completion:(void (^)(NSData *, NSString *))completion {
    if (!completion) return;
    if (!NSThread.isMainThread) {
        dispatch_async(dispatch_get_main_queue(), ^{ completion(nil, changed); });
        return;
    }
    EECaptureRequest *request = [EECaptureRequest new];
    request.bundleID = bundleID;
    request.header = header;
    request.valid = valid;
    request.reply = completion;
    [request start];
}
@end
