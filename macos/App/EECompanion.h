#pragma once
#import <AppKit/AppKit.h>

// Main thread only. Interaction lines are local UI, never candidate text.
typedef NS_ENUM(NSInteger, EECompanionEvent) {
    EECompanionTyping, EECompanionSelecting, EECompanionAsking,
    EECompanionWaiting, EECompanionAnsweredLine, EECompanionSprint,
    EECompanionFlip, EECompanionFollow, EECompanionCopied, EECompanionEdit,
    EECompanionPicture, EECompanionInserted, EECompanionChat, EECompanionPlain,
    EECompanionEventCount
};
NSString *EECompanionLine(EECompanionEvent event);

// One passive view per panel. present: can be called on every redraw.
// note: is for an actual gesture, never text or application identifiers.
@interface EECompanionFeedback : NSView
@property(nonatomic,readonly) CGFloat preferredHeight;
- (void)present:(EECompanionEvent)event;
- (void)note:(EECompanionEvent)event;
- (void)attachTo:(NSView *)parent frame:(NSRect)frame tint:(NSColor *)color;
- (void)reset;
@end
void EEManageCompanion(void);
BOOL EECompanionRecall(NSString *request);

// Only for ordinary text commands. Capture the revision before starting and
// call Answered once on a successful reply, with the original user request.
NSUInteger EECompanionRevision(void);
NSString *EECompanionPrompt(NSString *request);
void EECompanionAnswered(NSString *request, NSUInteger revision);

// Do not send ranked results to a model. Only report confirmed local choices
// after a successful insert or copy, never raw input, previews or AI replies.
extern NSString *const EECompanionPad;
BOOL EECompanionHabitsEnabled(void);
NSArray<NSString *> *EECompanionWords(NSString *bundle, NSString *spelling, BOOL initials, NSArray<NSString *> *local);
void EECompanionPicked(NSString *bundle, NSString *spelling, BOOL initials, NSString *word);

BOOL EETestCompanion(void);
