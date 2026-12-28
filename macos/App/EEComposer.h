#import <InputMethodKit/InputMethodKit.h>
@class EEModel, EECandidates;

BOOL EELoadPinyin(void);

/// A composition belongs to exactly one InputMethodKit client.
@interface EEComposer : NSObject
- (instancetype)initWithClient:(id)client model:(EEModel *)model panel:(EECandidates *)panel;
- (BOOL)handle:(NSEvent *)event;
- (void)finish:(BOOL)commitSpelling;
- (void)refresh;
@end
