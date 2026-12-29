#pragma once
#import "EECompanion.h"

namespace EECompanion {
NSArray<NSString *> *tones();
NSArray<NSString *> *lengths();
NSDictionary *settings();
NSString *describe();
BOOL save(NSString *name, NSInteger tone, NSInteger length, BOOL enabled, BOOL learn, BOOL interactive, BOOL habits);
BOOL forgetOwner(BOOL clear);
NSArray *records(NSString *query);
BOOL forgetRows(NSArray *selected);
BOOL clearRows();
BOOL testPanel();
BOOL interactionsEnabled();
NSString *feedbackLine(EECompanionEvent event,NSUInteger variant);
BOOL testFeedback(BOOL enabled);
}
