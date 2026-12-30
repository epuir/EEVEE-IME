#pragma once
#import <Foundation/Foundation.h>

// Ephemeral per-pad snapshots. Other candidates are retained for undo only,
// never included in a follow-up or the learning queue.
@interface EEPadTurn : NSObject
@property(copy) NSString *prompt, *recipient;
@property(copy) NSArray<NSString *> *answers;
@property(copy) NSDictionary<NSString *,NSString *> *captions;
@property BOOL rejected;
@property NSUInteger index;
@end

NSString *EEPadQuestion(NSString *raw);
NSString *EEPadFollowPrompt(NSArray<EEPadTurn *> *history, NSString *question, NSString *recipient);
