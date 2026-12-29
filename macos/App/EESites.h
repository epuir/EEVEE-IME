#pragma once
#import <AppKit/AppKit.h>

NSView *EESitesPage(NSRect frame);
void EESitesFromAddress(NSArray<NSDictionary *> *sources, NSString *question, BOOL split);
BOOL EETestSites(void);
