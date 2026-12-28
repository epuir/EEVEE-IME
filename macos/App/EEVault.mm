#import "EEVault.h"
#import "EEWork.h"
#import "EECompletion.h"
#import <Security/Security.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

// Objective-C selectors exported by EESealer.swift.
@interface EESealer : NSObject
+ (NSData *)seal:(NSData *)data key:(NSData *)key area:(NSString *)area;
+ (NSData *)open:(NSData *)data key:(NSData *)key area:(NSString *)area;
@end

NSNotificationName const EEAccessChanged = @"EEAccessChanged";
namespace {
constexpr NSUInteger cap = 8*1024*1024;
NSUInteger revision;
NSMutableDictionary<NSString *, NSData *> *offline;
NSMutableDictionary<NSString *, NSDictionary *> *grants;
NSData *sessionKey;

BOOL validArea(NSString *s) {
    return s.length && [s rangeOfString:@"\\A[a-z][a-z-]{0,32}\\z" options:NSRegularExpressionSearch].location != NSNotFound;
}
NSURL *fileFor(NSString *area, BOOL create) {
    NSFileManager *fm = NSFileManager.defaultManager;
    NSURL *folder = [[fm URLsForDirectory:NSApplicationSupportDirectory inDomains:NSUserDomainMask].firstObject
        URLByAppendingPathComponent:@"EEVEE/Workspace" isDirectory:YES];
    if (!folder) return nil;
    if (create && ![fm createDirectoryAtURL:folder withIntermediateDirectories:YES
                     attributes:@{NSFilePosixPermissions:@0700} error:nullptr]) return nil;
    if ([[fm attributesOfItemAtPath:folder.path error:nullptr][NSFileType] isEqual:NSFileTypeSymbolicLink]) return nil;
    return [folder URLByAppendingPathComponent:[area stringByAppendingString:@".sealed"]];
}
NSData *key(BOOL create) {
    if (sessionKey) return sessionKey;
    if (offline) return nil;
    NSMutableDictionary *q = [@{(__bridge id)kSecClass:(__bridge id)kSecClassGenericPassword,
        (__bridge id)kSecAttrService:@"EEVEE-IME.macOS.Workspace",
        (__bridge id)kSecAttrAccount:@"local-v1", (__bridge id)kSecReturnData:@YES} mutableCopy];
    CFTypeRef result = NULL;
    OSStatus status = SecItemCopyMatching((__bridge CFDictionaryRef)q, &result);
    NSData *data = CFBridgingRelease(result);
    if (status == errSecSuccess && data.length == 32) return sessionKey = data;
    if (status != errSecItemNotFound || !create) return nil;
    NSMutableData *secret = [NSMutableData dataWithLength:32];
    if (SecRandomCopyBytes(kSecRandomDefault,secret.length,secret.mutableBytes) != errSecSuccess) return nil;
    [q removeObjectForKey:(__bridge id)kSecReturnData];
    q[(__bridge id)kSecValueData] = secret;
    q[(__bridge id)kSecAttrAccessible] = (__bridge id)kSecAttrAccessibleWhenUnlockedThisDeviceOnly;
    status = SecItemAdd((__bridge CFDictionaryRef)q,nullptr);
    if (status == errSecDuplicateItem) return key(NO);
    if (status != errSecSuccess) return nil;
    return sessionKey = [secret copy];
}
BOOL isPermission(NSString *area) {
    return [area isEqual:@"projects"] || [area isEqual:@"memory"];
}
NSString *grantKey(NSString *area) { return [@"allow-" stringByAppendingString:area]; }
NSDictionary *grant(NSString *area) {
    if (!isPermission(area)) return nil;
    if (!grants) grants = [NSMutableDictionary dictionary];
    if (grants[area]) return grants[area];
    NSDictionary *value = EEVaultRead(grantKey(area));
    if (!value) return nil;
    if (value.count && (![value[@"apps"] isKindOfClass:NSArray.class] ||
                        ![value[@"recipient"] isKindOfClass:NSString.class])) return nil;
    for (id name in value[@"apps"]) if (![name isKindOfClass:NSString.class]) return nil;
    grants[area] = value;
    return value;
}
BOOL saveGrant(NSString *area, NSArray *apps, NSString *recipient, BOOL useBrief) {
    NSDictionary *value = @{@"apps":[apps copy],@"recipient":recipient,@"brief":@(useBrief)};
    if (!EEVaultWrite(grantKey(area),value)) return NO;
    grants[area] = value;
    ++revision;
    [NSNotificationCenter.defaultCenter postNotificationName:EEAccessChanged object:area];
    EEPreferencesChanged();
    return YES;
}
void message(NSString *s) {
    NSAlert *a = [NSAlert new];
    a.messageText = s;
    [a runModal];
}
}

NSDictionary *EEVaultRead(NSString *area) {
    if (!NSThread.isMainThread || !validArea(area)) return nil;
    NSData *blob = offline[area];
    if (!offline) {
        NSURL *url = fileFor(area,NO);
        if (!url) return nil;
        NSError *problem = nil;
        NSDictionary *attrs = [NSFileManager.defaultManager attributesOfItemAtPath:url.path error:&problem];
        if (!attrs) return [problem.domain isEqual:NSCocoaErrorDomain] &&
            (problem.code == NSFileReadNoSuchFileError || problem.code == NSFileNoSuchFileError) ? @{} : nil;
        if (![attrs[NSFileType] isEqual:NSFileTypeRegular] || [attrs fileSize]>cap+64) return nil;
        blob = [NSData dataWithContentsOfURL:url options:0 error:nullptr];
        if (!blob) return nil;
    }
    if (!blob) return @{};
    NSData *secret = key(NO);
    if (!secret) return nil;
    NSData *plain = [EESealer open:blob key:secret area:area];
    if (!plain.length || plain.length > cap) return nil;
    id obj = [NSJSONSerialization JSONObjectWithData:plain options:0 error:nullptr];
    return [obj isKindOfClass:NSDictionary.class] ? obj : nil;
}
BOOL EEVaultWrite(NSString *area, NSDictionary *value) {
    if (!NSThread.isMainThread || !validArea(area) || ![value isKindOfClass:NSDictionary.class] ||
        ![NSJSONSerialization isValidJSONObject:value]) return NO;
    NSData *plain = [NSJSONSerialization dataWithJSONObject:value options:0 error:nullptr];
    if (!plain.length || plain.length > cap) return NO;
    // Never treat a locked Keychain or unreadable store as an empty database.
    if (!EEVaultRead(area)) return NO;
    NSData *secret = key(YES);
    if (!secret) return NO;
    NSData *blob = [EESealer seal:plain key:secret area:area];
    if (!blob.length) return NO;
    if (offline) { offline[area] = blob; return YES; }
    NSURL *url = fileFor(area,YES);
    return url && [blob writeToURL:url options:NSDataWritingAtomic error:nullptr];
}
NSUInteger EEAccessRevision(void) { return revision; }
BOOL EEIsTerminal(NSString *bundle) {
    return bundle.length && [bundle rangeOfString:@"(?:^|\\.)(?:terminal|iterm2?|wezterm|ghostty|warp(?:-stable)?|alacritty|kitty|hyper|tabby)(?:\\.|$)"
        options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location != NSNotFound;
}
BOOL EEAccessOn(NSString *area) { return [grant(area)[@"recipient"] isEqual:EERecipient()]; }
BOOL EEAccessAllowed(NSString *area, NSString *bundle) {
    if (!bundle.length || [bundle isEqual:NSBundle.mainBundle.bundleIdentifier] || EEIsTerminal(bundle) ||
        [bundle rangeOfString:@"password|keychainaccess|bitwarden|keepass" options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location != NSNotFound)
        return NO;
    return EEAccessOn(area) && [grant(area)[@"apps"] containsObject:bundle];
}
BOOL EEMayUseBrief(NSString *bundle) {
    return EEContextEnabled() && EEAccessAllowed(@"memory",bundle) && [grant(@"memory")[@"brief"] isEqual:@YES];
}
void EEManageAccess(NSString *area) {
    if (!isPermission(area)) return;
    [grants removeObjectForKey:area];
    NSDictionary *original = grant(area);
    if (!original) { message(@"无法读取授权记录。请先确认已解锁本机钥匙串。"); return; }
    BOOL memory = [area isEqual:@"memory"];
    NSString *recipient = EERecipient();
    NSMutableArray *apps = [original[@"apps"] mutableCopy] ?: [NSMutableArray array];
    NSButton *enable = [NSButton checkboxWithTitle:memory ? @"启用跨应用任务记忆" : @"允许从应用内查询项目资料" target:nil action:nullptr];
    enable.state = EEAccessOn(area) ? NSControlStateValueOn : NSControlStateValueOff;
    NSButton *chat = [NSButton checkboxWithTitle:@"允许 EEVEE 独立聊天" target:nil action:nullptr];
    chat.state = [apps containsObject:@"eevee.chat"] ? NSControlStateValueOn : NSControlStateValueOff;
    [apps removeObject:@"eevee.chat"];
    NSButton *brief = [NSButton checkboxWithTitle:@"补全时附任务简述（还需开启「参考前文」）" target:nil action:nullptr];
    brief.state = enable.state && [original[@"brief"] isEqual:@YES] ? NSControlStateValueOn : NSControlStateValueOff;
    NSView *form = [[NSView alloc] initWithFrame:NSMakeRect(0,0,442,memory ? 151 : 122)];
    CGFloat top = NSHeight(form.bounds);
    enable.frame = NSMakeRect(0,top-26,442,24);
    chat.frame = NSMakeRect(0,top-54,442,24);
    [form addSubview:enable]; [form addSubview:chat];
    if (memory) { brief.frame = NSMakeRect(0,top-82,442,24); [form addSubview:brief]; }
    NSPopUpButton *list = [[NSPopUpButton alloc] initWithFrame:NSMakeRect(0,6,442,28) pullsDown:NO];
    [form addSubview:list];
    NSTextField *label = [NSTextField labelWithString:@"已允许的应用（按应用标识匹配，浏览器内所有网站共用权限）"];
    label.textColor = NSColor.secondaryLabelColor;
    label.frame = NSMakeRect(2,37,440,20);
    [form addSubview:label];
    NSAlert *a = [NSAlert new];
    a.messageText = memory ? @"跨应用记忆 · 使用权限" : @"项目资料库 · 使用权限";
    a.informativeText = [NSString stringWithFormat:@"当前服务为 %@。\n%@",EEProviderLabel(), memory ?
        @"仅从允许的应用收录确认选词和成功的普通指令。普通文字请求会把相关任务摘要、偏好与近期记录发给此服务。仅在允许跨应用分享时启用。" :
        @"在允许的应用中用「查项目 关键词」检索已启用的资料。先显示本机命中片段，每次确认后才发送给此服务。"];
    a.accessoryView = form;
    a.window.sharingType = NSWindowSharingNone;
    [a addButtonWithTitle:@"保存"];
    [a addButtonWithTitle:@"取消"];
    [a addButtonWithTitle:@"添加应用…"];
    NSButton *remove = [a addButtonWithTitle:@"移除所选"];
    for (;;) {
        [list removeAllItems];
        [list addItemsWithTitles:apps.count ? apps : @[@"未添加应用"]];
        remove.enabled = list.enabled = apps.count>0;
        NSInteger response = [a runModal];
        if (response == NSAlertThirdButtonReturn) {
            NSOpenPanel *panel = [NSOpenPanel openPanel];
            panel.allowedContentTypes = @[UTTypeApplicationBundle];
            panel.directoryURL = [NSURL fileURLWithPath:@"/Applications" isDirectory:YES];
            panel.allowsMultipleSelection = YES;
            if ([panel runModal] == NSModalResponseOK) for (NSURL *url in panel.URLs) {
                NSString *bid = [NSBundle bundleWithURL:url].bundleIdentifier;
                if (!bid.length || [apps containsObject:bid]) continue;
                if (EEIsTerminal(bid) || [bid isEqual:NSBundle.mainBundle.bundleIdentifier] ||
                    [bid rangeOfString:@"password|keychainaccess|bitwarden|keepass" options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location != NSNotFound) {
                    message(@"终端、密码管理器和输入法自身不能加入此列表。"); continue;
                }
                [apps addObject:bid];
            }
            continue;
        }
        if (response == NSAlertThirdButtonReturn+1) { [apps removeObject:list.titleOfSelectedItem]; continue; }
        if (response != NSAlertFirstButtonReturn) return;
        if (![recipient isEqual:EERecipient()]) { message(@"服务已变更，请重新核对权限。"); return; }
        if (enable.state && !apps.count && !chat.state) { message(@"请先选择允许的应用。"); continue; }
        if (chat.state) [apps addObject:@"eevee.chat"];
        if (!saveGrant(area,apps,enable.state ? recipient : @"",memory && brief.state))
            message(@"授权未保存，请检查本机钥匙串和磁盘。");
        return;
    }
}

BOOL EEVaultOffline(void) { return offline != nil; }
void EEStartOfflineVault(void) {
    offline = [NSMutableDictionary dictionary];
    grants = [NSMutableDictionary dictionary];
    NSMutableData *testKey = [NSMutableData dataWithLength:32];
    if (SecRandomCopyBytes(kSecRandomDefault,testKey.length,testKey.mutableBytes)==errSecSuccess) sessionKey = testKey;
}
BOOL EETestVault(void) {
    if (!offline || !sessionKey || !EEVaultWrite(@"sample",@{@"text":@"offline sample"}) ||
        ![EEVaultRead(@"sample")[@"text"] isEqual:@"offline sample"] || EEVaultRead(@"../sample")) return NO;
    if (EEAccessOn(@"memory") || EEAccessOn(@"projects")) return NO;
    NSArray *apps = @[@"org.example.Editor",@"org.example.Messenger"];
    if (!saveGrant(@"memory",apps,EERecipient(),NO) ||
        !saveGrant(@"projects",@[@"org.example.Editor"],EERecipient(),NO)) return NO;
    return EEAccessAllowed(@"memory",@"org.example.Editor") && !EEAccessAllowed(@"memory",@"org.example.Other")
        && !EEAccessAllowed(@"memory",@"com.apple.Terminal") && !EEAccessAllowed(@"projects",@"org.example.Messenger");
}
