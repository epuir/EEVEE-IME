#import <Foundation/Foundation.h>

NS_ASSUME_NONNULL_BEGIN
// Only for the local workspace. AI queries use queryPerson: instead.
typedef NS_ENUM(NSInteger, EETaskDate) { EETaskAny, EETaskToday, EETaskWeek, EETaskOverdue };

// Main thread only. One active operation, cancelled operations never call back.
@interface EETasks : NSObject
- (instancetype)initWithEndpoint:(NSString *)url token:(NSString *)token;
- (void)discover:(void (^)(NSArray<NSString *> *names, NSString *error))completion;
+ (nullable NSString *)toolFor:(NSString *)role inNames:(NSArray<NSString *> *)names;
+ (NSString *)validateMapping:(NSDictionary *)mapping names:(NSArray *)names token:(NSString *)token;
- (instancetype)initWithEndpoint:(NSString *)url token:(NSString *)token
                            tools:(NSArray *)names mapping:(nullable NSDictionary *)mapping;
// The empty string selects the signed-in account, nil leaves the list unfiltered.
- (void)browse:(NSArray<NSString *> *)kinds person:(nullable NSString *)person
       keyword:(NSString *)keyword date:(EETaskDate)date valid:(BOOL (^)(void))valid
    completion:(void (^)(NSArray<NSDictionary *> *rows, NSString *error))completion;
- (void)detail:(NSDictionary *)selection valid:(BOOL (^)(void))valid
    completion:(void (^)(NSString *body, NSString *error))completion;
// An empty name explicitly selects current_user. Named matches stay local.
- (void)queryPerson:(NSString *)name requirements:(BOOL)requirements bugs:(BOOL)bugs
              valid:(BOOL (^)(void))valid completion:(void (^)(NSString *local, NSString *json))completion;
- (void)cancel;
@end
NS_ASSUME_NONNULL_END
