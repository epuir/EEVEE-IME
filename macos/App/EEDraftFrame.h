#pragma once
#import <Foundation/Foundation.h>
@class EEAttachments;

// A suspended editor or a previous answer. No reference to IMK's client,
// no file paths, no live application reads, and no persistent storage.
@interface EEDraftFrame : NSObject
@property(copy) NSString *draft, *recipient, *application, *attachmentRecipient;
@property(copy) NSArray<NSString *> *answers;
@property(copy) NSDictionary<NSString *,NSString *> *captions;
@property(copy) NSString *explanation;
@property BOOL rejected;
@property NSUInteger caret, anchor, selected;
@property BOOL latin, manual;
@property(strong) EEAttachments *materials;
@property(readonly) NSRange selection;
- (NSString *)request:(NSString *)request;
@end

BOOL EETestDraftFrame(void);
NSUInteger EEDraftBoundary(NSString *draft,NSUInteger position);
NSUInteger EEDraftLineEdge(NSString *draft,NSUInteger caret,BOOL end);
