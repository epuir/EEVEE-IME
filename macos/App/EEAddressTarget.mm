#import "EEAddress.h"
#import "EEAddressTarget.h"
#import "EEVault.h"
#import <ApplicationServices/ApplicationServices.h>
#import <Carbon/Carbon.h>

namespace {
enum class Field { Blocked, Page, Address };

BOOL matches(NSString *text, NSString *pattern) {
    return text.length && [text rangeOfString:pattern options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound;
}

// A page can imitate a browser control's name. Its AXWebArea ancestor always
// takes precedence. Never request AXValue, selected text, AXURL or a page title.
Field classify(NSString *role, NSString *subrole, NSString *identifier, NSString *label,
               BOOL web, BOOL toolbar, BOOL reachedWindow) {
    if (matches(subrole,@"secure|password|protected")) return Field::Blocked;
    if (web) return Field::Page;
    if (!reachedWindow || ![@[@"AXTextField",@"AXComboBox",@"AXSearchField"] containsObject:role]) return Field::Blocked;
    if (matches(identifier,@"\\A(?:webBrowserAddressAndSearchField|addressAndSearchBar|urlbar-input|"
            @"omnibox(?:view)?|locationBar(?:TextField)?|kOmniboxElementId|addressBar)\\z")) return Field::Address;
    if (toolbar && matches(label,@"address (?:and search )?bar|address and search|search or enter (?:web)?site name|"
        @"smart search field|search or enter address|地址栏|地址列|搜索或输入网址|搜索或输入网站名称|"
        @"地址和搜索|搜索或输入地址|智慧型搜尋|搜尋或輸入網址|網址列")) return Field::Address;
    return Field::Blocked;
}

id attribute(id object, NSString *name) {
    if (!object || CFGetTypeID((__bridge CFTypeRef)object)!=AXUIElementGetTypeID()) return nil;
    CFTypeRef value = nullptr;
    if (AXUIElementCopyAttributeValue((__bridge AXUIElementRef)object,(__bridge CFStringRef)name,&value)!=kAXErrorSuccess) return nil;
    return CFBridgingRelease(value);
}
NSString *stringAttr(id object, NSString *name) {
    id s = attribute(object,name);
    return [s isKindOfClass:NSString.class] ? s : @"";
}
BOOL equalElement(id a, id b) {
    return a && b && CFGetTypeID((__bridge CFTypeRef)a)==AXUIElementGetTypeID() &&
        CFGetTypeID((__bridge CFTypeRef)b)==AXUIElementGetTypeID() &&
        CFEqual((__bridge CFTypeRef)a,(__bridge CFTypeRef)b);
}

// A standard window alone is not evidence of a regular browsing profile.
// A browser that supplies no positive mode indication gets text lookup only.
BOOL ordinaryMode(NSArray *flags, NSString *identifier, NSString *mode) {
    if (matches([identifier stringByAppendingString:mode],@"incognito|inprivate|private|无痕|隐身|隐私|私密|隱私|無痕")) return NO;
    BOOL regular = matches(mode,@"\\A(?:regular|normal|standard|普通|正常)\\z");
    for (id flag in flags) {
        if (CFGetTypeID((__bridge CFTypeRef)flag)!=CFBooleanGetTypeID() || [flag boolValue]) return NO;
        regular = YES;
    }
    return regular;
}
BOOL ordinaryWindow(id window) {
    NSMutableArray *flags = [NSMutableArray array];
    for (NSString *attributeName in @[@"AXPrivateBrowsing",@"AXIsPrivate",@"AXIncognito",@"AXIsIncognito"]) {
        id flag = attribute(window,attributeName);
        if (flag) [flags addObject:flag];
    }
    return ordinaryMode(flags,stringAttr(window,@"AXIdentifier"),stringAttr(window,@"AXBrowsingMode"));
}
}

@implementation EEAddressTarget {
    NSString *_bundle;
    id _application, _window, _field;
    pid_t _pid;
}
+ (BOOL)browser:(NSString *)bundle {
    return bundle.length && [@[@"com.apple.safari",@"com.apple.safaritechnologypreview",
        @"com.google.chrome",@"com.google.chrome.beta",@"com.google.chrome.canary",@"com.microsoft.edgemac",
        @"com.microsoft.edgemac.beta",@"org.chromium.chromium",@"org.mozilla.firefox",@"org.mozilla.firefoxdeveloperedition",
        @"com.brave.browser",@"com.vivaldi.vivaldi",@"com.operasoftware.opera",@"company.thebrowser.browser"]
        containsObject:bundle.lowercaseString];
}
+ (instancetype)probe:(NSString *)bundle {
    EEAddressTarget *target = [EEAddressTarget new];
    [target inspect:bundle];
    return target;
}
- (void)inspect:(NSString *)bundle {
    _reason = @"无法验证当前输入位置。请用 ⌘L 聚焦浏览器地址栏后重试。";
    if (EEVaultOffline() || ![EEAddressTarget browser:bundle] || IsSecureEventInputEnabled()) return;
    NSRunningApplication *app = NSWorkspace.sharedWorkspace.frontmostApplication;
    if (![app.bundleIdentifier isEqual:bundle] || app.processIdentifier<=0) return;
    if (!AXIsProcessTrusted()) {
        _reason = @"需在「系统设置 → 隐私与安全性 → 辅助功能」允许 EEVEE 验证浏览器焦点。未发送指令。";
        return;
    }
    _bundle = bundle;
    _pid = app.processIdentifier;
    _application = CFBridgingRelease(AXUIElementCreateApplication(_pid));
    if (!_application) return;
    AXUIElementSetMessagingTimeout((__bridge AXUIElementRef)_application,0.12f);
    _window = attribute(_application,@"AXFocusedWindow");
    _field = attribute(_application,@"AXFocusedUIElement");
    if (!_window || !_field) return;
    NSString *role = stringAttr(_field,@"AXRole"), *subrole = stringAttr(_field,@"AXSubrole");
    if (matches(subrole,@"secure|password|protected")) {
        _reason = @"受保护的输入框不能使用网址候选。";
        return;
    }
    BOOL toolbar = NO, web = NO, reached = NO;
    id node = _field;
    for (NSUInteger i=0; node && i<32; i++) {
        if (equalElement(node,_window)) { reached = YES; break; }
        NSString *kind = stringAttr(node,@"AXRole");
        if ([kind isEqual:@"AXWebArea"]) { web = YES; break; }
        if ([kind isEqual:@"AXToolbar"]) toolbar = YES;
        node = attribute(node,@"AXParent");
    }
    Field field = classify(role,subrole,web ? @"" : stringAttr(_field,@"AXIdentifier"),
        toolbar ? stringAttr(_field,@"AXDescription") : @"",web,toolbar,reached);
    if (field==Field::Page) { _page = YES; _ordinary=ordinaryWindow(_window); return; }
    if (field!=Field::Address || [attribute(_field,@"AXEnabled") isEqual:@NO]) return;
    _ordinary = ordinaryWindow(_window);
    _reason = nil;
}
- (BOOL)valid { return !_reason && !_page && [self sameField]; }
- (BOOL)validPage { return _page && [self sameField]; }
- (BOOL)sameField {
    if (EEVaultOffline() || IsSecureEventInputEnabled() || !AXIsProcessTrusted()) return NO;
    NSRunningApplication *app = NSWorkspace.sharedWorkspace.frontmostApplication;
    if (app.processIdentifier!=_pid || ![app.bundleIdentifier isEqual:_bundle] ||
        !equalElement(_window,attribute(_application,@"AXFocusedWindow")) ||
        !equalElement(_field,attribute(_application,@"AXFocusedUIElement")) ||
        matches(stringAttr(_field,@"AXSubrole"),@"secure|password|protected") ||
        [attribute(_field,@"AXEnabled") isEqual:@NO]) return NO;
    return !_ordinary || ordinaryWindow(_window);
}
+ (BOOL)test {
    return [self browser:@"com.apple.Safari"] && ![self browser:@"org.example.Editor"] &&
        classify(@"AXTextField",@"",@"",@"Address and search bar",NO,YES,YES)==Field::Address &&
        classify(@"AXTextField",@"",@"WEBBrowserAddressAndSearchField",@"",NO,NO,YES)==Field::Address &&
        classify(@"AXTextField",@"",@"omnibox",@"",YES,YES,YES)==Field::Page &&
        classify(@"AXTextField",@"AXSecureTextField",@"omnibox",@"",YES,YES,YES)==Field::Blocked &&
        classify(@"AXTextField",@"",@"",@"",NO,NO,YES)==Field::Blocked &&
        !ordinaryMode(@[],@"AXStandardWindow",@"") && !ordinaryMode(@[@YES],@"",@"normal") &&
        !ordinaryMode(@[@NO],@"Incognito",@"") && ordinaryMode(@[@NO],@"",@"") &&
        ordinaryMode(@[],@"",@"regular");
}
@end

BOOL EEAddressProtectsDraft(NSString *bundle) {
    // Do not probe the accessibility hierarchy on every pinyin keystroke.
    // Browser commands remain local until the explicit submit and focus check.
    return [EEAddressTarget browser:bundle];
}

// The separate, opt-in recent-page feature reads only a focused, top-level
// document. Do not traverse a tab strip, URL field, history, form or subframe.
@implementation EEAddressDocument {
    pid_t _pid;
    id _app, _window, _document;
    NSString *_url;
}
+ (instancetype)front:(pid_t)pid {
    if (EEVaultOffline() || pid<=0 || !AXIsProcessTrusted() || IsSecureEventInputEnabled()) return nil;
    NSRunningApplication *front = NSWorkspace.sharedWorkspace.frontmostApplication;
    if (front.processIdentifier!=pid || ![EEAddressTarget browser:front.bundleIdentifier]) return nil;
    EEAddressDocument *source = [self new];
    source->_pid = pid;
    source->_app = CFBridgingRelease(AXUIElementCreateApplication(pid));
    if (!source->_app) return nil;
    AXUIElementSetMessagingTimeout((__bridge AXUIElementRef)source->_app,0.1f);
    source->_window = attribute(source->_app,@"AXFocusedWindow");
    if (!source->_window || !ordinaryWindow(source->_window)) return nil;
    source->_document = [source focusedDocument];
    return source->_document ? source : nil;
}
- (id)focusedDocument {
    id cursor = attribute(_app,@"AXFocusedUIElement"), found = nil;
    for (NSUInteger i=0; cursor && i<28; i++) {
        if (equalElement(cursor,_window)) return found;
        NSString *role = stringAttr(cursor,@"AXRole");
        if (!role.length || matches(role,@"TextField|TextArea|ComboBox|Toolbar|Password|SearchField") ||
            matches(stringAttr(cursor,@"AXSubrole"),@"secure|password|protected") ||
            [attribute(cursor,@"AXEditable") isEqual:@YES]) return nil;
        if ([role isEqual:@"AXWebArea"]) {
            if (found || [attribute(cursor,@"AXLoaded") isEqual:@NO] ||
                [attribute(cursor,@"AXBusy") isEqual:@YES]) return nil;
            found = cursor;
        }
        cursor = attribute(cursor,@"AXParent");
    }
    return nil;
}
- (NSString *)documentURL {
    id url = attribute(_document,@"AXURL");
    if ([url isKindOfClass:NSURL.class]) return [url absoluteString];
    return [url isKindOfClass:NSString.class] ? url : nil;
}
- (BOOL)valid {
    if (EEVaultOffline() || !AXIsProcessTrusted() || IsSecureEventInputEnabled() ||
        NSWorkspace.sharedWorkspace.frontmostApplication.processIdentifier!=_pid ||
        !equalElement(_window,attribute(_app,@"AXFocusedWindow")) || !ordinaryWindow(_window) ||
        !equalElement(_document,[self focusedDocument])) return NO;
    return !_url || [_url isEqual:[self documentURL]];
}
- (NSDictionary *)read:(BOOL (^)(NSString *))allow {
    if (![self valid]) return nil;
    _url = [[self documentURL] copy];
    if (!_url.length || !allow(_url)) return nil;
    NSString *title = stringAttr(_document,@"AXTitle");
    if (!title.length || title.length>200) return nil;
    // A title-only snapshot is preferable to falling back to unrestricted
    // AXChildren, which may include hidden content or editable values.
    NSMutableString *excerpt = [NSMutableString string];
    NSArray *visible = attribute(_document,@"AXVisibleChildren");
    if ([visible isKindOfClass:NSArray.class]) {
        for (NSUInteger i=0; i<MIN(visible.count,16u) && excerpt.length<480; i++) {
            id node = visible[i];
            if (![stringAttr(node,@"AXRole") isEqual:@"AXStaticText"] ||
                [attribute(node,@"AXEditable") isEqual:@YES] ||
                matches(stringAttr(node,@"AXSubrole"),@"secure|password|protected")) continue;
            NSString *text = stringAttr(node,@"AXValue");
            if (!text.length || text.length>480-excerpt.length) continue;
            if (excerpt.length) [excerpt appendString:@" "];
            [excerpt appendString:text];
        }
    }
    if (![self valid]) return nil;
    return @{@"url":_url,@"title":title,@"excerpt":excerpt.copy};
}
@end
