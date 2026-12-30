#import "../App/EEChat.h"
#import "../App/EEAttachments.h"
#import "../App/EEProfiles.h"
#import "../Model/EEModel.h"
#import "../App/EEWork.h"
#import "../App/EETasks.h"
#import "../App/EEVault.h"
#import "../App/EEMemory.h"
#import "../App/EEPublicLookup.h"
#import "../App/EEControlCenter.h"
#import "../App/EEEffects.h"
#import <stdio.h>
#import <stdlib.h>
#import <string.h>

#define CHECK(...) do { if (!(__VA_ARGS__)) { \
    fprintf(stderr, "Chat check failed at line %d\n", __LINE__); exit(1); \
} } while (0)

@interface EEChat (OfflineChecks)
- (instancetype)initWithModel:(EEModel *)model;
- (void)begin:(NSString *)prompt inquiry:(EEInquiry *)query work:(EEWork *)work image:(NSData *)jpeg;
- (void)begin:(NSString *)prompt inquiry:(EEInquiry *)query work:(EEWork *)work image:(NSData *)jpeg
      captured:(BOOL)captured source:(NSString *)source;
- (void)clear:(id)sender;
- (void)stop:(id)sender;
- (void)send:(id)sender;
- (void)reuse:(id)sender;
- (void)reuseText:(id)sender;
- (void)retry:(id)sender;
- (void)pin:(id)sender;
- (void)adoptQuestion:(NSString *)question answer:(NSString *)answer recipient:(NSString *)recipient;
- (void)chooseEffort:(NSPopUpButton *)sender;
- (void)toggleSummary:(id)sender;
- (void)useOption:(NSInteger)number;
- (void)continuePartial:(id)sender;
- (BOOL)importPasteboard:(NSPasteboard *)board;
- (BOOL)importURLs:(NSArray<NSURL *> *)urls recipient:(NSString *)recipient;
@end
// These tests never launch the control center or a command.
static BOOL (^webValid)(void);
static void (^webDeliver)(NSString *,NSString *);
static BOOL (^automaticValid)(void);
static void (^automaticFinish)(NSString *,NSString *);
static BOOL lookupStopped;
BOOL EECanAutoLookup(NSString *prompt) { return [prompt isEqual:@"上海天气"]; }
EEStopLookup EEAutoLookup(NSString *query, BOOL (^valid)(void), void (^finish)(NSString *,NSString *)) {
    CHECK(EECanAutoLookup(query) && valid());
    lookupStopped=NO;
    automaticValid=valid;
    automaticFinish=finish;
    return ^{ lookupStopped=YES; };
}
NSString *EEPublicQuery(NSString *prompt) {
    if (EECanAutoLookup(prompt)) return prompt;
    return [prompt hasPrefix:@"/web "] ? [prompt substringFromIndex:5] : nil;
}
BOOL EEChatPublicLookup(NSString *keywords,BOOL (^valid)(void),void (^deliver)(NSString *,NSString *)) {
    CHECK([keywords isEqual:@"城市天气"] && valid());
    webValid=valid;
    webDeliver=deliver;
    return YES;
}
void EEOpenTerminal(NSString *request) { CHECK(false); }
void EEOpenMemory(void) { CHECK(false); }
static NSString *effectRequest;
void EEOpenEffects(NSString *request) { effectRequest = [request copy]; }
static NSUInteger linkOpens;
static NSString *linkPrompt,*linkSource;
void EEOpenCodexTask(NSString *prompt,NSString *source) {
    CHECK(EECodexLinkRequested(prompt));
    ++linkOpens;
    linkPrompt=prompt.copy;
    linkSource=source.copy;
    // Simulate the local authorization check declining a request.
}

// Keep both boundaries asynchronous from the controller's perspective.
// The test explicitly delivers the reply or cancels the pending operation.
@interface EEChatModelFixture : EEModel
@property NSUInteger calls, stopped;
@property(copy) NSString *prompt, *rules;
@property(copy) NSString *purpose, *question;
@property(copy) void (^progress)(NSString *,NSString *);
@property(copy) NSData *image;
@property(copy) NSArray<NSData *> *images;
@property(copy) BOOL (^valid)(void);
@property(copy) void (^pending)(NSString *, NSString *);
- (void)reply:(NSString *)answer;
- (void)fail:(NSString *)error;
@end

@implementation EEChatModelFixture
- (void)plainChat:(NSString *)prompt instructions:(NSString *)instructions valid:(BOOL (^)(void))valid
       completion:(void (^)(NSString *, NSString *))completion {
    self.progress=self.chatProgress;
    self.chatProgress=nil;
    [self chat:prompt instructions:instructions jpeg:nil valid:valid completion:completion];
}
- (void)chat:(NSString *)prompt instructions:(NSString *)instructions jpeg:(NSData *)jpeg
       valid:(BOOL (^)(void))valid completion:(void (^)(NSString *, NSString *))completion {
    CHECK(NSThread.isMainThread && !_pending && valid && valid());
    ++_calls;
    self.prompt = prompt;
    self.rules = instructions;
    self.purpose=self.requestPurpose;
    self.question=self.reviewQuestion;
    self.requestPurpose=self.reviewQuestion=nil;
    self.image = jpeg;
    self.images = jpeg ? @[jpeg] : @[];
    self.valid = valid;
    self.pending = completion;
}
- (void)chat:(NSString *)prompt instructions:(NSString *)instructions images:(NSArray<NSData *> *)images
       valid:(BOOL (^)(void))valid completion:(void (^)(NSString *, NSString *))completion {
    self.progress=self.chatProgress;
    self.chatProgress=nil;
    [self chat:prompt instructions:instructions jpeg:images.firstObject valid:valid completion:completion];
    self.images=images;
}
- (void)reply:(NSString *)answer {
    CHECK(_pending && _valid());
    auto callback = self.pending;
    self.pending = nil;
    self.valid = nil;
    callback(answer, @"");
}
- (void)fail:(NSString *)error {
    CHECK(_pending && _valid());
    auto callback=self.pending;
    self.pending=nil;
    self.valid=nil;
    callback(@"",error);
}
- (void)cancel {
    if (_pending) ++_stopped;
    self.pending = nil;
    self.valid = nil;
}
@end

@interface EEChatTasksFixture : EETasks
@property NSUInteger calls, stopped;
@property BOOL requirements, bugs;
@property(copy) NSString *person;
@property(copy) BOOL (^valid)(void);
@property(copy) void (^pending)(NSString *, NSString *);
- (void)deliver:(NSString *)local payload:(NSString *)json;
@end

@implementation EEChatTasksFixture
- (void)queryPerson:(NSString *)name requirements:(BOOL)requirements bugs:(BOOL)bugs
              valid:(BOOL (^)(void))valid completion:(void (^)(NSString *, NSString *))completion {
    CHECK(NSThread.isMainThread && !_pending && valid && valid());
    ++_calls;
    self.person = name;
    self.requirements = requirements;
    self.bugs = bugs;
    self.valid = valid;
    self.pending = completion;
}
- (void)deliver:(NSString *)local payload:(NSString *)json {
    CHECK(_pending && _valid());
    auto callback = self.pending;
    self.pending = nil;
    self.valid = nil;
    callback(local, json);
}
- (void)cancel {
    if (_pending) ++_stopped;
    self.pending = nil;
    self.valid = nil;
}
@end

@interface EEChatWorkFixture : EEWork
@property BOOL enabled, denySummary;
@property(strong) EEChatTasksFixture *tasks;
@end

@implementation EEChatWorkFixture
- (BOOL)allowed { return _enabled; }
- (NSString *)revision { return @"test-revision"; }
- (BOOL)requirements { return YES; }
- (BOOL)bugs { return YES; }
- (EETasks *)client { CHECK(self.allowed); return self.tasks; }
- (BOOL)maySend:(NSString *)json { return self.allowed && !_denySummary && json.length; }
@end

// Keep the real query action and cancellation checks. Substitute the
// window and connection boundaries so no Keychain or network is involved.
@interface EEWorkspaceView : NSView
- (void)query:(id)sender;
- (void)change:(id)sender;
- (void)detail:(id)sender;
@end
@interface EEManualTasks : EEChatTasksFixture
@property EETaskDate date;
@property(copy) NSString *keyword;
@end
@implementation EEManualTasks
- (void)queryPerson:(NSString *)name requirements:(BOOL)requirements bugs:(BOOL)bugs
              valid:(BOOL (^)(void))valid completion:(void (^)(NSString *, NSString *))completion { CHECK(false); }
- (void)browse:(NSArray<NSString *> *)kinds person:(NSString *)person keyword:(NSString *)keyword date:(EETaskDate)date
        valid:(BOOL (^)(void))valid completion:(void (^)(NSArray<NSDictionary *> *, NSString *))completion {
    CHECK(NSThread.isMainThread && !self.pending && valid && valid());
    self.calls++;
    self.person=person;
    self.keyword=keyword;
    self.date=date;
    self.requirements=[kinds containsObject:@"需求"];
    self.bugs=[kinds containsObject:@"Bug"];
    self.valid=valid;
    self.pending=^(NSString *local, NSString *body) {
        completion(@[@{@"title":local,@"summary":local,@"body":body,@"identifier":@"sample-id"}],@"");
    };
}
- (void)detail:(NSDictionary *)row valid:(BOOL (^)(void))valid completion:(void (^)(NSString *, NSString *))completion {
    CHECK(valid() && [row[@"identifier"] isEqual:@"sample-id"]);
    self.valid=valid;
    self.pending=completion;
}
@end
@interface EEManualWork : EEChatWorkFixture
@property BOOL removed;
@end
@implementation EEManualWork
- (BOOL)connected { return !_removed; }
- (NSArray *)localKinds { return @[@"需求",@"Bug",@"迭代"]; }
- (EETasks *)localClient { CHECK(!self.allowed); return self.tasks; }
- (BOOL)maySend:(NSString *)json { CHECK(false); return NO; }
@end
@interface EEManualPage : EEWorkspaceView
@property(strong) EEManualWork *fixture;
@end
@implementation EEManualPage
- (BOOL)visiblePage { return YES; }
- (EEWork *)connection { return self.fixture; }
@end

static void checkManualWorkspace() {
    EEManualPage *page = [[EEManualPage alloc] initWithFrame:NSMakeRect(0,0,580,435)];
    page.fixture = [EEManualWork new];
    EEManualTasks *tasks = [EEManualTasks new];
    page.fixture.tasks = tasks;
    NSTextView *output = [page valueForKey:@"output"];
    NSSegmentedControl *scope = [page valueForKey:@"scope"];
    NSSegmentedControl *kind = [page valueForKey:@"kind"];
    NSTextField *person = [page valueForKey:@"person"];
    NSTextField *keyword = [page valueForKey:@"keyword"];
    CHECK(!page.fixture.allowed && !tasks.calls);
    keyword.stringValue=@"我今天有哪些任务";
    [page query:nil];
    CHECK(tasks.calls==1 && [tasks.person isEqual:@""] && tasks.requirements && tasks.bugs);
    CHECK(tasks.date==EETaskToday && !tasks.keyword.length);
    [tasks deliver:@"local result" payload:@"private-data"];
    CHECK([output.string containsString:@"local result"] && [output.string containsString:@"private-data"]);
    [page detail:nil];
    [tasks deliver:@"local detail" payload:@""];
    CHECK([output.string isEqual:@"local detail"]);
    scope.selectedSegment = 1;
    [page change:scope];
    [page query:nil];
    CHECK(!output.string.length && tasks.calls==1);
    person.stringValue = @"张三";
    kind.selectedSegment = 2;
    [page query:nil];
    CHECK(tasks.calls==2 && [tasks.person isEqual:@"张三"] && !tasks.requirements && tasks.bugs);
    auto stale = tasks.pending;
    [page query:nil]; // Cancel.
    stale(@"late result",@"private-data");
    CHECK(!output.string.length && tasks.stopped==1);
    [page query:nil];
    CHECK(tasks.valid());
    page.fixture.removed = YES;
    CHECK(!tasks.valid());
    [page change:nil];
    CHECK(!tasks.pending && !output.string.length);
    page.fixture.removed=NO;
    kind.selectedSegment=3;
    [page change:kind];
    [page query:nil];
    CHECK(!tasks.person && !tasks.requirements && !tasks.bugs && !scope.enabled);
    [page change:nil];
    puts("Manual workspace query, cancellation and local-only display passed.");
}

static void excludes(EEChatModelFixture *model, NSArray<NSString *> *values) {
    for (NSString *value in values)
        CHECK(![model.prompt containsString:value] && ![model.rules containsString:value]);
}

// This fixture never reads the general pasteboard or files on disk.
@interface EEChatBoard : NSObject
@property(copy) NSString *text;
@property(copy) NSData *picture;
@end
@implementation EEChatBoard
- (NSString *)availableTypeFromArray:(NSArray *)types { return self.picture ? NSPasteboardTypePNG : NSPasteboardTypeString; }
- (NSString *)stringForType:(NSString *)type { return self.text; }
- (NSData *)dataForType:(NSString *)type { return [type isEqual:NSPasteboardTypePNG] ? self.picture : nil; }
- (NSArray *)readObjectsForClasses:(NSArray *)classes options:(NSDictionary *)options { return nil; }
- (NSPasteboard *)draggingPasteboard { return (NSPasteboard *)self; }
@end

static NSData *pictureFixture() {
    NSBitmapImageRep *rep=[[NSBitmapImageRep alloc] initWithBitmapDataPlanes:nullptr pixelsWide:8 pixelsHigh:8
        bitsPerSample:8 samplesPerPixel:4 hasAlpha:YES isPlanar:NO colorSpaceName:NSDeviceRGBColorSpace bytesPerRow:32 bitsPerPixel:32];
    CHECK(rep);
    memset(rep.bitmapData,0xff,256);
    return [rep representationUsingType:NSBitmapImageFileTypePNG properties:@{}];
}

static void checkChatMaterials() {
    EEChatModelFixture *model=[EEChatModelFixture new];
    EEChat *room=[[EEChat alloc] initWithModel:model];
    NSTextView *draft=[room valueForKey:@"draft"], *log=[room valueForKey:@"logView"];
    NSButton *pin=[room valueForKey:@"pin"], *reuse=[room valueForKey:@"reuse"], *retry=[room valueForKey:@"retry"];
    auto files=^EEAttachments *{ return [room valueForKey:@"materials"]; };
    pin.state=NSControlStateValueOn; [room pin:pin];
    CHECK(room.window.level==NSFloatingWindowLevel);
    pin.state=NSControlStateValueOff; [room pin:pin];
    CHECK(room.window.level==NSNormalWindowLevel);
    draft.string=@"first-question";
    [room send:nil];
    CHECK([model.purpose isEqual:@"ordinary"] && [model.question isEqual:@"first-question"]);
    [model reply:@"first-answer"];

    EEChatBoard *board=[EEChatBoard new];
    board.text=[@"code-start" stringByPaddingToLength:12100 withString:@"a" startingAtIndex:0];
    CHECK([room importPasteboard:(NSPasteboard *)board] && !draft.string.length && files().length==12100);
    CHECK(![files() replaceText:0 text:@"code-only-here"]);
    NSData *png=pictureFixture();
    CHECK(![files() addJPEG:png] && ![files() addJPEG:png]);
    for (NSString *restricted in @[@"查一下我的需求",@"查项目 样例",@"终端任务 统计",@"我想要屏幕下雪",@"总结刚才的网页",@"问联通 还有什么任务",@"联通摘要"]) {
        draft.string=restricted;
        [room send:nil];
        CHECK(!linkOpens && !model.pending && [draft.string isEqual:restricted] && files().images.count==2);
    }
    draft.string=@"分析本轮材料";
    [room send:nil];
    CHECK(model.images.count==2 && [model.prompt containsString:@"code-only-here"] && files().empty);
    CHECK([model.purpose isEqual:@"attachmentOnly"] && !model.question);
    excludes(model,@[@"first-answer",@"first-question"]);
    auto late=model.pending;
    [room stop:nil];
    CHECK(retry.enabled && [draft.string isEqual:@"分析本轮材料"] && files().images.count==2 && files().texts.count==1);
    [room retry:nil];
    late(@"obsolete-reply",@"");
    CHECK(![log.string containsString:@"obsolete-reply"] && model.images.count==2 && model.pending);
    [model reply:@""];
    CHECK(retry.enabled && files().images.count==2 && [draft.string isEqual:@"分析本轮材料"]);
    [room retry:nil];
    [model reply:@"manual-image-result"];
    CHECK(reuse.enabled && files().empty && !retry.enabled);
    [room reuse:nil];
    CHECK(files().images.count==2 && files().texts.count==0 && !model.pending);
    [room send:nil]; // Picture-only message.
    CHECK(model.pending && model.images.count==2 && model.prompt.length);
    CHECK([model.purpose isEqual:@"attachmentOnly"] && !model.question);
    [model reply:@"pictures-only-result"];
    [room reuse:nil];
    draft.string=@"查看附图";
    [room send:nil];
    CHECK([model.purpose isEqual:@"attachment"] && [model.question isEqual:@"查看附图"]);
    excludes(model,@[@"first-answer",@"first-question",@"code-only-here"]);
    [model reply:@"本轮附图说明"];
    draft.string=@"plain-follow-up";
    [room send:nil];
    CHECK(!model.images.count && [model.prompt containsString:@"first-answer"]);
    CHECK(!model.purpose && !model.question);
    excludes(model,@[@"code-only-here",@"manual-image-result",@"pictures-only-result",@"分析本轮材料"]);
    [model reply:@"token=synthetic-do-not-replay"];
    draft.string=@"总结刚才的网页";
    [room send:nil];
    CHECK(!model.pending);
    draft.string=@"next-turn";
    [room send:nil];
    excludes(model,@[@"synthetic-do-not-replay",@"总结刚才的网页"]);
    draft.string=@"unsent-next-draft";
    [room stop:nil];
    CHECK([draft.string isEqual:@"unsent-next-draft"] && retry.enabled);
    [room clear:nil];
    CHECK(!retry.enabled && !reuse.enabled && files().empty && !log.string.length);

    NSMutableString *longFile=[[@"" stringByPaddingToLength:52000 withString:@"x" startingAtIndex:0] mutableCopy];
    [longFile insertString:@"middle-marker" atIndex:27500];
    CHECK(![files() addText:longFile name:@"sample.txt"]);
    draft.string=@"核对中间内容";
    [room send:nil];
    CHECK([model.prompt containsString:@"sample.txt"] && ![model.prompt containsString:@"middle-marker"]);
    CHECK(!model.purpose && !model.question);
    [model reply:@"{\"read\":2,\"start\":27000}"];
    NSDate *end=[NSDate dateWithTimeIntervalSinceNow:3];
    while (!model.pending && end.timeIntervalSinceNow>0)
        [NSRunLoop.mainRunLoop runUntilDate:[NSDate dateWithTimeIntervalSinceNow:.005]];
    NSTextField *status=[room valueForKey:@"status"];
    CHECK([status.stringValue containsString:@"已调阅 1"] && model.pending && [model.prompt containsString:@"middle-marker"]);
    CHECK(!model.purpose && !model.question);
    NSString *prefix=[@"" stringByPaddingToLength:11999 withString:@"文" startingAtIndex:0];
    [model reply:[prefix stringByAppendingString:@"🙂last-page"]];
    NSButton *pages=[room valueForKey:@"pages"];
    CHECK(pages.enabled && ![log.string containsString:@"last-page"]);
    draft.string=@"next-question";
    [room send:nil];
    excludes(model,@[@"sample.txt",@"核对中间内容",@"middle-marker",@"last-page"]);
    [model reply:@"new-answer"];
    [room clear:nil];
    puts("Chat attachment boundaries, paste, retry, image reuse and stale callbacks passed.");
}

static void checkChatPrivacy() {
    EEChatModelFixture *model=[EEChatModelFixture new];
    EEChat *room=[[EEChat alloc] initWithModel:model];
    NSTextView *draft=[room valueForKey:@"draft"], *log=[room valueForKey:@"logView"];
    NSTextField *status=[room valueForKey:@"status"];
    draft.string=@"验证码会过期，修改密码后请重新登录。";
    [room send:nil];
    CHECK([model.prompt isEqual:@"验证码会过期，修改密码后请重新登录。"] && !model.purpose);
    [model reply:@"请用密码管理器。"];
    draft.string=@"再讲一下";
    [room send:nil];
    CHECK([model.prompt containsString:@"请用密码管理器"] && [model.prompt containsString:@"验证码会过期"]);
    [model reply:@"已解释"];
    [room clear:nil];
    draft.string=@"查错，密码为“模拟 凭据”，授权码 4137，电话 138-0000-0000，token=DemoEcho_42。";
    [room send:nil];
    CHECK(model.pending && !model.question && !model.purpose && [model.prompt containsString:@"查错"] &&
        [model.prompt containsString:@"[已脱敏]"] && [log.string containsString:@"已脱敏"]);
    excludes(model,@[@"模拟",@"凭据",@"4137",@"138-", @"DemoEcho"]);
    [model reply:@"已核对 DemoEcho_42 和 4137，请先联系 ticket@example.invalid。"];
    CHECK(![log.string containsString:@"DemoEcho"] && ![log.string containsString:@"4137"] &&
        ![log.string containsString:@"example.invalid"] && [status.stringValue containsString:@"遮盖"]);
    draft.string=@"继续说明";
    [room send:nil];
    CHECK([model.prompt containsString:@"已核对"] && [model.prompt containsString:@"请先联系"]);
    excludes(model,@[@"DemoEcho",@"4137",@"example.invalid"]);
    [model reply:@"已处理"];
    [room clear:nil];
    EEAttachments *files=[room valueForKey:@"materials"];
    CHECK(![files addText:@"{\"api_key\":\"sample-4488 xx\"}，自测值 Demo-7788。" name:@"ticket@example.invalid"]);
    CHECK(![files addText:@"token=Demo-7788，已结束。" name:@"demo.txt"]);
    draft.string=@"比较两个文件和 Demo-7788";
    [room send:nil];
    CHECK([model.prompt containsString:@"demo.txt"] && [model.prompt containsString:@"已结束"]);
    excludes(model,@[@"sample-4488",@"Demo-7788",@"example.invalid"]);
    [room stop:nil];
    CHECK([draft.string containsString:@"Demo-7788"]); // Only unsent drafts recover the user's original.
    [room retry:nil];
    excludes(model,@[@"sample-4488",@"Demo-7788",@"example.invalid"]);
    [model reply:@"附件已查看"];
    [room clear:nil];
    NSButton *automatic=[room valueForKey:@"automatic"];
    CHECK(automatic.state==NSControlStateValueOff);
    automatic.state=NSControlStateValueOn;
    draft.string=@"上海天气";
    [room send:nil];
    CHECK(automaticValid && automaticValid() && !model.pending);
    auto late=automaticFinish;
    [room stop:nil];
    CHECK(lookupStopped && !automaticValid() && [draft.string isEqual:@"上海天气"]);
    [room send:nil];
    late(@"过期来源",@"过期请求");
    CHECK(![log.string containsString:@"过期来源"] && automaticValid());
    automaticFinish(@"核对日期和天气来源",@"已查证");
    CHECK(!draft.string.length && [log.string containsString:@"核对日期和天气来源"] &&
        ![[room valueForKey:@"history"] count] && ![room.window isVisible]);
    draft.string=@"下一轮";
    [room send:nil];
    CHECK([model.prompt isEqual:@"下一轮"]);
    [model reply:@"完成"];
    [room clear:nil];
    CHECK(automatic.state==NSControlStateValueOff);
    automaticValid=nil; automaticFinish=nil;
    puts("Chat redaction, attachment isolation, local history and opt-in automatic verification passed.");
}

@interface EEFailingHistoryRoom : EEChat
@property BOOL writable;
@end
@implementation EEFailingHistoryRoom
- (EEAnswerWrite)recordAnswer:(NSString *)answer question:(NSString *)question source:(NSString *)source
                     version:(NSUInteger)version {
    CHECK([source isEqual:@"org.example.Messenger"] && version==EEMemoryRevision());
    CHECK(![answer containsString:@"example.invalid"]);
    return _writable ? EEAnswerStored : EEAnswerWriteFailed;
}
@end

// Inject failures only at the write boundary. The normal task binding, access
// revision, model and source checks still run when building each next prompt.
static void checkHistoryFailure() {
    EEChatModelFixture *model=[EEChatModelFixture new];
    EEFailingHistoryRoom *room=[[EEFailingHistoryRoom alloc] initWithModel:model];
    auto submit=^(NSString *text) {
        [room begin:text inquiry:nil work:nil image:nil captured:NO source:@"org.example.Messenger"];
        CHECK(model.pending && [model.prompt containsString:@"核对文案"]);
    };
    NSTextField *status=[room valueForKey:@"status"];
    NSDictionary *before=EEVaultRead(@"memory");
    for (int n=1;n<=5;++n) {
        submit([NSString stringWithFormat:@"步骤 %d",n]);
        if (n>1) CHECK([model.prompt containsString:@"临时摘要"] && [model.prompt containsString:@"[已脱敏]"]);
        [model reply:[NSString stringWithFormat:@"结果 %d，请联系 test@example.invalid",n]];
        CHECK([status.stringValue containsString:@"写入失败"]);
    }
    submit(@"继续");
    CHECK([model.prompt containsString:@"结果 2"] && [model.prompt containsString:@"结果 5"]);
    excludes(model,@[@"结果 1",@"example.invalid"]);
    room.writable=YES;
    [model reply:@"恢复成功"];
    CHECK([status.stringValue containsString:@"写入已恢复"] && ![room valueForKey:@"tail"]);
    submit(@"再次检查");
    excludes(model,@[@"临时摘要",@"结果 5"]);
    room.writable=NO;
    [model reply:@"隔离检查"];
    CHECK([room valueForKey:@"tail"]);
    [room begin:@"编辑器请求" inquiry:nil work:nil image:nil captured:NO source:@"org.example.Editor"];
    excludes(model,@[@"隔离检查",@"临时摘要"]);
    [room stop:nil];
    [room clear:nil];
    CHECK(![room valueForKey:@"tail"] && [before isEqual:EEVaultRead(@"memory")]);
    puts("Four-turn masked fallback, source isolation and recovery without backfill passed.");
}

static void checkChatRecovery() {
    EEChatModelFixture *model=[EEChatModelFixture new];
    EEChat *room=[[EEChat alloc] initWithModel:model];
    NSTextView *draft=[room valueForKey:@"draft"], *log=[room valueForKey:@"logView"];
    NSPopUpButton *effort=[room valueForKey:@"thinking"];
    CHECK(effort.enabled && effort.numberOfItems==6 && !model.chatThinkingOverride);
    [effort selectItemAtIndex:4]; [room chooseEffort:effort];
    CHECK([model.chatThinkingOverride isEqual:@3]);
    [effort selectItemAtIndex:0]; [room chooseEffort:effort];
    CHECK(!model.chatThinkingOverride);
    auto submit=^(NSString *value) {
        draft.string=value;
        [room send:nil];
        CHECK(model.pending && !effort.enabled && !model.image);
    };
    submit(@"测试日志清理");
    [model reply:@"\ufeff[[EEVEE_CHAT]][[EEVEE_CHAT]]\n[[EEVEE_EXPLAIN]]\033[32m有效正文\033[0m\u200b"];
    CHECK([log.string containsString:@"有效正文"] && ![log.string containsString:@"EEVEE_CHAT"] &&
          ![log.string containsString:@"32m"] && effort.enabled && model.calls==1);
    submit(@"怎么处理这个问题？");
    NSString *original=model.prompt;
    [model reply:@"问题：怎么处理这个问题"];
    CHECK(model.calls==3 && model.pending && [model.prompt isEqual:original] && [model.rules containsString:@"重新回答"]);
    [model reply:@"1. 先核对设置\n2. 再收集错误日志"];
    CHECK(!model.pending && [[room valueForKey:@"suggestions"] count]==2);
    draft.string=@"已有草稿";
    [room useOption:2]; [room useOption:0];
    CHECK([draft.string hasPrefix:@"已有草稿\n再收集错误日志"] && [draft.string containsString:@"请改成"] && !model.pending);
    [room clear:nil];
    submit(@"这个例子怎么理解");
    [model fail:@"没有收到文字回答，请重试"];
    CHECK(model.pending && model.calls==5);
    [model reply:@"[[EEVEE_CHAT]]\n*#*"];
    CHECK(!model.pending && model.calls==5 && [draft.string isEqual:@"这个例子怎么理解"]);
    submit(@"失败的传输");
    [model fail:@"网络不可用"];
    CHECK(!model.pending && model.calls==6);
    submit(@"不处理工具消息");
    [model reply:@"[[EEVEE_TOOL]]动作"];
    CHECK(!model.pending && model.calls==7 && ![log.string containsString:@"EEVEE_TOOL"]);
    submit(@"password=mock");
    CHECK(!model.purpose && !model.question);
    [model reply:@""];
    CHECK(!model.pending && model.calls==8);
    submit(@"取消后禁止重试");
    auto late=model.pending;
    [room stop:nil];
    late(@"",@"");
    CHECK(!model.pending && model.calls==9);
    [room clear:nil];
    CHECK(![EEChat canContinueQuestion:@"问题" answer:@"回答" recipient:@"another-recipient"]);
    CHECK(![EEChat canContinueQuestion:@"问题" answer:@"to\u200bken=synthetic" recipient:EERecipient()]);
    CHECK(![EEChat canContinueQuestion:@"查一下我的需求" answer:@"本地结果" recipient:EERecipient()]);
    CHECK([EEChat canContinueQuestion:@"写一段开场白" answer:@"今天一起讨论" recipient:EERecipient()]);
    [room adoptQuestion:@"写一段开场白" answer:@"今天一起讨论" recipient:EERecipient()];
    CHECK(model.calls==9 && !model.pending && [log.string containsString:@"今天一起讨论"] && !draft.string.length);
    submit(@"再补一段");
    CHECK([model.prompt containsString:@"写一段开场白"] && [model.prompt containsString:@"今天一起讨论"]);
    CHECK(!model.purpose && !model.question);
    [model reply:@"=SUM(A1:A3)"];
    CHECK([[room valueForKey:@"suggestions"] count]==1);
    [room clear:nil];
    submit(@"写一段短文");
    auto partial=model.pending;
    model.pending=nil;
    partial(@"现有的开头",EEModelTruncated);
    CHECK(model.pending && [model.prompt containsString:@"现有的开头"] && ![model.prompt containsString:@"写一段短文"]);
    CHECK(!model.question && !model.purpose && !model.images.count);
    [model fail:@"服务不可用"];
    CHECK(!model.pending && [log.string containsString:@"现有的开头"] && [log.string containsString:@"不完整"] &&
        ![[room valueForKey:@"history"] count] && !draft.string.length);
    [room continuePartial:nil];
    CHECK(!model.pending && [draft.string containsString:@"现有的开头"] && [draft.string containsString:@"写一段短文"]);
    [room send:nil];
    CHECK(model.pending && [model.prompt containsString:@"现有的开头"]);
    CHECK(!model.purpose && !model.question);
    [model reply:@"后续段落"];
    CHECK(![[room valueForKey:@"history"] count]);
    submit(@"换个话题");
    excludes(model,@[@"现有的开头",@"后续段落"]);
    [model reply:@"好的"];
    [room clear:nil];
    submit(@"请写长篇游记");
    [model reply:@"清早出门，第一站是海边灯塔。\n[[EEVEE_CONTINUE]]"];
    CHECK(model.pending && !model.purpose && !model.question && ![model.prompt containsString:@"请写长篇游记"]);
    [model reply:@"第一站是海边灯塔。午后返回港口。"];
    CHECK([log.string containsString:@"清早出门，第一站是海边灯塔。午后返回港口。"] &&
        ![log.string containsString:@"EEVEE_CONTINUE"] && [[room valueForKey:@"history"] count]==1);
    [room clear:nil];
    submit(@"请分段讲述");
    NSUInteger startCalls=model.calls;
    for (int i=0;i<4;i++) {
        CHECK(model.pending);
        [model reply:[NSString stringWithFormat:@"段落%d\n[[EEVEE_CONTINUE]]",i]];
    }
    CHECK(!model.pending && model.calls==startCalls+3 && [log.string containsString:@"段落3"] &&
        [log.string containsString:@"不完整"] && ![[room valueForKey:@"history"] count]);
    [room clear:nil];
    submit(@"请继续介绍");
    [model reply:@"第一段\n[[EEVEE_CONTINUE]]"];
    auto cancelled=model.pending;
    CHECK(cancelled && model.progress);
    [room stop:effort];
    cancelled(@"过期续写",@"");
    CHECK(!model.pending && ![log.string containsString:@"过期续写"] && [draft.string isEqual:@"请继续介绍"]);
    [room clear:nil];
    submit(@"写几句普通文字");
    [model reply:@"某人的 password=mock\n[[EEVEE_CONTINUE]]"];
    CHECK(!model.pending && ![log.string containsString:@"password=mock"]);
    [room clear:nil];
    NSUInteger calls=model.calls;
    draft.string=@"问联通还有哪些待办";
    [room send:nil];
    CHECK(linkOpens==1 && [linkPrompt isEqual:@"问联通还有哪些待办"] && [linkSource isEqual:@"eevee.chat"]);
    [room begin:@"联通摘要：排期" inquiry:nil work:nil image:nil captured:NO source:@"org.example.Editor"];
    CHECK(linkOpens==2 && [linkPrompt isEqual:@"联通摘要：排期"] && [linkSource isEqual:@"org.example.Editor"]);
    [room begin:@"问联通 上周结论" inquiry:nil work:nil image:[NSData data] captured:YES source:@"org.example.Editor"];
    CHECK(linkOpens==2 && !log.string.length && !draft.string.length && ![[room valueForKey:@"history"] count] &&
          model.calls==calls && !model.pending);
    CHECK(![EEChat canContinueQuestion:@"联通摘要" answer:@"本机资料" recipient:EERecipient()]);
    submit(@"普通聊天");
    excludes(model,@[@"联通摘要",@"排期",@"问联通",@"上周结论"]);
    [model reply:@"普通回答"];
    [room clear:nil];
    puts("Chat cleanup, one-shot recovery, draft options, local effort and continuation passed.");
}

static void checkPictureRecipients(NSUserDefaults *defaults) {
    NSDictionary *original=[defaults volatileDomainForName:NSArgumentDomain];
    NSString *identity=NSUUID.UUID.UUIDString;
    NSMutableDictionary *primary=[@{@"id":@"codex",@"provider":@"codex",@"model":@"writer",@"endpoint":@"",
        @"name":@"Codex",@"identity":identity,@"images":@"no",
        @"modelOptions":@[@{@"model":@"reader-a",@"images":@"yes"},@{@"model":@"reader-b",@"images":@"yes"},
                           @{@"model":@"text-only",@"images":@"no"}]} mutableCopy];
    auto useReader=^(NSString *modelID) {
        [defaults removeVolatileDomainForName:NSArgumentDomain];
        NSMutableDictionary *domain=[@{@"EEModel.UseAPI":@NO,@"EEModel.CodexProfile.v1":primary.copy,
            @"EEModel.Roles.v1":@{}} mutableCopy];
        [defaults setVolatileDomain:domain forName:NSArgumentDomain];
        if (modelID) {
            NSString *owner=EEModel.profileIdentity;
            NSDictionary *grant=@{@"id":@"codex",@"identity":identity,@"model":modelID,@"consent":@YES};
            [defaults removeVolatileDomainForName:NSArgumentDomain];
            domain[@"EEModel.Roles.v1"]=@{owner:@{@"vision":grant}};
            [defaults setVolatileDomain:domain forName:NSArgumentDomain];
        }
        [NSNotificationCenter.defaultCenter postNotificationName:EEModelProfileChanged object:nil];
    };
    useReader(nil);
    EEChatModelFixture *model=[EEChatModelFixture new];
    EEChat *room=[[EEChat alloc] initWithModel:model];
    NSTextView *draft=[room valueForKey:@"draft"];
    auto files=^EEAttachments *{ return [room valueForKey:@"materials"]; };
    EEChatBoard *board=[EEChatBoard new];
    board.picture=pictureFixture();
    auto paste=^BOOL { return [room importPasteboard:(NSPasteboard *)board]; };
    auto drop=^BOOL { return [(id<NSDraggingDestination>)draft performDragOperation:(id<NSDraggingInfo>)board]; };
    CHECK(!EEModel.canAcceptPictures && !paste() && !drop() && files().empty);

    // Only these two fresh synthetic files are used by the picker callback.
    NSURL *base=[NSURL fileURLWithPath:[NSTemporaryDirectory() stringByAppendingPathComponent:NSUUID.UUID.UUIDString]];
    NSURL *png=[base URLByAppendingPathExtension:@"png"], *code=[base URLByAppendingPathExtension:@"mm"];
    CHECK([board.picture writeToURL:png atomically:YES]);
    CHECK([@"int value = 4;" writeToURL:code atomically:YES encoding:NSUTF8StringEncoding error:nullptr]);
    CHECK(![room importURLs:@[code,png] recipient:EEModel.pictureRecipient] && files().empty);
    CHECK([room importURLs:@[code] recipient:EEModel.pictureRecipient] && files().texts.count==1);
    draft.string=@"检查这段代码";
    [room send:nil];
    CHECK(model.pending && !model.images.count && [model.prompt containsString:@"int value = 4;"]);
    [model reply:@"代码说明"];
    [room reuseText:nil];
    [room reuseText:nil];
    CHECK(!model.pending && files().texts.count==1 && [files().texts[0][@"text"] isEqual:@"int value = 4;"]);
    [files() removeText:0];

    useReader(@"reader-a");
    NSString *first=EEModel.pictureRecipient;
    CHECK(first.length && paste() && files().images.count==1);
    draft.string=@"描述附件";
    useReader(@"reader-b");
    CHECK(EEModel.canAcceptPictures && ![first isEqual:EEModel.pictureRecipient]);
    [room send:nil];
    CHECK(!model.pending && files().images.count==1 && [draft.string isEqual:@"描述附件"]);
    CHECK(!drop() && files().images.count==1);
    [files() removeImage:0];
    CHECK(![room importURLs:@[png] recipient:first] && files().empty);
    CHECK([room importURLs:@[png] recipient:EEModel.pictureRecipient] && drop());
    [room send:nil];
    CHECK(model.pending && model.images.count==2);
    [model reply:@"图片说明"];
    useReader(@"reader-a");
    [room reuse:nil];
    CHECK(files().empty);
    useReader(@"reader-b");
    [room reuse:nil];
    CHECK(files().images.count==2);
    [room send:nil];
    CHECK(model.pending);
    [room stop:nil];
    useReader(nil);
    [room retry:nil];
    CHECK(!model.pending && files().images.count==2);
    [room clear:nil];
    primary[@"images"]=@"yes";
    useReader(@"text-only");
    CHECK(!EEModel.canAcceptPictures && !paste() && files().empty);
    useReader(nil);
    CHECK(EEModel.canAcceptPictures && paste());
    [room clear:nil];
    CHECK([NSFileManager.defaultManager removeItemAtURL:png error:nullptr]);
    CHECK([NSFileManager.defaultManager removeItemAtURL:code error:nullptr]);
    [defaults removeVolatileDomainForName:NSArgumentDomain];
    [defaults setVolatileDomain:original forName:NSArgumentDomain];
}

static void checkCollaborators(NSUserDefaults *defaults) {
    NSDictionary *original=[defaults volatileDomainForName:NSArgumentDomain];
    auto apply=^(NSDictionary *values) {
        [defaults removeVolatileDomainForName:NSArgumentDomain];
        [defaults setVolatileDomain:values forName:NSArgumentDomain];
    };
    // A window consent for just the primary must not authorize the vision role.
    NSDictionary *vision=@{@"id":@"codex",@"identity":@"codex",@"consent":@YES,@"model":@"reader"};
    NSDictionary *standard=@{@"id":@"codex",@"provider":@"codex",@"model":@"",@"endpoint":@"",
        @"name":@"Codex",@"identity":@"codex"};
    apply(@{@"EEModel.UseAPI":@NO,@"EEWindowRecipient":@"codex",@"EEModel.CodexProfile.v1":standard,
            @"EEModel.Roles.v1":@{@"codex":@{@"vision":vision}}});
    CHECK([EERecipient() isEqual:@"codex"] && !EEAttachWindow());
    apply(@{@"EEModel.UseAPI":@NO,@"EEWindowRecipient":@"codex",@"EEModel.CodexProfile.v1":@{}});
    CHECK(![EERecipient() isEqual:@"codex"] && !EEAttachWindow() && !EEModel.canAcceptPictures);
    NSDictionary *codex=@{@"id":@"codex",@"provider":@"codex",@"model":@"custom",@"endpoint":@"",
        @"name":@"Codex",@"identity":NSUUID.UUID.UUIDString};
    apply(@{@"EEModel.UseAPI":@NO,@"EEWindowRecipient":@"codex",@"EEModel.CodexProfile.v1":codex});
    CHECK(![EERecipient() isEqual:@"codex"] && !EEAttachWindow() && [EEProviderLabel() containsString:@"custom"]);

    // This profile never reaches the keychain or any network transport.
    NSString *uid=NSUUID.UUID.UUIDString;
    NSMutableDictionary *profile=[@{@"id":uid,@"identity":NSUUID.UUID.UUIDString,@"name":@"Offline",
        @"model":@"example",@"provider":@"aioa",@"endpoint":@"https://offline.example.invalid/v1/responses",
        @"businessConsent":@YES,@"expert":@"offline-expert",@"efforts":@[@"small",@"large"]} mutableCopy];
    auto refresh=^{
        apply(@{@"EEModel.UseAPI":@YES,@"EEModel.LastProfile":uid,@"EEModel.Profiles.v1":@[profile.copy]});
        [NSNotificationCenter.defaultCenter postNotificationName:EEModelProfileChanged object:nil];
    };
    refresh();
    EEChatModelFixture *model=[EEChatModelFixture new];
    EEChat *room=[[EEChat alloc] initWithModel:model];
    NSPopUpButton *effort=[room valueForKey:@"thinking"];
    CHECK(!effort.hidden && effort.numberOfItems==4);
    [effort selectItemAtIndex:3]; [room chooseEffort:effort];
    CHECK([model.chatThinkingOverride isEqual:@2]);
    profile[@"efforts"]=@[@"large",@"small"];
    refresh();
    CHECK([model.chatThinkingOverride isEqual:@1] && [effort.titleOfSelectedItem containsString:@"large"]);
    profile[@"efforts"]=@[];
    refresh();
    CHECK(effort.hidden && !model.chatThinkingOverride);
    NSTextView *draft=[room valueForKey:@"draft"];
    draft.string=@"整理产品材料";
    [room send:nil];
    CHECK([model.purpose isEqual:@"business"] && !model.question && [model.prompt isEqual:@"整理产品材料"]);
    NSTextView *log=[room valueForKey:@"logView"], *summary=[room valueForKey:@"summaryView"];
    NSButton *show=[room valueForKey:@"summaryButton"];
    auto progress=model.progress;
    CHECK(progress && !model.chatProgress);
    progress(@"未完成草稿",@"服务端摘要");
    CHECK([log.string containsString:@"未完成草稿"] && !show.hidden && summary.enclosingScrollView.hidden);
    [room toggleSummary:nil];
    CHECK([summary.string isEqual:@"服务端摘要"] && ![log.string containsString:@"服务端摘要"]);
    [model reply:@"仅当前窗口"];
    progress(@"过期草稿",@"过期摘要");
    CHECK(![log.string containsString:@"草稿"] && !show.hidden && [log.string containsString:@"仅当前窗口"]);
    [room toggleSummary:nil];
    CHECK([summary.string isEqual:@"服务端摘要"]);
    draft.string=@"再短一点";
    [room send:nil];
    CHECK([model.purpose isEqual:@"business"] && !model.question && [model.prompt containsString:@"仅当前窗口"]);
    CHECK(![model.prompt containsString:@"摘要"] && ![model.prompt containsString:@"草稿"] && show.hidden);
    [model reply:@"好的"];
    draft.string=@"继续整理";
    [room send:nil];
    auto late=model.progress;
    CHECK(late);
    late(@"待撤销",@"摘要");
    [room stop:show];
    late(@"过期草稿",@"过期摘要");
    CHECK(show.hidden && ![log.string containsString:@"待撤销"] && ![log.string containsString:@"草稿"]);
    draft.string=@"请重新回答";
    [room send:nil];
    CHECK(model.progress && model.pending);
    model.progress(@"临时内容",@"摘要");
    [model fail:@"服务不可用"];
    CHECK(show.hidden && ![log.string containsString:@"临时内容"] && [log.string containsString:@"服务不可用"]);
    profile[@"expert"]=@"different-expert";
    refresh();
    draft.string=@"再查一次材料";
    [room send:nil];
    CHECK(!model.pending && [log.string containsString:@"授权已更改"]);
    [room clear:nil];
    draft.string=@"新问题";
    [room send:nil];
    CHECK(model.pending && [model.purpose isEqual:@"business"] && [model.prompt isEqual:@"新问题"]);
    [model reply:@"已整理"];
    [room clear:nil];
    apply(original);
}

int main() {
    @autoreleasepool {
        // NSArgumentDomain is volatile and local to this test process.
        NSUserDefaults *defaults = NSUserDefaults.standardUserDefaults;
        [defaults removeVolatileDomainForName:NSArgumentDomain];
        [defaults setVolatileDomain:@{@"EEModel.UseAPI":@NO, @"EEWindowRecipient":@""}
                            forName:NSArgumentDomain];
        [NSApplication sharedApplication];
        EEStartOfflineVault();
        CHECK(EETestVault());
        checkManualWorkspace();
        checkChatMaterials();
        checkChatPrivacy();
        checkChatRecovery();
        checkPictureRecipients(defaults);
        checkCollaborators(defaults);
        CHECK(!EEAttachWindow());
        EEChatModelFixture *model = [EEChatModelFixture new];
        EEChatTasksFixture *tasks = [EEChatTasksFixture new];
        EEChatWorkFixture *work = [EEChatWorkFixture new];
        work.tasks = tasks;
        EEChat *room = [[EEChat alloc] initWithModel:model];
        NSTextView *log = [room valueForKey:@"logView"];
        CHECK([log isKindOfClass:NSTextView.class] && ![room.window isVisible]);
        NSTextView *draft = [room valueForKey:@"draft"];
        draft.string=@"/web 城市天气";
        [room send:nil];
        CHECK(webValid && webValid() && !model.calls);
        webDeliver(@"城市天气",@"气象资料");
        CHECK(!draft.string.length && [log.string containsString:@"气象资料"]);
        CHECK(![room.window isVisible] && ![room.window isKeyWindow]);
        [room setValue:@"different-task" forKey:@"taskAtOpen"];
        draft.string=@"不能带到其他任务";
        [room send:nil];
        CHECK(!webValid() && !model.calls && draft.string.length);
        [room clear:nil];
        webDeliver(@"城市天气",@"迟到的资料");
        CHECK(![log.string containsString:@"迟到的资料"]);
        webDeliver=nil;
        webValid=nil;
        draft.string = @"我想要屏幕下雪";
        [room send:nil];
        CHECK(!model.calls && !tasks.calls && [effectRequest containsString:@"下雪"] && !draft.string.length);
        [room begin:@"查项目 测试" inquiry:nil work:nil image:nil];
        CHECK(!model.calls && !tasks.calls && [log.string containsString:@"使用权限"]);
        [room clear:nil];

        auto ordinary = ^(NSString *text) {
            [room begin:text inquiry:nil work:nil image:nil];
            CHECK(model.pending && !model.image && [model.prompt containsString:text]);
        };
        auto lookup = ^(NSString *text) {
            EEInquiry *query = [EEInquiry parse:text];
            CHECK(query);
            [room begin:text inquiry:query work:work image:nil];
        };
        // Only a permitted source can carry a task across applications. Its
        // answer must not leak into the independently permissioned chat history.
        NSString *taskID = NSUUID.UUID.UUIDString;
        NSDictionary *task = @{@"id":taskID,@"title":@"海报校对",@"summary":@"核对文案",
            @"preference":@"短句",@"keywords":@"海报",@"archived":@NO};
        CHECK(EEVaultWrite(@"memory",@{@"version":@1,@"tasks":@[task],@"fixed":taskID,@"auto":@NO,@"paused":@NO}));
        EEMemoryRecord(@"org.example.Editor",@"确认底色",NO);
        checkHistoryFailure();
        [room begin:@"整理结论" inquiry:nil work:nil image:nil captured:NO source:@"org.example.Messenger"];
        CHECK(model.pending && [model.prompt containsString:@"确认底色"] && [model.prompt containsString:@"核对文案"]);
        CHECK(!model.purpose && !model.question);
        [model reply:@"仅本轮可见"];
        ordinary(@"ordinary-first");
        excludes(model,@[@"确认底色",@"核对文案",@"仅本轮可见",@"整理结论"]);
        [model reply:@"answer-first"];
        CHECK([log.string containsString:@"answer-first"]);
        ordinary(@"ordinary-second");
        CHECK([model.prompt containsString:@"ordinary-first"] && [model.prompt containsString:@"answer-first"]);
        [model reply:@"answer-second"];
        [room clear:nil];
        CHECK(![log.string containsString:@"ordinary-first"] && ![log.string containsString:@"answer-second"]);
        ordinary(@"cancel-this");
        excludes(model, @[@"ordinary-first",@"answer-first",@"ordinary-second",@"answer-second"]);
        auto lateAnswer = model.pending;
        [room stop:nil];
        CHECK(!model.pending && model.stopped == 1);
        ordinary(@"ordinary-after-stop");
        lateAnswer(@"late-model-result", @"");
        CHECK(![log.string containsString:@"late-model-result"]);
        [model reply:@"answer-after-stop"];

        NSUInteger before = model.calls;
        lookup(@"查一下我的需求");
        CHECK(model.calls == before && !tasks.calls && [log.string containsString:@"外部连接"]);
        work.enabled = YES;
        lookup(@"查一下他的需求");
        CHECK(model.calls == before && !tasks.calls && [log.string containsString:@"单聊对象"]);

        lookup(@"查一下我目前的需求和Bug");
        CHECK(tasks.calls == 1 && [tasks.person isEqual:@""] && tasks.requirements && tasks.bugs);
        [tasks deliver:@"local-only-a" payload:@"{\"需求\":[{\"标题\":\"private-row-a\"}],\"Bug\":[]}"];
        CHECK(model.calls == before + 1 && !model.image && [model.prompt containsString:@"private-row-a"]);
        excludes(model, @[@"local-only-a",@"ordinary-after-stop",@"answer-after-stop"]);
        [model reply:@"private-summary-a"];
        CHECK([log.string containsString:@"local-only-a"] && [log.string containsString:@"private-summary-a"]);

        lookup(@"查一下张三的Bug");
        CHECK(tasks.calls == 2 && [tasks.person isEqual:@"张三"] && !tasks.requirements && tasks.bugs);
        [tasks deliver:@"local-only-b" payload:@"{\"Bug\":[{\"标题\":\"private-row-b\"}]}"];
        CHECK(model.calls == before + 2 && !model.image && [model.prompt containsString:@"private-row-b"]);
        excludes(model, @[@"张三",@"local-only-b",@"private-row-a",@"private-summary-a",@"answer-after-stop"]);
        [model reply:@"private-summary-b"];
        CHECK([log.string containsString:@"local-only-b"] && [log.string containsString:@"private-summary-b"]);
        lookup(@"查一下他的需求"); // A typed name never establishes the current chat partner.
        CHECK(tasks.calls == 2 && model.calls == before + 2);

        ordinary(@"continue-chat");
        CHECK([model.prompt containsString:@"answer-after-stop"]);
        excludes(model, @[@"张三",@"local-only-a",@"local-only-b",@"private-row-a",@"private-row-b",
            @"private-summary-a",@"private-summary-b",@"查一下我目前的需求和Bug"]);
        [model reply:@"regular-result"];

        before = model.calls;
        work.denySummary = YES;
        lookup(@"查一下我的需求");
        [tasks deliver:@"not-for-summary" payload:@"{\"需求\":[{\"标题\":\"blocked-row\"}]}"];
        CHECK(model.calls == before && [log.string containsString:@"not-for-summary"]);
        work.denySummary = NO;
        lookup(@"查一下我的需求");
        CHECK(tasks.pending);
        auto lateReport = tasks.pending;
        [room stop:nil];
        lateReport(@"late-task-result", @"{}");
        CHECK(![log.string containsString:@"late-task-result"]);
        CHECK(!tasks.pending && tasks.stopped == 1 && model.calls == before);

        lookup(@"查一下我的需求");
        work.enabled = NO;
        CHECK(tasks.valid && !tasks.valid());
        tasks.pending(@"revoked-task", @"{}");
        tasks.pending = nil;
        tasks.valid = nil;
        CHECK(![log.string containsString:@"revoked-task"] && model.calls == before);

        // Simulated recognition, from a synthetic header to an exact task
        // lookup. A group, stale consent or cleared room never means "me".
        auto allowPictures = ^(BOOL on) {
            [defaults removeVolatileDomainForName:NSArgumentDomain];
            [defaults setVolatileDomain:@{@"EEModel.UseAPI":@NO, @"EEWindowRecipient":on ? @"codex" : @""}
                                forName:NSArgumentDomain];
            CHECK(EEAttachWindow() == on);
        };
        work.enabled = YES;
        allowPictures(YES);
        NSData *header = [@"test-header" dataUsingEncoding:NSUTF8StringEncoding];
        [room begin:@"描述画面" inquiry:nil work:nil image:header captured:YES source:@"org.example.Editor"];
        CHECK([model.purpose isEqual:@"screenshot"] && [model.question isEqual:@"描述画面"]);
        [model reply:@"窗口说明"];
        auto peer = ^{
            NSString *q = @"他现在还有什么任务";
            [room begin:q inquiry:[EEInquiry parse:q] work:work image:header];
            CHECK(model.pending && [model.image isEqual:header]);
            CHECK(!model.purpose && !model.question);
            excludes(model,@[@"answer-after-stop",@"private-summary-a",@"private-row-b"]);
        };
        before = tasks.calls;
        peer();
        [model reply:@"GROUP"];
        CHECK(tasks.calls == before);
        peer();
        allowPictures(NO);
        CHECK(!model.valid());
        auto delayed = model.pending;
        model.pending = nil;
        delayed(@"DM|张三",@"");
        CHECK(tasks.calls == before);
        allowPictures(YES);
        peer();
        [model reply:@"DM|张三"];
        CHECK(tasks.calls == before+1 && [tasks.person isEqual:@"张三"] && tasks.requirements && tasks.bugs);
        [tasks deliver:@"local-peer" payload:@"{\"Bug\":[{\"标题\":\"peer-row\"}]}"];
        CHECK(!model.image && [model.prompt containsString:@"peer-row"]);
        CHECK(!model.purpose && !model.question);
        excludes(model,@[@"张三",@"local-peer",@"test-header"]);
        [model reply:@"peer-summary"];
        lookup(@"他还有哪些 Bug");
        CHECK(tasks.calls == before+2 && [tasks.person isEqual:@"张三"] && !tasks.requirements && tasks.bugs);
        [tasks deliver:@"no-matching-bugs" payload:@""];
        CHECK(!model.pending);
        ordinary(@"follow-up");
        excludes(model,@[@"peer-row",@"peer-summary",@"local-peer",@"张三"]);
        [model reply:@"ok"];
        [room clear:nil];
        lookup(@"他现在还有什么任务");
        CHECK(tasks.calls == before+2 && !model.pending);
        allowPictures(NO);
        [room clear:nil];
        CHECK(!log.string.length && ![room.window isVisible]);
        puts("EEVEE offline chat checks passed");
    }
    return 0;
}
