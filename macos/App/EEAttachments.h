#pragma once
#import <AppKit/AppKit.h>

@class EEModel;
@interface EEAttachments : NSObject <NSCopying>
@property(nonatomic,readonly) NSArray<NSData *> *images;
// Only manually supplied pictures carry this recipient across copies and retries.
@property(nonatomic,readonly,copy) NSString *pictureRecipient;
@property(nonatomic,readonly) NSString *pictureError;
+ (NSString *)pictureErrorForRecipient:(NSString *)recipient;
@property(nonatomic,readonly) NSArray<NSDictionary<NSString *,NSString *> *> *texts;
@property(nonatomic,readonly) NSUInteger length;
@property(nonatomic,readonly) BOOL empty;
@property(nonatomic,copy) void (^progress)(NSUInteger reads, NSUInteger characters);
// Return nil on success. Mutations are all-or-nothing.
- (NSString *)addURLs:(NSArray<NSURL *> *)urls;
- (NSString *)addPasteboard:(NSPasteboard *)pasteboard;
- (NSString *)addText:(NSString *)text name:(NSString *)name;
- (NSString *)addJPEG:(NSData *)jpeg;
- (NSString *)replaceText:(NSUInteger)i text:(NSString *)text;
- (void)removeText:(NSUInteger)i;
- (void)removeImage:(NSUInteger)i;
- (NSString *)promptFor:(NSString *)question error:(NSString **)error;
// For long documents, allow bounded in-memory lookups in this copy only.
// Cancel via [model cancel] and the caller's validity block.
- (void)chat:(NSString *)question instructions:(NSString *)instructions model:(EEModel *)model
       valid:(BOOL (^)(void))valid completion:(void (^)(NSString *text, NSString *error))completion;
@end

BOOL EETestAttachments(void);
