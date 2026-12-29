#pragma once
#import <AppKit/AppKit.h>

@class EEModel;
@interface EEAnswerWindow : NSWindowController <NSWindowDelegate>
- (instancetype)initWithQuestion:(NSString *)question bundle:(NSString *)bundle;
@property(readonly) BOOL detached;
- (BOOL)detachModel:(EEModel *)model choices:(NSArray<NSString *> *)choices selected:(NSUInteger)selected;
- (void)receive:(NSArray<NSString *> *)choices error:(NSString *)message;
+ (void)closeAll;
@end
BOOL EETestAnswerWindow(void);
