#pragma once
#import <Foundation/Foundation.h>

namespace EETerminalReview {
NSString *problem(NSString *script);
NSString *risk(NSString *script);
NSString *json(id value);
NSDictionary *decode(NSString *answer);
NSArray *variants(NSString *answer);
NSString *excerpt(NSString *output);
BOOL test(void);
}

// Manual mode confirms every stage. Automatic mode confirms the exact initial
// materials, recipient set and bounded follow-up stages once for this request.
@interface EETerminalTeam : NSObject
- (void)start:(NSString *)prompt automatic:(BOOL)automatic valid:(BOOL (^)(void))valid
      approve:(BOOL (^)(NSString *stage,NSString *destination,NSString *rules,NSString *payload,NSUInteger calls))approve
     progress:(void (^)(NSString *status))progress
       finish:(void (^)(NSString *answer,NSString *message,BOOL direct))finish;
- (void)cancel;
+ (BOOL)test;
@end
