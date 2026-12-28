#ifdef EE_MODEL_TESTS
#import "EEModel.h"
#import <stdio.h>
#import <stdlib.h>
#import <unistd.h>
#import <string.h>

#define CHECK(condition) do { if (!(condition)) { \
    fprintf(stderr, "EEModel assertion failed on line %d\n", __LINE__); exit(1); } } while (0)

// Invoked via the production socket/stdio transport. Never read a user's
// account, launch an installed CLI, or access Keychain or the network.
static NSDictionary *readRequest(NSString *method) {
    char line[8192];
    CHECK(fgets(line, sizeof(line), stdin));
    NSData *data = [NSData dataWithBytes:line length:strlen(line)];
    NSDictionary *frame = [NSJSONSerialization JSONObjectWithData:data options:0 error:nil];
    CHECK([frame[@"method"] isEqual:method]);
    return frame[@"params"];
}

static void sendJSON(NSDictionary *frame) {
    NSData *data = [NSJSONSerialization dataWithJSONObject:frame options:0 error:nil];
    CHECK(fwrite(data.bytes, 1, data.length, stdout) == data.length);
    fputc('\n', stdout);
    fflush(stdout);
}

static int fakeServer(void) {
    NSArray *args = NSProcessInfo.processInfo.arguments;
    CHECK([args containsObject:@"features.shell_tool=false"]);
    CHECK([args containsObject:@"features.hooks=false"]);
    CHECK([args containsObject:@"web_search=disabled"]);
    CHECK([args containsObject:@"project_doc_max_bytes=0"]);
    CHECK(![[args componentsJoinedByString:@" "] containsString:@"离线请求"]);
    CHECK([readRequest(@"initialize")[@"capabilities"][@"experimentalApi"] isEqual:@YES]);
    sendJSON(@{@"id":@1, @"result":@{}});
    readRequest(@"initialized");
    readRequest(@"account/read");
    sendJSON(@{@"id":@2, @"result":@{@"account":@{@"type":@"chatgpt"}}});
    readRequest(@"config/read");
    sendJSON(@{@"id":@3, @"result":@{@"config":@{@"web_search":@"disabled"}}});
    NSDictionary *options = readRequest(@"thread/start");
    CHECK([options[@"ephemeral"] isEqual:@YES] && [options[@"isolatedDynamicTools"] isEqual:@YES]);
    CHECK([options[@"dynamicTools"] isEqual:@[]] && [options[@"environments"] isEqual:@[]]);
    CHECK([options[@"sandbox"] isEqual:@"read-only"] && [options[@"approvalPolicy"] isEqual:@"never"]);
    CHECK(![options.description containsString:@"离线请求"]);
    CHECK([NSFileManager.defaultManager contentsOfDirectoryAtPath:@"." error:nil].count == 0);
    sendJSON(@{@"id":@4, @"result":@{@"modelProvider":@"openai", @"approvalPolicy":@"never",
        @"thread":@{@"id":@"a", @"ephemeral":@YES}, @"sandbox":@{@"type":@"readOnly"},
        @"isolatedDynamicTools":@YES, @"instructionSources":@[]}});
    NSDictionary *turn = readRequest(@"turn/start");
    CHECK([turn[@"threadId"] isEqual:@"a"] && [turn[@"input"] count] == 1);
    NSString *text = turn[@"input"][0][@"text"];
    BOOL retry = [text hasPrefix:@"请严格"];
    if (retry) text = [text substringFromIndex:[text rangeOfString:@"\n"].location+1];
    NSDictionary *req = [NSJSONSerialization JSONObjectWithData:[text dataUsingEncoding:NSUTF8StringEncoding] options:0 error:nil];
    CHECK(req.count == 2 && [req[@"application"] isEqual:@"模拟客户端"]);
    NSString *prompt = req[@"request"];
    CHECK([prompt hasPrefix:@"离线请求"]);
    sendJSON(@{@"id":@5, @"result":@{@"turn":@{@"id":@"b"}}});
    if ([prompt hasSuffix:@"挂起"]) {
        sleep(20); return 0;
    }
    if ([prompt hasSuffix:@"工具"]) {
        sendJSON(@{@"method":@"item/tool/call", @"id":@42, @"params":@{}});
        return 0;
    }
    NSString *answer = @"~~~json\n{\"choices\":[\" 甲 \",\"乙\",\"甲\",3,null,\"x\\ny\",\"丙\",\"丁\",\"戊\",\"己\"]}\n~~~";
    if ([prompt hasSuffix:@"修复"] && !retry) answer = @"[malformed";
    if ([prompt hasSuffix:@"失败"]) answer = @"{\"choices\":[\"a\\nb\"]}";
    sendJSON(@{@"method":@"item/completed", @"params":@{@"threadId":@"a", @"turnId":@"b",
        @"item":@{@"type":@"agentMessage", @"text":answer, @"phase":@"final_answer"}}});
    sendJSON(@{@"method":@"item/completed", @"params":@{@"threadId":@"a", @"turnId":@"b",
        @"item":@{@"type":@"agentMessage", @"text":@"[]", @"phase":@"commentary"}}});
    NSString *status = [prompt hasSuffix:@"截断"] ? @"failed" : @"completed";
    sendJSON(@{@"method":@"turn/completed", @"params":@{@"threadId":@"a",
        @"turn":@{@"id":@"b", @"status":status}}});
    return 0;
}

static void checkAnswer(EEModel *model, NSString *prompt, BOOL success) {
    __block BOOL complete = NO;
    [model answer:prompt application:@"模拟客户端" completion:^(NSArray<NSString *> *choices, NSString *message) {
        CHECK(NSThread.isMainThread && !complete);
        if (success) {
            NSArray *expected = @[@"甲",@"乙",@"丙",@"丁",@"戊",@"己"];
            CHECK([choices isEqual:expected] && !message.length);
        } else {
            CHECK(!choices.count && message.length);
        }
        complete = YES;
    }];
    NSDate *end = [NSDate dateWithTimeIntervalSinceNow:8];
    while (!complete && end.timeIntervalSinceNow > 0)
        [NSRunLoop.mainRunLoop runUntilDate:[NSDate dateWithTimeIntervalSinceNow:0.02]];
    CHECK(complete);
}

int main(int argc, char **argv) {
    @autoreleasepool {
        if (argc > 1 && strcmp(argv[1], "app-server") == 0) return fakeServer();
        EEModel *model = [EEModel new];
        for (NSString *endpoint in @[@"http://example.org/", @"https://a:b@example.org", @"https://example.org/?k=x"]) {
            NSError *error = nil;
            CHECK(![EEModel configureAPIEndpoint:endpoint model:@"test" key:@"unused" error:&error] && error);
        }
        checkAnswer(model, @"   ", NO);
        [model answer:@"离线请求挂起" application:@"模拟客户端"
            completion:^(NSArray *choices, NSString *message) { CHECK(NO); }];
        [NSRunLoop.mainRunLoop runUntilDate:[NSDate dateWithTimeIntervalSinceNow:0.15]];
        checkAnswer(model, @"离线请求\"中文\"", YES);
        checkAnswer(model, @"离线请求修复", YES);
        checkAnswer(model, @"离线请求失败", NO);
        checkAnswer(model, @"离线请求截断", NO);
        checkAnswer(model, @"离线请求工具", NO);
        puts("EEModel offline tests passed");
    }
    return 0;
}
#endif
