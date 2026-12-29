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
@property (nonatomic, copy) void (^togglePin)(void);
@property (nonatomic) BOOL pinned;
@property (nonatomic, copy) void (^lockRange)(NSUInteger index, NSRange range);
@property (nonatomic) NSUInteger initialCount;
@property (nonatomic, copy) NSString *locks;
@property (nonatomic) NSRange focusRange;
- (void)presentAt:(NSRect)cursor title:(NSString *)title draft:(NSString *)draft
           items:(NSArray<NSString *> *)items selected:(NSUInteger)selected
            hint:(NSString *)hint preview:(BOOL)preview;
- (void)hide;
@end
