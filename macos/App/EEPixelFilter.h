#pragma once
#import <Foundation/Foundation.h>

// Main thread. Toggling on requires an explicit user action and confirmation.
// EEPixelStateChanged posts an optional userInfo[@"message"] on the main thread.
void EETogglePixelFilter(void);
BOOL EEPixelActive(void);
void EEStopPixelFilter(void);
BOOL EETestPixelFilter(void);
