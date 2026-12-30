#import "EEProvider.h"
#import <stdio.h>
#import <stdlib.h>

#define REQUIRE(...) do { if (!(__VA_ARGS__)) { \
    fprintf(stderr, "EEProvider failed at line %d\n", __LINE__); exit(1); } } while (0)

static NSData *json(id value) {
    NSData *data = [NSJSONSerialization dataWithJSONObject:value options:0 error:NULL];
    REQUIRE(data != nil);
    return data;
}

static void checkDirectory(void) {
    NSDictionary *gateway = @{@"provider":@"compatible",
        @"endpoint":@"https://gateway.example.invalid:8443/project/v1/chat/completions"};
    NSURL *url = [EEProvider catalogURL:gateway];
    REQUIRE([url.absoluteString isEqual:@"https://gateway.example.invalid:8443/project/v1/models"]);
    REQUIRE(![EEProvider catalogURL:gateway kind:@"experts"]);
    REQUIRE(![EEProvider catalogURL:@{@"provider":@"codex"}]);
    for (NSString *base in @[@"http://127.0.0.1:11434",@"http://[::1]:8088",@"https://gateway.invalid/tenant"]) {
        NSDictionary *local=@{@"provider":@"compatible",@"endpoint":[base stringByAppendingString:@"/v1/"]};
        REQUIRE([[EEProvider requestURL:local].absoluteString isEqual:[base stringByAppendingString:@"/v1/chat/completions"]]);
        REQUIRE([[EEProvider catalogURL:local].absoluteString isEqual:[base stringByAppendingString:@"/v1/models"]]);
    }
    for (NSString *bad in @[@"http://localhost/v1",@"http://127.0.0.1.example.invalid/v1",@"http://127.1/v1",
                             @"http://127.0.0.1:65536/v1",@"http://[::1]@host.invalid/v1",@"http://127.0.0.1:0/v1",
                             @"http://127.0.0.1/v1?secret",@"http://127.0.0.1%2f.example.invalid/v1",
                             @"http://127.0.0.1@host.invalid/v1",@"http://127.0.0.1\\host.invalid/v1"]) {
        NSDictionary *row=@{@"provider":@"compatible",@"endpoint":bad};
        REQUIRE(![EEProvider requestURL:row] && ![EEProvider catalogURL:row]);
    }
    REQUIRE(![EEProvider requestURL:@{@"provider":@"aioa",@"endpoint":@"http://127.0.0.1/v1/responses"}]);
    REQUIRE(![EEProvider requestURL:@{@"provider":@"openai",@"endpoint":@"http://127.0.0.1/v1"}]);
    for (NSString *value in @[@"http://service.invalid/chat/completions",
                             @"https://user@service.invalid/chat/completions",
                             @"https://service.invalid/chat/completions?key=test",
                             @"https://service.invalid/chat/completions#join",
                             @"https://service.invalid/chat/other"])
        REQUIRE(![EEProvider catalogURL:@{@"endpoint":value}]);
    NSMutableURLRequest *request = [NSMutableURLRequest requestWithURL:url];
    NSString *key = @"fixture-marker";
    [EEProvider authorize:request key:key connection:gateway];
    REQUIRE([[request valueForHTTPHeaderField:@"Authorization"] isEqual:@"Bearer fixture-marker"] &&
            [[request valueForHTTPHeaderField:@"Accept"] isEqual:@"application/json"] &&
            !request.HTTPBody && !request.HTTPShouldHandleCookies && ![url.absoluteString containsString:key]);
    [EEProvider authorize:request key:@"bad\nkey" connection:gateway];
    REQUIRE(![request valueForHTTPHeaderField:@"Authorization"]);

    NSData *page = json(@{@"has_more":@YES, @"last_id":@"one/b+c", @"data":@[
        @{@"id":@"one/b+c", @"name":@"第一项", @"input_modalities":@[@"text", @"image"],
          @"reasoning":@{@"supported_levels":@[@"normal", @"slow"], @"default_level":@"slow"}},
        @{@"id":@"one/b+c", @"name":@"duplicate"}, @{@"id":@"plain"},
        @{@"id":key}, @{@"id":@"echo-fixture-marker"}, @{@"id":@"bad id"}, @{@"id":@42}, NSNull.null,
        @{@"id":@"no-picture", @"input_modalities":@[@"text"], @"reasoning_efforts":@[]},
        @{@"id":@"other", @"name":@"echo-fixture-marker",
          @"capabilities":@{@"vision":@YES, @"reasoning_efforts":@[@"normal",key]}},
        @{@"id":@"broken", @"supported_reasoning_efforts":@[@"ok", @"bad level"]},
        @{@"id":@"no-default", @"supports_vision":@NO,
          @"reasoning_efforts":@[@"lo", @"hi"], @"default_reasoning_effort":@"bad"}]});
    REQUIRE(![EEProvider parseCatalog:page excludingKey:key]);
    NSDictionary *part = [EEProvider catalogPage:page excludingKey:key];
    NSArray *rows = part[@"rows"];
    REQUIRE([part[@"cursor"] isEqual:@"one/b+c"] && rows.count == 6 &&
            ![rows.description containsString:key]);
    REQUIRE([rows[0][@"name"] isEqual:@"第一项"] && [rows[0][@"images"] isEqual:@YES] &&
            [rows[0][@"efforts"] isEqual:@[@"normal", @"slow"]] &&
            [rows[0][@"suggestedEffort"] isEqual:@"slow"]);
    REQUIRE(!rows[1][@"images"] && !rows[1][@"efforts"]);
    REQUIRE([rows[2][@"images"] isEqual:@NO] && [rows[2][@"efforts"] isEqual:@[]]);
    REQUIRE([rows[3][@"name"] isEqual:@"other"] && [rows[3][@"images"] isEqual:@YES] &&
            !rows[3][@"efforts"] && !rows[4][@"efforts"]);
    REQUIRE([rows[5][@"images"] isEqual:@NO] && !rows[5][@"suggestedEffort"]);

    NSArray *data = @[@{@"model":@"current", @"id":@"ignored", @"displayName":@"名称",
        @"inputModalities":@[@"image"], @"supportedReasoningEfforts":@[
            @{@"reasoningEffort":@"low", @"description":@"ignored"}, @{@"reasoningEffort":@"high"}]},
        @{@"hidden":@YES, @"model":@"removed"}];
    NSArray *codex = [EEProvider parseCatalog:json(@{@"result":@{@"data":data, @"nextCursor":NSNull.null}})];
    REQUIRE(codex.count == 1 && [codex.firstObject[@"id"] isEqual:@"current"] &&
            [codex.firstObject[@"name"] isEqual:@"名称"] && [codex.firstObject[@"images"] isEqual:@YES] &&
            [codex.firstObject[@"efforts"] isEqual:@[@"low", @"high"]]);
    NSData *shared = json(@{@"data":data});
    REQUIRE([[EEProvider catalogPage:shared excludingKey:nil kind:@"codex"][@"rows"] isEqual:codex]);
    REQUIRE([[EEProvider catalogPage:shared excludingKey:key kind:@"models"][@"rows"][0][@"id"] isEqual:@"ignored"]);
    REQUIRE(![EEProvider catalogPage:shared excludingKey:key kind:@"unknown"]);
    NSDictionary *tools = @{@"experts":@"expert_0123456789abcdef0123456789abcdef",
                            @"connectors":@"team-mcp:01234567-89ab-cdef-0123-456789abcdef"};
    for (NSString *kind in tools) {
        NSString *uid = tools[kind];
        NSDictionary *tool = @{@"id":uid, @"model":@"backend", @"enabled":@NO};
        NSDictionary *toolsPage = [EEProvider catalogPage:json(@{@"data":@[tool]}) excludingKey:key kind:kind];
        REQUIRE([toolsPage[@"rows"][0][@"id"] isEqual:uid] && [toolsPage[@"rows"][0][@"enabled"] isEqual:@NO]);
        for (NSArray *bad in @[@[tool,tool], @[tool,@{@"model":uid}], @[tool,@{@"id":@"bad_id"}],
                               @[@{@"id":uid, @"enabled":@1}]])
            REQUIRE(![EEProvider catalogPage:json(@{@"data":bad}) excludingKey:key kind:kind]);
        REQUIRE(![EEProvider catalogPage:json(@{@"data":@[tool]}) excludingKey:uid kind:kind]);
    }
    for (NSDictionary *invalid in @[@{}, @{@"data":@{}}, @{@"data":data,@"error":@"bad"},
             @{@"data":data, @"has_more":@1}, @{@"data":data, @"has_more":@YES},
             @{@"data":data, @"has_more":@YES, @"last_id":key}, @{@"data":data, @"nextCursor":@42}])
        REQUIRE(![EEProvider catalogPage:json(invalid) excludingKey:key]);
    REQUIRE(![EEProvider parseCatalog:[NSMutableData dataWithLength:2*1024*1024 + 1]]);
    REQUIRE(![EEProvider validatedEfforts:@[@"a", @"A"]]);
    REQUIRE(![EEProvider validatedEfforts:@[@"x\ny"]]);
    REQUIRE(![EEProvider validatedEfforts:@[@42]]);
    NSMutableArray *levels = [NSMutableArray array];
    for (int i=0; i<20; ++i) [levels addObject:[NSString stringWithFormat:@"level-%d", i]];
    REQUIRE([EEProvider validatedEfforts:levels].count == 20);
    [levels addObject:@"extra"];
    REQUIRE(![EEProvider validatedEfforts:levels]);
}


static void checkMessaging(void) {
    NSArray *messages = @[@{@"role":@"system", @"content":@"rules"}, @{@"role":@"user", @"content":@"test"}];
    NSDictionary *standard = [EEProvider body:@{} model:@"selected" messages:messages effort:nil];
    REQUIRE(standard.count == 2 && [standard[@"model"] isEqual:@"selected"] &&
            [standard[@"messages"] isEqual:messages]);
    NSDictionary *openai = [EEProvider body:@{@"provider":@"openai"} model:@"selected" messages:messages effort:@"high"];
    REQUIRE([openai[@"reasoning_effort"] isEqual:@"high"] && openai[@"max_completion_tokens"] && !openai[@"max_tokens"]);
    NSDictionary *deep = @{@"provider":@"deepseek"};
    NSDictionary *body = [EEProvider body:deep model:@"new" messages:messages effort:@"max"];
    REQUIRE([body[@"thinking"][@"type"] isEqual:@"enabled"] && [body[@"reasoning_effort"] isEqual:@"max"] &&
            [body[@"model"] isEqual:@"new"]);
    body = [EEProvider body:deep model:@"new" messages:messages effort:@""];
    REQUIRE([body[@"thinking"][@"type"] isEqual:@"disabled"] && !body[@"reasoning_effort"]);
    REQUIRE(![EEProvider body:deep model:@"new" messages:messages effort:@"invalid level"]);

    NSDictionary *reply = [EEProvider response:json(@{@"choices":@[
       @{@"message":@{@"role":@"assistant", @"content":@"完成", @"tool_calls":NSNull.null}}]}) connection:deep];
    REQUIRE([reply[@"choices"][0][@"message"][@"content"] isEqual:@"完成"] &&
            [reply[@"choices"][0][@"finish_reason"] isEqual:@"stop"]);
    for (NSDictionary *message in @[@{@"content":@"x", @"refusal":@"no"},
             @{@"content":@"x", @"tool_calls":@[@{}]}, @{@"content":@"x", @"function_call":@{}},
             @{@"content":@"x", @"role":@"tool"}])
        REQUIRE(![EEProvider response:json(@{@"choices":@[@{@"message":message}]}) connection:deep]);
}

static void checkResponses(void) {
    NSDictionary *service = @{@"provider":@"aioa", @"endpoint":@"https://service.invalid/v1/responses"};
    for (NSString *kind in @[@"models", @"connectors", @"experts"])
        REQUIRE([[EEProvider catalogURL:service kind:kind].path isEqual:[@"/v1/" stringByAppendingString:kind]]);
    REQUIRE(![EEProvider catalogURL:service kind:@"../unexpected"]);
    NSArray *messages = @[@{@"role":@"system", @"content":@"rules"}, @{@"role":@"user", @"content":@"test"}];
    NSDictionary *plain = [EEProvider body:service model:@"" messages:messages effort:nil];
    REQUIRE(plain.count == 3 && [plain[@"stream"] isEqual:@YES] && [plain[@"connectors"] isEqual:@[]] &&
            [plain[@"input"] containsString:@"rules"] && [plain[@"input"] containsString:@"test"]);
    NSMutableDictionary *turn = service.mutableCopy;
    turn[@"aioaStreaming"]=@NO;
    turn[@"aioaShowSummary"]=@YES;
    NSDictionary *options=[EEProvider body:turn model:@"" messages:messages effort:nil];
    REQUIRE([options[@"stream"] isEqual:@NO] && [options[@"include_events"] isEqual:@YES]);
    turn[@"connectors"] = @[@"demo"];
    turn[@"expert"] = @"expert_0123456789abcdef0123456789abcdef";
    NSString *jpeg = @"data:image/jpeg;base64,/9j/2Q==";
    NSArray *graphic = @[messages.firstObject, @{@"role":@"user", @"content":@[
        @{@"type":@"text", @"text":@"prompt"},
        @{@"type":@"image_url", @"image_url":@{@"url":jpeg,@"detail":@"high"}}]}];
    NSDictionary *body = [EEProvider body:turn model:@"picked" messages:graphic effort:@"more"];
    REQUIRE([body[@"connectors"] isEqual:turn[@"connectors"]] && [body[@"expert"] isEqual:turn[@"expert"]] &&
            [body[@"reasoning"][@"effort"] isEqual:@"more"] && [body[@"model"] isEqual:@"picked"] &&
            [body[@"input"][0][@"role"] isEqual:@"user"]);
    NSArray *parts = body[@"input"][0][@"content"];
    REQUIRE(parts.count == 2 && [parts[0][@"type"] isEqual:@"input_text"] &&
            [parts[0][@"text"] containsString:@"rules"] && [parts[0][@"text"] containsString:@"prompt"] &&
            [parts[1] isEqual:@{@"type":@"input_image", @"image_url":jpeg}]);
    turn[@"connectors"] = @[@"demo", @"demo"];
    REQUIRE(![EEProvider body:turn model:@"picked" messages:graphic effort:nil]);
    REQUIRE(![EEProvider body:service model:@"picked" messages:[messages arrayByAddingObjectsFromArray:messages] effort:nil]);

    NSString *receipt = @"resp_0123456789abcdef0123456789abcdef";
    NSData *pending = json(@{@"status":@"in_progress", @"id":receipt});
    REQUIRE([[EEProvider pendingID:pending connection:service] isEqual:receipt] &&
            ![EEProvider pendingID:pending connection:@{}] && ![EEProvider response:pending connection:service]);
    REQUIRE(![EEProvider pendingID:json(@{@"status":@"in_progress", @"id":@"../other"}) connection:service]);
    NSArray *output = @[@{@"type":@"reasoning", @"text":@"private"}, @{@"type":@"message",
        @"role":@"assistant", @"content":@[@{@"type":@"output_text", @"text":@"<think>private</think>有"},
                                           @{@"type":@"output_text", @"text":@"效"}]}];
    NSDictionary *reply = [EEProvider response:json(@{@"status":@"completed", @"output":output}) connection:service];
    REQUIRE([reply[@"choices"][0][@"message"][@"content"] isEqual:@"有效"] &&
            [reply[@"choices"][0][@"finish_reason"] isEqual:@"stop"] && ![reply.description containsString:@"private"]);
    reply = [EEProvider response:json(@{@"status":@"incomplete", @"output_text":@"partial",
                         @"incomplete_details":@{@"reason":@"max_output_tokens"}}) connection:service];
    REQUIRE([reply[@"choices"][0][@"finish_reason"] isEqual:@"length"]);
    for (NSDictionary *invalid in @[@{@"status":@"failed", @"output":output},
          @{@"status":@"incomplete", @"incomplete_details":@{@"reason":@"content_filter"}, @"output":output},
          @{@"status":@"completed", @"output":@[@{@"type":@"reasoning",@"text":@"private"}]},
          @{@"status":@"completed", @"output":@[@{@"type":@"message", @"content":@[@{@"type":@"refusal"}]}]}])
        REQUIRE(![EEProvider response:json(invalid) connection:service]);
}

static NSDictionary *events(NSString *source,NSString *receipt) {
    EEAioaStream *stream=[[EEAioaStream alloc] initWithSummary:YES receipt:receipt];
    return [stream appendData:[source dataUsingEncoding:NSUTF8StringEncoding]] && [stream finish] ? stream.result : nil;
}

static void checkStream(void) {
    NSString *source=@"\uFEFF: hello\r\n\r\n"
        @"data: {\"type\":\"response.reasoning_text.delta\",\"delta\":\"private\"}\r\n\r\n"
        @"data: {\"type\":\"response.function_call_arguments.delta\",\"delta\":\"private\"}\n\n"
        @"data: {\"type\":\"delta\",\"role\":\"tool\",\"delta\":\"private\"}\n\n"
        @"data: {\"type\":\"delta\",\"delta\":{\"role\":\"tool\",\"content\":\"private\"}}\n\n"
        @"data: {\"type\":\"delta\",\"delta\":{\"type\":\"reasoning\",\"content\":\"private\"}}\n\n"
        @"event: response.reasoning_summary_text.delta\r\ndata: {\"delta\":\"公开\"}\r\n\r\n"
        @"data: {\"type\":\"response.reasoning_summary_text.done\",\"text\":\"公开摘要\"}\n"
        @"data: {\"type\":\"response.reasoning_summary_part.done\",\"part\":{\"type\":\"summary_text\",\"text\":\"公开摘要\"}}\n\n"
        @"data: {\"type\":\"response.reasoning_summary_text.delta\",\"summary_index\":1,\"delta\":\"第二段\"}\n\n"
        @"event: response.output_text.delta\ndata: {\"delta\":\"<think>private\"}\n\n"
        @"data: {\"type\":\"response.output_text.delta\",\"delta\":\"</think>草稿\"}\n\n"
        @"data: {\"type\":\"response.output_text.done\",\"text\":\"正文\"}\n\n"
        @"data: {\"type\":\"response.output_text.delta\",\"delta\":\"🧭\"}\n\n"
        @"data: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n";
    EEAioaStream *stream=[[EEAioaStream alloc] initWithSummary:YES receipt:nil];
    __block NSUInteger count=0;
    stream.preview=^(NSString *answer,NSString *summary){
        REQUIRE(![answer containsString:@"private"] && ![summary containsString:@"private"]);
        count++;
    };
    NSData *bytes=[source dataUsingEncoding:NSUTF8StringEncoding];
    for (NSUInteger i=0;i<bytes.length;i++) REQUIRE([stream appendData:[bytes subdataWithRange:NSMakeRange(i,1)]]);
    REQUIRE(count && [stream finish] && [stream.result[@"choices"][0][@"message"][@"content"] isEqual:@"正文🧭"]);
    REQUIRE([stream.result[@"summary"] isEqual:@"公开摘要\n\n第二段"]);
    stream=[[EEAioaStream alloc] initWithSummary:NO receipt:nil];
    REQUIRE([stream appendData:bytes] && [stream finish] && !stream.result[@"summary"]);

    NSString *draft=@"data: {\"type\":\"delta\",\"delta\":\"draft\"}\n\n";
    REQUIRE(!events(draft,nil)); // EOF without a terminal event
    REQUIRE(events([draft stringByAppendingString:@"data: [DONE]"],nil));
    NSString *end=@"data: {\"type\":\"response.completed\",\"response\":{\"id\":\"reply\",\"output_text\":\"final\"}}\n\n";
    NSDictionary *result=events([draft stringByAppendingString:end],@"reply");
    REQUIRE([result[@"choices"][0][@"message"][@"content"] isEqual:@"final"] && !events(end,@"other"));
    for (NSString *failure in @[@"event: response.cancelled\n\n",@"data: {invalid}\n\n",
        @"event: response.completed\ndata: {\"type\":\"delta\",\"delta\":\"x\"}\n\n",
        @"data: {\"type\":\"response.refusal.delta\"}\n\n",@"data: {\"type\":\"error\"}\n\n",
        @"data: {\"type\":\"response.incomplete\",\"incomplete_details\":{\"reason\":\"content_filter\"}}\n\n"])
        REQUIRE(!events([draft stringByAppendingFormat:@"%@data: [DONE]\n\n",failure],nil));
    result=events([draft stringByAppendingString:@"data: {\"type\":\"response.incomplete\",\"incomplete_details\":{\"reason\":\"max_output_tokens\"}}\n\n"],nil);
    REQUIRE([result[@"choices"][0][@"finish_reason"] isEqual:@"length"]);
    stream=[[EEAioaStream alloc] initWithSummary:YES receipt:nil];
    REQUIRE(![stream appendData:[NSData dataWithBytes:"\xff\n" length:2]]);
    stream=[[EEAioaStream alloc] initWithSummary:YES receipt:nil];
    REQUIRE(![stream appendData:[NSMutableData dataWithLength:1024*1024+1]]);

    NSData *body=json(@{@"status":@"completed",@"output_text":@"ok<think>private<think>private</think>private",
        @"output":@[@{@"type":@"reasoning",@"text":@"private",@"summary":@[
            @{@"type":@"reasoning_text",@"text":@"private"},@{@"type":@"summary_text",@"text":@"摘要"}]}]});
    result=[EEProvider response:body connection:@{@"provider":@"aioa",@"aioaShowSummary":@YES}];
    REQUIRE([result[@"summary"] isEqual:@"摘要"] && [result[@"choices"][0][@"message"][@"content"] isEqual:@"ok"]);
    REQUIRE(![EEProvider response:body connection:@{@"provider":@"aioa"}][@"summary"]);
}

int main(void) {
    @autoreleasepool {
        checkDirectory();
        checkMessaging();
        checkResponses();
        checkStream();
    }
    puts("Provider catalog, capabilities, scoped model requests and response validation passed.");
    return 0;
}
