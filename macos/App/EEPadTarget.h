#pragma once
#import <AppKit/AppKit.h>

@interface EEPadTarget : NSObject
+ (instancetype)fromShortcut:(NSRunningApplication *)origin;
+ (instancetype)fromCompatibility:(NSRunningApplication *)origin;
@property(readonly) NSString *bundle, *name, *reason;
@property(readonly) BOOL needsPermission;
@property(readonly) NSUInteger replaced;
+ (void)requestPermission;
- (BOOL)matchesSelection:(NSRange)range;
- (BOOL)matchesMark:(NSRange)mark selection:(NSRange)selection;
- (BOOL)raiseOriginalWindow;
- (BOOL)blenderEditor;
- (BOOL)cocosConsole;
// An eligible shortcut binding records only the window identity, not pixels.
@property(readonly) BOOL canCapture;
- (void)prepareCapture;
- (BOOL)activateCaptureOrigin;
- (BOOL)isCaptureOrigin;
- (BOOL)matchesCaptureOrigin;
// Top-left normalized geometry only. No text, pictures or extra AX permissions.
- (NSRect)focusArea;
- (void)write:(NSString *)text valid:(BOOL (^)(void))valid completion:(void (^)(BOOL success, NSString *message))done;
@end
BOOL EETestPadTarget(void);
