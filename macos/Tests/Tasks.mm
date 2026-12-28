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
enum Scenario { standardReply, named, ambiguous, incomplete, forbidden, expired, revoked, failed };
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
                result = @{@"tools":@[@{@"name":@"requirement_list",@"inputSchema":schema},
                   @{@"name":@"defect_list",@"inputSchema":schema,@"annotations":@{@"destructiveHint":@(scenario==forbidden)}}]};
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
                result = @{@"structuredContent":@{@"data":@{@"user":person}}};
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
            CHECK(NSThread.isMainThread && !error.length && names.count==3 && ![names containsObject:@"task_delete"]);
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
        puts("EEVEE offline task checks passed");
    }
}
