#import "EEPadTarget.h"
#import "EEVault.h"
#import "EECapture.h"
#import "EECompletion.h"
#import "EEAddressTarget.h"
#import <ApplicationServices/ApplicationServices.h>
#import <Carbon/Carbon.h>

namespace {
NSString *const changed = @"原窗口、控件或选区已变化，未回填。请复制全文。";
NSString *const uncertain = @"无法确认写入结果，请核对原输入框后再决定是否复制。";

AXUIElementRef element(id obj) {
    return obj && CFGetTypeID((__bridge CFTypeRef)obj)==AXUIElementGetTypeID()
        ? (__bridge AXUIElementRef)obj : nullptr;
}
BOOL owned(id obj, pid_t pid) {
    pid_t owner=0;
    return element(obj) && AXUIElementGetPid(element(obj),&owner)==kAXErrorSuccess && owner==pid;
}
id readAX(id obj, NSString *name, BOOL *safe=nullptr) {
    CFTypeRef result=nullptr;
    AXError error=element(obj) ? AXUIElementCopyAttributeValue(element(obj),(__bridge CFStringRef)name,&result)
                               : kAXErrorInvalidUIElement;
    if (error==kAXErrorSuccess) return CFBridgingRelease(result);
    if (safe && error!=kAXErrorAttributeUnsupported && error!=kAXErrorNoValue) *safe=NO;
    return nil;
}
BOOL same(id a, id b) {
    return a && b && CFEqual((__bridge CFTypeRef)a,(__bridge CFTypeRef)b);
}
BOOL ordinary(NSString *role, NSString *metadata, BOOL enabled, BOOL settable, BOOL protectedField) {
    if (!enabled || !settable || protectedField ||
        ![@[@"AXTextArea",@"AXTextField",@"AXSearchField",@"AXComboBox"] containsObject:role ?: @""]) return NO;
    return [metadata rangeOfString:@"secure|protected|password|passwd|passcode|secret|credential|one[- ]?time|otp|"
        @"captcha|token|private.?key|verification.?code|credit.?card|密码|密碼|口令|验证码|驗證碼|密钥|银行卡|安全码|"
        @"omnibox|urlbar|address.?bar|addressandsearch|locationbar|地址栏"
        options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location==NSNotFound;
}
BOOL fits(CFRange range, CFIndex count) {
    return range.location>=0 && range.length>=0 && range.length<=8192 && count>=range.location &&
        range.length<=count-range.location;
}
BOOL equalRange(CFRange a, CFRange b) { return a.location==b.location && a.length==b.length; }
BOOL ordinaryCaptureApp(NSString *bundle) {
    if (!bundle.length || EEIsTerminal(bundle) || [EEAddressTarget browser:bundle]) return NO;
    return [bundle rangeOfString:@"safari|chrome|chromium|firefox|torbrowser|brave|microsoftedge|browser|"
        @"vivaldi|opera|librewolf|waterfox|orion|thebrowser|password|keychain|authenticator|bitwarden|keepass|"
        @"remote.?desktop|screensharing|teamviewer|anydesk|parallels|vmware|virtualbox"
        options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location==NSNotFound;
}
// Match the same top layer-zero window EECapture will use against the
// accessibility window of the original field. Never fall through a sheet.
BOOL sameWindowBounds(id window,pid_t pid) {
    id origin=readAX(window,@"AXPosition"), size=readAX(window,@"AXSize");
    CGRect ax={};
    if (!origin || !size || CFGetTypeID((__bridge CFTypeRef)origin)!=AXValueGetTypeID() ||
        CFGetTypeID((__bridge CFTypeRef)size)!=AXValueGetTypeID() ||
        !AXValueGetValue((__bridge AXValueRef)origin,kAXValueTypeCGPoint,&ax.origin) ||
        !AXValueGetValue((__bridge AXValueRef)size,kAXValueTypeCGSize,&ax.size)) return NO;
    NSArray *windows=CFBridgingRelease(CGWindowListCopyWindowInfo(
        kCGWindowListOptionOnScreenOnly|kCGWindowListExcludeDesktopElements,kCGNullWindowID));
    for (NSDictionary *row in windows) {
        if (![row[(__bridge NSString *)kCGWindowIsOnscreen] boolValue] ||
            ![row[(__bridge NSString *)kCGWindowLayer] isEqual:@0]) continue;
        NSDictionary *bounds=row[(__bridge NSString *)kCGWindowBounds];
        CGRect cg={};
        return [row[(__bridge NSString *)kCGWindowOwnerPID] intValue]==pid && bounds &&
            CGRectMakeWithDictionaryRepresentation((__bridge CFDictionaryRef)bounds,&cg) && CGRectEqualToRect(ax,cg);
    }
    return NO;
}
BOOL selection(id field, CFRange& range, CFIndex& count) {
    id value=readAX(field,@"AXSelectedTextRange");
    id length=readAX(field,@"AXNumberOfCharacters");
    if (!value || CFGetTypeID((__bridge CFTypeRef)value)!=AXValueGetTypeID() ||
        !AXValueGetValue((__bridge AXValueRef)value,kAXValueTypeCFRange,&range) ||
        ![length isKindOfClass:NSNumber.class]) return NO;
    count=[length integerValue];
    BOOL safe=YES;
    id ranges=readAX(field,@"AXSelectedTextRanges",&safe);
    return safe && fits(range,count) && (!ranges || ([ranges isKindOfClass:NSArray.class] && [ranges count]==1));
}
BOOL sameSelection(CFRange range, CFIndex length, NSString *selected,
                   CFRange saved, CFIndex savedLength, NSString *original) {
    return length==savedLength && fits(range,length) && equalRange(range,saved) &&
        [selected isKindOfClass:NSString.class] && selected.length==(NSUInteger)range.length && [selected isEqual:original];
}
BOOL eligible(pid_t expected, NSRunningApplication *original) {
    NSRunningApplication *front=NSWorkspace.sharedWorkspace.frontmostApplication;
    return expected>0 && expected!=NSRunningApplication.currentApplication.processIdentifier && !original.terminated &&
        front.processIdentifier==expected && [original isEqual:front] && [front.bundleIdentifier isEqual:original.bundleIdentifier];
}
BOOL blenderArea(NSString *bundle,NSString *role,NSString *metadata) {
    if (![bundle.lowercaseString isEqual:@"org.blenderfoundation.blender"] || ![role isEqual:@"AXTextArea"] ||
        !metadata.length || metadata.length>1024) return NO;
    return [metadata rangeOfString:@"console|terminal|shell|交互式|控制台|命令行|终端"
        options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location==NSNotFound &&
        [metadata rangeOfString:@"(?:^|[^a-z])text[ _-]*editor(?:$|[^a-z])|文本编辑器|文字編輯器"
        options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound;
}
}

@implementation EEPadTarget {
    NSRunningApplication *_origin;
    pid_t _pid;
    id _app, _window, _field;
    CFRange _range;
    CFIndex _length;
    NSString *_selected;
    BOOL (^_windowGuard)(void);
}
+ (instancetype)fromShortcut:(NSRunningApplication *)origin {
    EEPadTarget *target=[self new];
    [target bind:origin];
    return target;
}
+ (void)requestPermission {
    if (EEVaultOffline()) return;
    NSDictionary *options=@{(__bridge NSString *)kAXTrustedCheckOptionPrompt:@YES};
    AXIsProcessTrustedWithOptions((__bridge CFDictionaryRef)options);
}
- (void)bind:(NSRunningApplication *)origin {
    _reason=@"原输入框不支持安全回填，请使用复制全文。";
    if (!NSThread.isMainThread || EEVaultOffline() || !origin.bundleIdentifier.length ||
        !eligible(origin.processIdentifier,origin) || IsSecureEventInputEnabled() || EEIsTerminal(origin.bundleIdentifier)) return;
    if (!AXIsProcessTrusted()) {
        _needsPermission=YES;
        _reason=@"回填需要辅助功能权限，授权后请从原输入框重按快捷键。";
        return;
    }
    _origin=origin;
    _pid=origin.processIdentifier;
    _app=CFBridgingRelease(AXUIElementCreateApplication(_pid));
    if (!owned(_app,_pid)) return;
    AXUIElementSetMessagingTimeout(element(_app),0.10f);
    _window=readAX(_app,@"AXFocusedWindow");
    _field=readAX(_app,@"AXFocusedUIElement");
    if (!owned(_window,_pid) || !owned(_field,_pid)) return;
    AXUIElementSetMessagingTimeout(element(_field),0.10f);
    if (![self focusOK] || !selection(_field,_range,_length)) return;
    // Never read AXValue or fetch surrounding text. Only compare an explicit
    // selection, if present, in memory until this binding is used or dropped.
    id selected=_range.length ? readAX(_field,@"AXSelectedText") : @"";
    if (![selected isKindOfClass:NSString.class] || [selected length]!=(NSUInteger)_range.length) return;
    _selected=[selected copy];
    _bundle=origin.bundleIdentifier.copy;
    _name=origin.localizedName ?: _bundle;
    _replaced=_range.length;
    _reason=nil;
}
- (void)prepareCapture {
    if (!EEVaultOffline() && NSThread.isMainThread && !_windowGuard && ordinaryCaptureApp(_bundle) &&
        EEAllowedApp(_bundle) && eligible(_pid,_origin) && sameWindowBounds(_window,_pid)) {
        BOOL (^guard)(void)=[EECapture windowGuard:_bundle];
        if (guard && guard()) _windowGuard=[guard copy];
    }
}
- (BOOL)focusOK {
    if (EEVaultOffline() || !AXIsProcessTrusted() || IsSecureEventInputEnabled() || !eligible(_pid,_origin) ||
        !owned(_window,_pid) || !owned(_field,_pid) || !same(_window,readAX(_app,@"AXFocusedWindow")) ||
        !same(_field,readAX(_app,@"AXFocusedUIElement")) || !same(_window,readAX(_field,@"AXWindow"))) return NO;
    BOOL safe=YES;
    NSString *role=readAX(_field,@"AXRole");
    NSMutableString *metadata=[NSMutableString string];
    for (NSString *name in @[@"AXSubrole",@"AXIdentifier",@"AXPlaceholderValue",@"AXDescription"]) {
        id value=readAX(_field,name,&safe);
        if ([value isKindOfClass:NSString.class]) [metadata appendFormat:@" %@ ",value];
    }
    id protectedField=readAX(_field,@"AXProtectedContent",&safe);
    Boolean writable=false;
    return safe && [readAX(_field,@"AXFocused") isEqual:@YES] &&
        AXUIElementIsAttributeSettable(element(_field),kAXSelectedTextAttribute,&writable)==kAXErrorSuccess &&
        ordinary(role,metadata,[readAX(_field,@"AXEnabled") isEqual:@YES],writable,protectedField && ![protectedField isEqual:@NO]);
}
- (BOOL)matchesSelection:(NSRange)range {
    return _bundle.length && _range.location>=0 && _range.length>=0 &&
        range.location==(NSUInteger)_range.location && range.length==(NSUInteger)_range.length && [self unchanged];
}
- (BOOL)unchanged {
    CFRange range{};
    CFIndex count=0;
    if (![self focusOK] || !selection(_field,range,count)) return NO;
    NSString *selected=range.length ? readAX(_field,@"AXSelectedText") : @"";
    return sameSelection(range,count,selected,_range,_length,_selected);
}
- (BOOL)canCapture {
    return NSThread.isMainThread && !EEVaultOffline() && _windowGuard && !_origin.terminated &&
        AXIsProcessTrusted() && !IsSecureEventInputEnabled() && EEAllowedApp(_bundle) && ordinaryCaptureApp(_bundle);
}
- (BOOL)activateCaptureOrigin {
    return self.canCapture && [EECapture authorized] &&
        [NSWorkspace.sharedWorkspace.frontmostApplication isEqual:NSRunningApplication.currentApplication] &&
        [_origin activateWithOptions:NSApplicationActivateIgnoringOtherApps];
}
- (BOOL)isCaptureOrigin {
    return !EEVaultOffline() && _windowGuard && eligible(_pid,_origin);
}
- (BOOL)matchesCaptureOrigin {
    return self.canCapture && [self isCaptureOrigin] && _windowGuard() &&
        [self unchanged] && sameWindowBounds(_window,_pid);
}
- (BOOL)blenderEditor {
    if (![self matchesCaptureOrigin]) return NO;
    NSMutableString *metadata=[NSMutableString string];
    BOOL safe=YES;
    for (NSString *attribute in @[@"AXIdentifier",@"AXTitle",@"AXDescription",@"AXSubrole"]) {
        id value=readAX(_field,attribute,&safe);
        if ([value isKindOfClass:NSString.class]) [metadata appendFormat:@" %@ ",value];
    }
    return safe && blenderArea(_bundle,readAX(_field,@"AXRole"),metadata);
}
- (BOOL)verified:(NSString *)text {
    CFRange range{};
    CFIndex count=0;
    if (![self focusOK] || !selection(_field,range,count) || count!=_length-_range.length+(CFIndex)text.length) return NO;
    CFRange inserted=CFRangeMake(_range.location,(CFIndex)text.length);
    if (!equalRange(range,inserted) && !equalRange(range,CFRangeMake(inserted.location+inserted.length,0))) return NO;
    AXValueRef requested=AXValueCreate(kAXValueTypeCFRange,&inserted);
    if (!requested) return NO;
    CFTypeRef result=nullptr;
    AXError status=AXUIElementCopyParameterizedAttributeValue(element(_field),
        kAXStringForRangeParameterizedAttribute,requested,&result);
    CFRelease(requested);
    id value=CFBridgingRelease(result);
    return status==kAXErrorSuccess && [value isEqual:text];
}
- (void)attempt:(NSString *)text until:(NSTimeInterval)deadline valid:(BOOL (^)(void))valid
           completion:(void (^)(BOOL,NSString *))done {
    if (!valid() || EEVaultOffline()) { done(NO,changed); return; }
    NSRunningApplication *front=NSWorkspace.sharedWorkspace.frontmostApplication;
    if (NSProcessInfo.processInfo.systemUptime>deadline || _origin.terminated ||
        (![front isEqual:NSRunningApplication.currentApplication] && ![front isEqual:_origin])) {
        done(NO,changed); return;
    }
    if (![front isEqual:_origin]) {
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW,40*NSEC_PER_MSEC),dispatch_get_main_queue(),^{
            [self attempt:text until:deadline valid:valid completion:done];
        });
        return;
    }
    if (![self unchanged] || !valid() || !eligible(_pid,_origin) || IsSecureEventInputEnabled() ||
        !same(_window,readAX(_app,@"AXFocusedWindow")) || !same(_field,readAX(_app,@"AXFocusedUIElement"))) {
        done(NO,changed); return;
    }
    // One AX write only. A timeout can mean the application accepted the edit.
    // Never retry, replace the entire value, synthesize keystrokes, or paste.
    AXError result=AXUIElementSetAttributeValue(element(_field),kAXSelectedTextAttribute,(__bridge CFStringRef)text);
    BOOL success=result==kAXErrorSuccess && [self verified:text];
    done(success,success ? @"已回填到原输入框。" : uncertain);
}
- (void)write:(NSString *)text valid:(BOOL (^)(void))valid completion:(void (^)(BOOL,NSString *))done {
    if (!NSThread.isMainThread || EEVaultOffline() || _reason || !text.length || text.length>200000 ||
        !valid() || !AXIsProcessTrusted() || _origin.terminated || IsSecureEventInputEnabled() ||
        ![_origin activateWithOptions:NSApplicationActivateIgnoringOtherApps]) { done(NO,changed); return; }
    [self attempt:text until:NSProcessInfo.processInfo.systemUptime+1 valid:valid completion:done];
}
@end

BOOL EETestPadTarget(void) {
    if (!EEVaultOffline() || !NSThread.isMainThread) return NO;
    NSString *blender=@"org.blenderfoundation.blender";
    if (!blenderArea(blender,@"AXTextArea",@"Text Editor") || !blenderArea(blender,@"AXTextArea",@"文本编辑器") ||
        blenderArea(blender,@"AXTextArea",@"Python Console · Text Editor") ||
        blenderArea(blender,@"AXTextArea",@"Python") || blenderArea(blender,@"AXTextField",@"Text Editor") ||
        blenderArea(@"org.example.editor",@"AXTextArea",@"Text Editor")) return NO;
    if (!ordinaryCaptureApp(@"org.example.editor") || ordinaryCaptureApp(@"com.google.Chrome") ||
        ordinaryCaptureApp(@"org.example.browser") || ordinaryCaptureApp(@"com.apple.Terminal") ||
        ordinaryCaptureApp(@"org.example.passwords") || [EEPadTarget fromShortcut:nil].canCapture) return NO;
    if (!ordinary(@"AXTextArea",@"",YES,YES,NO) || ordinary(@"AXTextField",@"AXSecureTextField",YES,YES,NO) ||
        ordinary(@"AXTextField",@"验证码",YES,YES,NO) || ordinary(@"AXButton",@"",YES,YES,NO) ||
        ordinary(@"AXTextArea",@"",NO,YES,NO) || ordinary(@"AXTextField",@"",YES,NO,NO) ||
        ordinary(@"AXTextArea",@"",YES,YES,YES)) return NO;
    CFRange r=CFRangeMake(3,2);
    return sameSelection(r,8,@"示例",r,8,@"示例") && !sameSelection(r,8,@"更换",r,8,@"示例") &&
        !sameSelection(CFRangeMake(2,2),8,@"示例",r,8,@"示例") && !sameSelection(r,9,@"示例",r,8,@"示例") &&
        !fits(CFRangeMake(-1,0),10) && !fits(CFRangeMake(2,4),5);
}
