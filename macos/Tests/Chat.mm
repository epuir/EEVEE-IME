#import "../App/EEChat.h"
#import "../Model/EEModel.h"
#import "../App/EEWork.h"
#import "../App/EETasks.h"
#import "../App/EEVault.h"
#import "../App/EEMemory.h"
#import "../App/EEControlCenter.h"
#import "../App/EEEffects.h"
#import <stdio.h>
#import <stdlib.h>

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
@end
// These tests never launch the control center or a command.
void EEOpenTerminal(NSString *request) { CHECK(false); }
void EEOpenMemory(void) { CHECK(false); }
static NSString *effectRequest;
void EEOpenEffects(NSString *request) { effectRequest = [request copy]; }

// Keep both boundaries asynchronous from the controller's perspective.
// The test explicitly delivers the reply or cancels the pending operation.
@interface EEChatModelFixture : EEModel
@property NSUInteger calls, stopped;
@property(copy) NSString *prompt, *rules;
@property(copy) NSData *image;
@property(copy) BOOL (^valid)(void);
@property(copy) void (^pending)(NSString *, NSString *);
- (void)reply:(NSString *)answer;
@end

@implementation EEChatModelFixture
- (void)chat:(NSString *)prompt instructions:(NSString *)instructions jpeg:(NSData *)jpeg
       valid:(BOOL (^)(void))valid completion:(void (^)(NSString *, NSString *))completion {
    CHECK(NSThread.isMainThread && !_pending && valid && valid());
    ++_calls;
    self.prompt = prompt;
    self.rules = instructions;
    self.image = jpeg;
    self.valid = valid;
    self.pending = completion;
}
- (void)reply:(NSString *)answer {
    CHECK(_pending && _valid());
    auto callback = self.pending;
    self.pending = nil;
    self.valid = nil;
    callback(answer, @"");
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
        CHECK(!EEAttachWindow());
        EEChatModelFixture *model = [EEChatModelFixture new];
        EEChatTasksFixture *tasks = [EEChatTasksFixture new];
        EEChatWorkFixture *work = [EEChatWorkFixture new];
        work.tasks = tasks;
        EEChat *room = [[EEChat alloc] initWithModel:model];
        NSTextView *log = [room valueForKey:@"logView"];
        CHECK([log isKindOfClass:NSTextView.class] && ![room.window isVisible]);
        NSTextView *draft = [room valueForKey:@"draft"];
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
        [room begin:@"整理结论" inquiry:nil work:nil image:nil captured:NO source:@"org.example.Messenger"];
        CHECK(model.pending && [model.prompt containsString:@"确认底色"] && [model.prompt containsString:@"核对文案"]);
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
        auto peer = ^{
            NSString *q = @"他现在还有什么任务";
            [room begin:q inquiry:[EEInquiry parse:q] work:work image:header];
            CHECK(model.pending && [model.image isEqual:header]);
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
