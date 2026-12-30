#import <AppKit/AppKit.h>
@class EEInquiry, EEWork, EEAttachments;

@interface EEChat : NSWindowController <NSWindowDelegate>
+ (void)open;
+ (void)resumeLatestFrom:(NSString *)source;
+ (void)showExplanation:(NSString *)text question:(NSString *)question recipient:(NSString *)recipient;
+ (NSArray<EEChat *> *)activeRooms;
/// Transfer an ordinary plain-text question and answer without starting a
/// model call. The source must exclude screenshots, memory and tool results.
+ (BOOL)canContinueQuestion:(NSString *)question answer:(NSString *)answer recipient:(NSString *)recipient;
+ (void)continueQuestion:(NSString *)question answer:(NSString *)answer recipient:(NSString *)recipient;
+ (void)start:(NSString *)prompt inquiry:(EEInquiry *)query work:(EEWork *)work image:(NSData *)jpeg source:(NSString *)source;
+ (void)start:(NSString *)prompt attachments:(EEAttachments *)attachments source:(NSString *)source;
@end
