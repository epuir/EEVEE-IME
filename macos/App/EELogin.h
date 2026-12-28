#pragma once
#import <AppKit/AppKit.h>

// System registration launches only the input method. Scripts and approval
// records stay in the encrypted terminal store, never in the login item.
NSString *EELoginSession(void);
BOOL EELoginRegister(BOOL *created, NSString *__autoreleasing *error);
BOOL EELoginUnregister(void);
BOOL EELoginEnabled(void);
BOOL EEEffectLoginOn(NSDictionary *preset);
NSString *EESetEffectLogin(NSDictionary *preset, BOOL enable);
void EELoginSettings(void);
void EEWatchLogin(void);
BOOL EETestLogin(void);
