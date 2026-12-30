#import <AppKit/AppKit.h>

// Main-thread shortcut only. Call immediately before EEOpenCenter(YES)
// with the frontmost process from the original key event.
void EEPadBindFocusedTarget(NSRunningApplication *origin);
void EEOpenCompatibility(NSRunningApplication *origin);
NSView *EEPadPage(NSRect frame);
BOOL EETestPad(void);
