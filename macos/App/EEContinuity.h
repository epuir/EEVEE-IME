#pragma once
#import <Foundation/Foundation.h>

BOOL EESameFieldEnabled(void);
void EEToggleSameField(void);
void EEClearTemporaryHistory(void);

@interface EEFieldDialogue : NSObject
+ (instancetype)match:(NSString *)bundle;
@property (readonly) NSUInteger rounds;
- (BOOL)current;
- (NSString *)context;
- (void)remember:(NSString *)question answer:(NSString *)answer;
@end
BOOL EETestContinuity(void);
