#pragma once
#import <Foundation/Foundation.h>

// NO only inspects the current user's enabled sources. Return 0 if enabled,
// 9 if the system has not enabled it, 1 for an invalid installation.
int EERunActivation(BOOL enable);
int EECheckSelected(void);
