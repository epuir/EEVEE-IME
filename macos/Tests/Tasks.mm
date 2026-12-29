#import "../App/EETasks.h"
#import <stdio.h>
#import <stdlib.h>

#ifndef EE_TASK_TESTS
#error Must use isolated test transport
#endif
#define CHECK(...) do { if (!(__VA_ARGS__)) { fprintf(stderr,"Task check failed at line %d\n",__LINE__); exit(1); } } while(0)

// Only the injected protocol sees requests. Never consult Keychain or the network.
static NSString *const endpoint = @"https://tasks.example.invalid/mcp";
static NSString *const testToken = @"example-only-key";
enum Scenario { standardReply, named, ambiguous, incomplete, forbidden, expired, revoked, failed, manual, mapped, changed, mismatch, scoped };
static Scenario scenario;
static int initializes, calls;
static NSData *json(id value) { return [NSJSONSerialization dataWithJSONObject:value options:0 error:nullptr]; }

@interface EETaskFixture : NSURLProtocol
@end
@implementation EETaskFixture
+ (BOOL)canInitWithRequest:(NSURLRequest *)request { return YES; }
+ (NSURLRequest *)canonicalRequestForRequest:(NSURLRequest *)request { return request; }
- (void)stopLoading {}
- (void)startLoading {
    NSURLRequest *request = self.request;
    CHECK([request.URL.absoluteString isEqual:endpoint] && [request.HTTPMethod isEqual:@"POST"]);
    CHECK(![request valueForHTTPHeaderField:@"Cookie"]);
    CHECK([[request valueForHTTPHeaderField:@"Authorization"] isEqual:[@"Bearer " stringByAppendingString:testToken]]);
    NSData *bytes = request.HTTPBody;
    if (!bytes) {
        NSInputStream *stream = request.HTTPBodyStream;
        [stream open];
        NSMutableData *buffer = [NSMutableData data];
        uint8_t raw[1024];
        NSInteger n;
        while ((n = [stream read:raw maxLength:sizeof raw]) > 0) [buffer appendBytes:raw length:n];
        [stream close];
        bytes = buffer;
    }
    NSDictionary *rpc = [NSJSONSerialization JSONObjectWithData:bytes options:0 error:nullptr];
    NSString *method = rpc[@"method"];
    NSDictionary *params = rpc[@"params"];
    NSDictionary *result = nil;
    BOOL sse = NO;
    NSInteger status = 200;
    if ([method isEqual:@"initialize"]) {
        ++initializes;
        CHECK(![request valueForHTTPHeaderField:@"Mcp-Session-Id"]);
        result = @{@"protocolVersion":@"2025-06-18",@"capabilities":@{@"tools":@{}}};
    } else {
        CHECK([[request valueForHTTPHeaderField:@"Mcp-Session-Id"] isEqual:@"test-session"]);
        CHECK([[request valueForHTTPHeaderField:@"MCP-Protocol-Version"] isEqual:@"2025-06-18"]);
        if ([method isEqual:@"notifications/initialized"]) {
            CHECK(!rpc[@"id"]);
            status = 202;
        } else if ([method isEqual:@"tools/list"]) {
            if (scenario==expired && initializes==1) status = 404;
            NSDictionary *schema = @{@"type":@"object",@"properties":@{@"scope":@{},@"view":@{},@"mine":@{},
                @"cursor":@{@"type":@"string"},@"limit":@{@"type":@"integer",@"maximum":@100}}};
            if (!params[@"cursor"]) {
                result = @{@"tools":@[@{@"name":@"current_user",@"inputSchema":@{@"type":@"object"}},
                    @{@"name":@"task_delete",@"inputSchema":schema,@"annotations":@{@"readOnlyHint":@YES}}],@"nextCursor":@"tools"};
            } else {
                CHECK([params[@"cursor"] isEqual:@"tools"]);
                NSDictionary *blocked=@{@"type":@"object",@"properties":@{@"where":@{@"properties":@{@"operationMode":@{}}}}};
                NSMutableArray *tools=[@[
                    @{@"name":@"requirement_list",@"inputSchema":schema},
                    @{@"name":@"defect_list",@"inputSchema":scenario==scoped ?
                        @{@"type":@"object",@"required":@[@"assigneeId"],@"properties":@{@"assigneeId":@{@"type":@"string"},@"q":@{}}} :
                        schema,@"annotations":@{@"destructiveHint":@(scenario==forbidden)}},
                    @{@"name":@"search_tasks",@"inputSchema":blocked},
                    @{@"name":@"get_task",@"inputSchema":schema,@"annotations":@{@"readOnlyHint":@NO}},
                    @{@"name":@"iteration_list",@"inputSchema":schema},
                    @{@"name":@"requirement_get",@"inputSchema":@{@"type":@"object",@"properties":@{@"requirementId":@{@"type":@"string"}}}},
                    @{@"name":@"defect_get",@"inputSchema":scenario==changed ? blocked :
                        @{@"type":@"object",@"properties":@{@"displayId":@{@"type":@"integer"}}}}
                ] mutableCopy];
                if (scenario==mapped) [tools addObject:@{@"name":@"list_tasks",@"inputSchema":schema}];
                result = @{@"tools":tools};
                sse = YES;
            }
        } else {
            ++calls;
            CHECK([method isEqual:@"tools/call"]);
            NSString *name = params[@"name"];
            NSDictionary *args = params[@"arguments"];
            NSDictionary *person = @{@"displayName":@"张三",@"id":@"u-main"};
            NSDictionary *other = @{@"displayName":@"张三",@"id":@"u-other"};
            if ([name isEqual:@"current_user"]) {
                CHECK(!args.count && scenario!=named && scenario!=ambiguous);
                result = @{@"structuredContent":@{@"data":@{@"user":scenario==mapped ? @{@"id":@71} : person}}};
            } else if (scenario==manual || scenario==mapped || scenario==mismatch || scenario==scoped) {
                if ([name isEqual:@"iteration_list"]) {
                    CHECK(!args.count);
                    result=@{@"structuredContent":@{@"iterations":@[@{@"name":@"第一轮",@"startAt":@"2030-01-02",
                        @"endAt":@"2030-01-18",@"goal":@"完成测试"}]}};
                } else if ([name isEqual:@"requirement_list"]) {
                    CHECK(!args.count);
                    result=@{@"structuredContent":@{@"requirements":@[
                        @{@"id":@"item-r",@"owner":person,@"title":@"界面",@"dueDate":@"2001-01-01"},
                        @{@"id":@"other",@"owner":other,@"title":@"界面",@"dueDate":@"2001-01-01"},
                        @{@"id":@"future",@"owner":person,@"title":@"界面",@"dueDate":@"2099-01-01"},
                        @{@"id":@"stable",@"owner":person,@"title":@"性能",@"dueDate":@"2001-01-01"}]}};
                } else if ([name isEqual:@"defect_list"]) {
                    if (scenario==scoped) CHECK([args isEqual:@{@"assigneeId":@"u-main",@"q":@"查询"}]);
                    else CHECK(!args.count);
                    result=@{@"structuredContent":@{@"data":@{@"items":@[@{@"displayId":@21,@"id":@"item-b",
                        @"assignee":other,@"title":@"图标"}]}}};
                } else if ([name isEqual:@"defect_get"]) {
                    CHECK([args isEqual:@{@"displayId":@21}]);
                    result=@{@"structuredContent":@{@"defect":@{@"title":@"图标",@"description":@"复现步骤",
                        @"id":scenario==mismatch ? @"wrong" : @"item-b"}}};
                } else if ([name isEqual:@"requirement_get"]) {
                    CHECK([args isEqual:@{@"requirementId":@"item-r"}]);
                    result=@{@"structuredContent":@{@"requirement":@{@"title":@"界面",@"noteHtml":@"<p>本地正文</p>"}}};
                } else {
                    CHECK([name isEqual:@"list_tasks"] && [args isEqual:@{@"assigneeId":@71,@"query":@"{userId}\""}]);
                    result=@{@"structuredContent":@{@"data":@{@"entries":@[@{@"brief":@"映射标题",@"team":@[@{@"uid":@71}]}]}}};
                }
            } else if ([name isEqual:@"requirement_list"]) {
                CHECK([args[@"mine"] isEqual:@"owned"] && [args[@"view"] isEqual:@"all"] && [args[@"scope"] isEqual:@"open"]);
                if (!args[@"cursor"]) result = @{@"structuredContent":@{@"items":@[@{@"owner":other,@"title":@"同名其他人"}],@"nextCursor":@"next"}};
                else {
                    CHECK([args[@"cursor"] isEqual:@"next"]);
                    result = @{@"structuredContent":@{@"items":@[@{@"owner":person,@"title":@"布局 张三 https://private.example.invalid/path",
                        @"displayId":@42,@"id":@"internal-value",@"dueAt":@"2030-01-02T10:00:00Z",@"note":@"private-body"}]}};
                }
            } else {
                CHECK([name isEqual:@"defect_list"] && [args[@"limit"] isEqual:@100]);
                if (scenario==named || scenario==ambiguous) CHECK(!args[@"mine"] && args.count==2);
                else CHECK([args[@"mine"] isEqual:@"assigned"]);
                NSDictionary *page = @{@"defects":@[@{@"title":@"图标",@"assignee":person,@"status":@"进行中"},
                    @{@"title":@"关闭项",@"assignee":other,@"status":scenario==ambiguous?@"新建":@"已关闭"}],
                    @"hasMore":@(scenario==incomplete)};
                result = @{@"content":@[@{@"type":@"text",@"text":[[NSString alloc] initWithData:json(page) encoding:NSUTF8StringEncoding]}]};
                if (scenario==failed) result = @{@"isError":@YES,@"structuredContent":@{@"message":@"private"}};
            }
        }
    }
    NSHTTPURLResponse *reply = [[NSHTTPURLResponse alloc] initWithURL:request.URL statusCode:status HTTPVersion:@"HTTP/1.1"
        headerFields:@{@"Mcp-Session-Id":@"test-session",@"Content-Type":sse?@"text/event-stream":@"application/json"}];
    [self.client URLProtocol:self didReceiveResponse:reply cacheStoragePolicy:NSURLCacheStorageNotAllowed];
    if (result) {
        NSData *payload = json(@{@"jsonrpc":@"2.0",@"id":rpc[@"id"],@"result":result});
        if (sse) {
            NSMutableData *chunk = [NSMutableData dataWithData:[@": ping\r\n\r\ndata: " dataUsingEncoding:NSUTF8StringEncoding]];
            [chunk appendData:payload];
            [chunk appendBytes:"\r" length:1];
            [self.client URLProtocol:self didLoadData:chunk];
            [self.client URLProtocol:self didLoadData:[NSData dataWithBytes:"\n\r\n" length:3]];
            return; // A real SSE server may keep this response open.
        }
        [self.client URLProtocol:self didLoadData:payload];
    }
    [self.client URLProtocolDidFinishLoading:self];
}
@end

static void waitUntil(BOOL (^ready)(void)) {
    NSDate *end = [NSDate dateWithTimeIntervalSinceNow:8];
    while (!ready() && end.timeIntervalSinceNow>0)
        [NSRunLoop.mainRunLoop runUntilDate:[NSDate dateWithTimeIntervalSinceNow:0.005]];
    CHECK(ready());
}
int main() {
    @autoreleasepool {
        EETasks *client = [[EETasks alloc] initWithEndpoint:endpoint token:testToken];
        __block BOOL done = NO;
        [client discover:^(NSArray *names, NSString *error) { CHECK(false); }];
        [client cancel];
        [client discover:^(NSArray *names, NSString *error) {
            CHECK(NSThread.isMainThread && !error.length && names.count==6 && ![names containsObject:@"task_delete"]);
            CHECK(![names containsObject:@"search_tasks"] && ![names containsObject:@"get_task"]);
            CHECK([[EETasks toolFor:@"迭代" inNames:names] isEqual:@"iteration_list"] && calls==0);
            done = YES;
        }];
        waitUntil(^BOOL { return done; });
        for (int mode=standardReply;mode<=failed;mode++) {
            scenario = (Scenario)mode;
            initializes = calls = 0;
            __block int checks = 0;
            done = NO;
            BOOL selfQuery = scenario!=named && scenario!=ambiguous;
            [client queryPerson:selfQuery?@"":@"张三" requirements:selfQuery bugs:YES valid:^BOOL {
                CHECK(NSThread.isMainThread);
                return ++checks < 3 || scenario!=revoked;
            } completion:^(NSString *local, NSString *text) {
                CHECK(NSThread.isMainThread && local.length && ![local containsString:@"private"] && ![text containsString:@"张三"]);
                if (scenario==standardReply || scenario==expired) {
                    CHECK(calls==4 && [local containsString:@"#42"] && [text containsString:@"2030-01-02"] && [text containsString:@"图标"]);
                    CHECK(![text containsString:@"internal"] && ![text containsString:@"同名"] && ![text containsString:@"关闭项"]);
                    CHECK(initializes==(scenario==expired?2:1));
                } else if (scenario==named) CHECK(calls==1 && [text containsString:@"图标"]);
                else {
                    CHECK(!text.length);
                    if (scenario==ambiguous) CHECK([local containsString:@"同名"]);
                    if (scenario==revoked || scenario==forbidden) CHECK(calls==0);
                }
                done = YES;
            }];
            waitUntil(^BOOL { return done; });
        }
        scenario=manual;
        auto allowed=^BOOL { return YES; };
        __block NSDictionary *bug=nil;
        for (NSString *kind in @[@"需求",@"Bug",@"迭代"]) {
            done=NO;
            calls=0;
            BOOL req=[kind isEqual:@"需求"], iteration=[kind isEqual:@"迭代"];
            [client browse:@[kind] person:req ? @"" : iteration ? nil : @"张三" keyword:req ? @"界面" : @""
                    date:req ? EETaskOverdue : EETaskAny valid:allowed completion:^(NSArray *rows, NSString *error) {
                CHECK(!error.length && rows.count==1 && calls==(req ? 2 : 1));
                NSDictionary *row=rows.firstObject;
                if (iteration) {
                    CHECK(![row[@"identifier"] length] && [row[@"body"] isEqual:@"完成测试"]);
                    CHECK([row[@"summary"] containsString:@"2030-01-02"] && [row[@"summary"] containsString:@"2030-01-18"]);
                    done=YES;
                    return;
                }
                if (!req) bug=row;
                CHECK([row[@"identifier"] isEqual:req ? @"item-r" : @"21"]);
                [client detail:row valid:allowed completion:^(NSString *text, NSString *issue) {
                    CHECK(!issue.length && [text containsString:req ? @"本地正文" : @"复现步骤"] && ![text containsString:@"<p>"]);
                    done=YES;
                }];
            }];
            waitUntil(^BOOL { return done; });
        }
        scenario=mismatch;
        done=NO;
        [client detail:bug valid:allowed completion:^(NSString *text, NSString *error) {
            CHECK([error containsString:@"编号"] && !text.length);
            done=YES;
        }];
        waitUntil(^BOOL { return done; });
        scenario=scoped;
        done=NO;
        calls=0;
        [client browse:@[@"Bug"] person:nil keyword:@"查询" date:EETaskAny valid:allowed completion:^(NSArray *rows, NSString *error) {
            CHECK(!error.length && calls==2 && rows.count==1);
            done=YES;
        }];
        waitUntil(^BOOL { return done; });
        scenario=changed;
        calls=0;
        done=NO;
        [client detail:bug valid:allowed completion:^(NSString *text, NSString *error) {
            CHECK(error.length && !text.length && !calls);
            done=YES;
        }];
        waitUntil(^BOOL { return done; });

        scenario=mapped;
        NSArray *tools=@[@"list_tasks",@"current_user"];
        NSDictionary *mapping=@{@"user":@"current_user",@"list":@"list_tasks",
            @"listArgs":@"{\"assigneeId\":\"\\u007buserId:int}\",\"query\":\"\\u007bquery}\"}",
            @"fields":@"{\"items\":\"data.entries\",\"title\":\"brief\",\"assigneeId\":\"team.0.uid\"}"};
        CHECK(![EETasks validateMapping:mapping names:tools token:testToken].length);
        for (NSString *bad in @[@"{\"data\":[{\"action\":\"read\"}]}",@"{\"id\":\"{id}\"}",
                                @"{\"query\":\"{query:int}\"}",@"{\"q\":\"example-only-key\"}"]) {
            NSMutableDictionary *unsafe=mapping.mutableCopy;
            unsafe[@"listArgs"]=bad;
            CHECK([EETasks validateMapping:unsafe names:tools token:testToken].length);
        }
        EETasks *custom=[[EETasks alloc] initWithEndpoint:endpoint token:testToken tools:tools mapping:mapping];
        done=NO;
        [custom browse:@[@"任务"] person:@"" keyword:@"{userId}\"" date:EETaskAny valid:allowed completion:^(NSArray *rows, NSString *error) {
            CHECK(!error.length && rows.count==1 && [rows.firstObject[@"summary"] containsString:@"映射标题"] && calls==2);
            done=YES;
        }];
        waitUntil(^BOOL { return done; });
        done=NO;
        [custom queryPerson:@"" requirements:YES bugs:NO valid:allowed completion:^(NSString *local, NSString *text) {
            CHECK(!text.length && calls==2);
            done=YES;
        }];
        waitUntil(^BOOL { return done; });
        puts("EEVEE offline task checks passed");
    }
}
