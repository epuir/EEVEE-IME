#import "EEWork.h"
#import "EEModel.h"
#import "EETasks.h"
#import "EECapture.h"
#import <Security/Security.h>
#import <CommonCrypto/CommonDigest.h>

NSString *EERecipient(void) {
    if (![EEModel usesAPI]) return @"codex";
    NSData *data = [NSJSONSerialization dataWithJSONObject:@[[EEModel apiEndpoint],[EEModel apiModel]] options:0 error:NULL];
    unsigned char digest[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256(data.bytes,(CC_LONG)data.length,digest);
    return [[NSData dataWithBytes:digest length:sizeof(digest)] base64EncodedStringWithOptions:0];
}
NSString *EEProviderLabel(void) {
    if (![EEModel usesAPI]) return @"Codex";
    return [NSString stringWithFormat:@"%@ · %@",[EEModel apiModel], [NSURL URLWithString:[EEModel apiEndpoint]].host ?: @"API"];
}
static NSString *const captureKey = @"EEWindowRecipient";
BOOL EEAttachWindow(void) {
    return [[NSUserDefaults.standardUserDefaults stringForKey:captureKey] isEqual:EERecipient()];
}
void EEToggleWindow(void) {
    if (EEAttachWindow()) { [NSUserDefaults.standardUserDefaults removeObjectForKey:captureKey]; return; }
    [NSApp activateIgnoringOtherApps:YES];
    NSString *recipient = EERecipient();
    NSAlert *alert = [NSAlert new];
    alert.messageText = @"提交 AI 指令时附上当前应用窗口？";
    alert.informativeText = [NSString stringWithFormat:
        @"接收服务为 %@。画面可能包含消息、账号和内部资料。查本人或指定姓名不附图，识别单聊对象仅发送窗口顶部。普通拼音不会截图。请只在允许分享的窗口中使用。", EEProviderLabel()];
    [alert addButtonWithTitle:@"取消"];
    [alert addButtonWithTitle:@"允许并检查录屏权限"];
    if ([alert runModal] != NSAlertSecondButtonReturn || ![recipient isEqual:EERecipient()]) return;
    [NSUserDefaults.standardUserDefaults setObject:recipient forKey:captureKey];
    if (![EECapture authorized]) [EECapture requestAccess];
}

namespace {
NSDictionary *itemKey() {
    return @{(__bridge id)kSecClass:(__bridge id)kSecClassGenericPassword,
             (__bridge id)kSecAttrService:@"EEVEE-IME.macOS.ReadOnlyTasks",
             (__bridge id)kSecAttrAccount:@"connection"};
}
NSUInteger generation;
EETasks *testing;
void info(NSString *text) {
    NSAlert *a = [NSAlert new];
    a.messageText = text;
    [a runModal];
}
BOOL save(NSDictionary *value) {
    NSDictionary *key = itemKey();
    if (!value) {
        OSStatus s = SecItemDelete((__bridge CFDictionaryRef)key);
        return s == errSecSuccess || s == errSecItemNotFound;
    }
    NSData *data = [NSJSONSerialization dataWithJSONObject:value options:0 error:NULL];
    if (!data) return NO;
    NSDictionary *attrs = @{(__bridge id)kSecValueData:data};
    OSStatus s = SecItemUpdate((__bridge CFDictionaryRef)key,(__bridge CFDictionaryRef)attrs);
    if (s == errSecItemNotFound) {
        NSMutableDictionary *add = key.mutableCopy;
        [add addEntriesFromDictionary:attrs];
        add[(__bridge id)kSecAttrAccessible] = (__bridge id)kSecAttrAccessibleWhenUnlockedThisDeviceOnly;
        s = SecItemAdd((__bridge CFDictionaryRef)add,NULL);
    }
    return s == errSecSuccess;
}
}

@implementation EEWork {
    NSDictionary *_snapshot;
    NSUInteger _version;
}
+ (instancetype)loadConnection {
    NSMutableDictionary *key = itemKey().mutableCopy;
    key[(__bridge id)kSecReturnData] = @YES;
    CFTypeRef result = NULL;
    OSStatus status = SecItemCopyMatching((__bridge CFDictionaryRef)key,&result);
    EEWork *work = [EEWork new];
    work->_version = generation;
    if (status == errSecItemNotFound) return work;
    if (status != errSecSuccess) return nil;
    NSData *data = CFBridgingRelease(result);
    NSDictionary *snapshot = [NSJSONSerialization JSONObjectWithData:data options:0 error:NULL];
    if (![snapshot isKindOfClass:NSDictionary.class] || ![snapshot[@"lists"] isKindOfClass:NSArray.class]) return nil;
    for (NSString *k in @[@"url",@"token",@"revision",@"recipient"])
        if (![snapshot[k] isKindOfClass:NSString.class]) return nil;
    work->_snapshot = snapshot;
    return work;
}
- (NSString *)revision { return _snapshot[@"revision"]; }
- (BOOL)connected { return _version == generation && self.revision.length > 0; }
- (BOOL)allowed { return self.connected && [_snapshot[@"recipient"] isEqual:EERecipient()]; }
- (BOOL)requirements { return [_snapshot[@"lists"] containsObject:@"requirement_list"]; }
- (BOOL)bugs { return [_snapshot[@"lists"] containsObject:@"defect_list"]; }
- (EETasks *)client {
    return self.allowed ? [self localClient] : nil;
}
- (EETasks *)localClient {
    if (!self.connected) return nil;
    return [[EETasks alloc] initWithEndpoint:_snapshot[@"url"] token:_snapshot[@"token"]];
}
- (BOOL)maySend:(NSString *)json {
    return self.allowed && json.length && ![json containsString:_snapshot[@"token"]] && ![json containsString:_snapshot[@"url"]];
}
+ (void)settings {
    [NSApp activateIgnoringOtherApps:YES];
    [testing cancel]; testing = nil;
    EEWork *current = [self loadConnection];
    if (!current) { info(@"无法读取钥匙串，未改动原连接。请先解锁登录钥匙串。"); return; }
    NSString *recipient = EERecipient();
    NSDictionary *saved = current->_snapshot;
    NSAlert *a = [NSAlert new];
    a.messageText = @"外部连接 · 只读查单";
    a.informativeText = @"地址和只读令牌仅存入本机登录钥匙串。测试只读取工具列表。启用后，仅在明确提问时查询；匹配的编号、标题、状态、优先级和日期会发给下方服务生成摘要。";
    NSView *form = [[NSView alloc] initWithFrame:NSMakeRect(0,0,445,206)];
    NSTextField *url = [NSTextField textFieldWithString:saved[@"url"] ?: @""];
    NSSecureTextField *token = [[NSSecureTextField alloc] initWithFrame:NSZeroRect];
    token.placeholderString = saved ? @"地址未变时留空沿用令牌" : @"仅令牌，不含 Bearer 前缀";
    url.placeholderString = @"HTTPS MCP 地址";
    NSArray<NSTextField *> *fields = @[url,token];
    for (int i=0; i<2; i++) {
        NSTextField *label = [NSTextField labelWithString:i ? @"只读令牌" : @"服务地址"];
        label.frame = NSMakeRect(0,173-36*i,70,21);
        fields[i].frame = NSMakeRect(74,172-36*i,367,25);
        [form addSubview:label]; [form addSubview:fields[i]];
    }
    NSButton *read = [NSButton checkboxWithTitle:@"我已确认服务端只授予读取权限" target:nil action:NULL];
    read.frame = NSMakeRect(0,100,441,23);
    [form addSubview:read];
    NSButton *grant = [NSButton checkboxWithTitle:@"允许此模型在我提问时查单" target:nil action:NULL];
    grant.frame = NSMakeRect(0,72,441,23);
    grant.state = current.allowed ? NSControlStateValueOn : NSControlStateValueOff;
    [form addSubview:grant];
    NSTextField *target = [NSTextField labelWithString:EEProviderLabel()];
    target.lineBreakMode = NSLineBreakByTruncatingMiddle;
    target.toolTip = [EEModel usesAPI] ? [EEModel apiEndpoint] : @"Codex";
    target.frame = NSMakeRect(18,48,420,21);
    [form addSubview:target];
    NSTextField *hint = [NSTextField wrappingLabelWithString:@"开启指令截图后，问「他还有什么任务」会先向同一服务发送窗口顶部截图，识别单聊对象。"];
    hint.textColor = NSColor.secondaryLabelColor;
    hint.frame = NSMakeRect(0,0,440,44);
    [form addSubview:hint];
    a.accessoryView = form;
    [a addButtonWithTitle:@"测试并保存"];
    [a addButtonWithTitle:@"取消"];
    if (saved) [a addButtonWithTitle:@"断开并移除"];
    a.window.sharingType = NSWindowSharingNone;
    for (;;) {
        NSModalResponse response = [a runModal];
        if (response == NSAlertThirdButtonReturn) {
            if (save(nil)) { ++generation; info(@"已移除本机连接。如需撤销令牌，请到任务服务中操作。"); }
            else info(@"钥匙串未能移除连接。");
            return;
        }
        if (response != NSAlertFirstButtonReturn) return;
        if (![recipient isEqual:EERecipient()]) { info(@"模型服务已切换，请重新核对。"); return; }
        NSString *address = [url.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
        NSString *secret = token.stringValue;
        BOOL same = [address isEqual:saved[@"url"]];
        if (same && !secret.length) secret = saved[@"token"];
        BOOL allow = grant.state == NSControlStateValueOn;
        if (!allow && same && [secret isEqual:saved[@"token"]]) {
            NSMutableDictionary *off = saved.mutableCopy;
            off[@"revision"] = NSUUID.UUID.UUIDString; off[@"recipient"] = @"";
            if (save(off)) { ++generation; info(@"已停用 AI 查单，连接仍保留在钥匙串中。"); }
            else info(@"未能停用查单，请检查钥匙串。");
            return;
        }
        if (!secret.length || !address.length || read.state != NSControlStateValueOn) {
            a.informativeText = @"请填写地址和令牌，确认服务端已配置只读权限。更换地址需要新令牌。";
            continue;
        }
        token.stringValue = @"";
        testing = [[EETasks alloc] initWithEndpoint:address token:secret];
        if (!testing) { info(@"请检查 HTTPS 地址和只读令牌。"); return; }
        NSUInteger ticket = ++generation;
        [testing discover:^(NSArray<NSString *> *names, NSString *error) {
            if (ticket != generation) return;
            testing = nil;
            if (![EERecipient() isEqual:recipient]) { info(@"模型已变化，未保存。"); return; }
            BOOL req = [names containsObject:@"requirement_list"], bug = [names containsObject:@"defect_list"];
            if (error.length || (!req && !bug)) { info(error.length ? error : @"未找到只读需求或 Bug 列表，未保存。"); return; }
            NSDictionary *value = @{@"url":address,@"token":secret,@"lists":names,@"revision":NSUUID.UUID.UUIDString,
                                    @"recipient":allow ? recipient : @""};
            if (!save(value)) { info(@"未能保存到登录钥匙串。"); return; }
            ++generation;
            info([NSString stringWithFormat:@"已连接%@%@。%@",req?@"需求":@"",bug?(req?@"和 Bug":@"Bug"):@"",
                allow ? @"现在可以在 AI 指令或独立聊天中查单。" : @"AI 查单尚未开启。"]);
        }];
        return;
    }
}
@end
