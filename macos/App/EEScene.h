#import <AppKit/AppKit.h>

BOOL EESceneLooksLike(NSString *code);
NSString *EESceneError(NSString *code);
NSString *EESceneDemo(void);
NSString *EEScenePrompt(void);
NSTask *EESceneLaunch(NSString *code, NSString *title, NSString **error);
void EESceneExport(NSWindow *window, NSString *code, NSString *title);
BOOL EETestScene(void);
