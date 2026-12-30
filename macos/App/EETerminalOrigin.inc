#import <ApplicationServices/ApplicationServices.h>
#import <Carbon/Carbon.h>
#import <InputMethodKit/InputMethodKit.h>

// Remember only the originating pane and selection. Do not fetch AXValue,
// read a screen, inspect the clipboard or log the user's terminal session.
namespace EETerminalOrigin {
id attr(id element, NSString *key) {
    if (!element || CFGetTypeID((__bridge CFTypeRef)element)!=AXUIElementGetTypeID()) return nil;
    CFTypeRef value=nullptr;
    if (AXUIElementCopyAttributeValue((__bridge AXUIElementRef)element,(__bridge CFStringRef)key,&value)!=kAXErrorSuccess) return nil;
    return CFBridgingRelease(value);
}
BOOL same(id a, id b) {
    return a && b && CFGetTypeID((__bridge CFTypeRef)a)==AXUIElementGetTypeID() &&
        CFGetTypeID((__bridge CFTypeRef)b)==AXUIElementGetTypeID() && CFEqual((__bridge CFTypeRef)a,(__bridge CFTypeRef)b);
}
BOOL caret(id field, CFIndex *location) {
    id data=attr(field,@"AXSelectedTextRange");
    CFRange r={};
    if (!data || CFGetTypeID((__bridge CFTypeRef)data)!=AXValueGetTypeID() ||
        !AXValueGetValue((__bridge AXValueRef)data,kAXValueTypeCFRange,&r) || r.location<0 || r.length) return NO;
    *location=r.location;
    return YES;
}
BOOL singleLine(NSString *s) {
    return s.length && [s rangeOfCharacterFromSet:NSCharacterSet.newlineCharacterSet].location==NSNotFound &&
        [s rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location==NSNotFound &&
        [s rangeOfString:@"[\\p{Cc}\\p{Cf}\\p{Zl}\\p{Zp}]" options:NSRegularExpressionSearch].location==NSNotFound &&
        !EETerminalReview::problem(s);
}
BOOL fresh(NSTimeInterval start, NSTimeInterval now) { return start>0 && now>=start && now-start<300; }
BOOL test() {
    return singleLine(@"pwd") && !singleLine(@"a\nb") && !singleLine(@"a\rb") && !singleLine(@"a\tb") &&
        !singleLine(@"a\u2028b") && !singleLine(@"a\u202Eb") && !singleLine(@"a\x1b[Ab") &&
        fresh(10,309) && !fresh(10,310) && !fresh(12,11);
}
}
@interface EETerminalPane : NSObject
+ (instancetype)capture:(NSString *)bundle client:(id)client;
- (NSString *)excerpt;
- (BOOL)matches:(BOOL)inFront;
- (BOOL)check:(BOOL)inFront rereading:(BOOL)rereading;
- (BOOL)insert:(NSString *)script;
@property(nonatomic,readonly) NSRunningApplication *app;
@end
@implementation EETerminalPane {
    id<IMKTextInput,NSObject> _client;
    id _application, _window, _field;
    CFIndex _caret;
}
+ (instancetype)capture:(NSString *)bundle client:(id)client {
    if (EEVaultOffline() || !EEIsTerminal(bundle) || !client || IsSecureEventInputEnabled() || !AXIsProcessTrusted()) return nil;
    NSRunningApplication *app=NSWorkspace.sharedWorkspace.frontmostApplication;
    if (![app.bundleIdentifier isEqual:bundle] || app.processIdentifier<=0) return nil;
    EETerminalPane *pane=[self new];
    pane->_app=app;
    pane->_client=client;
    pane->_application=CFBridgingRelease(AXUIElementCreateApplication(app.processIdentifier));
    if (!pane->_application) return nil;
    AXUIElementSetMessagingTimeout((__bridge AXUIElementRef)pane->_application,0.4f);
    pane->_window=EETerminalOrigin::attr(pane->_application,@"AXFocusedWindow");
    pane->_field=EETerminalOrigin::attr(pane->_application,@"AXFocusedUIElement");
    if (!EETerminalOrigin::caret(pane->_field,&pane->_caret) || ![pane matches:YES]) return nil;
    return pane;
}
- (BOOL)matches:(BOOL)inFront { return [self check:inFront rereading:NO]; }
- (BOOL)check:(BOOL)inFront rereading:(BOOL)rereading {
    using namespace EETerminalOrigin;
    if (EEVaultOffline() || _app.terminated || IsSecureEventInputEnabled() || !AXIsProcessTrusted() ||
        (inFront && NSWorkspace.sharedWorkspace.frontmostApplication.processIdentifier!=_app.processIdentifier)) return NO;
    @try {
        if (![[_client bundleIdentifier] isEqual:_app.bundleIdentifier]) return NO;
    } @catch (NSException *) { return NO; }
    CFIndex location=0;
    id field=attr(_application,@"AXFocusedUIElement");
    BOOL valid=same(_window,attr(_application,@"AXFocusedWindow")) && same(_field,field) &&
        same(_window,attr(field,@"AXWindow")) && [attr(field,@"AXRole") isEqual:@"AXTextArea"] &&
        ![attr(field,@"AXSubrole") isEqual:@"AXSecureTextField"] &&
        ![attr(field,@"AXProtectedContent") isEqual:@YES] && caret(field,&location);
    // Only an explicitly authorized fresh preview may advance to a new
    // prompt in this same pane. A pending insertion cannot move its target.
    if (valid && rereading) _caret=location;
    return valid && location==_caret;
}
- (NSString *)excerpt {
    if (![self check:NO rereading:YES] || _caret<=0) return nil;
    CFIndex count=MIN(_caret,32768);
    CFRange span=CFRangeMake(_caret-count,count);
    id parameter=CFBridgingRelease(AXValueCreate(kAXValueTypeCFRange,&span));
    CFTypeRef result=nullptr;
    if (!parameter || AXUIElementCopyParameterizedAttributeValue((__bridge AXUIElementRef)_field,
        CFSTR("AXStringForRange"),(__bridge CFTypeRef)parameter,&result)!=kAXErrorSuccess) return nil;
    NSString *text=CFBridgingRelease(result);
    if (![text isKindOfClass:NSString.class] || text.length>(NSUInteger)count || ![self matches:NO]) return nil;
    // Suppress the fragment at a truncated boundary, which could split a secret.
    if (_caret>count) {
        NSRange first=[text rangeOfCharacterFromSet:NSCharacterSet.newlineCharacterSet];
        if (first.location==NSNotFound) return nil;
        text=[text substringFromIndex:NSMaxRange(first)];
    }
    return EETerminalReview::excerpt(text);
}
- (BOOL)insert:(NSString *)script {
    if (!EETerminalOrigin::singleLine(script) || ![self matches:YES]) return NO;
    @try {
        [_client insertText:script replacementRange:NSMakeRange(NSNotFound,0)];
        return YES;
    } @catch (NSException *) { return NO; }
}
@end
