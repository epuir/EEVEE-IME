#pragma once
#import <AppKit/AppKit.h>

// Main thread. Only confirmed text and successful ordinary instructions.
NSView *EEMemoryPage(NSRect frame);
void EEMemoryRecord(NSString *bundle, NSString *text, BOOL instruction);
// Replace EEMemoryRecord(...,YES) on a successful ordinary text-only answer.
// Pass the revision used to build the request. Pass nil for an unshareable
// answer to keep only the existing short-term instruction behavior.
typedef NS_ENUM(NSInteger, EEAnswerWrite) {
    EEAnswerSkipped, EEAnswerStored, EEAnswerExcerpt, EEAnswerWriteFailed
};
// Only an authorized turn that reached the store can report a failed write.
EEAnswerWrite EEMemoryRecordAnswer(NSString *source, NSString *question, NSString *answer, NSUInteger expectedRevision);
// Empty when out of scope. Completion receives a brief, never the journal.
NSString *EEMemoryContext(NSString *bundle, NSString *prompt, BOOL completion);
NSUInteger EEMemoryRevision(void);
// A fixed, accessible, unpaused task on the main thread. Nil grants no access.
NSString *EECurrentConversationTask(NSString *source);
// Snapshots have no authority of their own. Recheck on every follow-up.
NSDictionary *EELatestSharedAnswer(NSString *source);
BOOL EECanResumeAnswer(NSDictionary *snapshot);
// Local project links use only stable identifiers. A link never grants access.
NSArray<NSDictionary *> *EEMemoryTopics(void);
BOOL EEPinMemoryTopic(NSString *identifier);
NSString *EEMemoryTopicForSearch(NSString *bundle, NSString *query);
NSString *EEAllowedCodexTopic(NSString *source, NSString *query);
BOOL EETestMemory(void);
