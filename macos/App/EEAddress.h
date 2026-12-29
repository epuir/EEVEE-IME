#pragma once
#import <AppKit/AppKit.h>

// Main thread. YES owns this command, including a rejected browser target.
// The session releases its callbacks before delivering insert or done.
BOOL EEAddressRequest(NSString *bundle, NSString *request, BOOL (^current)(void),
                      void (^insert)(NSString *), void (^done)(void));
BOOL EEAddressProtectsDraft(NSString *bundle);
BOOL EEAddressKey(NSEvent *event);
void EECancelAddress(void);
void EEManageAddressMemory(void);
BOOL EETestAddress(void);
