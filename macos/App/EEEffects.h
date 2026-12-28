#pragma once
#import <AppKit/AppKit.h>

// Main thread. A request only changes the preview, never a live effect.
void EEOpenEffects(NSString *request);
NSUInteger EEActiveEffects(void); // Includes paused instances.
BOOL EEStartFavoriteEffect(NSDictionary *preset);
void EEStopEffects(void);
BOOL EETestEffects(void);
