#pragma once
#import <AppKit/AppKit.h>
@class EEPadTarget;

// Requests are routed only from explicit outermost text commands.
BOOL EEStickerRequest(NSString *request);
void EEOpenStickerRequest(NSString *request, NSRunningApplication *origin);
void EEOpenPadStickers(NSString *request, EEPadTarget *origin);
void EEOpenStickers(NSString *topic); // Empty topic opens the offline collection.
BOOL EETestSticker(void);
