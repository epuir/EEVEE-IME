#import <AppKit/AppKit.h>

static const NSUInteger EEPageSize = 5;
NSArray<NSString *> *EESkins(void);
NSInteger EESkinIndex(void);

@interface EECandidates : NSObject
@property (nonatomic, copy) void (^choose)(NSUInteger index);
@property (nonatomic, copy) void (^chooseSuggestion)(NSUInteger index);
@property (nonatomic, copy) NSArray<NSString *> *suggestions;
@property (nonatomic, copy) void (^page)(NSInteger direction);
@property (nonatomic, copy) void (^dismiss)(void);
- (void)presentAt:(NSRect)cursor title:(NSString *)title draft:(NSString *)draft
           items:(NSArray<NSString *> *)items selected:(NSUInteger)selected
            hint:(NSString *)hint preview:(BOOL)preview;
- (void)hide;
@end
