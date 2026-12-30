#pragma once
#import <AppKit/AppKit.h>

// Main thread. A request only changes the preview, never a live effect.
void EEOpenEffects(NSString *request);
NSUInteger EEActiveEffects(void); // Includes paused instances.
BOOL EEStartFavoriteEffect(NSDictionary *preset);
void EEStopEffects(void);
BOOL EETestEffects(void);

// Read-only local snapshots. An action is valid only for the same task and state.
FOUNDATION_EXPORT NSNotificationName const EEEffectsChanged;
NSArray<NSDictionary *> *EEEffectTasks(void);
typedef NS_ENUM(NSInteger, EEEffectAction) { EEEffectOpen, EEEffectToggle, EEEffectStop, EEEffectAudio };
BOOL EEControlEffect(NSDictionary *task, EEEffectAction action);
NSString *EEPreviewEffectChange(NSDictionary *task, NSDictionary *changes);
BOOL EEApplyEffectChange(NSDictionary *task, NSDictionary *changes);
