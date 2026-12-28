#import <AppKit/AppKit.h>
@class EEInquiry, EEWork;

@interface EEChat : NSWindowController <NSWindowDelegate>
+ (void)open;
+ (NSArray<EEChat *> *)activeRooms;
+ (void)start:(NSString *)prompt inquiry:(EEInquiry *)query work:(EEWork *)work image:(NSData *)jpeg source:(NSString *)source;
@end
