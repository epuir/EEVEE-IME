#pragma once
#import <AppKit/AppKit.h>

NSView *EEProjectsPage(NSRect frame);
void EEStartProjectWeb(void);
void EEStopProjectWeb(void);
BOOL EEProjectsEnabled(void);
NSUInteger EEProjectsRevision(void);
// Called on the main thread. An empty excerpt means no usable result.
void EEProjectSearch(NSString *source, NSString *query, BOOL (^valid)(void), void (^done)(NSString *excerpt));
BOOL EETestProjects(void);
