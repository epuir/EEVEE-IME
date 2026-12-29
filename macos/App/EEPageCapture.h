#pragma once
#import <AppKit/AppKit.h>

// A manual capture lives on the link. JPEG bytes have separate vault areas
// so a full set of images never competes with the project text budget.
BOOL EEPageCaptureValid(NSDictionary *source);
BOOL EEPageCaptureEditing(NSString *projectID, NSDictionary *source);
void EEPageCapturePrune(NSArray *before, NSArray *after);
void EEOpenPageCapture(NSString *projectID, NSDictionary *source,
                       BOOL (^current)(NSDictionary *), BOOL (^save)(NSDictionary *, NSDictionary *));
void EEStopPageCapture(void);
BOOL EETestPageCapture(void);
