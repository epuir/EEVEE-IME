#import "EEProfiles.h"
#import "EEMemory.h"
#import "EEModel.h"
#import "EEVault.h"
#import <AppKit/AppKit.h>

@interface EEProfileProgress : NSObject
- (void)stop:(id)sender;
@end

namespace {
NSAlert *dialog(NSString *title,NSString *body,NSArray<NSString *> *buttons) {
    NSAlert *a=[NSAlert new];
    a.window.sharingType=NSWindowSharingNone;
    a.messageText=title;
    a.informativeText=body;
    for (NSString *button in buttons) {
        NSButton *b=[a addButtonWithTitle:button];
        if ([button isEqual:@"取消"] || [button isEqual:@"关闭"]) b.keyEquivalent=@"\033";
    }
    return a;
}
void note(NSString *message) {
    [dialog(@"EEVEE",message,@[@"关闭"]) runModal];
}
NSView *form(NSAlert *a,NSInteger rows,CGFloat extra=0) {
    NSView *v=[[NSView alloc] initWithFrame:NSMakeRect(0,0,486,rows*36+extra)];
    a.accessoryView=v;
    return v;
}
void field(NSView *v,NSInteger index,NSString *title,NSControl *control) {
    CGFloat y=NSHeight(v.bounds)-36*index-29;
    NSTextField *label=[NSTextField labelWithString:title];
    label.frame=NSMakeRect(0,y+3,113,20);
    [v addSubview:label];
    control.frame=NSMakeRect(114,y,372,26);
    [control setAccessibilityLabel:title];
    [v addSubview:control];
}
NSTextField *input(NSView *v,NSInteger index,NSString *title,NSString *value,BOOL secret=NO) {
    NSTextField *text=secret ? [NSSecureTextField new] : [NSTextField new];
    text.stringValue=value ?: @"";
    text.usesSingleLineMode=YES;
    [(NSTextFieldCell *)text.cell setScrollable:YES];
    field(v,index,title,text);
    return text;
}
NSPopUpButton *menu(NSView *v,NSInteger index,NSString *label,NSArray *items,NSInteger selected=0) {
    NSPopUpButton *pick=[[NSPopUpButton alloc] initWithFrame:NSZeroRect pullsDown:NO];
    [pick addItemsWithTitles:items];
    if (selected>=0 && selected<pick.numberOfItems) [pick selectItemAtIndex:selected];
    field(v,index,label,pick);
    return pick;
}
void preview(NSView *v,NSString *value,CGFloat height) {
    NSScrollView *scroll=[[NSScrollView alloc] initWithFrame:NSMakeRect(0,0,NSWidth(v.frame),height)];
    scroll.hasVerticalScroller=YES;
    scroll.borderType=NSBezelBorder;
    NSTextView *text=[[NSTextView alloc] initWithFrame:NSMakeRect(0,0,NSWidth(scroll.contentView.bounds),height)];
    text.editable=NO;
    text.richText=NO;
    text.textContainerInset=NSMakeSize(8,8);
    text.font=[NSFont systemFontOfSize:13];
    text.string=value;
    text.autoresizingMask=NSViewWidthSizable;
    scroll.documentView=text;
    [v addSubview:scroll];
}

BOOL editProfile(NSDictionary *old) {
    NSAlert *a=dialog(old ? @"编辑 API 配置" : @"新建 API 配置",
        @"使用完整的 HTTPS Chat Completions 地址。密钥单独保存在本机钥匙串。变更地址或模型、重填密钥后，敏感上下文需要重新授权。\n"
         "思考档位用于官方 DeepSeek Pro 及明确选用 Pro 的图片问答，其他接口沿用服务默认设置。高档位可能增加时间与费用。",
        @[@"保存并启用",@"取消"]);
    NSView *v=form(a,7);
    NSTextField *name=input(v,0,@"显示名称",old[@"name"]);
    NSTextField *endpoint=input(v,1,@"接口地址",old[@"endpoint"]);
    endpoint.placeholderString=@"https://…/v1/chat/completions";
    NSTextField *model=input(v,2,@"模型",old[@"model"]);
    NSTextField *key=input(v,3,@"API 密钥",@"",YES);
    key.placeholderString=old ? @"地址未变时可留空保留原密钥" : @"必填，仅用于本配置";
    NSArray *levels=@[@"关闭思考",@"轻量",@"深度",@"最高（Max）"];
    NSPopUpButton *instruction=menu(v,4,@"输入法指令",levels,[old[@"instruction"] integerValue]);
    NSPopUpButton *chat=menu(v,5,@"独立聊天",levels,[old[@"chat"] integerValue]);
    NSPopUpButton *manual=menu(v,6,@"手动文字补全",levels,[old[@"manual"] integerValue]);
    a.window.initialFirstResponder=name;
    while ([a runModal]==NSAlertFirstButtonReturn) {
        NSError *error=nil;
        BOOL saved=[EEModel saveProfile:old[@"id"] name:name.stringValue endpoint:endpoint.stringValue
            model:model.stringValue key:key.stringValue instruction:instruction.indexOfSelectedItem
            chat:chat.indexOfSelectedItem manual:manual.indexOfSelectedItem error:&error];
        key.stringValue=@"";
        if (saved) return YES;
        note(error.localizedDescription ?: @"未能保存配置。");
    }
    key.stringValue=@"";
    return NO;
}
BOOL editCodex() {
    NSAlert *a=dialog(@"Codex 推理强度",
        @"自动档根据任务长度、类型和图片选择低、中或高。补全保持低强度。最高档需要 CLI 和模型支持，等待时间和用量可能增加。",
        @[@"保存并启用",@"取消"]);
    NSView *v=form(a,2);
    NSArray *levels=@[@"自动",@"低",@"中",@"高",@"最高（Ultra）"];
    NSPopUpButton *instruction=menu(v,0,@"输入法指令",levels,[EEModel codexThinkingForChat:NO]);
    NSPopUpButton *chat=menu(v,1,@"独立聊天",levels,[EEModel codexThinkingForChat:YES]);
    if ([a runModal]!=NSAlertFirstButtonReturn) return NO;
    [EEModel setCodexInstruction:instruction.indexOfSelectedItem chat:chat.indexOfSelectedItem];
    [EEModel useCodex];
    return YES;
}

// Save only the local binding. Neither the excerpt nor any question or answer is persisted.
NSString *const area=@"codex-links";
NSUInteger linkVersion;
BOOL shortText(id value,NSUInteger limit) {
    return [value isKindOfClass:NSString.class] && [value length]<=limit &&
        [(NSString *)value rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location==NSNotFound;
}
NSDictionary *binding(NSDictionary *row,NSDictionary *topic,BOOL paused) {
    NSString *uid=row[@"id"], *title=row[@"title"], *folder=row[@"folder"];
    if (!shortText(uid,36) || uid.length!=36 || ![[NSUUID alloc] initWithUUIDString:uid] ||
        [uid isEqual:@"00000000-0000-0000-0000-000000000000"] ||
        !shortText(title,100) || !title.length || !shortText(folder,60) ||
        [folder containsString:@"/"] || [folder containsString:@"\\"]) return nil;
    if (topic && (!shortText(topic[@"id"],128) || !shortText(topic[@"title"],256))) return nil;
    return @{@"id":uid,@"title":title,@"folder":folder,@"paused":@(paused),
             @"topic":topic[@"id"] ?: @"",@"topicName":topic[@"title"] ?: @""};
}
NSArray<NSDictionary *> *bindings() {
    NSDictionary *stored=EEVaultRead(area);
    if (!stored) return nil;
    if (!stored.count) return @[];
    NSArray *rows=stored[@"links"];
    if (![rows isKindOfClass:NSArray.class] || rows.count>128) return nil;
    NSMutableSet *seen=[NSMutableSet set];
    for (NSDictionary *row in rows) {
        if (![row isKindOfClass:NSDictionary.class] || !row[@"topic"] || !row[@"topicName"] ||
            (row[@"paused"]!=(__bridge id)kCFBooleanTrue && row[@"paused"]!=(__bridge id)kCFBooleanFalse)) return nil;
        NSDictionary *topic=@{@"id":row[@"topic"],@"title":row[@"topicName"]};
        if (![row isEqual:binding(row,topic,[row[@"paused"] boolValue])] || [seen containsObject:row[@"id"]]) return nil;
        [seen addObject:row[@"id"]];
    }
    return rows;
}
BOOL authorized(NSDictionary *row) {
    return row && ![row[@"paused"] boolValue] && [bindings() containsObject:row];
}
NSArray<NSDictionary *> *taskRows(NSString *topic) {
    if (!topic.length) return @[];
    NSMutableArray *active=[NSMutableArray array];
    for (NSDictionary *row in bindings()) {
        if ([row[@"topic"] isEqual:topic] && ![row[@"paused"] boolValue]) [active addObject:row];
    }
    return active.copy;
}
BOOL replaceLink(NSDictionary *old,NSDictionary *value) {
    NSMutableArray *rows=bindings().mutableCopy;
    if (!rows || (old && ![rows containsObject:old])) return NO;
    if (old) [rows removeObject:old];
    if (value) {
        for (NSDictionary *row in rows) if ([row[@"id"] isEqual:value[@"id"]]) return NO;
        if (rows.count>=128) return NO;
        [rows addObject:value];
    }
    if (!EEVaultWrite(area,@{@"links":rows})) return NO;
    ++linkVersion;
    return YES;
}
NSString *describe(NSDictionary *row) {
    NSString *scope=[row[@"topic"] length] ? [NSString stringWithFormat:@"\n关联任务　%@",row[@"topicName"]] : @"";
    return [NSString stringWithFormat:@"%@\n文件夹　%@\n编号　%@%@",row[@"title"],
            [row[@"folder"] length] ? row[@"folder"] : @"无",row[@"id"],scope];
}
NSArray *titles(NSArray<NSDictionary *> *rows) {
    NSMutableArray *list=[NSMutableArray array];
    for (NSDictionary *row in rows) {
        NSString *uid=row[@"id"];
        NSString *state=[row[@"paused"] boolValue] ? @"已暂停 · " : @"";
        NSString *topic=[row[@"topicName"] length] ? [row[@"topicName"] stringByAppendingString:@" · "] : @"";
        [list addObject:[NSString stringWithFormat:@"%lu. %@%@%@ · %@ · %@",(unsigned long)list.count+1,
            state,topic,row[@"title"],row[@"folder"],[uid substringFromIndex:28]]];
    }
    return list;
}

EECodexReader *reader;
EEModel *answer;
NSPanel *progress;
EEProfileProgress *target;
NSUInteger revision;
void stop() {
    ++revision;
    [reader cancel]; reader=nil;
    [answer cancel]; answer=nil;
    [progress orderOut:nil]; progress=nil;
}
NSUInteger begin(NSString *message) {
    stop();
    if (!target) target=[EEProfileProgress new];
    progress=[[NSPanel alloc] initWithContentRect:NSMakeRect(0,0,390,66) styleMask:NSWindowStyleMaskTitled
        backing:NSBackingStoreBuffered defer:NO];
    progress.releasedWhenClosed=NO;
    progress.title=@"EEVEE · Codex";
    progress.level=NSFloatingWindowLevel;
    NSTextField *label=[NSTextField labelWithString:message];
    label.frame=NSMakeRect(18,22,270,22);
    [progress.contentView addSubview:label];
    NSButton *cancel=[NSButton buttonWithTitle:@"停止" target:target action:@selector(stop:)];
    cancel.frame=NSMakeRect(296,16,80,32);
    cancel.keyEquivalent=@"\033";
    [progress.contentView addSubview:cancel];
    [progress center];
    [progress makeKeyAndOrderFront:nil];
    return revision;
}
void addLink(NSString *cursor) {
    if (EEModel.usesAPI) { note(@"请先切换到 Codex。"); return; }
    NSUInteger token=begin(@"正在列出当前账号的本地对话…");
    reader=[EECodexReader new];
    [reader list:cursor valid:^BOOL{ return token==revision; }
        completion:^(NSArray *rows,NSString *next,NSString *message) {
            if (token!=revision) return;
            stop();
            if (message.length) { note(message); return; }
            if (!rows.count && !next.length) { note(@"没有可联通的对话。"); return; }
            NSAlert *a=dialog(@"选择 Codex 对话",
                @"仅列出当前账号的持久对话。这里只显示标题、文件夹名和编号末位，下一步可以查看完整编号。",
                @[@"核对",@"取消",@"下一页"]);
            NSView *v=form(a,1);
            NSPopUpButton *pick=menu(v,0,@"本机对话",titles(rows));
            a.buttons.firstObject.enabled=rows.count>0;
            a.buttons.lastObject.enabled=next.length>0;
            NSInteger action=[a runModal];
            if (action==NSAlertThirdButtonReturn && next.length) { addLink(next); return; }
            if (action!=NSAlertFirstButtonReturn || pick.indexOfSelectedItem<0 || EEModel.usesAPI) return;
            NSDictionary *row=rows[pick.indexOfSelectedItem];
            NSArray *topics=EEMemoryTopics() ?: @[];
            NSMutableArray *names=[NSMutableArray array];
            for (NSDictionary *topic in topics) [names addObject:[NSString stringWithFormat:@"%lu. %@",
                (unsigned long)names.count+1,topic[@"title"]]];
            [names addObject:@"不绑定任务 · 仅从管理窗口手动读取"];
            NSAlert *confirm=dialog(@"确认只读联通",[describe(row) stringByAppendingString:
                @"\n\n本机加密保存对话和任务标识，不保存正文。任务联通只允许在已授权应用中读取当前固定、未暂停的任务。使用「联通摘要」或「问联通 …」时会逐次核对，不修改原对话。"],
                @[@"确认联通",@"取消"]);
            NSPopUpButton *task=menu(form(confirm,1),0,@"EEVEE 任务",names);
            if ([confirm runModal]!=NSAlertFirstButtonReturn || EEModel.usesAPI) return;
            NSInteger index=task.indexOfSelectedItem;
            NSDictionary *chosen=index>=0 && (NSUInteger)index<topics.count ? topics[index] : nil;
            if (chosen && ![EEMemoryTopics() containsObject:chosen]) { note(@"任务已变更，请重新选择。"); return; }
            NSDictionary *link=binding(row,chosen,NO);
            if (!link || !replaceLink(nil,link)) { note(@"未保存。请检查是否已联通、已达 128 条或本机存储不可用。"); return; }
            EEOpenCodexLinks();
        }];
}
void ask(NSDictionary *row,NSString *excerpt,NSString *prefill,NSString *source,BOOL (^authorizedNow)(void)) {
    if (!authorizedNow()) { note(@"任务、联通或授权已变化，没有发送。"); return; }
    NSAlert *a=dialog(@"核对本次发送内容", [describe(row) stringByAppendingString:
        @"\n\n仅把下方摘录和本次提问发给独立临时 Codex 对话。请核对敏感信息。不会续写或修改原对话。"],
        @[@"发送到 Codex",@"取消"]);
    NSView *v=form(a,1,214);
    NSTextField *question=input(v,0,@"本次提问",prefill ?: @"");
    question.placeholderString=@"例如：接下来还有哪些工作？";
    a.window.initialFirstResponder=question;
    preview(v,excerpt,210);
    if ([a runModal]!=NSAlertFirstButtonReturn) return;
    NSString *prompt=[question.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (!prompt.length || prompt.length>8000) { note(@"请输入 1 至 8000 字的问题，没有发送。"); return; }
    BOOL (^valid)(void)=^BOOL{
        return authorizedNow() && (!source.length || [row[@"topic"] isEqual:EEAllowedCodexTopic(source,prompt)]);
    };
    if (!valid()) { note(@"问题含敏感信息、当前任务已变更或授权已失效，没有发送。"); return; }
    NSData *body=[NSJSONSerialization dataWithJSONObject:@{@"excerpt":excerpt,@"question":prompt} options:0 error:nullptr];
    NSString *text=[[NSString alloc] initWithData:body encoding:NSUTF8StringEncoding];
    if (!text.length) { note(@"无法编码本次提问。"); return; }
    NSUInteger token=begin(@"正在等待临时 Codex 对话回答…");
    answer=[EEModel new];
    [answer codexExcerpt:text sourceThread:row[@"id"] valid:^BOOL{ return token==revision && valid(); }
        completion:^(NSString *reply,NSString *message) {
            if (token!=revision) return;
            stop();
            if (message.length) { note(message); return; }
            if (!valid()) { note(@"联通或任务授权已变化，已丢弃回答。"); return; }
            NSAlert *result=dialog(@"Codex 回答",@"可选择文字复制，关闭后不保留本次问答。",@[@"关闭"]);
            preview(form(result,0,320),reply,320);
            [result runModal];
        }];
}
void readLink(NSDictionary *row,NSString *source,NSString *request) {
    if (EEModel.usesAPI) { note(@"请先切换到 Codex。"); return; }
    NSString *topic=row[@"topic"];
    NSUInteger version=linkVersion;
    NSUInteger access=EEAccessRevision(), memory=topic.length ? EEMemoryRevision() : 0;
    BOOL (^allowed)(void)=^BOOL {
        if (version!=linkVersion || EEModel.usesAPI || !authorized(row)) return NO;
        // A task binding never grants an independent stand-alone read. Paused,
        // unpinned, removed or archived tasks also invalidate a preview in flight.
        if (!topic.length) return !source.length;
        return source.length && access==EEAccessRevision() && memory==EEMemoryRevision() &&
            [topic isEqual:EEAllowedCodexTopic(source,request)];
    };
    if (!allowed()) {
        note(@"请核对联通是否暂停、关联任务是否已固定、跨应用记忆是否开启，以及当前应用的授权。管理窗口使用独立聊天的权限。");
        return;
    }
    NSAlert *a=dialog(@"只读预览", [describe(row) stringByAppendingString:
        @"\n\n仅查看这条对话最近 6 轮中的已完成文字，最多 3100 字。忽略附件、工具和中间过程。"],
        @[@"读取到本机",@"取消"]);
    if ([a runModal]!=NSAlertFirstButtonReturn) return;
    if (!allowed()) { note(@"联通或授权已变化，没有读取。"); return; }
    NSUInteger token=begin(@"正在核对账号并读取获准的文字…");
    reader=[EECodexReader new];
    [reader read:row[@"id"] valid:^BOOL{ return token==revision && allowed(); }
        completion:^(NSString *excerpt,NSString *message) {
            if (token!=revision) return;
            stop();
            if (message.length || !excerpt.length) { note(message.length ? message : @"暂无可预览的完整文字。"); return; }
            ask(row,excerpt,EECodexLinkQuery(request),source,allowed);
        }];
}
}

@implementation EEProfileProgress
- (void)stop:(id)sender { stop(); }
@end

void EEOpenProfiles(void) {
    [NSApp activateIgnoringOtherApps:YES];
    NSArray *rows=EEModel.apiProfiles;
    NSMutableArray *names=[NSMutableArray arrayWithObject:@"Codex · 当前 CLI 登录"];
    NSInteger selected=0;
    for (NSDictionary *row in rows) {
        if ([row[@"id"] isEqual:EEModel.selectedProfile]) selected=names.count;
        [names addObject:[NSString stringWithFormat:@"%lu. %@ · %@ · %@",(unsigned long)names.count,
            row[@"name"],row[@"model"],[NSURL URLWithString:row[@"endpoint"]].host]];
    }
    NSAlert *a=dialog(@"模型配置",[NSString stringWithFormat:
        @"当前使用 %@。切换会停止进行中的请求。可分别设置指令与聊天的思考强度。",EEModel.profileName],
        @[@"启用所选",@"编辑",@"新建 API",@"删除",@"关闭"]);
    NSPopUpButton *pick=menu(form(a,1),0,@"配置",names,selected);
    NSInteger action=[a runModal]-NSAlertFirstButtonReturn;
    NSInteger index=pick.indexOfSelectedItem;
    NSDictionary *row=index>0 ? rows[index-1] : nil;
    if (action==0 && ![EEModel selectProfile:row[@"id"] ?: @"codex"]) note(@"配置不可用，请重新选择。");
    if (action==1) { if (row) editProfile(row); else editCodex(); }
    if (action==2) editProfile(nil);
    if (action==3) {
        if (!row) { note(@"内置 Codex 配置无法删除。"); return; }
        NSAlert *remove=dialog(@"删除 API 配置",[NSString stringWithFormat:
            @"移除「%@」及它在本机钥匙串中的密钥。删除当前配置后会切换到 Codex。",row[@"name"]],@[@"取消",@"删除"]);
        if ([remove runModal]!=NSAlertSecondButtonReturn) return;
        if (![EEModel removeProfile:row[@"id"]]) note(@"未能移除配置，请检查钥匙串。");
    }
}

void EEOpenCodexTask(NSString *prompt,NSString *source) {
    if (!EECodexLinkRequested(prompt)) return;
    stop();
    [NSApp activateIgnoringOtherApps:YES];
    if (EEModel.usesAPI) { note(@"任务联通仅在当前使用 Codex 时可用。"); return; }
    NSString *topic=EEAllowedCodexTopic(source,prompt);
    if (!topic.length) {
        note(@"没有可读取的任务。请开启跨应用记忆、固定当前任务、允许来源应用，并检查问题中是否包含敏感信息。");
        return;
    }
    NSArray *rows=taskRows(topic);
    if (!rows.count) { note(@"当前固定任务没有可用的 Codex 联通，请在「Codex 联通」中添加或恢复对话。"); return; }
    NSAlert *pick=dialog(@"选择当前任务的联通对话",
        @"仅列出本机保存且未暂停的关联。核对后只读取所选对话。摘要或提问需要另行确认，原对话不会收到新内容。",
        @[@"核对",@"取消"]);
    NSPopUpButton *menuView=menu(form(pick,1),0,@"关联对话",titles(rows));
    if ([pick runModal]!=NSAlertFirstButtonReturn || menuView.indexOfSelectedItem<0) return;
    readLink(rows[menuView.indexOfSelectedItem],source,prompt);
}

void EEOpenCodexLinks(void) {
    stop();
    [NSApp activateIgnoringOtherApps:YES];
    NSArray *rows=bindings();
    if (!rows) { note(@"本机联通记录不可用，无法读取。"); return; }
    NSAlert *a=dialog(@"Codex 对话 · 只读",
        @"点击「添加联通」才会请求本机当前账号的对话列表。读取和提问均需逐次确认。暂停或解除后停止后续访问，已发出的文字无法撤回。",
        @[@"读取并提问",@"添加联通",@"暂停或恢复",@"解除",@"关闭"]);
    NSPopUpButton *pick=menu(form(a,1),0,@"已联通",rows.count ? titles(rows) : @[@"尚未联通"]);
    a.buttons[0].enabled=a.buttons[2].enabled=a.buttons[3].enabled=rows.count>0;
    NSInteger action=[a runModal]-NSAlertFirstButtonReturn;
    if (action==1) { addLink(nil); return; }
    if (!rows.count || pick.indexOfSelectedItem<0) return;
    NSDictionary *row=rows[pick.indexOfSelectedItem];
    if (action==0) readLink(row,[row[@"topic"] length] ? @"eevee.chat" : @"",@"");
    if (action==2 || action==3) {
        BOOL paused=[row[@"paused"] boolValue];
        NSString *verb=action==3 ? @"解除联通" : paused ? @"恢复联通" : @"暂停联通";
        if ([dialog(verb,describe(row),@[@"取消",verb]) runModal]!=NSAlertSecondButtonReturn) return;
        NSMutableDictionary *changed=row.mutableCopy;
        changed[@"paused"]=@(!paused);
        if (!replaceLink(row,action==3 ? nil : changed)) { note(@"未能更新本机授权。"); return; }
        EEOpenCodexLinks();
    }
}

BOOL EETestProfiles(void) {
    if (!EEVaultOffline()) return NO;
    if (!EECodexLinkRequested(@"联通摘要") || ![EECodexLinkQuery(@"联通摘要：验收") containsString:@"验收"] ||
        ![EECodexLinkQuery(@"问联通 还有哪些问题") isEqual:@"还有哪些问题"] ||
        EECodexLinkRequested(@"介绍联通摘要") || EECodexLinkRequested(@"我问联通系统")) return NO;
    NSDictionary *row=@{@"id":@"11111111-2222-3333-4444-555555555555",@"title":@"样例",@"folder":@"项目",
        @"preview":@"不存储的正文",@"cwd":@"/absolute/private"};
    NSDictionary *topic=@{@"id":@"task",@"title":@"本地任务",@"body":@"不存储的正文"};
    NSDictionary *on=binding(row,topic,NO), *off=binding(row,topic,YES);
    if (!on || !off || [on.description containsString:@"不存储"] || [on.description containsString:@"private"] ||
        binding(@{},nil,NO) || authorized(on) || !replaceLink(nil,on) || !authorized(on) ||
        taskRows(@"task").count!=1 || taskRows(@"other").count || taskRows(nil).count ||
        replaceLink(nil,on) || !replaceLink(on,off) || authorized(on) || authorized(off) || taskRows(@"task").count ||
        !replaceLink(off,on) || !authorized(on) || !replaceLink(on,nil) || authorized(on)) return NO;
    NSDictionary *standalone=binding(row,nil,NO);
    if (!replaceLink(nil,standalone) || taskRows(@"task").count || !replaceLink(standalone,nil)) return NO;
    return bindings()!=nil && !bindings().count;
}
