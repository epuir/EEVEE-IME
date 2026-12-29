#pragma once
#import <AppKit/AppKit.h>
#import <QuartzCore/QuartzCore.h>
#include "EEEffectsMotion.h"

// A transparent particle layer. The same renderer backs the preview, live
// displays and the windowless bitmap test.
@interface EEEffectsCanvas : NSObject
@property(nonatomic, readonly) CALayer *layer;
@property(nonatomic) double intensity;
- (instancetype)initWithSeed:(uint32_t)seed;
- (void)setInput:(const EEWeather::Input &)input;
- (void)preview:(EEWeather::Settings)settings size:(CGSize)size seconds:(double)seconds;
- (void)advance:(EEWeather::Settings)settings size:(CGSize)size
          count:(int)count seconds:(double)seconds;
@end

BOOL EETestEffectPixels(void);
CALayer *EEEffectsPreviewLayer(void); // Windowless 440×245 preview background.
