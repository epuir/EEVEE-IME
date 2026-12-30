#import "EEProfiles.h"
#import "EEWork.h"
#import "EEMemory.h"
#import "EEModel.h"
#import "EEModelManager.h"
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
NSTextView *preview(NSView *v,NSString *value,CGFloat height) {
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
    return text;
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
BOOL sendingSummary;
void stop() {
    ++revision;
    sendingSummary=NO;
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
            NSAlert *confirm=dialog(@"确认联通",[describe(row) stringByAppendingString:
                @"\n\n本机加密保存对话和任务标识，不保存正文。任务联通只允许在已授权应用中访问当前固定、未暂停的任务。读取和提问不修改原对话。只有单独预览并确认的摘要才会写回。"],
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
NSString *editedSummary(NSString *value) {
    NSString *body=[value stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (!body.length || body.length>3000 ||
        [body rangeOfString:@"[\\x00-\\x08\\x0B\\x0C\\x0E-\\x1F\\x7F-\\x9F]" options:NSRegularExpressionSearch].location!=NSNotFound)
        return nil;
    return body;
}
void editSummary(NSDictionary *row, NSString *reply, BOOL (^authorizedNow)(void)) {
    NSAlert *a=dialog(@"编辑联通摘要",[describe(row) stringByAppendingString:
        @"\n\n可填写 1 至 3000 字。请先移除敏感内容。复制只使用系统剪贴板，写回需要再次确认。"],
        @[@"取消",@"复制摘要",@"预览写回…"]);
    NSTextView *body=preview(form(a,0,260),reply,260);
    body.editable=YES;
    body.allowsUndo=YES;
    [body setAccessibilityLabel:@"可编辑的联通摘要"];
    a.window.initialFirstResponder=body;
    while (YES) {
        NSInteger action=[a runModal];
        if (action!=NSAlertSecondButtonReturn && action!=NSAlertThirdButtonReturn) return;
        if (!authorizedNow()) { note(@"联通或任务授权已变化，操作已停止。"); return; }
        NSString *value=editedSummary(body.string);
        if (!value) { note(@"请保留 1 至 3000 字，不含特殊控制符。"); continue; }
        if (action==NSAlertThirdButtonReturn) {
            NSAlert *review=dialog(@"将摘要写回指定 Codex 对话？",[describe(row) stringByAppendingString:
                @"\n\n只写入下方文字，作为后续对话的隐藏上下文。不会发布可见消息、触发回复或执行命令。"
                 "以后提问时模型可能参考这些内容。写入后无法通过解除联通撤回。"],
                @[@"返回编辑",@"确认写回"]);
            preview(form(review,0,260),value,260);
            if ([review runModal]!=NSAlertSecondButtonReturn) continue;
            if (!authorizedNow()) { note(@"授权已变化，未发送摘要。"); return; }
            NSUInteger token=begin(@"正在核对目标并写入已确认的摘要…");
            sendingSummary=YES;
            reader=[EECodexReader new];
            [reader appendSummary:value toThread:row[@"id"] valid:^BOOL{ return token==revision && authorizedNow(); }
                completion:^(BOOL ok,NSString *error) {
                    if (token!=revision) return;
                    stop();
                    note(ok ? @"摘要已写入隐藏上下文。已打开的 Codex 对话可能需要重新打开。" :
                         error.length ? error : @"未确认写入结果，请先检查原对话。");
                }];
            return;
        }
        NSPasteboard *board=NSPasteboard.generalPasteboard;
        [board clearContents];
        if (![board setString:value forType:NSPasteboardTypeString]) note(@"无法复制摘要。");
        return;
    }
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
            NSAlert *result=dialog(@"Codex 回答",@"可选中文字复制，或编辑成摘要。关闭后不保留本次问答。",@[@"关闭",@"编辑摘要…"]);
            preview(form(result,0,320),reply,320);
            if ([result runModal]==NSAlertSecondButtonReturn && valid()) editSummary(row,reply,valid);
        }];
}
void readLink(NSDictionary *row,NSString *source,NSString *request,BOOL manual=NO) {
    if (EEModel.usesAPI) { note(@"请先切换到 Codex。"); return; }
    NSString *topic=row[@"topic"];
    NSString *recipient=EERecipient();
    NSUInteger version=linkVersion;
    NSUInteger access=EEAccessRevision(), memory=topic.length ? EEMemoryRevision() : 0;
    BOOL (^allowed)(void)=^BOOL {
        if (version!=linkVersion || EEModel.usesAPI || ![recipient isEqual:EERecipient()] || !authorized(row)) return NO;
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
    if (manual) { editSummary(row,@"",allowed); return; }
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
- (void)stop:(id)sender {
    BOOL writing=sendingSummary;
    stop();
    if (writing) note(@"已停止等待。已发出的写入可能生效，请先检查目标对话再决定是否重试。");
}
@end

void EEOpenProfiles(void) {
    EEOpenModelManager(NO);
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
    NSAlert *a=dialog(@"Codex 对话联通",
        @"添加联通才会读取当前账号的对话列表。提问使用临时会话。摘要可自行填写或生成，只有预览并确认后才写回。暂停或解除无法撤回已发送的文字。",
        @[@"读取并提问",@"添加联通",@"暂停或恢复",@"解除",@"联通摘要…",@"关闭"]);
    NSPopUpButton *pick=menu(form(a,1),0,@"已联通",rows.count ? titles(rows) : @[@"尚未联通"]);
    a.buttons[0].enabled=a.buttons[2].enabled=a.buttons[3].enabled=a.buttons[4].enabled=rows.count>0;
    NSInteger action=[a runModal]-NSAlertFirstButtonReturn;
    if (action==1) { addLink(nil); return; }
    if (!rows.count || pick.indexOfSelectedItem<0) return;
    NSDictionary *row=rows[pick.indexOfSelectedItem];
    if (action==0 || action==4) {
        BOOL manual=NO;
        if (action==4) {
            NSAlert *mode=dialog(@"联通摘要",describe(row),@[@"取消",@"手动填写…",@"生成摘要…"]);
            NSInteger choice=[mode runModal];
            if (choice!=NSAlertSecondButtonReturn && choice!=NSAlertThirdButtonReturn) return;
            manual=choice==NSAlertSecondButtonReturn;
        }
        readLink(row,[row[@"topic"] length] ? @"eevee.chat" : @"",action==4 ? @"联通摘要" : @"",manual);
    }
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
    if (![editedSummary(@"  一\n二  ") isEqual:@"一\n二"] || editedSummary(@"  ") || editedSummary(@"a\x01!")
        || editedSummary([@"字" stringByPaddingToLength:3001 withString:@"字" startingAtIndex:0])) return NO;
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
    return bindings()!=nil && !bindings().count && EETestModelManager();
}
