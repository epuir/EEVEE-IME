#pragma once
#import <Foundation/Foundation.h>

BOOL EEReviewVisible(void);
void EEReview(NSString *title, NSString *text, NSString *action, BOOL (^valid)(void), void (^reply)(BOOL));
