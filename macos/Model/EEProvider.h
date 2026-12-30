#import <Foundation/Foundation.h>

NS_ASSUME_NONNULL_BEGIN

/// Wire formats only. EEModel owns the active account, transport, cancellation
/// and per-turn grants. No provider stores credentials or performs network I/O.
@interface EEProvider : NSObject
+ (nullable NSURL *)requestURL:(NSDictionary *)connection;
+ (nullable NSURL *)catalogURL:(NSDictionary *)connection;
+ (nullable NSURL *)catalogURL:(NSDictionary *)connection kind:(NSString *)kind;
+ (nullable NSArray<NSString *> *)validatedEfforts:(nullable NSArray *)levels;
/// A single page returns rows and an unescaped cursor. Only publish a directory
/// after the last page, when cursor is the empty string.
+ (nullable NSDictionary *)catalogPage:(NSData *)data excludingKey:(nullable NSString *)key kind:(NSString *)kind;
+ (nullable NSDictionary *)catalogPage:(NSData *)data excludingKey:(nullable NSString *)key;
+ (nullable NSArray<NSDictionary *> *)parseCatalog:(NSData *)data excludingKey:(nullable NSString *)key;
+ (nullable NSArray<NSDictionary *> *)parseCatalog:(NSData *)data;
+ (void)authorize:(NSMutableURLRequest *)request key:(nullable NSString *)key connection:(NSDictionary *)connection;
/// Pass a request-scoped connection. Include connectors/expert only for an
/// explicitly approved business chat, never for any helper or test request.
+ (nullable NSDictionary *)body:(NSDictionary *)connection model:(NSString *)model
                        messages:(NSArray *)messages effort:(nullable NSString *)effort;
/// A receipt is not a reply. Only the same service may be polled with this ID.
+ (nullable NSString *)pendingID:(NSData *)data connection:(NSDictionary *)connection;
/// Normalize to one Chat Completions choice. "length" is a partial result.
+ (nullable NSDictionary *)response:(NSData *)data connection:(NSDictionary *)connection;
@end

/// Incremental Responses SSE reader. No network I/O or connection state.
/// A terminal event is required for result, even when previews were produced.
@interface EEAioaStream : NSObject
- (instancetype)initWithSummary:(BOOL)summary receipt:(nullable NSString *)receipt;
@property(nullable,copy) void (^preview)(NSString *text, NSString *summary);
@property(nullable,readonly,copy) NSDictionary *result;
- (BOOL)appendData:(NSData *)data;
- (BOOL)finish;
@end

NS_ASSUME_NONNULL_END
