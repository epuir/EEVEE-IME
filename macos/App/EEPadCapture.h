#pragma once
#import <AppKit/AppKit.h>
@class EEPadTarget;

// A single explicit request. The original app must stay in front from
// capture until the model has finished. No screenshot is retained for reuse.
@interface EEPadCapture : NSObject
@property(readonly) BOOL active;
- (void)begin:(EEPadTarget *)target prompt:(NSString *)prompt mayReview:(BOOL)mayReview valid:(BOOL (^)(void))valid
        ready:(void (^)(NSArray<NSData *> *images))ready failed:(void (^)(NSString *message))failed;
- (BOOL)current;
- (void)close;
- (void)returnToPanel;
@end
BOOL EETestPadCapture(void);
