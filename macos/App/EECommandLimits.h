#pragma once
#import <Foundation/Foundation.h>

static inline NSUInteger EECheckedLimit(NSInteger value) {
    return value>=512 && value<=200000 ? (NSUInteger)value : 200000;
}
static inline NSUInteger EECommandLimit(void) {
    return EECheckedLimit([NSUserDefaults.standardUserDefaults integerForKey:@"EECommandLimit"]);
}
