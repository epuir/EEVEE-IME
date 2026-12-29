#import <AppKit/AppKit.h>
@class EETasks;

// Consent follows the selected model service. No credentials in preferences.
NSString *EERecipient(void);
NSString *EEProviderLabel(void);
BOOL EEAttachWindow(void);
void EEToggleWindow(void);

@interface EEWork : NSObject
+ (void)settings;
+ (instancetype)loadConnection;
- (BOOL)maySend:(NSString *)json;
@property(readonly) BOOL connected, allowed, requirements, bugs;
@property(readonly) NSArray<NSString *> *localKinds;
@property(readonly) NSString *revision;
- (EETasks *)client;
- (EETasks *)localClient;
@end

@interface EEInquiry : NSObject
+ (instancetype)parse:(NSString *)prompt;
+ (BOOL)isMessenger:(NSString *)identifier;
+ (NSString *)contact:(NSString *)result;
@property BOOL contact, general, requirements, bugs;
@property(copy) NSString *name;
@end
