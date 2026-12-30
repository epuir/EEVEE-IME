#import <InputMethodKit/InputMethodKit.h>
@class EEModel, EECandidates;

BOOL EELoadPinyin(void);

/// A composition belongs to exactly one InputMethodKit client.
@interface EEComposer : NSObject
- (instancetype)initWithClient:(id)client model:(EEModel *)model panel:(EECandidates *)panel;
- (BOOL)handle:(NSEvent *)event;
- (void)finish:(BOOL)commitSpelling;
- (BOOL)park;
@property(readonly) BOOL parked, idle;
+ (instancetype)resumeForClient:(id)client onActivation:(BOOL)activation;
+ (void)closeParked;
+ (BOOL)testParkedSessions;
- (void)refresh;
@end
