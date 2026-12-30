#pragma once
#import <AppKit/AppKit.h>

// Main thread, owned by the caller until completion. This object receives
// only an already captured JPEG. Never pass a full frame for headerOnly.
// nil cancels, an empty array explicitly requests text without an image.
// singleImage packs the selected crops into one reviewed image for chat.
@interface EECrop : NSObject
@property NSRect focusArea;
- (void)preview:(NSData *)jpeg details:(NSString *)details recipient:(NSString *)recipient
     headerOnly:(BOOL)headerOnly singleImage:(BOOL)singleImage valid:(BOOL (^)(void))valid
          reply:(void (^)(NSArray<NSData *> *images))reply;
- (void)close; // Tear down silently when the composition itself is discarded.
@end
BOOL EETestCrop(void);
