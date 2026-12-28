#import <Foundation/Foundation.h>

NS_ASSUME_NONNULL_BEGIN
// Main thread only. One active operation, cancelled operations never call back.
@interface EETasks : NSObject
- (instancetype)initWithEndpoint:(NSString *)url token:(NSString *)token;
- (void)discover:(void (^)(NSArray<NSString *> *names, NSString *error))completion;
// An empty name explicitly selects current_user. Named matches stay local.
- (void)queryPerson:(NSString *)name requirements:(BOOL)requirements bugs:(BOOL)bugs
              valid:(BOOL (^)(void))valid completion:(void (^)(NSString *local, NSString *json))completion;
- (void)cancel;
@end
NS_ASSUME_NONNULL_END
