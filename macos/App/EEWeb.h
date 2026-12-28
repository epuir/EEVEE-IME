#pragma once
#import <Foundation/Foundation.h>

// A single public URL. The caller supplies a thread-safe cancellation check.
BOOL EEWebCanFetch(NSString *url);
void EEWebFetch(NSString *url, BOOL (^valid)(void), void (^done)(NSString *text, NSString *error));
BOOL EETestWeb(void);
