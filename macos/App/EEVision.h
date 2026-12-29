#pragma once
#import <AppKit/AppKit.h>
#import "EEModel.h"

@interface EEVision : NSObject
- (void)preview:(NSData *)jpeg details:(NSString *)details recipient:(NSString *)recipient
      deepSeek:(BOOL)deepSeek valid:(BOOL (^)(void))valid
         reply:(void (^)(BOOL send, EEWritingMode mode))reply;
- (void)close;
@end
