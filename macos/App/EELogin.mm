#import "EELogin.h"
#import "EEVault.h"
#import "EETerminalJobs.h"
#import <Carbon/Carbon.h>
#import <Security/AuthSession.h>
#import <ServiceManagement/ServiceManagement.h>
#include <sys/sysctl.h>
#include <unistd.h>

namespace {
BOOL fakeRegistered;

BOOL installed() {
    NSString *path = [NSHomeDirectory() stringByAppendingPathComponent:@"Library/Input Methods/EEVEE.app"];
    return getuid()!=0 && geteuid()==getuid() &&
        [NSBundle.mainBundle.bundleIdentifier isEqual:@"com.epuir.inputmethod.EEVEE"] &&
        [NSBundle.mainBundle.bundlePath.stringByResolvingSymlinksInPath isEqual:path.stringByResolvingSymlinksInPath];
}
BOOL loginEvent(NSAppleEventDescriptor *event) {
    return event.eventClass == kCoreEventClass && event.eventID == kAEOpenApplication &&
        [event paramDescriptorForKeyword:keyAEPropData].enumCodeValue == keyAELaunchedAsLogInItem;
}
}

NSString *EELoginSession(void) {
    if (EEVaultOffline()) return @"test-login-1";
    SecuritySessionId session = 0;
    char boot[80] = {};
    size_t size = sizeof(boot);
    if (SessionGetInfo(callerSecuritySession,&session,nullptr)!=errSecSuccess || !session ||
        sysctlbyname("kern.bootsessionuuid",boot,&size,nullptr,0)!=0 || size<2 || size>sizeof(boot)) return nil;
    boot[sizeof(boot)-1] = 0;
    return [NSString stringWithFormat:@"%s-%u",boot,(unsigned)session];
}
BOOL EELoginEnabled(void) {
    if (EEVaultOffline()) return fakeRegistered;
    return installed() && SMAppService.mainAppService.status == SMAppServiceStatusEnabled;
}
BOOL EELoginRegister(BOOL *created, NSString *__autoreleasing *error) {
    *created = NO;
    if (EEVaultOffline()) {
        *created = !fakeRegistered;
        fakeRegistered = YES;
        return YES;
    }
    if (!installed()) {
        *error = @"请用安装后的 EEVEE 开启登录自启。";
        return NO;
    }
    SMAppService *service = SMAppService.mainAppService;
    if (service.status==SMAppServiceStatusEnabled || service.status==SMAppServiceStatusRequiresApproval) return YES;
    NSError *reason = nil;
    if (![service registerAndReturnError:&reason]) {
        *error = [NSString stringWithFormat:@"注册登录项失败。请检查安装位置和系统设置。%@",reason.localizedDescription ?: @""];
        return NO;
    }
    *created = YES;
    return YES;
}
BOOL EELoginUnregister(void) {
    if (EEVaultOffline()) { fakeRegistered = NO; return YES; }
    SMAppService *service = SMAppService.mainAppService;
    return service.status==SMAppServiceStatusNotRegistered || [service unregisterAndReturnError:nullptr];
}
void EELoginSettings(void) {
    if (!EEVaultOffline()) [SMAppService openSystemSettingsLoginItems];
}
BOOL EEEffectLoginOn(NSDictionary *preset) {
    return preset && [EETerminalDesk.shared loginForEffect:preset];
}
NSString *EESetEffectLogin(NSDictionary *preset, BOOL enable) {
    EETerminalDesk *desk = EETerminalDesk.shared;
    return [desk setLogin:enable forEffect:preset] ? nil : desk.problem;
}
void EEWatchLogin(void) {
    if (EEVaultOffline()) return;
    // Only a system login launch can consume pre-approved favorites. Opening a
    // window, switching keyboards, CLI checks and normal starts do nothing.
    [NSNotificationCenter.defaultCenter addObserverForName:NSApplicationDidFinishLaunchingNotification
        object:NSApp queue:nil usingBlock:^(__unused NSNotification *note) {
            if (!loginEvent(NSAppleEventManager.sharedAppleEventManager.currentAppleEvent) || !EELoginEnabled()) return;
            NSString *session = EELoginSession();
            if (session.length) [EETerminalDesk.shared startLoginFavorites:session];
        }];
}

BOOL EETestLogin(void) {
    if (!EEVaultOffline() || fakeRegistered) return NO;
    NSAppleEventDescriptor *event = [NSAppleEventDescriptor appleEventWithEventClass:kCoreEventClass
        eventID:kAEOpenApplication targetDescriptor:NSAppleEventDescriptor.currentProcessDescriptor
        returnID:kAutoGenerateReturnID transactionID:kAnyTransactionID];
    if (!event || loginEvent(event) || loginEvent(nil)) return NO;
    [event setParamDescriptor:[NSAppleEventDescriptor descriptorWithEnumCode:keyAELaunchedAsLogInItem]
        forKeyword:keyAEPropData];
    if (!loginEvent(event)) return NO;
    EETerminalDesk *desk = [EETerminalDesk new];
    if (!desk || desk.favorites.count || desk.jobs.count) return NO;
    NSDictionary *before = EEVaultRead(@"terminal");
    NSDictionary *beforeEffects = EEVaultRead(@"effects");
    if (!beforeEffects || beforeEffects.count) return NO;
    BOOL ok = ^BOOL {
        if (![desk record:@"printf 'login'" directory:@"/" name:@"登录测试" confirmedRun:NO] ||
            ![desk favorite:desk.recent.firstObject name:@"登录测试"]) return NO;
        NSDictionary *item = desk.favorites.firstObject;
        if (item[@"login"] || EELoginEnabled() || ![desk setLogin:YES forFavorite:item] ||
            !EELoginEnabled() || [desk startLoginFavorites:EELoginSession()] || desk.jobs.count) return NO;
        item = desk.favorites.firstObject;
        NSMutableDictionary *different = item.mutableCopy;
        different[@"command"] = @"printf 'edited'";
        if ([desk setLogin:YES forFavorite:different]) return NO;
        NSDictionary *saved = EEVaultRead(@"terminal");
        NSMutableDictionary *edited = saved.mutableCopy;
        edited[@"favorites"] = @[different];
        if (!EEVaultWrite(@"terminal",edited)) return NO;
        EETerminalDesk *mismatch = [EETerminalDesk new];
        if ([mismatch startLoginFavorites:@"test-login-2"] || mismatch.jobs.count) {
            [mismatch shutdown]; return NO;
        }
        if (!EEVaultWrite(@"terminal",saved)) return NO;
        if (![desk favorite:item name:@"重命名"] || !desk.favorites.firstObject[@"login"]) return NO;
        // A revoked system permission cannot schedule a run.
        fakeRegistered = NO;
        if ([desk startLoginFavorites:@"test-login-2"] || desk.jobs.count) return NO;
        fakeRegistered = YES;
        if ([desk startLoginFavorites:@"test-login-2"]!=1 || desk.jobs.count!=1 ||
            [desk startLoginFavorites:@"test-login-2"]) return NO;
        EETerminalDesk *reopened = [EETerminalDesk new];
        if ([reopened startLoginFavorites:@"test-login-2"] || reopened.jobs.count) {
            [reopened shutdown]; return NO;
        }
        if (![desk setLogin:NO forFavorite:desk.favorites.firstObject] || EELoginEnabled() ||
            [desk startLoginFavorites:@"test-login-3"]) return NO;
        NSDictionary *preset = @{@"kind":@0,@"speed":@1,@"density":@1,@"wind":@0,@"color":@(-1),@"pile":@NO};
        if ([desk setLogin:YES forEffect:preset] || EELoginEnabled()) return NO;
        if (!EEVaultWrite(@"effects",@{@"presets":@[preset]}) ||
            ![desk setLogin:YES forFavorite:desk.favorites.firstObject] || ![desk setLogin:YES forEffect:preset] ||
            ![desk favorite:desk.favorites.firstObject name:@""] || !EELoginEnabled() ||
            ![desk loginForEffect:preset] || ![desk setLogin:NO forEffect:preset] || EELoginEnabled()) return NO;
        // An EEVEE login entry the user already owned must be left alone.
        fakeRegistered = YES;
        return !desk.favorites.count && [desk setLogin:YES forEffect:preset] &&
            [desk setLogin:NO forEffect:preset] && EELoginEnabled();
    }();
    [desk shutdown];
    fakeRegistered = NO;
    return EEVaultWrite(@"terminal",before) && EEVaultWrite(@"effects",beforeEffects) && ok;
}
