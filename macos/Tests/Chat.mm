#import "../App/EEChat.h"
#import "../Model/EEModel.h"
#import "../App/EEWork.h"
#import "../App/EETasks.h"
#import <stdio.h>
#import <stdlib.h>

#define CHECK(...) do { if (!(__VA_ARGS__)) { \
    fprintf(stderr, "Chat check failed at line %d\n", __LINE__); exit(1); \
} } while (0)

@interface EEChat (OfflineChecks)
- (instancetype)initWithModel:(EEModel *)model;
- (void)begin:(NSString *)prompt inquiry:(EEInquiry *)query work:(EEWork *)work image:(NSData *)jpeg;
- (void)clear:(id)sender;
- (void)stop:(id)sender;
@end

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
        CHECK(!EEAttachWindow());
        EEChatModelFixture *model = [EEChatModelFixture new];
        EEChatTasksFixture *tasks = [EEChatTasksFixture new];
        EEChatWorkFixture *work = [EEChatWorkFixture new];
        work.tasks = tasks;
        EEChat *room = [[EEChat alloc] initWithModel:model];
        NSTextView *log = [room valueForKey:@"logView"];
        CHECK([log isKindOfClass:NSTextView.class] && ![room.window isVisible]);

        auto ordinary = ^(NSString *text) {
            [room begin:text inquiry:nil work:nil image:nil];
            CHECK(model.pending && !model.image && [model.prompt containsString:text]);
        };
        auto lookup = ^(NSString *text) {
            EEInquiry *query = [EEInquiry parse:text];
            CHECK(query);
            [room begin:text inquiry:query work:work image:nil];
        };
        ordinary(@"ordinary-first");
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
