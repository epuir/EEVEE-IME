#import <AppKit/AppKit.h>
@class EEInquiry, EEWork;

@interface EEChat : NSWindowController <NSWindowDelegate>
+ (void)open;
+ (void)start:(NSString *)prompt inquiry:(EEInquiry *)query work:(EEWork *)work image:(NSData *)jpeg;
@end
