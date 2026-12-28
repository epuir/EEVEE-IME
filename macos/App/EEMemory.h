#pragma once
#import <AppKit/AppKit.h>

// Main thread. Only confirmed text and successful ordinary instructions.
NSView *EEMemoryPage(NSRect frame);
void EEMemoryRecord(NSString *bundle, NSString *text, BOOL instruction);
// Empty when out of scope. Completion receives a brief, never the journal.
NSString *EEMemoryContext(NSString *bundle, NSString *prompt, BOOL completion);
NSUInteger EEMemoryRevision(void);
// Local project links use only stable identifiers. A link never grants access.
NSArray<NSDictionary *> *EEMemoryTopics(void);
BOOL EEPinMemoryTopic(NSString *identifier);
NSString *EEMemoryTopicForSearch(NSString *bundle, NSString *query);
BOOL EETestMemory(void);
