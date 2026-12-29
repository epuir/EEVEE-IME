#pragma once
#import <Foundation/Foundation.h>
@class EEModel;

// Main thread. Capture is a single user action, never a background observer.
void EEManageRecentPages(void);
void EERememberCurrentPage(void);
void EEClearRecentPages(void);
BOOL EERecentPageRequested(NSString *prompt);
void EERecallRecentPage(NSString *prompt, EEModel *model, BOOL (^current)(void),
                        void (^completion)(NSString *reply, NSString *error));

// Only for the local website manager. Revalidate the exact row at confirmation.
NSArray<NSDictionary *> *EERecentPages(void);
BOOL EERecentPageCurrent(NSDictionary *row);
BOOL EETestRecentPages(void);
