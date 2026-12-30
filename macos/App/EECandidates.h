#import <AppKit/AppKit.h>
@class EECompanionFeedback;

static const NSUInteger EEPageSize = 5;
NSArray<NSString *> *EESkins(void);
NSInteger EESkinIndex(void);

@interface EECandidates : NSObject
@property(nonatomic,readonly) EECompanionFeedback *feedback;
@property (nonatomic, copy) void (^choose)(NSUInteger index);
@property (nonatomic, copy) void (^forget)(NSString *spelling,NSString *word);
@property (nonatomic, copy) NSString *learningSpelling;
@property (nonatomic) BOOL continuation;
@property (nonatomic, copy) void (^chooseSuggestion)(NSUInteger index);
@property (nonatomic, copy) NSArray<NSString *> *suggestions;
@property (nonatomic, copy) void (^page)(NSInteger direction);
@property (nonatomic, copy) void (^dismiss)(void);
@property (nonatomic, copy) void (^togglePin)(void);
@property (nonatomic) BOOL pinned;
@property (nonatomic) BOOL canAttach;
@property (nonatomic,copy) NSArray<NSData *> *images;
@property (nonatomic,copy) NSArray<NSString *> *documents;
@property (nonatomic,copy) BOOL (^attach)(NSPasteboard *pasteboard);
@property (nonatomic,copy) void (^removeAttachment)(BOOL photo,NSUInteger index);
@property (nonatomic,copy) void (^follow)(void);
@property (nonatomic,copy) void (^reject)(void);
@property (nonatomic,copy) void (^explain)(void);
@property (nonatomic,copy) NSDictionary<NSString *,NSString *> *captions;
@property (nonatomic) BOOL canExplain;
@property (nonatomic,copy) void (^fillScript)(void);
@property (nonatomic) BOOL canFillScript, confirmScript, cocosScript;
@property (nonatomic) NSUInteger scriptReplacement;
@property (nonatomic,copy) void (^copyResult)(void);
@property (nonatomic,copy) NSString *editText;
@property (nonatomic) NSUInteger editAnchor, editCaret;
@property (nonatomic,copy) void (^selectDraft)(NSString *draft,NSUInteger anchor,NSUInteger caret);
@property (nonatomic) BOOL child,canFollow;
@property (nonatomic) BOOL copyOnly,canContinue;
@property (nonatomic,copy) void (^continueChat)(void);
@property (nonatomic,copy) void (^detachResult)(void);
@property (nonatomic) BOOL canDetach;
@property (nonatomic,copy) NSString *effortTitle;
@property (nonatomic,copy) void (^cycleEffort)(void);
@property (nonatomic, copy) void (^lockRange)(NSUInteger index, NSRange range);
@property (nonatomic) NSUInteger initialCount;
@property (nonatomic, copy) NSString *locks;
@property (nonatomic) NSRange focusRange;
- (void)presentAt:(NSRect)cursor title:(NSString *)title draft:(NSString *)draft
           items:(NSArray<NSString *> *)items selected:(NSUInteger)selected
            hint:(NSString *)hint preview:(BOOL)preview;
- (void)hide;
@end
