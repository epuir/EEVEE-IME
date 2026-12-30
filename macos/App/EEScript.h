#pragma once
#import <Foundation/Foundation.h>

@class EEModel;
// Keep explicit script operations, especially local syntax checks, out of
// generic AI paths even when the body looks like a different instruction.
static inline BOOL EEScriptCommand(NSString *text) {
    return text.length && [text rangeOfString:@"\\A\\s*/(?:blender|cocos)(?:\\s|[:：]|\\z)"
        options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound;
}
typedef NS_ENUM(NSInteger, EEScriptKind) { EEScriptNone, EEScriptPython, EEScriptJavaScript };
EEScriptKind EEScriptFor(NSString *app, NSString *request);
void EEPrepareScript(EEScriptKind kind, NSString *request, EEModel *model, BOOL (^valid)(void),
                     void (^completion)(NSArray<NSString *> *values, NSString *status));
BOOL EETestScripts(void);
BOOL EECanFillBlender(NSString *text);
BOOL EECocosHost(NSString *bundle);
BOOL EECanFillCocos(NSString *text);
