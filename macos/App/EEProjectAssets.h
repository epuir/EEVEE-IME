#pragma once
#import <Foundation/Foundation.h>

// Create a fresh catalog for each user-bound directory. The caller validates
// every directory entry and filename before making it visible here.
@interface EEProjectAssets : NSObject
+ (BOOL)art:(NSString *)name;
+ (BOOL)nameOnly:(NSString *)name;
+ (NSString *)uuid:(NSString *)raw;
- (void)found:(NSString *)path;
- (BOOL)index:(NSString *)path data:(NSData *)data; // YES suppresses raw text
- (void)emit:(void (^)(NSString *path,NSString *details))hit;
@end
BOOL EETestProjectAssets(void);
