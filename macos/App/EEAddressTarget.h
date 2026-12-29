#pragma once
#import <Foundation/Foundation.h>

@interface EEAddressTarget : NSObject
+ (BOOL)browser:(NSString *)bundle;
+ (instancetype)probe:(NSString *)bundle;
@property(nonatomic,readonly) BOOL page, ordinary;
@property(nonatomic,readonly) NSString *reason;
- (BOOL)valid;
- (BOOL)validPage;
+ (BOOL)test;
@end

// Used only after requesting a one-time capture from the input menu.
@interface EEAddressDocument : NSObject
+ (instancetype)front:(pid_t)pid;
- (BOOL)valid;
- (NSDictionary *)read:(BOOL (^)(NSString *url))allow;
@end
