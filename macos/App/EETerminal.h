#pragma once
#import <AppKit/AppKit.h>

// Main thread. Opening a draft never contacts a model or launches a command.
NSView *EETerminalPage(NSRect frame);
NSUInteger EETerminalRunning(void);
void EETerminalDraft(NSString *request);
void EEOpenTerminalSource(NSString *request, NSString *bundle, id client);
void EEOpenDesktopCommand(void);
void EEOpenTerminalList(void);
void EEAdjustEffectTask(NSDictionary *task, NSString *request);
int EERunTerminalHost(void);
void EETerminalShutdown(void);
BOOL EETestTerminal(void);
BOOL EETestTerminalEditor(void);
