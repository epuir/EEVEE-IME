#pragma once
#import <AppKit/AppKit.h>
BOOL EEProjectContactsValid(NSArray *rows);
NSDictionary *EEProjectMatchContact(NSArray *rows, NSString *query);
NSArray *EEProjectEditContacts(NSArray *rows, NSArray *(^loadAuthors)(void));
BOOL EETestProjectPeople(void);
