#import <Foundation/Foundation.h>

NS_ASSUME_NONNULL_BEGIN

typedef NS_ENUM(NSInteger, EEWritingMode) {
    EEWritingSelected, EEWritingFlash, EEWritingPro, EEWritingLight, EEWritingDeep, EEWritingMax
};

/// One active request per input controller. Call on the main thread only.
/// A new request supersedes the old one. Cancelled requests never call back.
@interface EEModel : NSObject
/// The caller explicitly marks an eligible turn. A missing purpose keeps
/// tools, private material and model-to-model calls on the original connection.
@property(nullable,copy) NSString *requestPurpose;
@property(nullable,copy) NSString *reviewQuestion;
/// Current user text only. Consumed once and never used for composite requests.
@property(nullable,copy) NSString *visionQuestion;
/// One plainChat or explicit chat image turn. Display-only snapshots on the main
/// thread. Only the final completion may become a message or follow-up.
@property(nullable,copy) void (^chatProgress)(NSString *text, NSString *summary);
/// One Codex spelling turn. The validated first candidate is provisional.
@property(nullable,copy) void (^spellingPreview)(NSString *word);
+ (NSArray<NSDictionary *> *)connections;
+ (NSDictionary *)optionsForConnection:(NSDictionary *)row model:(NSString *)uid;
+ (BOOL)canAcceptPictures;
+ (BOOL)primaryVisionOnly;
+ (NSString *)pictureRecipient;
+ (BOOL)saveConnection:(NSDictionary *)fields key:(NSString *)key error:(NSError **)error;
+ (id)fetchCatalog:(NSDictionary *)fields key:(NSString *)key
        completion:(void (^)(NSArray<NSDictionary *> *rows, NSString *message))done;
+ (id)testConnection:(NSDictionary *)fields key:(NSString *)key
          completion:(void (^)(BOOL ok, NSString *message))done;
+ (id)verifyCodexLogin:(void (^)(BOOL ok, NSString *message))done;
+ (NSDictionary *)roleSettings;
+ (BOOL)saveRoles:(NSDictionary *)roles error:(NSError **)error;
+ (nullable NSArray<NSString *> *)currentEfforts;
+ (NSString *)roleLabel:(NSString *)role;
+ (NSString *)collaborationIdentity;
+ (BOOL)businessEnabled;
/// Window-local override for chats only. nil follows the profile. Codex
/// supports 0…4, DeepSeek Pro 0…3. Other providers keep their native settings.
@property(nullable,copy) NSNumber *chatThinkingOverride;
/// One-shot setting. Set immediately before an ordinary answer: call only.
/// Consumed on entry, including validation failure, and cleared on cancel.
@property(nullable,copy) NSNumber *instructionThinkingOverride;
/// Consumed by the next text-only spelling request. Requires a separate
/// permission and verification of the original field at the call site.
@property BOOL extendedPrefixOnce;
+ (BOOL)deepSeekWriting;
/// Public profile descriptors never contain keys. Scene preferences are
/// snapshotted per request and the identity changes when credentials change.
+ (NSArray<NSDictionary *> *)apiProfiles;
+ (NSString *)profileIdentity;
+ (NSString *)profileName;
+ (NSString *)selectedProfile;
+ (BOOL)selectProfile:(NSString *)identifier;
+ (BOOL)removeProfile:(NSString *)identifier;
+ (BOOL)saveProfile:(nullable NSString *)identifier name:(NSString *)name endpoint:(NSString *)endpoint
             model:(NSString *)model key:(NSString *)key instruction:(NSInteger)instruction
              chat:(NSInteger)chat manual:(NSInteger)manual error:(NSError * _Nullable * _Nullable)error;
+ (NSInteger)manualThinking;
+ (void)setManualThinking:(NSInteger)level;
+ (NSInteger)codexThinkingForChat:(BOOL)chat;
+ (void)setCodexInstruction:(NSInteger)instruction chat:(NSInteger)chat;
/// Locked positions use one Han glyph per initial, with dots for free positions.
/// A JPEG must already have been previewed and confirmed for this mode.
- (void)completeSpelling:(NSString *)spelling context:(NSString *)context candidates:(NSArray<NSString *> *)candidates
                   locks:(NSString *)locks jpeg:(nullable NSData *)jpeg mode:(EEWritingMode)mode
                   valid:(BOOL (^)(void))valid
              completion:(void (^)(NSArray<NSString *> *choices, NSString *message))completion;
/// One text-only request for a full, abbreviated or mixed pinyin spelling.
/// Context may be empty. Send only the preceding text the user has allowed.
/// Returns up to two distinct Han candidates, including possible local hits.
- (void)completeSpelling:(NSString *)spelling context:(NSString *)context candidates:(NSArray<NSString *> *)candidates
                   valid:(BOOL (^)(void))valid
              completion:(void (^)(NSArray<NSString *> *choices, NSString *message))completion;
- (void)answer:(NSString *)prompt application:(NSString *)application
    completion:(void (^)(NSArray<NSString *> *choices, NSString *message))completion;
/// Pass a normalized in-memory JPEG (up to 2 MiB) or nil. The validity
/// check runs on the main thread before sending and accepting a response.
- (void)answer:(NSString *)prompt application:(NSString *)application jpeg:(nullable NSData *)jpeg
         valid:(BOOL (^)(void))valid
    completion:(void (^)(NSArray<NSString *> *choices, NSString *message))completion;
/// Independent, single-turn plain text. No application, history or candidate
/// formatting is supplied. On failure reply is empty and message explains why.
- (void)chat:(NSString *)prompt instructions:(NSString *)instructions jpeg:(nullable NSData *)jpeg
       valid:(BOOL (^)(void))valid
  completion:(void (^)(NSString *reply, NSString *message))completion;
/// Opt in only for display-only prose. Explicit output-limit responses may
/// return both text and EEModelTruncated. Never treat this as a complete answer.
- (void)plainChat:(NSString *)prompt instructions:(NSString *)instructions
            valid:(BOOL (^)(void))valid
       completion:(void (^)(NSString *reply, NSString *message))completion;
/// A confirmed excerpt must still belong to the current Codex account.
/// Verify membership again in the temporary answering process. No resume/write.
- (void)codexExcerpt:(NSString *)prompt sourceThread:(NSString *)identifier
               valid:(BOOL (^)(void))valid
          completion:(void (^)(NSString *reply, NSString *message))completion;
/// Explicit attachment flow only. Up to four normalized in-memory JPEGs.
/// With DeepSeek the user must confirm Flash for pictures and Pro for text.
- (void)chat:(NSString *)prompt instructions:(NSString *)instructions images:(NSArray<NSData *> *)images
       valid:(BOOL (^)(void))valid
  completion:(void (^)(NSString *reply, NSString *message))completion;
- (void)answer:(NSString *)prompt application:(NSString *)application images:(NSArray<NSData *> *)images
         valid:(BOOL (^)(void))valid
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
#ifdef EE_MODEL_TESTS
+ (void)testStatus:(NSInteger)status;
+ (void)testAPI:(NSData * (^ _Nullable)(NSURLRequest *request))responder;
#endif
@end

/// Separate stdio connection per gesture. Only appendSummary can modify a thread.
@interface EECodexReader : NSObject
/// One explicitly confirmed context item, never a new turn. Do not retry on error.
- (void)appendSummary:(NSString *)body toThread:(NSString *)identifier valid:(BOOL (^)(void))valid
           completion:(void (^)(BOOL success,NSString *message))completion;
/// Starts a dedicated ephemeral web search. Only pass user-confirmed public
/// keywords. Never returns model prose, tools or linked conversation data.
- (void)searchPublic:(NSString *)query valid:(BOOL (^)(void))valid
         completion:(void (^)(NSArray<NSDictionary *> *rows, NSString *message))completion;
- (void)list:(nullable NSString *)cursor valid:(BOOL (^)(void))valid
  completion:(void (^)(NSArray<NSDictionary *> *rows, NSString *next, NSString *message))completion;
- (void)read:(NSString *)identifier valid:(BOOL (^)(void))valid
  completion:(void (^)(NSString *excerpt, NSString *message))completion;
- (void)cancel;
@end

FOUNDATION_EXPORT NSNotificationName const EEModelProfileChanged;
FOUNDATION_EXPORT NSString *const EEModelTruncated;
FOUNDATION_EXPORT BOOL EECanContinueProse(NSString *prompt, NSString *answer);
FOUNDATION_EXPORT BOOL EEAllowedSearchKeywords(NSString *query);

NS_ASSUME_NONNULL_END
