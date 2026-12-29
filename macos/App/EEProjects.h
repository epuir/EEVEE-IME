#pragma once
#import <AppKit/AppKit.h>
@class EEModel;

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
// Intent recognition never reads a library, calls a service or grants access.
NSString *EEProjectAutoTerms(NSString *prompt);
void EEProjectAnswer(NSWindow *window, EEModel *model, NSString *source, NSString *query,
                     BOOL (^valid)(void), void (^progress)(NSString *), void (^done)(NSString *, NSString *));
BOOL EETestProjects(void);
