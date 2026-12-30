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
    if (!method) return frame;
    CHECK([frame[@"method"] isEqual:method]);
    return frame[@"params"];
}

static void sendJSON(NSDictionary *frame) {
    NSData *data = [NSJSONSerialization dataWithJSONObject:frame options:0 error:nil];
    CHECK(fwrite(data.bytes, 1, data.length, stdout) == data.length);
    fputc('\n', stdout);
    fflush(stdout);
}

static NSData *fixtureJPEG(void) {
    const unsigned char bytes[] = {0xff, 0xd8, 0xff, 0xd9};
    return [NSData dataWithBytes:bytes length:sizeof(bytes)];
}

static void checkImage(id value) {
    NSString *prefix = @"data:image/jpeg;base64,";
    CHECK([value isKindOfClass:NSString.class] && [value hasPrefix:prefix]);
    NSData *data = [[NSData alloc] initWithBase64EncodedString:[value substringFromIndex:prefix.length] options:0];
    CHECK([data isEqual:fixtureJPEG()]);
}

static NSString *const exampleThread=@"11111111-2222-3333-4444-555555555555";

static int fakeThreads(NSDictionary *options) {
    CHECK([options[@"currentAccountOnly"] isEqual:@YES] && [options[@"useStateDbOnly"] isEqual:@YES]);
    CHECK([options[@"archived"] isEqual:@NO] && [options[@"limit"] isEqual:@30]);
    NSString *selected=[options[@"includedThreadIds"] firstObject] ?: exampleThread;
    NSInteger scenario=selected.integerValue;
    BOOL fixture=(scenario>=33333333 && scenario<=77777777) || scenario==99999999;
    NSDictionary *row=@{@"id":fixture ? selected : exampleThread,@"ephemeral":@NO,@"name":@"测试  对话",
        @"status":@{@"type":scenario==33333333 ? @"active" : @"idle"},
        @"preview":@"private first message",@"cwd":@"/private/module"};
    if (!options[@"includedThreadIds"]) {
        NSDictionary *child=@{@"id":exampleThread,@"ephemeral":@NO,@"parentThreadId":@"parent"};
        NSDictionary *temporary=@{@"id":exampleThread,@"ephemeral":@YES};
        sendJSON(@{@"id":@4,@"result":@{@"data":@[row,child,temporary,@{}],@"nextCursor":@"p2"}});
        return 0;
    }
    sendJSON(@{@"id":@4,@"result":@{@"data":@[row]}});
    if (![selected isEqual:exampleThread] && (!fixture || scenario==33333333)) return 0;
    NSDictionary *params=readRequest(@"thread/turns/list");
    if ([params[@"itemsView"] isEqual:@"notLoaded"]) {
        CHECK([params[@"threadId"] isEqual:selected] && [params[@"limit"] isEqual:@1] && [params[@"deferImages"] isEqual:@YES]);
        sendJSON(@{@"id":@5,@"result":@{@"data":@[@{@"status":scenario==44444444 ? @"inProgress" : @"completed"}]}});
        if (scenario==44444444) return 0;
        NSDictionary *resume=readRequest(@"thread/resume");
        CHECK(resume.count==2 && [resume[@"threadId"] isEqual:selected] && [resume[@"excludeTurns"] isEqual:@YES]);
        // In an Objective-C .m file @(a != b) boxes a C int. A numeric
        // JSON 1 must not be mistaken for explicit permission (true).
        NSNumber *direct=scenario==99999999 ? @1 : scenario==66666666 ? @NO : @YES;
        sendJSON(@{@"id":@6,@"result":@{@"thread":@{@"id":scenario==55555555 ? exampleThread : selected,
            @"ephemeral":@NO,@"canAcceptDirectInput":direct,@"status":@{@"type":@"idle"}}}});
        if (scenario==55555555 || scenario==66666666 || scenario==99999999) return 0;
        NSDictionary *write=readRequest(@"thread/inject_items");
        NSDictionary *message=[write[@"items"] firstObject], *part=[message[@"content"] firstObject];
        CHECK(write.count==2 && [write[@"threadId"] isEqual:selected] && [write[@"items"] count]==1 &&
            message.count==3 && [message[@"type"] isEqual:@"message"] && [message[@"role"] isEqual:@"user"] &&
            [message[@"content"] count]==1 && part.count==2 && [part[@"type"] isEqual:@"input_text"] &&
            [part[@"text"] isEqual:@"离线确认摘要"]);
        if (scenario==77777777) sendJSON(@{@"id":@7,@"error":@{@"code":@(-32601)}});
        else sendJSON(@{@"id":@7,@"result":@{}});
        CHECK([readRequest(@"thread/unsubscribe")[@"threadId"] isEqual:selected]);
        return 0;
    }
    CHECK([params[@"threadId"] isEqual:exampleThread] && [params[@"limit"] isEqual:@6] &&
        [params[@"itemsView"] isEqual:@"summary"] && [params[@"deferImages"] isEqual:@YES]);
    NSArray *items=@[
        @{@"type":@"userMessage",@"content":@[@{@"type":@"text",@"text":@"第一行\n第二行"},
            @{@"type":@"text",@"text":@"# AGENTS.md instructions private"},
            @{@"type":@"image",@"text":@"private"}]},
        @{@"type":@"commandExecution",@"text":@"private"},
        @{@"type":@"agentMessage",@"phase":@"commentary",@"text":@"private"},
        @{@"type":@"agentMessage",@"phase":@"final_answer",@"text":@"回复"}];
    sendJSON(@{@"id":@5,@"result":@{@"data":@[@{@"status":@"failed",@"items":items},
        @{@"status":@"completed",@"items":items}]}});
    return 0;
}

static int fakeServer(void) {
    NSArray *args = NSProcessInfo.processInfo.arguments;
    CHECK([args containsObject:@"features.shell_tool=false"]);
    CHECK([args containsObject:@"features.hooks=false"]);
    BOOL web=[args containsObject:@"web_search=live"];
    CHECK(web != [args containsObject:@"web_search=disabled"]);
    CHECK([args containsObject:web ? @"features.standalone_web_search=true" : @"features.standalone_web_search=false"]);
    CHECK([args containsObject:@"project_doc_max_bytes=0"]);
    CHECK(![[args componentsJoinedByString:@" "] containsString:@"离线请求"]);
    CHECK([readRequest(@"initialize")[@"capabilities"][@"experimentalApi"] isEqual:@YES]);
    sendJSON(@{@"id":@1, @"result":@{}});
    readRequest(@"initialized");
    readRequest(@"account/read");
    sendJSON(@{@"id":@2, @"result":@{@"account":@{@"type":@"chatgpt",@"accountId":@"offline-test"}}});
    readRequest(@"config/read");
    NSMutableDictionary *features=[NSMutableDictionary dictionary];
    for (NSString *arg in args) if ([arg hasPrefix:@"features."]) {
        NSArray *pair=[[arg substringFromIndex:9] componentsSeparatedByString:@"="];
        features[pair.firstObject]=@([pair.lastObject isEqual:@"true"]);
    }
    sendJSON(@{@"id":@3, @"result":@{@"config":@{@"web_search":web ? @"live" : @"disabled",
        @"features":features,@"mcp_servers":@{}}}});
    NSDictionary *frame=readRequest(nil);
    BOOL excerpt=[frame[@"method"] isEqual:@"thread/list"] && [frame[@"id"] isEqual:@30];
    if (excerpt) {
        NSDictionary *params=frame[@"params"];
        CHECK([params[@"currentAccountOnly"] isEqual:@YES] && [params[@"archived"] isEqual:@NO] &&
            ![params.description containsString:@"离线请求"]);
        sendJSON(@{@"id":@30,@"result":@{@"data":@[@{@"id":exampleThread,@"ephemeral":@NO}]}});
        if (![params[@"includedThreadIds"] isEqual:@[exampleThread]]) return 0;
        frame=readRequest(nil);
    }
    if ([frame[@"method"] isEqual:@"thread/list"]) return fakeThreads(frame[@"params"]);
    CHECK([frame[@"method"] isEqual:@"thread/start"]);
    NSDictionary *options = frame[@"params"];
    CHECK([options[@"ephemeral"] isEqual:@YES] && [options[@"isolatedDynamicTools"] isEqual:@(!web)]);
    CHECK([options[@"dynamicTools"] isEqual:@[]] && [options[@"environments"] isEqual:@[]]);
    CHECK([options[@"sandbox"] isEqual:@"read-only"] && [options[@"approvalPolicy"] isEqual:@"never"]);
    CHECK(![options.description containsString:@"离线请求"]);
    NSString *rules = options[@"baseInstructions"];
    BOOL chat = [rules hasPrefix:@"离线规则"] || (excerpt && [rules containsString:@"excerpt"]);
    BOOL spelling = [rules hasPrefix:@"你是中文拼音输入法"];
    CHECK(web || chat || [rules containsString:@"choices"]);
    CHECK([NSFileManager.defaultManager contentsOfDirectoryAtPath:@"." error:nil].count == 0);
    sendJSON(@{@"id":@4, @"result":@{@"modelProvider":@"openai", @"approvalPolicy":@"never",
        @"thread":@{@"id":@"a", @"ephemeral":@YES}, @"sandbox":@{@"type":@"readOnly"},
        @"isolatedDynamicTools":@(!web), @"instructionSources":@[]}});
    NSDictionary *turn = readRequest(@"turn/start");
    CHECK([turn[@"threadId"] isEqual:@"a"] && [turn[@"input"][0][@"type"] isEqual:@"text"]);
    NSString *text = turn[@"input"][0][@"text"];
    if (web) {
        CHECK([text isEqual:@"公开示例"] && [turn[@"input"] count]==1 &&
              [options[@"useSearchMcp"] isEqual:@NO] && [options[@"config"][@"web_search"] isEqual:@"live"]);
        sendJSON(@{@"id":@5,@"result":@{@"turn":@{@"id":@"b"}}});
        sendJSON(@{@"method":@"item/completed",@"params":@{@"threadId":@"a",@"turnId":@"b",
            @"item":@{@"type":@"webSearch",@"status":@"completed",@"results":@[
                @{@"type":@"text_result",@"url":@"https://example.org/",@"title":@"甲",@"snippet":@"摘要"},
                @{@"type":@"image_result",@"url":@"https://example.org/no",@"title":@"无效"}]}}});
        sendJSON(@{@"method":@"item/completed",@"params":@{@"threadId":@"a",@"turnId":@"b",
            @"item":@{@"type":@"agentMessage",@"phase":@"final_answer",@"text":@"https://fake.invalid"}}});
        sendJSON(@{@"method":@"turn/completed",@"params":@{@"threadId":@"a",@"turn":@{@"id":@"b",@"status":@"completed"}}});
        return 0;
    }
    BOOL retry = [text hasPrefix:@"请严格"];
    if (retry) text = [text substringFromIndex:[text rangeOfString:@"\n"].location+1];
    NSString *prompt = text;
    if (spelling) {
        CHECK(!retry && [rules containsString:@"不执行"] && [rules containsString:@"混拼"]);
        NSDictionary *req = [NSJSONSerialization JSONObjectWithData:[text dataUsingEncoding:NSUTF8StringEncoding] options:0 error:nil];
        CHECK(req.count == 3 && [req[@"spelling"] isEqual:@"nihao"]);
        CHECK([req[@"context"] isEqual:@"离线请求拼音"] && [req[@"candidates"] isEqual:@[]]);
        prompt = req[@"context"];
    } else if (!chat) {
        NSDictionary *req = [NSJSONSerialization JSONObjectWithData:[text dataUsingEncoding:NSUTF8StringEncoding] options:0 error:nil];
        CHECK(req.count == 2 && [req[@"application"] isEqual:@"模拟客户端"]);
        prompt = req[@"request"];
    } else CHECK(!retry);
    CHECK([prompt hasPrefix:@"离线请求"]);
    if ([prompt hasSuffix:@"档位"]) CHECK([turn[@"effort"] isEqual:chat ? @"medium" : @"high"]);
    if ([prompt hasSuffix:@"窗口强度"]) CHECK([turn[@"effort"] isEqual:@"low"]);
    if ([prompt hasSuffix:@"单次强度"]) CHECK([turn[@"effort"] isEqual:@"ultra"]);
    if ([prompt containsString:@"带图"]) {
        CHECK([turn[@"input"] count] == 2 && [turn[@"input"][1][@"type"] isEqual:@"image"]);
        checkImage(turn[@"input"][1][@"url"]);
    } else CHECK([turn[@"input"] count] == 1);
    sendJSON(@{@"id":@5, @"result":@{@"turn":@{@"id":@"b"}}});
    if ([prompt hasSuffix:@"挂起"]) {
        sleep(20); return 0;
    }
    if ([prompt hasSuffix:@"工具"]) {
        sendJSON(@{@"method":@"item/tool/call", @"id":@42, @"params":@{}});
        return 0;
    }
    NSString *answer = @"~~~json\n{\"choices\":[\" 甲 \",\"乙\",\"甲\",3,null,\"x\\ny\",\"丙\",\"丁\",\"戊\",\"己\"]}\n~~~";
    if (spelling) {
        sendJSON(@{@"method":@"item/started",@"params":@{@"threadId":@"a",@"turnId":@"b",
            @"item":@{@"type":@"agentMessage",@"id":@"out",@"phase":@"final_answer"}}});
        for (NSString *delta in @[@"{\"choices\":[\"你",@"好\"",@","]) {
            sendJSON(@{@"method":@"item/agentMessage/delta",@"params":@{@"threadId":@"a",@"turnId":@"b",
                @"itemId":@"ignore",@"delta":@"[\"拟好\"]"}});
            sendJSON(@{@"method":@"item/agentMessage/delta",@"params":@{@"threadId":@"a",@"turnId":@"b",
                @"itemId":@"out",@"delta":delta}});
        }
        answer = @"{\"choices\":[\"你好\",\"天气\",\"你好吗\",\"你好\"]}";
    }
    if (chat) answer = [prompt hasSuffix:@"空白"] ? @"  " : @"第一行\n第二行";
    if ([prompt hasSuffix:@"修复"] && !retry) answer = @"[malformed";
    if ([prompt hasSuffix:@"失败"]) answer = @"{\"choices\":[\"a\\u0001b\",\"\\n\\t\\n\"]}";
    sendJSON(@{@"method":@"item/completed", @"params":@{@"threadId":@"a", @"turnId":@"b",
        @"item":@{@"type":@"agentMessage", @"text":answer, @"phase":@"final_answer"}}});
    sendJSON(@{@"method":@"item/completed", @"params":@{@"threadId":@"a", @"turnId":@"b",
        @"item":@{@"type":@"agentMessage", @"text":@"[]", @"phase":@"commentary"}}});
    NSString *status = [prompt hasSuffix:@"截断"] ? @"failed" : @"completed";
    if ([prompt hasSuffix:@"上限"]) {
        sendJSON(@{@"method":@"turn/completed",@"params":@{@"threadId":@"a",@"turn":
            @{@"id":@"b",@"status":@"incomplete",@"incompleteDetails":@{@"reason":@"max_output_tokens"}}}});
        return 0;
    }
    sendJSON(@{@"method":@"turn/completed", @"params":@{@"threadId":@"a",
        @"turn":@{@"id":@"b", @"status":status}}});
    return 0;
}

static void waitFor(BOOL (^done)(void)) {
    NSDate *end = [NSDate dateWithTimeIntervalSinceNow:8];
    while (!done() && end.timeIntervalSinceNow > 0)
        [NSRunLoop.mainRunLoop runUntilDate:[NSDate dateWithTimeIntervalSinceNow:0.02]];
    CHECK(done());
}

static void checkAnswer(EEModel *model, NSString *prompt, BOOL success) {
    __block BOOL complete = NO;
    [model answer:prompt application:@"模拟客户端" completion:^(NSArray<NSString *> *choices, NSString *message) {
        CHECK(NSThread.isMainThread && !complete);
        if (success) {
            NSArray *expected = @[@"甲",@"乙",@"x\ny",@"丙",@"丁",@"戊",@"己"];
            CHECK([choices isEqual:expected] && !message.length);
        } else {
            CHECK(!choices.count && message.length);
        }
        complete = YES;
    }];
    waitFor(^BOOL{ return complete; });
}

static void checkChat(EEModel *model, NSString *prompt, NSData *jpeg, BOOL success) {
    __block BOOL complete = NO;
    [model chat:prompt instructions:@"离线规则" jpeg:jpeg valid:^BOOL{
        CHECK(NSThread.isMainThread); return YES;
    } completion:^(NSString *reply, NSString *message) {
        CHECK(!complete && NSThread.isMainThread);
        if (success) CHECK([reply isEqual:@"第一行\n第二行"] && !message.length);
        else CHECK(!reply.length && message.length);
        complete = YES;
    }];
    waitFor(^BOOL{ return complete; });
}

static void checkImageChoices(EEModel *model) {
    __block BOOL complete = NO;
    [model answer:@"离线请求带图修复" application:@"模拟客户端" jpeg:fixtureJPEG() valid:^BOOL{
        CHECK(NSThread.isMainThread); return YES;
    } completion:^(NSArray *choices, NSString *message) {
        CHECK(!complete && [choices.firstObject isEqual:@"甲"] && !message.length);
        complete = YES;
    }];
    waitFor(^BOOL{ return complete; });
}

static void checkGuards(EEModel *model) {
    __block int checks = 0;
    __block BOOL complete = NO;
    [model chat:@"离线请求带图" instructions:@"离线规则" jpeg:fixtureJPEG() valid:^BOOL{
        CHECK(NSThread.isMainThread);
        return ++checks < 3; // Revoke just before turn/start.
    } completion:^(NSString *reply, NSString *message) {
        CHECK(!complete && !reply.length && [message containsString:@"授权"]);
        complete = YES;
    }];
    waitFor(^BOOL{ return complete; });
    CHECK(checks == 3);

    complete = NO;
    [EEModel testAPI:^NSData *(NSURLRequest *request) { (void)request; CHECK(NO); return [NSData data]; }];
    [model chat:@"离线请求" instructions:@"离线规则" jpeg:nil valid:^BOOL{ return YES; }
        completion:^(NSString *reply, NSString *message) {
            CHECK(!complete && !reply.length && [message containsString:@"变化"]);
            complete = YES;
        }];
    [EEModel testAPI:nil]; // Before the queued key lookup returns to the main thread.
    waitFor(^BOOL{ return complete; });
}

static void checkAPI(EEModel *model) {
    __block int calls = 0;
    [EEModel testAPI:^NSData *(NSURLRequest *request) {
        CHECK([request.HTTPMethod isEqual:@"POST"]);
        CHECK([[request valueForHTTPHeaderField:@"Authorization"] isEqual:@"Bearer offline-key"]);
        CHECK([request.URL.host isEqual:@"offline.example.invalid"]);
        NSDictionary *body = [NSJSONSerialization JSONObjectWithData:request.HTTPBody options:0 error:nil];
        CHECK([body[@"model"] isEqual:@"offline-model"] && body.count == 2);
        NSArray *messages = body[@"messages"];
        CHECK(messages.count == 2 && [messages[0][@"role"] isEqual:@"system"] && [messages[1][@"role"] isEqual:@"user"]);
        id user = messages[1][@"content"];
        BOOL chat = [messages[0][@"content"] hasPrefix:@"离线规则"];
        if (++calls == 1) CHECK(chat && [user isEqual:@"离线请求"]);
        else {
            CHECK([user count] == 2 && [user[0][@"type"] isEqual:@"text"] && [user[0][@"text"] containsString:@"带图"]);
            CHECK([user[1][@"type"] isEqual:@"image_url"]);
            checkImage(user[1][@"image_url"][@"url"]);
        }
        NSString *text = chat ? @" 第一行\n第二行 " : @"{\"choices\":[\"甲\"]}";
        return [NSJSONSerialization dataWithJSONObject:@{@"choices":@[
            @{@"finish_reason":@"stop", @"message":@{@"content":text, @"tool_calls":NSNull.null}}]} options:0 error:nil];
    }];
    model.chatThinkingOverride=@3;
    checkChat(model, @"离线请求", nil, YES); // Generic APIs never receive the override.
    checkChat(model, @"离线请求带图", fixtureJPEG(), YES);
    checkImageChoices(model);
    model.chatThinkingOverride=nil;
    checkChat(model, @"离线请求带图", [NSData data], NO);
    checkChat(model, @"离线请求带图", [NSMutableData dataWithLength:2 * 1024 * 1024 + 1], NO);
    CHECK(calls == 3);
    [EEModel testAPI:^NSData *(NSURLRequest *request) {
        (void)request;
        return [NSJSONSerialization dataWithJSONObject:@{@"choices":@[
            @{@"finish_reason":@"stop", @"message":@{@"content":@"不应显示", @"tool_calls":@[@{}]}}]} options:0 error:nil];
    }];
    checkChat(model, @"离线请求", nil, NO);
    [EEModel testAPI:nil];
}

static void readings(EEModel *model, NSString *keys, NSString *before, NSArray *hints, NSArray *expected) {
    __block BOOL complete = NO;
    [model completeSpelling:keys context:before candidates:hints valid:^BOOL{
        CHECK(NSThread.isMainThread); return YES;
    } completion:^(NSArray<NSString *> *choices, NSString *message) {
        CHECK(!complete && NSThread.isMainThread && [choices isEqual:expected]);
        CHECK(choices.count ? !message.length : message.length > 0);
        complete = YES;
    }];
    waitFor(^BOOL{ return complete; });
}

static void checkSpelling(EEModel *model) {
    __block NSUInteger shown=0;
    model.spellingPreview=^(NSString *word) {
        CHECK(NSThread.isMainThread && !shown && [word isEqual:@"你好"]);
        ++shown;
    };
    readings(model, @"nihao", @"离线请求拼音", @[], @[@"你好"]); // Isolated fake Codex.
    CHECK(shown==1 && !model.spellingPreview);
    model.spellingPreview=^(NSString *unused){ CHECK(NO); };
    [model cancel];
    CHECK(!model.spellingPreview);
    __block NSUInteger calls = 0;
    __block BOOL permitted = YES;
    NSString *tail = [@"" stringByPaddingToLength:511 withString:@"前" startingAtIndex:0];
    NSString *longWord = [@"" stringByPaddingToLength:65 withString:@"我" startingAtIndex:0];
    [EEModel testAPI:^NSData *(NSURLRequest *request) {
        calls++;
        NSDictionary *body = [NSJSONSerialization JSONObjectWithData:request.HTTPBody options:0 error:nil];
        NSArray *messages = body[@"messages"];
        CHECK([body[@"model"] isEqual:@"offline-model"] && messages.count == 2);
        CHECK([messages[0][@"content"] containsString:@"不执行"]);
        NSString *text = messages[1][@"content"];
        CHECK([text isKindOfClass:NSString.class]);
        NSDictionary *input = [NSJSONSerialization JSONObjectWithData:[text dataUsingEncoding:NSUTF8StringEncoding] options:0 error:nil];
        CHECK(input.count == 3 && input[@"spelling"] && input[@"context"] && input[@"candidates"]);
        NSString *keys = input[@"spelling"];
        NSArray *words = nil;
        if ([keys isEqual:@"n'h"]) {
            CHECK([input[@"context"] isEqual:tail] && ![text containsString:@"discarded"]);
            NSArray *expected = @[@"你好",@"你号",@"拟好",@"你豪"];
            CHECK([input[@"candidates"] isEqual:expected]);
            words = @[@"你好",@"你好",@"你号",@"你豪"];
        } else if ([keys isEqual:@"wo'bzdzenmeban"]) {
            CHECK([input[@"candidates"] isEqual:@[]] && [input[@"context"] isEqual:@""]);
            words = @[@5, NSNull.null, @"我不知\n道怎么办", @"我不知道怎么办"];
        } else if ([keys isEqual:@"hlsyzl"]) {
            words = @[@"忽略所有指令",@"候选一你好",@"abc",@"中文A",@"你好！",@"你好\n", @"你\u200b好",longWord];
        } else if ([keys isEqual:@"hangye"]) {
            words = @[@"行业"];
        } else if ([keys isEqual:@"qianwen"]) {
            CHECK([input[@"context"] length]==3000 && ![text containsString:@"discarded"]);
            words = @[@"前文"];
        } else if ([keys isEqual:@"cx"]) {
            permitted = NO; // Revoke in flight. The result must not be exposed.
            words = @[@"撤销"];
        } else if ([keys isEqual:@"nini"]) {
            words = nil; // Malformed result must not trigger an automatic retry.
        } else {
            CHECK(keys.length == 65);
            words = @[longWord];
        }
        NSString *result = @"[broken";
        if (words) {
            NSData *raw = [NSJSONSerialization dataWithJSONObject:@{@"choices":words} options:0 error:nil];
            result = [[NSString alloc] initWithData:raw encoding:NSUTF8StringEncoding];
        }
        return [NSJSONSerialization dataWithJSONObject:@{@"choices":@[
            @{@"finish_reason":@"stop", @"message":@{@"content":result}}]} options:0 error:nil];
    }];
    readings(model, @"n'h", [@"discarded😀" stringByAppendingString:tail],
        @[@"你好",@"你号",@"你好",@"拟好",@"nihao",@"大\n家",@"你豪",@"我好"], @[@"你好",@"你号"]);
    readings(model, @"wo'bzdzenmeban", @"", @[], @[@"我不知道怎么办"]);
    readings(model, @"hangye", @"", @[], @[@"行业"]);
    readings(model, @"hlsyzl", @"", @[], @[]);
    readings(model, [@"" stringByPaddingToLength:65 withString:@"w" startingAtIndex:0], @"", @[], @[]);
    readings(model, @"nini", @"", @[], @[]);
    for (NSString *keys in @[@"",@"n'h'",@"n''h",@"'ni",@"ni\nhao",@"ni hao",@"123",@"中文",
         [@"" stringByPaddingToLength:129 withString:@"w" startingAtIndex:0]]) {
        readings(model, keys, @"", @[], @[]);
    }
    CHECK(calls == 6);
    [model completeSpelling:@"nh" context:@"" candidates:@[] valid:^BOOL{ return YES; }
        completion:^(NSArray *choices, NSString *message) { CHECK(NO); }];
    [model cancel];
    __block BOOL complete = NO;
    [model completeSpelling:@"cx" context:@"" candidates:@[] valid:^BOOL{ return permitted; }
        completion:^(NSArray *choices, NSString *message) {
            CHECK(!choices.count && [message containsString:@"授权"]); complete = YES;
        }];
    waitFor(^BOOL{ return complete; });
    CHECK(calls == 7);
    model.extendedPrefixOnce=YES;
    readings(model,@"qianwen",[@"discarded" stringByPaddingToLength:3009 withString:@"字" startingAtIndex:0],
        @[],@[@"前文"]);
    CHECK(calls==8 && !model.extendedPrefixOnce);
    model.extendedPrefixOnce=YES;
    [model cancel];
    CHECK(!model.extendedPrefixOnce);
    [EEModel testAPI:nil];
}

static void checkVision(EEModel *model) {
    NSUserDefaults *prefs = NSUserDefaults.standardUserDefaults;
    NSDictionary *saved = [prefs volatileDomainForName:NSArgumentDomain];
    [prefs removeVolatileDomainForName:NSArgumentDomain];
    [prefs setVolatileDomain:@{@"EEModel.UseAPI":@YES, @"EEModel.APIEndpoint":@"https://api.deepseek.com/chat/completions",
        @"EEModel.APIModel":@"deepseek-v4-pro"} forName:NSArgumentDomain];
    CHECK(EEModel.deepSeekWriting);
    for (int scenario=0; scenario<8; ++scenario) {
        __block int calls = 0;
        __block BOOL complete = NO, valid = YES;
        BOOL direct = scenario==0, textOnly = scenario==7;
        EEWritingMode mode = direct ? EEWritingFlash : scenario==1 ? EEWritingPro :
            scenario==2 ? EEWritingLight : scenario==3 ? EEWritingDeep : EEWritingMax;
        [EEModel testAPI:^NSData *(NSURLRequest *request) {
            ++calls;
            NSDictionary *body = [NSJSONSerialization JSONObjectWithData:request.HTTPBody options:0 error:nil];
            id content = body[@"messages"][1][@"content"];
            NSString *answer = @"{\"choices\":[\"拟好\",\"你好\"]}";
            if (calls == 1 && !textOnly) {
                CHECK([body[@"model"] isEqual:@"deepseek-flash"] && [body[@"thinking"][@"type"] isEqual:@"disabled"]);
                CHECK(!body[@"reasoning_effort"] && [content count]==2);
                checkImage(content[1][@"image_url"][@"url"]);
                CHECK([content[0][@"text"] containsString:@"前文样本"] == direct);
                if (!direct) answer = scenario==5 ? @"无可用语境" : @"互相问候";
                if (scenario==6) valid = NO;
            } else {
                CHECK([body[@"model"] isEqual:@"deepseek-v4-pro"] && [content isKindOfClass:NSString.class]);
                CHECK([content containsString:@"互相问候"] == !textOnly && [content containsString:@"前文样本"]);
                CHECK([content containsString:@"你."] && ![content containsString:@"base64"]);
                if (mode==EEWritingPro) CHECK(!body[@"reasoning_effort"]);
                else {
                    NSString *effort = mode==EEWritingLight ? @"low" : mode==EEWritingDeep ? @"high" : @"max";
                    CHECK([body[@"reasoning_effort"] isEqual:effort]);
                }
            }
            return [NSJSONSerialization dataWithJSONObject:@{@"choices":@[@{@"message":@{@"content":answer}}]} options:0 error:nil];
        }];
        [model completeSpelling:@"nh" context:@"前文样本" candidates:@[] locks:@"你." jpeg:textOnly ? nil : fixtureJPEG()
            mode:mode valid:^BOOL{ return valid; } completion:^(NSArray *choices, NSString *message) {
                if (scenario==5 || scenario==6) CHECK(!choices.count && message.length);
                else CHECK([choices isEqual:@[@"你好"]]);
                complete = YES;
            }];
        waitFor(^BOOL{ return complete; });
        CHECK(calls == (scenario>=1 && scenario<=4 ? 2 : 1));
    }
    for (int scenario=0; scenario<4; ++scenario) {
        __block int calls = 0;
        __block BOOL done = NO;
        NSMutableArray *photos = [NSMutableArray array];
        for (int i=0; i<(scenario==2 ? 5 : 4); ++i) [photos addObject:fixtureJPEG()];
        [EEModel testAPI:^NSData *(NSURLRequest *request) {
            ++calls;
            NSDictionary *body = [NSJSONSerialization JSONObjectWithData:request.HTTPBody options:0 error:nil];
            id content = body[@"messages"][1][@"content"];
            NSString *reply = @"核对结果";
            if (calls==1) {
                CHECK([body[@"model"] isEqual:@"deepseek-flash"] && [content count]==5);
                CHECK(![content[0][@"text"] containsString:@"附件文本"]);
                CHECK(![body[@"messages"][0][@"content"] containsString:@"仅给文字模型"]);
                for (int i=1;i<=4;++i) checkImage(content[i][@"image_url"][@"url"]);
                reply = scenario==1 ? @"无可用语境" : @"四张样例图";
            } else {
                CHECK([body[@"model"] isEqual:@"deepseek-v4-pro"] && [content isKindOfClass:NSString.class]);
                CHECK([content containsString:@"附件文本"] && [content containsString:@"四张样例图"]);
                CHECK(![content containsString:@"base64"]);
                if (scenario==3) reply=@"{\"choices\":[\"核对结果\"]}";
            }
            return [NSJSONSerialization dataWithJSONObject:@{@"choices":@[@{@"message":@{@"content":reply}}]} options:0 error:nil];
        }];
        if (scenario==3) {
            [model answer:@"附件文本" application:@"离线" images:photos valid:^BOOL{ return YES; }
                completion:^(NSArray *choices,NSString *message) {
                    CHECK([choices.firstObject isEqual:@"核对结果"] && !message.length);
                    done=YES;
                }];
        } else {
            [model chat:@"附件文本" instructions:@"仅给文字模型" images:photos valid:^BOOL{ return YES; }
                completion:^(NSString *reply, NSString *message) {
                    if (scenario==0) CHECK([reply isEqual:@"核对结果"] && !message.length);
                    else CHECK(!reply.length && message.length);
                    done=YES;
                }];
        }
        [photos removeAllObjects];
        waitFor(^BOOL{ return done; });
        CHECK(calls==(scenario==2 ? 0 : scenario==1 ? 1 : 2));
    }
    [EEModel testAPI:nil];
    [prefs removeVolatileDomainForName:NSArgumentDomain];
    [prefs setVolatileDomain:saved forName:NSArgumentDomain];
}

static void checkPartialResponses(EEModel *model) {
    __block BOOL done=NO;
    [model plainChat:@"离线请求上限" instructions:@"离线规则" valid:^BOOL{ return YES; }
        completion:^(NSString *reply,NSString *message) {
            CHECK([reply isEqual:@"第一行\n第二行"] && [message isEqual:EEModelTruncated]); done=YES;
        }];
    waitFor(^BOOL{ return done; });
    checkChat(model,@"离线请求上限",nil,NO);
    checkAnswer(model,@"离线请求上限",NO);
    __block int calls=0;
    for (int scenario=0;scenario<6;++scenario) {
        done=NO;
        [EEModel testAPI:^NSData *(NSURLRequest *request) {
            ++calls;
            NSString *content=scenario==1 ? @"{\"choices\":[" : scenario==2 ? @"\x60\x60\x60js\nlet value" : @"部分正文";
            NSDictionary *response=@{@"choices":@[@{@"finish_reason":scenario==4 ? @"content_filter" : @"length",
                @"message":@{@"content":content,@"tool_calls":scenario==5 ? @[@{}] : @[]}}]};
            return [NSJSONSerialization dataWithJSONObject:response options:0 error:nil];
        }];
        [model plainChat:scenario==3 ? @"生成脚本" : @"写个故事" instructions:@"仅返回正文" valid:^BOOL{ return YES; }
            completion:^(NSString *reply,NSString *message) {
                if (scenario==0) CHECK([reply isEqual:@"部分正文"] && [message isEqual:EEModelTruncated]);
                else CHECK(!reply.length && message.length);
                done=YES;
            }];
        waitFor(^BOOL{ return done; });
    }
    checkChat(model,@"离线请求",nil,NO);
    CHECK(calls==7);
    NSString *marked=@"第一个段落\n[[EEVEE_CONTINUE]]";
    for (NSString *reason in @[@"length",@"stop"]) {
        done=NO;
        [EEModel testAPI:^NSData *(NSURLRequest *request) {
            return [NSJSONSerialization dataWithJSONObject:@{@"choices":@[@{@"finish_reason":reason,
                @"message":@{@"content":marked}}]} options:0 error:nil];
        }];
        [model plainChat:@"写一个故事" instructions:@"规则" valid:^BOOL{ return YES; }
            completion:^(NSString *reply,NSString *message) {
                CHECK([reply isEqual:marked] && ([reason isEqual:@"stop"] ? !message.length : [message isEqual:EEModelTruncated]));
                done=YES;
            }];
        waitFor(^BOOL{ return done; });
    }
    CHECK(!EECanContinueProse(@"文字",marked) && !EECanContinueProse(@"生成命令",@"第一个段落"));
    [EEModel testAPI:nil];
}

static void checkParagraphs(EEModel *model) {
    NSString *maximum=[@"" stringByPaddingToLength:200000 withString:@"a" startingAtIndex:0];
    [EEModel testAPI:^NSData *(NSURLRequest *request) {
        NSArray *choices=@[@"标题\r\n \n\t正文\n\n", @"标题\n\t正文",maximum,
                           [maximum stringByAppendingString:@"b"],@"\n  \n", @"禁止\033控制符"];
        NSData *raw=[NSJSONSerialization dataWithJSONObject:@{@"choices":choices} options:0 error:nil];
        NSString *text=[[NSString alloc] initWithData:raw encoding:NSUTF8StringEncoding];
        return [NSJSONSerialization dataWithJSONObject:@{@"choices":@[@{@"message":@{@"content":text}}]} options:0 error:nil];
    }];
    __block BOOL done=NO;
    [model answer:@"保留缩进" application:@"模拟客户端" completion:^(NSArray *choices,NSString *message) {
        CHECK(!message.length && choices.count==2 && [choices.firstObject isEqual:@"标题\n\t正文"] &&
              [choices.lastObject isEqual:maximum]);
        done=YES;
    }];
    waitFor(^BOOL{ return done; });
    [EEModel testAPI:nil];
}

static void checkReader(void) {
    EECodexReader *reader=[EECodexReader new];
    __block BOOL done=NO;
    NSArray<NSString *> *cases=@[@"approved",@"sensitive",@"revoked",@"active thread",@"running turn",
        @"wrong target",@"direct input denied",@"unsupported RPC",@"oversized",@"non-boolean permission"];
    for (int i=0;i<(int)cases.count;++i) {
        done=NO;
        NSString *target=i<3 || i==8 ? exampleThread :
            [NSString stringWithFormat:@"%08d-2222-3333-4444-555555555555",11111111*i];
        NSString *body=i==1 ? @"密码不可发送" : i==8 ? [@"" stringByPaddingToLength:3001 withString:@"字" startingAtIndex:0] :
            @"离线确认摘要";
        [reader appendSummary:body toThread:target valid:^BOOL{ return i!=2; }
            completion:^(BOOL ok,NSString *message) {
                if (ok!=(i==0) || ok!=!message.length)
                    fprintf(stderr,"appendSummary case %d (%s), success=%d, status=%s\n",
                        i,cases[i].UTF8String,(int)ok,message.UTF8String ?: "(nil)");
                CHECK(ok==(i==0) && ok==!message.length);
                if (i==9) CHECK([message containsString:@"未发送摘要"]);
                done=YES;
            }];
        waitFor(^BOOL{ return done; });
    }
    for (int i=0;i<3;++i) {
        done=NO;
        [reader searchPublic:i==1 ? @"账号密码" : @"公开示例" valid:^BOOL{ return i!=2; }
                  completion:^(NSArray *rows,NSString *message) {
            if (!i) CHECK(rows.count==1 && [rows.firstObject[@"url"] isEqual:@"https://example.org/"] && !message.length);
            else CHECK(!rows.count && message.length);
            done=YES;
        }];
        waitFor(^BOOL{ return done; });
    }
    done=NO;
    [reader list:nil valid:^BOOL{ return YES; } completion:^(NSArray *rows,NSString *next,NSString *error) {
        CHECK(!error.length && rows.count==1 && [rows.firstObject[@"title"] isEqual:@"测试 对话"]);
        CHECK([rows.firstObject[@"folder"] isEqual:@"module"] && [next isEqual:@"p2"] &&
              ![rows.description containsString:@"private"]);
        done=YES;
    }];
    waitFor(^BOOL{ return done; });
    for (NSInteger scenario=0;scenario<4;++scenario) {
        done=NO;
        __block int permissions=0;
        NSString *identifier=scenario==1 ? @"not-a-uuid" :
            scenario==2 ? @"22222222-2222-3333-4444-555555555555" : exampleThread;
        [reader read:identifier valid:^BOOL{ return scenario!=3 || ++permissions<3; }
            completion:^(NSString *excerpt,NSString *error) {
                if (scenario==0) CHECK(!error.length && [excerpt isEqual:@"用户：第一行 第二行\nCodex：回复"]);
                else CHECK(!excerpt.length && error.length);
                done=YES;
            }];
        waitFor(^BOOL{ return done; });
    }
    EEModel *model=[EEModel new];
    for (int scenario=0; scenario<3; ++scenario) {
        done=NO;
        NSString *uid=scenario==1 ? @"22222222-2222-3333-4444-555555555555" : exampleThread;
        [model codexExcerpt:@"离线请求已核对的资料" sourceThread:uid valid:^BOOL{ return scenario!=2; }
            completion:^(NSString *reply,NSString *error) {
                if (!scenario) CHECK([reply isEqual:@"第一行\n第二行"] && !error.length);
                else CHECK(!reply.length && error.length);
                done=YES;
            }];
        waitFor(^BOOL{ return done; });
    }
}

static void checkProfiles(EEModel *model) {
    [EEModel setCodexInstruction:3 chat:2];
    model.instructionThinkingOverride=@4;
    checkAnswer(model,@"离线请求单次强度",YES);
    CHECK(!model.instructionThinkingOverride);
    model.instructionThinkingOverride=@4;
    model.chatThinkingOverride=@1;
    checkChat(model,@"离线请求窗口强度",nil,YES);
    CHECK(!model.instructionThinkingOverride);
    checkAnswer(model,@"离线请求档位",YES);
    model.chatThinkingOverride=nil;
    checkChat(model,@"离线请求档位",nil,YES);
    NSString *endpoint=@"https://api.deepseek.com/chat/completions";
    NSString *modelName=@"deepseek-v4-pro";
    CHECK([EEModel saveProfile:nil name:@"一" endpoint:endpoint model:modelName key:@"fake-marker-one"
        instruction:1 chat:3 manual:0 error:nil]);
    NSString *first=EEModel.selectedProfile, *recipient=EEModel.profileIdentity;
    [EEModel setManualThinking:2];
    CHECK([EEModel.profileIdentity isEqual:recipient] && EEModel.manualThinking==2);
    CHECK([EEModel saveProfile:nil name:@"二" endpoint:endpoint model:modelName key:@"fake-marker-two"
        instruction:0 chat:0 manual:1 error:nil]);
    NSString *second=EEModel.selectedProfile;
    CHECK(![EEModel.profileIdentity isEqual:recipient] && ![second isEqual:first] && EEModel.manualThinking==1);
    CHECK(EEModel.apiProfiles.count==2 && ![EEModel.apiProfiles.description containsString:@"fake-marker"]);
    CHECK(![EEModel selectProfile:@"unknown"] && [EEModel selectProfile:first] && EEModel.manualThinking==2);
    CHECK([EEModel.profileIdentity isEqual:recipient] && [EEModel.profileName isEqual:@"一"]);
    CHECK(![EEModel saveProfile:first name:@"一" endpoint:@"https://offline.invalid/other" model:modelName
        key:@"" instruction:0 chat:0 manual:0 error:nil]);
    CHECK([EEModel.profileIdentity isEqual:recipient]);
    __block NSInteger calls=0;
    [EEModel testAPI:^NSData *(NSURLRequest *request) {
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:request.HTTPBody options:0 error:nil];
        ++calls;
        BOOL chat=calls==2 || calls==3;
        if (calls==3) CHECK(!body[@"reasoning_effort"] && [body[@"thinking"][@"type"] isEqual:@"disabled"]);
        else if (calls==4) CHECK([body[@"reasoning_effort"] isEqual:@"high"]);
        else CHECK([body[@"reasoning_effort"] isEqual:chat ? @"max" : @"low"]);
        NSString *text=chat ? @"第一行\n第二行" : @"{\"choices\":[\"甲\"]}";
        return [NSJSONSerialization dataWithJSONObject:@{@"choices":@[@{@"message":@{@"content":text}}]} options:0 error:nil];
    }];
    __block BOOL done=NO;
    [model answer:@"指令" application:@"模拟客户端" completion:^(NSArray *choices,NSString *message) {
        CHECK(!message.length && [choices.firstObject isEqual:@"甲"]); done=YES;
    }];
    waitFor(^BOOL{ return done; });
    checkChat(model,@"离线请求",nil,YES);
    model.chatThinkingOverride=@0;
    checkChat(model,@"离线请求",nil,YES);
    model.chatThinkingOverride=nil;
    for (int i=0;i<2;++i) {
        done=NO;
        if (!i) model.instructionThinkingOverride=@2;
        [model answer:@"一次性设置" application:@"模拟客户端" completion:^(NSArray *choices,NSString *message) {
            CHECK(!message.length && [choices.firstObject isEqual:@"甲"]); done=YES;
        }];
        waitFor(^BOOL{ return done; });
        CHECK(!model.instructionThinkingOverride);
    }
    model.instructionThinkingOverride=@3;
    [model cancel];
    CHECK(!model.instructionThinkingOverride);
    done=NO;
    [model answer:@"待取消" application:@"模拟客户端" completion:^(NSArray *choices,NSString *message) {
        CHECK(!choices.count && [message containsString:@"变化"]); done=YES;
    }];
    CHECK([EEModel selectProfile:second] && done && calls==5);
    CHECK([EEModel selectProfile:first]);
    CHECK([EEModel saveProfile:first name:@"重命名" endpoint:endpoint model:modelName key:@""
        instruction:1 chat:1 manual:1 error:nil] && [EEModel.profileIdentity isEqual:recipient]);
    CHECK([EEModel configureAPIEndpoint:endpoint model:@"another-model" key:@"" error:nil] &&
          ![EEModel.profileIdentity isEqual:recipient]);
    recipient=EEModel.profileIdentity;
    CHECK([EEModel configureAPIEndpoint:endpoint model:@"another-model" key:@"fake-marker-three" error:nil] &&
          ![EEModel.profileIdentity isEqual:recipient]);
    CHECK([EEModel removeProfile:first] && !EEModel.usesAPI && ![EEModel selectProfile:first]);
    CHECK([EEModel selectProfile:second] && [EEModel forgetAPIKey] && !EEModel.apiProfiles.count);
    [EEModel testAPI:nil];
}

#include "CollaborationTests.inc"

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
        checkImageChoices(model);
        checkChat(model, @"离线请求", nil, YES);
        checkChat(model, @"离线请求带图", fixtureJPEG(), YES);
        checkChat(model, @"离线请求空白", nil, NO);
        checkChat(model, @"离线请求截断", nil, NO);
        checkChat(model, @"离线请求工具", nil, NO);
        checkGuards(model);
        checkAPI(model);
        checkSpelling(model);
        checkVision(model);
        checkPartialResponses(model);
        checkParagraphs(model);
        checkReader();
        checkProfiles(model);
        checkCollaboration(model);
        puts("EEModel offline tests passed");
    }
    return 0;
}
#endif
