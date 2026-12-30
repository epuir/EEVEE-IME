#pragma once
#import <AppKit/AppKit.h>

@interface EEPadTarget : NSObject
+ (instancetype)fromShortcut:(NSRunningApplication *)origin;
@property(readonly) NSString *bundle, *name, *reason;
@property(readonly) BOOL needsPermission;
@property(readonly) NSUInteger replaced;
+ (void)requestPermission;
- (BOOL)matchesSelection:(NSRange)range;
- (BOOL)blenderEditor;
// An eligible shortcut binding records only the window identity, not pixels.
@property(readonly) BOOL canCapture;
- (void)prepareCapture;
- (BOOL)activateCaptureOrigin;
- (BOOL)isCaptureOrigin;
- (BOOL)matchesCaptureOrigin;
- (void)write:(NSString *)text valid:(BOOL (^)(void))valid completion:(void (^)(BOOL success, NSString *message))done;
@end
BOOL EETestPadTarget(void);
