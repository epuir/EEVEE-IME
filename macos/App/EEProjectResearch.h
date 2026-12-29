#pragma once
#import "EEProjects.h"

typedef void (^EEProjectLookup)(NSString *query, NSString *label, NSUInteger first,
                                void (^found)(NSString *excerpt, NSSet<NSString *> *labels));
// Each lookup is bound by the caller to the same approved sources. Only a
// previously previewed label can become a line request, never a path to open.
void EEProjectResearch(NSWindow *window, EEModel *model, NSString *query, NSArray<NSDictionary *> *pictures,
                       EEProjectLookup lookup, BOOL (^valid)(void), void (^progress)(NSString *),
                       void (^done)(NSString *, NSString *));
BOOL EETestProjectResearch(void);
