#pragma once
#import <Foundation/Foundation.h>
@class EEModel;

BOOL EEEditRequested(NSString *request);
void EEReviewEdit(id client, NSString *request, EEModel *model, BOOL (^valid)(void),
                  void (^ready)(NSRange range,NSString *value,NSString *error));
BOOL EETestTextEdit(void);
