#import "EEActivation.h"
#import <Carbon/Carbon.h>
#include <cstdio>
#include <pwd.h>
#include <unistd.h>

namespace {
NSString *const identifier = @"com.epuir.inputmethod.EEVEE";

bool installed(NSBundle *bundle) {
    // TIS affects the login session even when a test overrides HOME.
    // Do not register a staging directory, backup, or unpacked download.
    const struct passwd *account = getpwuid(getuid());
    if (!account || !account->pw_dir || !*account->pw_dir || getuid() != geteuid() || !getuid()) return false;
    NSString *home = [NSString stringWithUTF8String:account->pw_dir];
    NSString *path = [home.stringByResolvingSymlinksInPath
        stringByAppendingPathComponent:@"Library/Input Methods/EEVEE.app"];
    return [bundle.bundlePath.stringByResolvingSymlinksInPath isEqualToString:path] &&
        [bundle.bundleIdentifier isEqualToString:identifier] &&
        [[bundle objectForInfoDictionaryKey:@"TISInputSourceID"] isEqual:identifier];
}

bool matches(CFStringRef value) {
    return value && CFStringCompare(value, (__bridge CFStringRef)identifier, kCFCompareCaseInsensitive) == kCFCompareEqualTo;
}

// Each lookup creates a fresh snapshot. Keep the matching object alive for
// the complete TIS call, including after the array has been released.
id findSource(bool includeDisabled) {
    NSArray *sources = CFBridgingRelease(TISCreateInputSourceList(nullptr, includeDisabled));
    for (id item in sources) {
        TISInputSourceRef source = (__bridge TISInputSourceRef)item;
        if (!matches((CFStringRef)TISGetInputSourceProperty(source, kTISPropertyInputSourceID)) ||
            !matches((CFStringRef)TISGetInputSourceProperty(source, kTISPropertyBundleID))) continue;
        NSArray *languages = (__bridge NSArray *)TISGetInputSourceProperty(source, kTISPropertyInputSourceLanguages);
        if (![languages containsObject:@"zh-Hans"] ||
            TISGetInputSourceProperty(source, kTISPropertyInputSourceIsSelectCapable) != kCFBooleanTrue) continue;
        if (includeDisabled || TISGetInputSourceProperty(source, kTISPropertyInputSourceIsEnabled) == kCFBooleanTrue)
            return item;
    }
    return nil;
}
}

int EECheckSelected(void) {
    if (!installed(NSBundle.mainBundle)) return 1;
    TISInputSourceRef current = TISCopyCurrentKeyboardInputSource();
    bool active = current && matches((CFStringRef)TISGetInputSourceProperty(current, kTISPropertyInputSourceID)) &&
        matches((CFStringRef)TISGetInputSourceProperty(current, kTISPropertyBundleID));
    if (current) CFRelease(current);
    if (!active) std::fprintf(stderr, "当前没有选中 EEVEE，请切换后重试。\n");
    return active ? 0 : 9;
}

int EERunActivation(BOOL enable) {
    NSBundle *bundle = NSBundle.mainBundle;
    if (!installed(bundle)) {
        std::fprintf(stderr, "请以当前 Mac 用户运行已安装在 ~/Library/Input Methods 的 EEVEE.app。\n");
        return 1;
    }
    if (enable) {
        OSStatus status = TISRegisterInputSource((__bridge CFURLRef)bundle.bundleURL);
        if (status != noErr) std::fprintf(stderr, "系统注册 EEVEE 时返回 %d，正在核对输入法列表。\n", (int)status);
    }

    bool registered = false;
    int limit = enable ? 24 : 4;
    for (int attempt = 0; ; ++attempt) {
        if (findSource(false)) {
            std::puts("EEVEE 已启用。请从菜单栏的输入法菜单切换到 EEVEE。");
            return 0;
        }
        if (!registered) {
            id item = findSource(true);
            registered = item != nil;
            if (enable && registered) {
                OSStatus status = TISEnableInputSource((__bridge TISInputSourceRef)item);
                if (status != noErr) std::fprintf(stderr, "系统启用 EEVEE 时返回 %d。\n", (int)status);
                // A delayed registration still gets a full verification window.
                limit = attempt + 24;
            }
        }
        // Allow TIS notifications to arrive. Never repeatedly request consent
        // or infer success from registration or TISEnableInputSource alone.
        if (attempt >= limit) break;
        [NSRunLoop.currentRunLoop runUntilDate:[NSDate dateWithTimeIntervalSinceNow:0.25]];
    }
    std::fprintf(stderr, "%s\n", registered ? "已注册 EEVEE，尚未确认启用。" : "系统尚未列出可用的 EEVEE 输入法。");
    std::fprintf(stderr, "如 macOS 提示授权，请核对并确认。前往「系统设置 → 键盘 → 文字输入 → 编辑」，"
                         "点 ＋ 并在「简体中文」下添加 EEVEE。若找不到，请保存工作，退出登录后重新登录再试。\n");
    return 9;
}
