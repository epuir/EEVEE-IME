#pragma once
#import <AppKit/AppKit.h>

// Main thread. Missing store is an empty dictionary, inaccessible store nil.
// Only JSON dictionaries up to 8 MiB. A failed save leaves the old data intact.
NSDictionary *EEVaultRead(NSString *area);
BOOL EEVaultWrite(NSString *area, NSDictionary *value);
extern NSNotificationName const EEAccessChanged;
BOOL EEAccessOn(NSString *area);
BOOL EEAccessAllowed(NSString *area, NSString *bundle);
BOOL EEMayUseBrief(NSString *bundle);
void EEManageAccess(NSString *area);
NSUInteger EEAccessRevision(void);
BOOL EEIsTerminal(NSString *bundle);
void EEStartOfflineVault(void);
BOOL EEVaultOffline(void);
BOOL EETestVault(void);
