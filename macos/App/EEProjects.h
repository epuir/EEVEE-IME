#pragma once
#import <AppKit/AppKit.h>

NSView *EEProjectsPage(NSRect frame);
void EEStartProjectWeb(void);
void EEStopProjectWeb(void);
BOOL EEProjectsEnabled(void);
NSUInteger EEProjectsRevision(void);
// Local sorting only. Keep the revision from before opening the picker.
NSArray<NSDictionary *> *EEProjectMemoryChoices(NSString *topic);
BOOL EEProjectSetMemoryLinks(NSString *topic, NSIndexSet *selected, NSUInteger revision);
// Called on the main thread. An empty excerpt means no usable result.
void EEProjectSearch(NSString *source, NSString *query, BOOL (^valid)(void), void (^done)(NSString *excerpt));
BOOL EETestProjects(void);
