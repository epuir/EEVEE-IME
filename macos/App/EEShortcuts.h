#pragma once
#import <AppKit/AppKit.h>

typedef NS_ENUM(NSInteger, EEShortcut) {
    EEShortcutCenter, EEShortcutPad, EEShortcutProjects, EEShortcutTerminal,
    EEShortcutSites, EEShortcutMemory, EEShortcutDesktop, EEShortcutLatin, EEShortcutComplete,
    EEShortcutVision, EEShortcutTypingMode, EEShortcutLock, EEShortcutUnlock,
    EEShortcutChat, EEShortcutPadMode, EEShortcutCount
};

BOOL EEShortcutMatches(EEShortcut action, NSEvent *event);
NSString *EEShortcutLabel(EEShortcut action);
void EEGlobalKey(EEShortcut action, UInt32 *code, UInt32 *modifiers);
void EEOpenShortcuts(void);
BOOL EETestShortcuts(void);
