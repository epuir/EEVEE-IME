#pragma once
#import <Foundation/Foundation.h>

@class EEModel;
typedef NS_ENUM(NSInteger, EEScriptKind) { EEScriptNone, EEScriptPython, EEScriptJavaScript };
EEScriptKind EEScriptFor(NSString *app, NSString *request);
void EEPrepareScript(EEScriptKind kind, NSString *request, EEModel *model, BOOL (^valid)(void),
                     void (^completion)(NSArray<NSString *> *values, NSString *status));
BOOL EETestScripts(void);
