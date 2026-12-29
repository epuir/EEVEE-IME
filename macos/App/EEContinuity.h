#pragma once
#import <Foundation/Foundation.h>

BOOL EESameFieldEnabled(void);
void EEToggleSameField(void);
void EEClearTemporaryHistory(void);
BOOL EELongPrefixEnabled(void);
void EEToggleLongPrefix(void);

// Per input session. Only manually accepted pinyin candidates are eligible.
@interface EEWritingField : NSObject
+ (instancetype)focus:(NSString *)bundle previous:(EEWritingField *)previous;
- (BOOL)current;
- (void)record:(NSString *)value;
- (NSString *)before:(id)client;
- (void)forget;
@end

@interface EEFieldDialogue : NSObject
+ (instancetype)match:(NSString *)bundle;
@property (readonly) NSUInteger rounds;
- (BOOL)current;
- (NSString *)context;
- (void)remember:(NSString *)question answer:(NSString *)answer;
@end
BOOL EETestContinuity(void);
