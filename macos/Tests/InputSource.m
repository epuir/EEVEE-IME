// Only used on the disposable GitHub-hosted runner. Send events directly
// to a private NSTextView, never to a global event queue or another app.
#import <AppKit/AppKit.h>
#import <Carbon/Carbon.h>
#import <stdio.h>

static void spin(double seconds) {
    [NSRunLoop.currentRunLoop runUntilDate:[NSDate dateWithTimeIntervalSinceNow:seconds]];
}
static NSString *sourceID(TISInputSourceRef source) {
    return source ? (__bridge NSString *)TISGetInputSourceProperty(source, kTISPropertyInputSourceID) : nil;
}
static void describe(TISInputSourceRef source) {
    for (id key in @[(__bridge id)kTISPropertyInputSourceType, (__bridge id)kTISPropertyInputSourceIsEnableCapable,
                     (__bridge id)kTISPropertyInputSourceIsEnabled,
                     (__bridge id)kTISPropertyInputSourceIsSelectCapable, (__bridge id)kTISPropertyInputSourceLanguages]) {
        NSLog(@"%@ = %@", key, (__bridge id)TISGetInputSourceProperty(source, (__bridge CFStringRef)key));
    }
}
static BOOL type(NSTextView *view, NSString *text, unsigned short keyCode) {
    NSEvent *event = [NSEvent keyEventWithType:NSEventTypeKeyDown location:NSZeroPoint
        modifierFlags:0 timestamp:NSProcessInfo.processInfo.systemUptime windowNumber:view.window.windowNumber
        context:nil characters:text charactersIgnoringModifiers:text isARepeat:NO keyCode:keyCode];
    BOOL used = [view.inputContext handleEvent:event];
    spin(.06);
    printf("key %d handled=%d, marked=%d, length=%lu\n", keyCode, used,
           view.hasMarkedText, (unsigned long)view.string.length);
    return used;
}
static int exercise(NSString *path, BOOL registration) {
    NSString *identifier = @"com.epuir.inputmethod.EEVEE";
    if (![[NSBundle bundleWithPath:path].bundleIdentifier isEqual:identifier]) return 1;
    OSStatus status = noErr;
    // Verify what the real installer did. Do not register a missing source
    // here, as that would conceal installation failures.
    NSDictionary *filter = @{(__bridge NSString *)kTISPropertyInputSourceID:identifier};
    NSArray *list __attribute__((objc_precise_lifetime)) =
        CFBridgingRelease(TISCreateInputSourceList((__bridge CFDictionaryRef)filter, true));
    if (!list.count) { fprintf(stderr, "Input source missing\n"); return 1; }
    TISInputSourceRef eevee = (__bridge TISInputSourceRef)list.firstObject;
    describe(eevee);
    NSArray *languages = (__bridge NSArray *)TISGetInputSourceProperty(eevee, kTISPropertyInputSourceLanguages);
    NSString *bundleID = (__bridge NSString *)TISGetInputSourceProperty(eevee, kTISPropertyBundleID);
    if (![[sourceID(eevee) lowercaseString] isEqual:identifier.lowercaseString] ||
        ![bundleID.lowercaseString isEqual:identifier.lowercaseString] ||
        ![languages containsObject:@"zh-Hans"] ||
        TISGetInputSourceProperty(eevee, kTISPropertyInputSourceIsSelectCapable) != kCFBooleanTrue) return 1;
    if (registration) {
        puts("Verified installed input source, simplified Chinese and select capability.");
        return 0;
    }
    TISInputSourceRef previous = TISCopyCurrentKeyboardInputSource();
    if (!previous) return 2;
    NSWindow *window = [[NSWindow alloc] initWithContentRect:NSMakeRect(100,100,420,240)
        styleMask:NSWindowStyleMaskTitled backing:NSBackingStoreBuffered defer:NO];
    NSTextView *field = [[NSTextView alloc] initWithFrame:window.contentView.bounds];
    window.contentView = field;
    [NSApp setActivationPolicy:NSApplicationActivationPolicyRegular];
    [NSApp activateIgnoringOtherApps:YES];
    [window makeKeyAndOrderFront:nil];
    [window makeFirstResponder:field];
    [field.inputContext activate];
    spin(.5);
    int result = 1;
    BOOL enabledForTest = NO, selectedForTest = NO;
    @try {
        // Try from a real foreground input context, with fresh snapshots.
        BOOL wasEnabled = TISGetInputSourceProperty(eevee, kTISPropertyInputSourceIsEnabled) == kCFBooleanTrue;
        if (!wasEnabled) {
            status = TISEnableInputSource(eevee);
            printf("Enable with active NSTextView: %d\n", (int)status);
            if (status != noErr) return 3;
        }
        // The installed-source snapshot can be stale after an enable operation.
        NSArray *enabled __attribute__((objc_precise_lifetime)) = nil;
        for (int n = 0; n < 20; ++n) {
            spin(.3);
            enabled = CFBridgingRelease(TISCreateInputSourceList((__bridge CFDictionaryRef)filter, false));
            if (enabled.count) break;
        }
        if (!enabled.count) {
            NSArray *latest __attribute__((objc_precise_lifetime)) =
                CFBridgingRelease(TISCreateInputSourceList((__bridge CFDictionaryRef)filter, true));
            if (latest.count) describe((__bridge TISInputSourceRef)latest.firstObject);
            fprintf(stderr, "%s\n", latest.count ? "Registered, absent from enabled list" : "Input source no longer registered");
            return latest.count ? 9 : 1;
        }
        TISInputSourceRef available = (__bridge TISInputSourceRef)enabled.firstObject;
        describe(available);
        if (TISGetInputSourceProperty(available, kTISPropertyInputSourceIsEnabled) != kCFBooleanTrue) return 9;
        enabledForTest = !wasEnabled;
        for (int n = 0; n < 10; ++n) {
            status = TISSelectInputSource(available);
            if (status != paramErr) break;
            spin(.5);
        }
        printf("Select input method: %d\n", (int)status);
        if (status != noErr) return 4;
        selectedForTest = YES;
        spin(1.5);
        TISInputSourceRef current = TISCopyCurrentKeyboardInputSource();
        BOOL active = [sourceID(current) isEqual:identifier];
        if (current) CFRelease(current);
        printf("EEVEE selected: %d, window key: %d, input context: %d\n", active, window.isKeyWindow,
            [field.inputContext.selectedKeyboardInputSource isEqual:identifier]);
        if (!active) return 5;
        type(field, @"n", kVK_ANSI_N);
        type(field, @"i", kVK_ANSI_I);
        type(field, @"h", kVK_ANSI_H);
        type(field, @"a", kVK_ANSI_A);
        type(field, @"o", kVK_ANSI_O);
        type(field, @" ", kVK_Space);
        if (![field.string isEqual:@"你好"] || field.hasMarkedText) return 6;
        type(field, @"s", kVK_ANSI_S);
        type(field, @"h", kVK_ANSI_H);
        type(field, @"i", kVK_ANSI_I);
        if (!field.hasMarkedText) return 7;
        type(field, @"\033", kVK_Escape);
        if (![field.string isEqual:@"你好"] || field.hasMarkedText) return 8;
        puts("InputMethodKit to NSTextView: nihao -> 你好, Escape cancelled second composition.");
        result = 0;
    } @finally {
        if (selectedForTest) TISSelectInputSource(previous);
        if (enabledForTest) TISDisableInputSource(eevee);
        CFRelease(previous);
        [window orderOut:nil];
        (void)list;
    }
    return result;
}
int main(int argc, const char *argv[]) {
    @autoreleasepool {
        if (argc != 3 || ![NSProcessInfo.processInfo.environment[@"GITHUB_ACTIONS"] isEqual:@"true"] ||
            ![NSProcessInfo.processInfo.environment[@"RUNNER_ENVIRONMENT"] isEqual:@"github-hosted"]) return 10;
        [NSApplication.sharedApplication finishLaunching];
        return exercise([NSString stringWithUTF8String:argv[1]], !strcmp(argv[2],"register"));
    }
}
