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

// Every stage discloses the exact payload(s) before starting. The caller owns
// the group, can cancel all work, and receives only a complete reviewed draft.
@interface EETerminalTeam : NSObject
- (void)start:(NSString *)prompt valid:(BOOL (^)(void))valid
      approve:(BOOL (^)(NSString *stage,NSString *destination,NSString *rules,NSString *payload,NSUInteger calls))approve
     progress:(void (^)(NSString *status))progress
       finish:(void (^)(NSString *script,NSString *message))finish;
- (void)cancel;
+ (BOOL)test;
@end
