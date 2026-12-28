#import <Foundation/Foundation.h>

NS_ASSUME_NONNULL_BEGIN

/// One active request per input controller. Call on the main thread only.
/// A new request supersedes the old one. Cancelled requests never call back.
@interface EEModel : NSObject
- (void)answer:(NSString *)prompt application:(NSString *)application
    completion:(void (^)(NSArray<NSString *> *choices, NSString *message))completion;
- (void)cancel;

/// API mode uses the complete HTTPS Chat Completions URL. Leave key empty to
/// keep the existing credential for the exact same endpoint.
+ (BOOL)configureAPIEndpoint:(NSString *)endpoint model:(NSString *)model
                         key:(NSString *)key error:(NSError * _Nullable * _Nullable)error;
+ (BOOL)usesAPI;
+ (NSString *)apiEndpoint;
+ (NSString *)apiModel;
+ (void)useCodex;       // Preserve the API configuration.
+ (BOOL)forgetAPIKey;   // Remove the API configuration and switch to Codex.
@end

NS_ASSUME_NONNULL_END
