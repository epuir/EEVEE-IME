#import "EECompletion.h"
#import "EEWork.h"
#import <InputMethodKit/InputMethodKit.h>

NSNotificationName const EECompletionChanged = @"EECompletionChanged";

namespace {
NSUserDefaults *prefs() { return NSUserDefaults.standardUserDefaults; }
NSString *keyFor(BOOL pad) { return pad ? @"EEAutoPad" : @"EEAutoTyping"; }
void toggle(NSString *key, NSString *title, NSString *details) {
    NSString *recipient = EERecipient();
    if ([[prefs() stringForKey:key] isEqual:recipient]) {
        [prefs() removeObjectForKey:key];
    } else {
        [NSApp activateIgnoringOtherApps:YES];
        NSAlert *a = [NSAlert new];
        a.messageText = title;
        a.informativeText = [NSString stringWithFormat:@"接收服务为 %@。\n\n%@\n\n只在允许分享这些内容时开启。请求可能消耗额度。",EEProviderLabel(),details];
        [a addButtonWithTitle:@"取消"];
        [a addButtonWithTitle:@"确认开启"];
        if ([a runModal] != NSAlertSecondButtonReturn || ![recipient isEqual:EERecipient()]) return;
        [prefs() setObject:recipient forKey:key];
    }
    EEPreferencesChanged();
}
}

void EEPreferencesChanged(void) {
    [NSNotificationCenter.defaultCenter postNotificationName:EECompletionChanged object:nil];
}
BOOL EEAutoEnabled(BOOL pad) { return [[prefs() stringForKey:keyFor(pad)] isEqual:EERecipient()]; }
BOOL EEContextEnabled(void) { return [[prefs() stringForKey:@"EEContextPermission"] isEqual:EERecipient()]; }
void EEToggleAuto(BOOL pad) {
    toggle(keyFor(pad),pad ? @"开启输入面板自动补全？" : @"开启系统拼音自动补全？",
           pad ? @"输入面板停顿时自动发送拼音及标准词库的参考候选。若授权参考前文，还会发送面板内的前文。不会附图。" :
                 @"普通拼音和 AI 指令草稿中，停顿后会自动发送拼音、标准词库的参考候选，以及本次锁定的字和位置。若已授权参考前文，还会发送前文。不会附图。可在「输入设置」排除应用。");
}
void EEToggleContext(void) {
    if (EEContextEnabled()) [prefs() removeObjectForKey:@"EELongPrefixRecipient"];
    toggle(@"EEContextPermission",@"允许补全参考前文？",
        @"手动和自动补全时，最多再发送光标前 512 个字符，可能包含公司资料或聊天内容。指令草稿与输入面板只使用各自内部的前文。不会读取选区或光标之后的内容。");
}
NSTimeInterval EEPauseSeconds(void) {
    NSInteger ms = [prefs() integerForKey:@"EEPauseMillis"];
    return ms >= 300 && ms <= 2000 ? ms / 1000.0 : 0.6;
}
BOOL EECanPredict(NSString *spelling, BOOL manual) {
    if (!spelling.length || spelling.length > 128) return NO;
    NSUInteger letters = 0;
    for (NSUInteger i=0; i<spelling.length; ++i) {
        unichar c = [spelling characterAtIndex:i];
        if (c >= 'a' && c <= 'z') ++letters;
        else if (c != '\'' || !i || i+1 == spelling.length || [spelling characterAtIndex:i-1] == '\'') return NO;
    }
    return letters >= (manual ? 1u : 2u);
}
BOOL EEAllowedApp(NSString *bundle) {
    if (!bundle.length || [bundle isEqual:NSBundle.mainBundle.bundleIdentifier]) return NO;
    if ([[prefs() stringArrayForKey:@"EEExcludedApps"] containsObject:bundle]) return NO;
    return [bundle rangeOfString:@"(?:^|\\.)(?:terminal|iterm2?|wezterm|ghostty|warp(?:-stable)?|1password[^.]*|onepassword[^.]*|passwords|keychainaccess|bitwarden[^.]*|keepass[^.]*)(?:\\.|$)"
        options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location == NSNotFound;
}
static NSString *filtered(NSString *text,NSUInteger limit) {
    if (!text.length) return @"";
    if (text.length > limit) {
        NSUInteger start = text.length-limit;
        if (CFStringIsSurrogateLowCharacter([text characterAtIndex:start])) ++start;
        text = [text substringFromIndex:start];
    }
    // Do not include a suspected credential, link or token in a prediction.
    if ([text rangeOfString:@"密码|验证码|口令|令牌|密钥|(?:password|token|secret|api[ _-]?key|bearer)\\b|://|[a-z0-9_=-]{24,}|[0-9]{6,}|[●•]{2,}"
        options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location != NSNotFound) return @"";
    return text;
}
NSString *EETrimContext(NSString *text) { return filtered(text,512); }
static NSString *prefixBeforeMark(id raw,NSUInteger limit) {
    id<IMKTextInput, NSObject> client = raw;
    @try {
        NSRange mark = client.markedRange;
        NSRange selection = client.selectedRange;
        if (!mark.length || mark.location == NSNotFound || !mark.location || selection.length ||
            selection.location < mark.location || selection.location-mark.location > mark.length) return @"";
        NSUInteger length = MIN(mark.location,limit);
        NSRange r = NSMakeRange(mark.location-length,length);
        NSRange actual = NSMakeRange(NSNotFound,0);
        NSString *s = [client stringFromRange:r actualRange:&actual];
        if (![s isKindOfClass:NSString.class] || actual.location < r.location ||
            actual.location > mark.location || actual.length != mark.location-actual.location ||
            s.length != actual.length) return @"";
        if (s.length && CFStringIsSurrogateLowCharacter([s characterAtIndex:0])) s = [s substringFromIndex:1];
        return filtered(s,limit);
    } @catch (NSException *exception) { return @""; }
}
NSString *EEPrefix(id raw) { return prefixBeforeMark(raw,512); }
NSString *EEManualPrefix(id raw,NSString *committed) {
    NSString *s=prefixBeforeMark(raw,2000);
    // Only extend a prefix that agrees with the recent text at the caret.
    // A deletion, moved caret or unavailable prefix can never resurrect history.
    if (s.length!=2000 || committed.length>3000 || s.length>=committed.length ||
        ![committed hasSuffix:s]) return s;
    @try {
        NSRange mark=[(id<IMKTextInput, NSObject>)raw markedRange];
        if (!mark.length || mark.location==NSNotFound || mark.location<committed.length) return s;
    } @catch (NSException *exception) { return @""; }
    return filtered(committed,3000);
}
