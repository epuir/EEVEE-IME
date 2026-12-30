#pragma once
#import <Foundation/Foundation.h>

namespace EEAddress {
BOOL safe(NSString *query);
NSString *keywords(NSString *reply);
NSString *menu(NSString *query, NSArray *rows);
NSArray *ranked(NSString *reply, NSArray *rows);
NSArray *codexResults(NSArray *evidence);
NSArray *batch(NSArray *selected, NSArray *fresh, NSArray *excluded);
NSString *siteName(NSString *query);
NSDictionary *direct(NSString *name, BOOL allowMemory);
void remember(NSString *name, NSDictionary *row);
BOOL testSearch(void);
}

// One ephemeral, bounded request to the fixed public index per explicit click.
@interface EEAddressIndex : NSObject <NSURLSessionDataDelegate>
- (void)search:(NSString *)query page:(NSUInteger)page completion:(void (^)(NSArray *))completion;
- (void)cancel;
@end
