#pragma once
#import <AppKit/AppKit.h>

extern NSNotificationName const EECompletionChanged;
void EEPreferencesChanged(void);
BOOL EEAutoEnabled(BOOL pad);
void EEToggleAuto(BOOL pad);
BOOL EEContextEnabled(void);
void EEToggleContext(void);
NSTimeInterval EEPauseSeconds(void);
BOOL EECanPredict(NSString *spelling, BOOL manual);
BOOL EEAllowedApp(NSString *bundle);
NSString *EEPrefix(id client);
NSString *EEManualPrefix(id client, NSString *committed);
NSString *EETrimContext(NSString *text);
NSArray<NSString *> *EEWords(NSString *spelling);
NSArray<NSString *> *EEStandardWords(NSString *spelling);
NSArray<NSString *> *EEReadingWords(NSString *spelling, BOOL initials, BOOL personal);
NSString *EEReadingKeys(NSString *spelling, BOOL initials);
