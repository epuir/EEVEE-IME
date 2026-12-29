#pragma once
#import <Foundation/Foundation.h>

void EEOpenProfiles(void);
void EEOpenCodexLinks(void);
BOOL EECodexLinkRequested(NSString *prompt);
NSString *EECodexLinkQuery(NSString *prompt);
void EEOpenCodexTask(NSString *prompt, NSString *source);
BOOL EETestProfiles(void);
