#import "EEDesktopShortcut.h"
#import "EECompletion.h"
#import "EEShortcuts.h"
#import "EETerminal.h"
#import <ApplicationServices/ApplicationServices.h>
#import <Carbon/Carbon.h>

namespace {
constexpr UInt32 signature=0x45454443; // EEDC
EventHandlerRef handler;
struct Binding {
    EEShortcut action;
    EventHotKeyRef key=nullptr;
    UInt32 code=0,modifiers=0,identifier=0;
    BOOL held=NO;
};
Binding bindings[]={{EEShortcutDesktop},{EEShortcutTerminal}};
UInt32 serial;
BOOL recording, quitting;
id finderMonitor;

BOOL enabled() {
    return !quitting && !recording && ![NSUserDefaults.standardUserDefaults boolForKey:@"EEDisableCenterKeys"];
}
BOOL wantsLess() {
    return enabled() && [NSUserDefaults.standardUserDefaults boolForKey:@"EEDesktopLess"];
}
BOOL safeToOpen() {
    return enabled() && !IsSecureEventInputEnabled() && !NSApp.modalWindow;
}
OSStatus shortcut(EventHandlerCallRef,EventRef event,void *) {
    EventHotKeyID key{};
    if (GetEventParameter(event,kEventParamDirectObject,typeEventHotKeyID,nullptr,
        sizeof(key),nullptr,&key)!=noErr || key.signature!=signature) return eventNotHandledErr;
    for (Binding &item:bindings) {
        if (!item.key || key.id!=item.identifier) continue;
        if (GetEventKind(event)==kEventHotKeyReleased) item.held=NO;
        else if (!item.held) {
            item.held=YES;
            if (safeToOpen()) {
                if (item.action==EEShortcutTerminal) EEOpenTerminalList();
                else EEOpenDesktopCommand();
            }
        }
        return noErr;
    }
    return eventNotHandledErr;
}
void updateShortcut() {
    // Unregister both old assignments first, including when their keys are swapped.
    for (Binding &item:bindings) {
        UInt32 code=0,modifiers=0;
        EEGlobalKey(item.action,&code,&modifiers);
        if (item.key && enabled() && item.code==code && item.modifiers==modifiers) continue;
        if (item.key) UnregisterEventHotKey(item.key);
        item.key=nullptr;
        item.held=NO;
        item.code=code;
        item.modifiers=modifiers;
    }
    if (!enabled() || !handler) return;
    for (Binding &item:bindings) {
        if (item.key) continue;
        item.identifier=++serial;
        EventHotKeyID key{signature,item.identifier};
        if (RegisterEventHotKey(item.code,item.modifiers,key,GetApplicationEventTarget(),0,&item.key)!=noErr)
            item.key=nullptr;
    }
}
BOOL isFinder(NSRunningApplication *app) {
    return app.processIdentifier>0 && [app.bundleIdentifier isEqual:@"com.apple.finder"];
}
BOOL surface(NSString *role,id selected) {
    return ( [role isEqual:@"AXList"] || [role isEqual:@"AXGroup"] ||
             [role isEqual:@"AXScrollArea"] || [role isEqual:@"AXBrowser"] ) &&
        [selected isKindOfClass:NSArray.class] && ![selected count];
}
id readAX(id object,CFStringRef attribute,BOOL *absent=nullptr) {
    if (!object || CFGetTypeID((__bridge CFTypeRef)object)!=AXUIElementGetTypeID()) return nil;
    CFTypeRef result=nullptr;
    AXError error=AXUIElementCopyAttributeValue((__bridge AXUIElementRef)object,attribute,&result);
    if (absent) *absent=error==kAXErrorNoValue || error==kAXErrorAttributeUnsupported;
    return CFBridgingRelease(result);
}
BOOL blankDesktop(NSRunningApplication *app) {
    if (!isFinder(app) || !AXIsProcessTrusted()) return NO;
    id finder=CFBridgingRelease(AXUIElementCreateApplication(app.processIdentifier));
    if (!finder) return NO;
    AXUIElementSetMessagingTimeout((__bridge AXUIElementRef)finder,0.12f);
    BOOL noWindow=NO;
    readAX(finder,kAXFocusedWindowAttribute,&noWindow);
    if (!noWindow) return NO;
    id focus=readAX(finder,kAXFocusedUIElementAttribute);
    BOOL outsideWindow=NO;
    readAX(focus,kAXWindowAttribute,&outsideWindow);
    if (!outsideWindow) return NO;
    id selected=readAX(focus,kAXSelectedChildrenAttribute) ?: readAX(focus,kAXSelectedRowsAttribute);
    return surface(readAX(focus,kAXRoleAttribute),selected) &&
        NSWorkspace.sharedWorkspace.frontmostApplication.processIdentifier==app.processIdentifier;
}
BOOL lessKey(NSEvent *key) {
    constexpr NSUInteger mask=NSEventModifierFlagControl|NSEventModifierFlagCommand|
                              NSEventModifierFlagOption|NSEventModifierFlagShift;
    return key.keyCode==kVK_ANSI_Comma && !key.isARepeat &&
        (key.modifierFlags&mask)==NSEventModifierFlagShift && [key.characters isEqual:@"<"];
}
void updateFinder() {
    // The opt-in Finder listener cannot consume a key. Never log or forward events.
    BOOL needed=wantsLess() && isFinder(NSWorkspace.sharedWorkspace.frontmostApplication) && AXIsProcessTrusted();
    if (!needed && finderMonitor) {
        [NSEvent removeMonitor:finderMonitor];
        finderMonitor=nil;
    }
    if (!needed || finderMonitor) return;
    finderMonitor=[NSEvent addGlobalMonitorForEventsMatchingMask:NSEventMaskKeyDown handler:^(NSEvent *key) {
        NSRunningApplication *app=NSWorkspace.sharedWorkspace.frontmostApplication;
        if (isFinder(app) && wantsLess() && safeToOpen() && lessKey(key) && blankDesktop(app))
            EEOpenDesktopCommand();
    }];
}
}

NSString *EEDesktopMenuTitle(void) {
    if (!enabled()) return @"桌面 AI 指令…";
    return [NSString stringWithFormat:@"桌面 AI 指令…  %@%@",EEShortcutLabel(EEShortcutDesktop),
        bindings[0].key ? @"" : @"（全局注册失败，请换键）"];
}
NSString *EETerminalMenuTitle(void) {
    if (!enabled()) return @"终端任务中心…";
    return [NSString stringWithFormat:@"终端任务中心…  %@%@",EEShortcutLabel(EEShortcutTerminal),
        bindings[1].key ? @"" : @"（全局注册失败，请换键）"];
}
void EECheckDesktopAccess(void) {
    if (!wantsLess() || AXIsProcessTrusted()) return;
    NSDictionary *options=@{(__bridge NSString *)kAXTrustedCheckOptionPrompt:@YES};
    AXIsProcessTrustedWithOptions((__bridge CFDictionaryRef)options);
}
void EEWatchDesktopCommand(void) {
    EventTypeSpec events[]={{kEventClassKeyboard,kEventHotKeyPressed},{kEventClassKeyboard,kEventHotKeyReleased}};
    InstallEventHandler(GetApplicationEventTarget(),shortcut,2,events,nullptr,&handler);
    NSNotificationCenter *center=NSNotificationCenter.defaultCenter;
    for (NSString *name in @[EECompletionChanged,@"EEShortcutsChanged",@"EEShortcutRecording"]) {
        [center addObserverForName:name object:nil queue:NSOperationQueue.mainQueue usingBlock:^(NSNotification *note) {
            if ([note.name isEqual:@"EEShortcutRecording"]) recording=[note.object boolValue];
            updateShortcut();
            updateFinder();
        }];
    }
    [NSWorkspace.sharedWorkspace.notificationCenter addObserverForName:NSWorkspaceDidActivateApplicationNotification
        object:nil queue:NSOperationQueue.mainQueue usingBlock:^(__unused NSNotification *note) { updateFinder(); }];
    [center addObserverForName:NSApplicationWillTerminateNotification object:nil queue:NSOperationQueue.mainQueue
        usingBlock:^(__unused NSNotification *note) {
            quitting=YES;
            updateFinder();
            updateShortcut();
            if (handler) RemoveEventHandler(handler);
            handler=nullptr;
        }];
    updateShortcut();
    updateFinder();
}

BOOL EETestDesktopShortcut(void) {
    UInt32 code=0, modifiers=0;
    EEGlobalKey(EEShortcutTerminal,&code,&modifiers);
    if (code!=kVK_ANSI_T || modifiers!=(controlKey|optionKey)) return NO;
    EEGlobalKey(EEShortcutDesktop,&code,&modifiers);
    auto key=^NSEvent *(NSEventModifierFlags flags,BOOL repeat) {
        return [NSEvent keyEventWithType:NSEventTypeKeyDown location:NSZeroPoint modifierFlags:flags
            timestamp:0 windowNumber:0 context:nil characters:@"<" charactersIgnoringModifiers:@","
            isARepeat:repeat keyCode:kVK_ANSI_Comma];
    };
    return code==kVK_ANSI_K && modifiers==(controlKey|optionKey) &&
        surface(@"AXGroup",@[]) && !surface(@"AXTextField",@[]) && !surface(@"AXList",@[@1]) &&
        !surface(@"AXGroup",nil) && lessKey(key(NSEventModifierFlagShift,NO)) &&
        !lessKey(key(NSEventModifierFlagShift,YES)) && !lessKey(key(NSEventModifierFlagCommand,NO));
}
