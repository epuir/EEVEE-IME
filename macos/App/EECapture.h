#pragma once
#import <Foundation/Foundation.h>

@interface EECapture : NSObject
+ (BOOL)authorized;
+ (BOOL (^)(void))windowGuard:(NSString *)bundleID;
// Call only from an explicit user action. A capture never requests access.
+ (void)requestAccess;
// Only in response to the explicit paste-image action.
+ (NSData *)clipboardJPEG;
// Submit on the main thread. Both blocks execute on that thread.
+ (void)captureApplication:(NSString *)bundleID
                headerOnly:(BOOL)header
                     valid:(BOOL (^)(void))valid
                completion:(void (^)(NSData *jpeg, NSString *message))completion;
@end

#ifdef EE_CAPTURE_TESTS
#import <CoreGraphics/CoreGraphics.h>
NSData *EETestCaptureJPEG(CGImageRef image, CGSize size, BOOL header);
BOOL EETestCaptureTarget(NSArray *before, NSArray *after, pid_t pid);
#endif
