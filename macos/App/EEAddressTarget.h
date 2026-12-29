#pragma once
#import <Foundation/Foundation.h>

@interface EEAddressTarget : NSObject
+ (BOOL)browser:(NSString *)bundle;
+ (instancetype)probe:(NSString *)bundle;
@property(nonatomic,readonly) BOOL page, ordinary;
@property(nonatomic,readonly) NSString *reason;
- (BOOL)valid;
+ (BOOL)test;
@end
