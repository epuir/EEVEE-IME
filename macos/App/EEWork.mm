#import "EEWork.h"
#import "EEModel.h"
#import "EEModelRouting.h"
#import "EETasks.h"
#import "EECapture.h"
#import "EEVault.h"
#import <Security/Security.h>
#import <CommonCrypto/CommonDigest.h>

static NSString *recipientDigest(NSArray *parts) {
    NSData *data = [NSJSONSerialization dataWithJSONObject:parts options:0 error:NULL];
    unsigned char digest[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256(data.bytes,(CC_LONG)data.length,digest);
    return [[NSData dataWithBytes:digest length:sizeof(digest)] base64EncodedStringWithOptions:0];
}
NSString *EERecipient(void) {
    if (![EEModel usesAPI]) return EEModel.profileIdentity;
    return recipientDigest(@[[EEModel apiEndpoint],[EEModel apiModel],[EEModel profileIdentity] ?: @""]);
}
NSString *EEProviderLabel(void) {
    if (![EEModel usesAPI]) {
        NSString *model=EEModel.connections.firstObject[@"model"];
        return model.length ? [@"Codex · " stringByAppendingString:model] : @"Codex";
    }
    NSString *model=EEModel.apiModel;
    return [NSString stringWithFormat:@"%@ · %@ · %@",[EEModel profileName] ?: @"API",
        model.length ? model : @"服务默认", [NSURL URLWithString:[EEModel apiEndpoint]].host ?: @"API"];
}
static NSString *const captureKey = @"EEWindowRecipient";
// Keep old single-recipient grants valid only while no assistant is used.
// Tasks, private data and memory still belong solely to EERecipient().
static NSString *captureRecipient(void) {
    NSDictionary *vision=EEModel.roleSettings[@"vision"];
    if (!vision) return EERecipient();
    if (![vision[@"consent"] boolValue] || [vision[@"stale"] boolValue]) return nil;
    return recipientDigest(@[@"window-v2",EERecipient(),vision[@"id"],vision[@"identity"],vision[@"model"] ?: @""]);
}
BOOL EEAttachWindow(void) {
    return [[NSUserDefaults.standardUserDefaults stringForKey:captureKey] isEqual:captureRecipient()];
}
void EEToggleWindow(void) {
    if (EEAttachWindow()) { [NSUserDefaults.standardUserDefaults removeObjectForKey:captureKey]; return; }
    [NSApp activateIgnoringOtherApps:YES];
    NSString *recipient = captureRecipient();
    NSAlert *alert = [NSAlert new];
    if (!recipient.length) {
        alert.messageText=@"识图助手已失效，请先在模型管理器重新授权或移除。";
        [alert runModal]; return;
    }
    alert.messageText = @"提交 AI 指令时附上当前应用窗口？";
    alert.informativeText = [NSString stringWithFormat:
        @"普通指令涉及的模型为 %@。画面可能包含消息、账号和内部资料。查本人或指定姓名不附图，识别单聊对象只把窗口顶部发送给主模型 %@。普通拼音不会截图。请只在允许分享的窗口中使用。",
        EERouting::destination(YES,YES), EEProviderLabel()];
    [alert addButtonWithTitle:@"取消"];
    [alert addButtonWithTitle:@"允许并检查录屏权限"];
    if ([alert runModal] != NSAlertSecondButtonReturn || ![recipient isEqual:captureRecipient()]) return;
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
NSDictionary *manualSettings(NSArray *names, NSDictionary *previous, NSString *token) {
    NSAlert *dialog=[NSAlert new];
    dialog.messageText=@"手动设置 · 仅本机查单";
    dialog.informativeText=@"从已识别的只读工具中选一组。参数使用 JSON 对象，留空传入 {}。列表可用 {query}、{userId}，详情使用 {id}。整数编号可写成 {userId:int} 或 {id:int}。不要填写令牌。";
    NSView *form=[[NSView alloc] initWithFrame:NSMakeRect(0,0,530,205)];
    NSArray *keys=@[@"user",@"list",@"detail"], *titles=@[@"当前用户",@"任务列表",@"任务详情"];
    NSArray *examples=@[@"{}",@"{\"query\":\"{query}\"}",@"{\"id\":\"{id}\"}"];
    NSMutableArray<NSPopUpButton *> *tools=[NSMutableArray array];
    NSMutableArray<NSTextField *> *args=[NSMutableArray array];
    for (NSUInteger i=0;i<3;i++) {
        CGFloat y=169-i*36;
        NSTextField *label=[NSTextField labelWithString:titles[i]];
        label.frame=NSMakeRect(0,y,72,22);
        NSPopUpButton *picker=[[NSPopUpButton alloc] initWithFrame:NSMakeRect(72,y,194,26) pullsDown:NO];
        [picker addItemWithTitle:i==1 ? @"选择列表工具" : @"不启用"];
        [picker addItemsWithTitles:names];
        NSString *key=keys[i], *choice=previous[key];
        if (!previous) choice=i==0 ? [EETasks toolFor:@"当前用户" inNames:names] : i==1 ? @"list_tasks" : nil;
        if ([names containsObject:choice ?: @""]) [picker selectItemWithTitle:choice];
        NSTextField *field=[NSTextField textFieldWithString:previous[[key stringByAppendingString:@"Args"]] ?: @""];
        field.frame=NSMakeRect(272,y,258,25);
        field.placeholderString=examples[i];
        [field setAccessibilityLabel:[titles[i] stringByAppendingString:@" JSON 参数"]];
        [tools addObject:picker]; [args addObject:field];
        for (NSView *v in @[label,picker,field]) [form addSubview:v];
    }
    NSTextField *label=[NSTextField labelWithString:@"字段映射（可选） · 路径用点分隔，数组下标从 0 开始"];
    label.frame=NSMakeRect(0,64,530,22);
    NSTextField *paths=[NSTextField textFieldWithString:previous[@"fields"] ?: @""];
    paths.frame=NSMakeRect(0,34,530,25);
    paths.placeholderString=@"{\"items\":\"data.rows\",\"title\":\"summary\",\"assignee\":\"owner.name\"}";
    NSTextField *keysHint=[NSTextField labelWithString:@"items, id, title, assignee, assigneeId, status, priority, start, due, body"];
    keysHint.frame=NSMakeRect(0,4,530,21);
    keysHint.textColor=NSColor.secondaryLabelColor;
    for (NSView *v in @[label,paths,keysHint]) [form addSubview:v];
    dialog.accessoryView=form;
    dialog.window.sharingType=NSWindowSharingNone;
    [dialog addButtonWithTitle:@"保存手动连接"];
    [dialog addButtonWithTitle:@"取消"];
    while ([dialog runModal]==NSAlertFirstButtonReturn) {
        NSMutableDictionary *mapping=[@{@"fields":paths.stringValue} mutableCopy];
        for (NSUInteger i=0;i<3;i++) {
            NSString *key=keys[i];
            if (tools[i].indexOfSelectedItem<=0) continue;
            mapping[key]=tools[i].titleOfSelectedItem;
            mapping[[key stringByAppendingString:@"Args"]]=args[i].stringValue;
        }
        NSString *error=[EETasks validateMapping:mapping names:names token:token];
        if (!error.length) return mapping;
        info(error);
    }
    return nil;
}
BOOL save(NSDictionary *value) {
    if (EEVaultOffline()) return NO;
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
    if (EEVaultOffline()) return [EEWork new];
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
    for (id name in snapshot[@"lists"]) if (![name isKindOfClass:NSString.class]) return nil;
    if (snapshot[@"mapping"] && ![snapshot[@"mapping"] isKindOfClass:NSDictionary.class]) return nil;
    work->_snapshot = snapshot;
    return work;
}
- (NSString *)revision { return _snapshot[@"revision"]; }
- (BOOL)connected { return _version == generation && self.revision.length > 0; }
- (BOOL)allowed { return self.connected && !_snapshot[@"mapping"] && [_snapshot[@"recipient"] isEqual:EERecipient()]; }
- (BOOL)requirements { return [_snapshot[@"lists"] containsObject:@"requirement_list"]; }
- (BOOL)bugs { return [_snapshot[@"lists"] containsObject:@"defect_list"]; }
- (NSArray<NSString *> *)localKinds {
    if (_snapshot[@"mapping"]) return @[@"任务"];
    NSMutableArray *kinds=[NSMutableArray array];
    for (NSString *kind in @[@"需求",@"Bug",@"迭代"])
        if ([EETasks toolFor:kind inNames:_snapshot[@"lists"]]) [kinds addObject:kind];
    return kinds;
}
- (EETasks *)client {
    return self.allowed ? [self localClient] : nil;
}
- (EETasks *)localClient {
    if (!self.connected) return nil;
    return [[EETasks alloc] initWithEndpoint:_snapshot[@"url"] token:_snapshot[@"token"]
                                      tools:_snapshot[@"lists"] mapping:_snapshot[@"mapping"]];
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
    a.informativeText = @"地址、只读令牌和工具设置仅存入本机登录钥匙串。测试只读取工具列表。启用 AI 后，仅在提问时查询需求和 Bug，匹配的编号、标题、状态、优先级和日期将发给下方服务生成摘要。";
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
    [a addButtonWithTitle:@"测试连接"];
    [a addButtonWithTitle:@"取消"];
    if (saved) [a addButtonWithTitle:@"断开并移除"];
    a.window.sharingType = NSWindowSharingNone;
    for (;;) {
        NSModalResponse response = [a runModal];
        if (response == NSAlertThirdButtonReturn) {
            NSAlert *confirm=[NSAlert new];
            confirm.messageText=@"从本机钥匙串移除连接并停用 AI 查单？";
            [confirm addButtonWithTitle:@"取消"];
            [confirm addButtonWithTitle:@"移除"];
            if ([confirm runModal]!=NSAlertSecondButtonReturn) return;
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
        if (!allow && current.allowed && same && [secret isEqual:saved[@"token"]] && read.state!=NSControlStateValueOn) {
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
            if (error.length || !names.count) { info(error.length ? error : @"未找到可用的只读查询工具。"); return; }
            NSMutableArray *kinds=[NSMutableArray array], *selected=[NSMutableArray array];
            for (NSString *kind in @[@"当前用户",@"需求",@"需求详情",@"Bug",@"Bug详情",@"迭代"]) {
                NSString *tool=[EETasks toolFor:kind inNames:names];
                if (!tool) continue;
                [selected addObject:tool];
                if ([@[@"需求",@"Bug",@"迭代"] containsObject:kind]) [kinds addObject:kind];
            }
            BOOL ai=allow && ([selected containsObject:@"requirement_list"] || [selected containsObject:@"defect_list"]);
            NSAlert *confirm=[NSAlert new];
            confirm.messageText=[NSString stringWithFormat:@"已识别 %lu 个只读工具",(unsigned long)names.count];
            confirm.informativeText=kinds.count ? [NSString stringWithFormat:
                @"自动识别到%@。%@\n手动设置只供本机查询，会停用 AI 查单。", [kinds componentsJoinedByString:@"、"],
                ai ? [@"保存后允许提问时查单，接收服务为 " stringByAppendingString:EEProviderLabel()] : @"未启用 AI 查单。"] :
                @"未匹配到需求、Bug 或迭代列表。可使用手动设置，仅供本机查询。";
            if (kinds.count) [confirm addButtonWithTitle:@"保存自动连接"];
            [confirm addButtonWithTitle:@"手动设置…"];
            [confirm addButtonWithTitle:@"取消"];
            confirm.window.sharingType=NSWindowSharingNone;
            NSModalResponse result=[confirm runModal];
            NSDictionary *mapping=nil;
            if (result==(kinds.count ? NSAlertSecondButtonReturn : NSAlertFirstButtonReturn)) {
                mapping=manualSettings(names,same ? saved[@"mapping"] : nil,secret);
                if (!mapping) return;
                [selected removeAllObjects];
                for (NSString *role in @[@"user",@"list",@"detail"]) if (mapping[role]) [selected addObject:mapping[role]];
                ai=NO;
            } else if (!kinds.count || result!=NSAlertFirstButtonReturn) return;
            if (ticket!=generation || ![recipient isEqual:EERecipient()]) { info(@"连接或模型已变化，未保存。"); return; }
            NSMutableDictionary *value=[@{@"url":address,@"token":secret,@"lists":selected,@"revision":NSUUID.UUID.UUIDString,
                                          @"recipient":ai ? recipient : @""} mutableCopy];
            if (mapping) value[@"mapping"]=mapping;
            if (!save(value)) { info(@"未能保存到登录钥匙串。"); return; }
            ++generation;
            info(ai ? @"连接已保存，可在 AI 指令或独立聊天中查单。" : @"连接已保存，可在工作空间手动查单。");
        }];
        return;
    }
}
@end
