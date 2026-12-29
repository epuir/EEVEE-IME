#import "EETasks.h"
#import <dispatch/dispatch.h>

namespace {
NSString *const invalid = @"任务服务返回格式异常，请检查连接。";
NSString *const incomplete = @"返回的任务列表不完整，请缩小范围或在原系统核对。";
NSString *const revoked = @"查询授权已变化，已停止读取。";
NSString *const unavailable = @"所需只读工具不可用，请重新测试连接。";
NSString *const ambiguous = @"存在同名负责人，无法可靠区分。";
NSString *const unknownOwner = @"无法核对部分事项的负责人，请在原系统确认。";
constexpr NSUInteger maxBytes = 2 * 1024 * 1024;
struct Failure { NSString *message; };
struct Expired {};
void checkTask(bool condition, NSString *message = invalid) {
    if (!condition) throw Failure{message};
}
NSDictionary *dict(id x) { return [x isKindOfClass:NSDictionary.class] ? x : nil; }
NSArray *array(id x) { return [x isKindOfClass:NSArray.class] ? x : nil; }
NSString *str(id x) { return [x isKindOfClass:NSString.class] ? x : @""; }
bool flag(id x, BOOL b) { return x == (b ? (__bridge id)kCFBooleanTrue : (__bridge id)kCFBooleanFalse); }
NSString *value(id x) {
    if ([x isKindOfClass:NSNumber.class] && !flag(x,YES) && !flag(x,NO)) return [x stringValue];
    return [str(x) stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
}
bool matches(NSString *s, NSString *pattern) {
    return [s rangeOfString:pattern options:NSRegularExpressionSearch].location != NSNotFound;
}
id parse(NSData *data) {
    return data.length ? [NSJSONSerialization JSONObjectWithData:data options:0 error:nullptr] : nil;
}
NSData *encode(id object) { return [NSJSONSerialization dataWithJSONObject:object options:0 error:nullptr]; }
NSURL *address(NSString *url, NSString *token) {
    checkTask(url.length <= 4096 && !matches(url,@"[\\s\\p{Cc}\\\\@]"),@"请填写完整的 HTTPS MCP 地址。");
    NSURLComponents *parts = [NSURLComponents componentsWithString:url];
    checkTask([parts.scheme.lowercaseString isEqual:@"https"] && parts.host.length && parts.URL &&
            !parts.user && !parts.password && !parts.query && !parts.fragment &&
            (!parts.port || (parts.port.integerValue > 0 && parts.port.integerValue <= 65535)),
            @"请填写不带账号、查询参数或片段的 HTTPS MCP 地址。");
    checkTask(token.length <= 16384 && matches(token,@"\\A[A-Za-z0-9._~+/-]+=*\\z"),@"请填写只读令牌，不含 Bearer 前缀。");
    return parts.URL;
}
}

// One bounded POST. The serial delegate queue signals once, including for SSE
// servers which leave their stream open after the matching JSON-RPC reply.
@interface EETaskReply : NSObject <NSURLSessionDataDelegate>
@property(nonatomic) NSInteger identifier;
@property(nonatomic) BOOL notification;
@property(nonatomic, strong) dispatch_semaphore_t done;
@property(nonatomic, copy) NSString *error;
@property(nonatomic, copy) NSDictionary *result;
@property(nonatomic, copy) NSString *sessionID;
@property(nonatomic) NSInteger status;
@end

@implementation EETaskReply {
    NSMutableData *_bytes;
    NSMutableString *_event;
    NSUInteger _line;
    BOOL _complete;
}
- (void)finish:(NSString *)error {
    if (_complete) return;
    _complete = YES;
    self.error = error;
    dispatch_semaphore_signal(self.done);
}
- (void)URLSession:(NSURLSession *)session task:(NSURLSessionTask *)task
    willPerformHTTPRedirection:(NSHTTPURLResponse *)response newRequest:(NSURLRequest *)request
    completionHandler:(void (^)(NSURLRequest *))completion {
    completion(nil);
}
- (void)URLSession:(NSURLSession *)session task:(NSURLSessionTask *)task
    didReceiveChallenge:(NSURLAuthenticationChallenge *)challenge
    completionHandler:(void (^)(NSURLSessionAuthChallengeDisposition, NSURLCredential *))completion {
    BOOL trust = [challenge.protectionSpace.authenticationMethod isEqual:NSURLAuthenticationMethodServerTrust];
    completion(trust ? NSURLSessionAuthChallengePerformDefaultHandling : NSURLSessionAuthChallengeCancelAuthenticationChallenge,nil);
}
- (void)URLSession:(NSURLSession *)session dataTask:(NSURLSessionDataTask *)task didReceiveResponse:(NSURLResponse *)response
    completionHandler:(void (^)(NSURLSessionResponseDisposition))completion {
    NSHTTPURLResponse *http = (NSHTTPURLResponse *)response;
    self.status = http.statusCode;
    self.sessionID = [http valueForHTTPHeaderField:@"Mcp-Session-Id"];
    NSString *type = http.MIMEType.lowercaseString;
    if (self.status == 401 || self.status == 403) [self finish:@"访问被拒绝，请核对只读令牌及有效期。"];
    else if (self.status < 200 || self.status >= 300) [self finish:@"任务请求失败，请检查服务地址及权限。"];
    else if (self.notification) [self finish:nil];
    else if (response.expectedContentLength > (int64_t)maxBytes) [self finish:incomplete];
    else if ([type isEqual:@"text/event-stream"]) _event = [NSMutableString string];
    else if (![type isEqual:@"application/json"]) [self finish:invalid];
    _bytes = [NSMutableData data];
    completion(_complete ? NSURLSessionResponseCancel : NSURLSessionResponseAllow);
}
- (void)consume:(NSData *)body {
    NSDictionary *frame = dict(parse(body));
    if (_event && frame[@"method"]) return; // Never execute server requests.
    if (![frame[@"jsonrpc"] isEqual:@"2.0"] || frame[@"method"] || flag(frame[@"id"],YES) ||
        ![frame[@"id"] isEqual:@(self.identifier)] || !dict(frame[@"result"])) {
        [self finish:frame[@"error"] ? @"服务拒绝了查询，请检查只读权限及参数。" : invalid];
        return;
    }
    if (frame[@"error"]) { [self finish:invalid]; return; }
    self.result = frame[@"result"];
    [self finish:nil];
}
- (void)URLSession:(NSURLSession *)session dataTask:(NSURLSessionDataTask *)task didReceiveData:(NSData *)data {
    if (_complete) return;
    NSUInteger start = _bytes.length;
    if (data.length > maxBytes-start) { [self finish:incomplete]; return; }
    [_bytes appendData:data];
    if (!_event) return;
    auto p = (const uint8_t *)_bytes.bytes;
    for (NSUInteger i=start; i<_bytes.length && !_complete; ++i) {
        if (p[i] != '\n' && p[i] != '\r') continue;
        if (p[i] == '\n' && i && p[i-1] == '\r') { _line = i+1; continue; }
        NSString *line = [[NSString alloc] initWithBytes:p+_line length:i-_line encoding:NSUTF8StringEncoding];
        _line = i+1;
        if (!line) { [self finish:invalid]; return; }
        if ([line hasPrefix:@"data:"]) [_event appendFormat:@"%@\n",[line substringFromIndex:5]];
        if (!line.length && _event.length) {
            [self consume:[_event dataUsingEncoding:NSUTF8StringEncoding]];
            [_event setString:@""];
        }
    }
}
- (void)URLSession:(NSURLSession *)session task:(NSURLSessionTask *)task didCompleteWithError:(NSError *)error {
    if (_complete) return;
    if (error) [self finish:@"无法连接任务服务，请检查网络、证书和地址。"];
    else if (_event) [self finish:incomplete];
    else [self consume:_bytes];
}
@end

// Accessed only on the main thread, including the check immediately before
// starting each POST and after every response.
@interface EETaskGrant : NSObject
@property(nonatomic, copy) BOOL (^valid)(void);
@property(nonatomic, strong) NSURLSessionTask *task;
@property(nonatomic) BOOL cancelled;
@end
@implementation EETaskGrant
@end

namespace {
bool approved(EETaskGrant *grant) {
    return !grant.cancelled && (!grant.valid || grant.valid()) && !grant.cancelled;
}
NSString *words(NSString *key) {
    NSString *s = [key stringByReplacingOccurrencesOfString:@"([a-z0-9])([A-Z])" withString:@"$1_$2"
        options:NSRegularExpressionSearch range:NSMakeRange(0,key.length)];
    return [s.lowercaseString stringByReplacingOccurrencesOfString:@"[^a-z0-9]+" withString:@"_"
        options:NSRegularExpressionSearch range:NSMakeRange(0,s.length)];
}
bool safeKeys(id obj, int depth=0) {
    if (depth>16) return false;
    for (NSString *key in dict(obj)) {
        if (key.length>128 || [key hasPrefix:@"__"] ||
            matches(words(key),@"(?:^|_)(?:actions?|ops?|operator|operations?|mode|method|verb|write|update|delete|create|edit|remove|"
                "patch|send|submit|save|apply|mutate|mutation|close|archive|assign|transition|notify|sync|execute|exec|commands?|cmd|"
                "script|code|sql|graphql|shell|tools?|webhook|url|uri|endpoint|http|https|proxy|callback|request|headers|authorization|"
                "token|password|secret|redirect|mark)(?:_|$)") || !safeKeys(dict(obj)[key],depth+1)) return false;
    }
    for (id item in array(obj)) if (!safeKeys(item,depth+1)) return false;
    return true;
}
bool readable(NSString *name, NSDictionary *schema, NSDictionary *hints) {
    if (!matches(name,@"\\A[A-Za-z0-9_.-]{1,128}\\z") || ![schema[@"type"] isEqual:@"object"] || !safeKeys(schema) ||
        (hints[@"readOnlyHint"] && !flag(hints[@"readOnlyHint"],YES)) ||
        (hints[@"destructiveHint"] && !flag(hints[@"destructiveHint"],NO))) return false;
    NSString *key = words(name);
    if ([@[@"me",@"whoami",@"who_am_i",@"current_user",@"my_tasks"] containsObject:key]) return true;
    bool noun=false, verb=false;
    for (NSString *word in [key componentsSeparatedByString:@"_"]) {
        if (matches(word,@"^(get|list|search|read|lookup|find|query|fetch|describe|show|count)$")) verb=true;
        else if (matches(word,@"^(accounts?|users?|members?|profiles?|identity|me|tasks?|issues?|tickets?|work|items?|workitems?|"
              "bugs?|defects?|requirements?|stories|story|cases?|projects?|sprints?|iterations?|milestones?|teams?|boards?|comments?|"
              "statuses|status|priorities|priority|categories|labels?|tags?|fields?|metadata|details?|activity|activities|history|"
              "progress|summary|summaries|overview|inbox|backlog|assignees?|assignments?|workspaces?|people)$")) noun=true;
        else if (!matches(word,@"^(my|mine|current|own|self|by|for|of|id|ids|number|key|name|title|info|all|active|open|"
              "closed|recent|assigned|to|due|overdue|today|pending|completed|related|parent|sub|batch|page|paginated|v[0-9]+)$")) return false;
    }
    return noun && !matches(key,@"^(open|comment)_") && (verb || (flag(hints[@"readOnlyHint"],YES) &&
        matches(key,@"^(current|my)_|_(details?|overview|summary)$")));
}
NSString *toolFor(NSString *role, NSArray *names) {
    NSDictionary *roles = @{
        @"当前用户":@[@"current_user",@"get_current_user",@"me",@"whoami",@"who_am_i",@"get_me"],
        @"需求":@[@"requirement_list",@"list_requirements",@"search_requirements"],
        @"需求详情":@[@"requirement_get",@"get_requirement"],
        @"Bug":@[@"defect_list",@"list_defects",@"search_defects",@"bug_list",@"list_bugs"],
        @"Bug详情":@[@"defect_get",@"get_defect",@"bug_get",@"get_bug"],
        @"迭代":@[@"iteration_list",@"list_iterations",@"sprint_list",@"list_sprints"]};
    for (NSString *candidate in roles[role]) {
        if ([names containsObject:candidate]) return candidate;
        NSString *found=nil;
        for (NSString *name in names) if ([words(name) isEqual:candidate]) {
            if (found) { found=nil; break; }
            found=name;
        }
        if (found) return found;
    }
    return nil;
}

struct Client {
    NSURL *url;
    NSString *token;
    EETaskGrant *grant;
    NSString *version = nil, *session = nil;
    NSInteger sequence = 0;
    NSMutableDictionary *tools = [NSMutableDictionary dictionary];
    dispatch_time_t deadline = dispatch_time(DISPATCH_TIME_NOW, 45 * NSEC_PER_SEC);

    NSDictionary *post(NSString *method, NSDictionary *params = nil) {
        BOOL notify = [method isEqual:@"notifications/initialized"];
        EETaskReply *reply = [EETaskReply new];
        reply.done = dispatch_semaphore_create(0);
        reply.notification = notify;
        reply.identifier = ++sequence;
        NSMutableDictionary *body = [@{@"jsonrpc":@"2.0",@"method":method} mutableCopy];
        if (!notify) body[@"id"] = @(sequence);
        if (params) body[@"params"] = params;
        NSMutableURLRequest *request = [NSMutableURLRequest requestWithURL:url];
        request.HTTPMethod = @"POST";
        request.HTTPBody = encode(body);
        checkTask(request.HTTPBody.length && request.HTTPBody.length <= 32768);
        [request setValue:@"application/json" forHTTPHeaderField:@"Content-Type"];
        [request setValue:@"application/json, text/event-stream" forHTTPHeaderField:@"Accept"];
        [request setValue:[@"Bearer " stringByAppendingString:token] forHTTPHeaderField:@"Authorization"];
        if (version) [request setValue:version forHTTPHeaderField:@"MCP-Protocol-Version"];
        if (session) [request setValue:session forHTTPHeaderField:@"Mcp-Session-Id"];
        NSURLSessionConfiguration *config = NSURLSessionConfiguration.ephemeralSessionConfiguration;
        config.HTTPShouldSetCookies = NO;
        config.HTTPCookieStorage = nil;
        config.URLCredentialStorage = nil;
        config.URLCache = nil;
        config.timeoutIntervalForRequest = 15;
#ifdef EE_TASK_TESTS
        Class fixture = NSClassFromString(@"EETaskFixture");
        checkTask(fixture != Nil);
        config.protocolClasses = @[fixture];
#endif
        NSURLSession *transport = [NSURLSession sessionWithConfiguration:config delegate:reply delegateQueue:nil];
        NSURLSessionDataTask *task = [transport dataTaskWithRequest:request];
        __block BOOL allowed = NO;
        dispatch_sync(dispatch_get_main_queue(), ^{
            if ((allowed = approved(grant))) {
                grant.task = task;
                [task resume];
            }
        });
        bool timeout = allowed && dispatch_semaphore_wait(reply.done,deadline) != 0;
        [transport invalidateAndCancel];
        dispatch_sync(dispatch_get_main_queue(), ^{
            grant.task = nil;
            allowed = allowed && approved(grant);
        });
        checkTask(allowed,revoked);
        checkTask(!timeout,@"任务服务连接超时。");
        if (reply.status == 404 && session) throw Expired{};
        checkTask(!reply.error,reply.error);
        if ([method isEqual:@"initialize"] && reply.sessionID) {
            checkTask(matches(reply.sessionID,@"\\A[!-~]{1,2048}\\z"));
            session = reply.sessionID;
        }
        return reply.result;
    }
    void discover() {
        version = session = nil;
        [tools removeAllObjects];
        NSDictionary *hello = post(@"initialize",@{@"protocolVersion":@"2025-11-25",@"capabilities":@{},
            @"clientInfo":@{@"name":@"eevee-ime",@"version":@"1.0"}});
        version = str(hello[@"protocolVersion"]);
        checkTask(([version isEqual:@"2025-11-25"] || [version isEqual:@"2025-06-18"]) &&
                dict(dict(hello[@"capabilities"])[@"tools"]),unavailable);
        post(@"notifications/initialized");
        NSMutableSet *names = [NSMutableSet set], *cursors = [NSMutableSet set];
        NSString *cursor = nil;
        NSUInteger bytes = 0;
        for (;;) {
            NSDictionary *page = post(@"tools/list",cursor ? @{@"cursor":cursor} : nil);
            NSArray *entries = array(page[@"tools"]);
            bytes += encode(page).length;
            checkTask(entries && bytes <= maxBytes && names.count+entries.count <= 512);
            for (id entry in entries) {
                NSDictionary *tool = dict(entry);
                NSString *name = str(tool[@"name"]);
                checkTask(name.length && ![names containsObject:name]);
                [names addObject:name];
                NSDictionary *hints = dict(tool[@"annotations"]), *schema = dict(tool[@"inputSchema"]);
                if ((tool[@"annotations"] && !hints) || !readable(name,schema,hints)) continue;
                tools[name] = schema;
            }
            if (!page[@"nextCursor"] || page[@"nextCursor"] == NSNull.null) break;
            cursor = str(page[@"nextCursor"]);
            checkTask(cursor.length && cursor.length <= 4096 && ![cursors containsObject:cursor] && cursors.count<31);
            [cursors addObject:cursor];
        }
    }
    id call(NSString *name, NSDictionary *args) {
        NSDictionary *schema = tools[name];
        checkTask(schema && safeKeys(args),unavailable);
        if (schema[@"required"]) checkTask(array(schema[@"required"]));
        for (id key in schema[@"required"]) checkTask(str(key).length && args[key],@"查询需要其他参数，请在原系统核对。");
        NSDictionary *result = post(@"tools/call",@{@"name":name,@"arguments":args});
        checkTask(!result[@"isError"] || flag(result[@"isError"],NO),@"查询失败，请核对只读权限和参数。");
        id data = result[@"structuredContent"];
        if (dict(data) || array(data)) return data;
        NSMutableArray *parts = [NSMutableArray array];
        for (id block in array(result[@"content"])) {
            if (![dict(block)[@"type"] isEqual:@"text"]) continue;
            id item = parse([str(dict(block)[@"text"]) dataUsingEncoding:NSUTF8StringEncoding]);
            checkTask(dict(item) || array(item));
            [parts addObject:item];
        }
        checkTask(parts.count > 0);
        return parts.count == 1 ? parts.firstObject : parts;
    }
};

id field(NSDictionary *row, NSArray *keys) {
    for (NSString *key in keys) if (row[key] && row[key] != NSNull.null) return row[key];
    return nil;
}
NSString *label(id item) {
    return dict(item) ? value(field(item,@[@"name",@"displayName",@"label",@"text",@"value",@"state"])) : value(item);
}
NSDictionary *identity(id obj) {
    for (int i=0;i<6;++i) {
        if (array(obj).count==1) { obj = [obj firstObject]; continue; }
        id next = field(dict(obj),@[@"user",@"currentUser",@"me",@"data",@"result"]);
        if (!dict(next) && !array(next)) break;
        obj = next;
    }
    return @{@"name":dict(obj) ? value(field(obj,@[@"displayName",@"name",@"fullName",@"username",@"login"])) : str(obj),
             @"id":value(field(dict(obj),@[@"userId",@"id",@"uid",@"accountId"]))};
}
NSArray *people(NSDictionary *row, BOOL req) {
    NSString *role = req ? @"owner" : @"assignee";
    id direct = row[role];
    if (direct == NSNull.null && !field(row,@[[role stringByAppendingString:@"Id"],[role stringByAppendingString:@"Name"]])) return @[];
    id raw = field(row,req ? @[@"owner",@"owners",@"assignee",@"assignees",@"responsible",@"assignedTo"] :
                                @[@"assignee",@"assignees",@"assignedTo",@"owner"]);
    if (array(raw)) {
        checkTask(array(raw).count <= 50,unknownOwner);
        NSMutableArray *result = [NSMutableArray array];
        for (id item in raw) [result addObject:identity(item)];
        return result;
    }
    NSMutableDictionary *p = [identity(raw) mutableCopy];
    id name = field(row,req ? @[@"ownerName",@"assigneeName",@"responsibleName"] : @[@"assigneeName",@"assignedToName",@"ownerName"]);
    id uid = field(row,req ? @[@"ownerId",@"assigneeId",@"responsibleId"] : @[@"assigneeId",@"assignedToId",@"ownerId"]);
    if (name) p[@"name"] = value(name);
    if (uid) p[@"id"] = value(uid);
    return @[p];
}
bool option(NSDictionary *fields, NSString *key, NSString *choice) {
    NSDictionary *s = dict(fields[key]);
    return s && (!s[@"type"] || [s[@"type"] isEqual:@"string"]) &&
           (!s[@"enum"] || [array(s[@"enum"]) containsObject:choice]);
}
NSInteger number(id x) {
    NSString *s = value(x);
    return matches(s,@"\\A[0-9]{1,9}\\z") ? s.integerValue : -1;
}
NSString *day(id x) {
    NSString *s = value(x);
    return matches(s,@"\\A[0-9]{4}-(?:0[1-9]|1[0-2])-(?:0[1-9]|[12][0-9]|3[01])(?:[T ]|\\z)") ?
        [s substringToIndex:10] : @"";
}

// Local profile templates are JSON data. Placeholders substitute values only,
// never parameter names or JSON syntax. Revalidate after loading from Keychain.
NSString *const invalidConfig = @"请检查模板和字段映射。模板须为只读 JSON 对象，留空传入 {}。";
NSDictionary *object(NSString *text) {
    if (!text.length) return @{};
    checkTask(text.length<=16384,invalidConfig);
    NSDictionary *result = dict(parse([text dataUsingEncoding:NSUTF8StringEncoding]));
    checkTask(result,invalidConfig);
    return result;
}
id path(id obj, NSString *key) {
    for (NSString *part in [key componentsSeparatedByString:@"."]) {
        if (dict(obj)) obj = dict(obj)[part];
        else {
            NSInteger index=number(part);
            if (index<0 || (NSUInteger)index>=array(obj).count) return nil;
            obj=array(obj)[index];
        }
    }
    return obj==NSNull.null ? nil : obj;
}
NSNumber *integerID(NSString *text) {
    checkTask(matches(text,@"\\A-?(0|[1-9][0-9]{0,18})\\z") && [@(text.longLongValue).stringValue isEqual:text],
              @"编号无法转换成整数，请检查参数和编号映射。");
    return @(text.longLongValue);
}
id expand(id obj, NSDictionary *params, NSUInteger &budget, NSMutableSet *used) {
    if (dict(obj)) {
        NSMutableDictionary *result=[NSMutableDictionary dictionary];
        for (NSString *key in dict(obj)) {
            checkTask(!matches(key,@"[{}]"),invalidConfig);
            result[key]=expand(dict(obj)[key],params,budget,used);
        }
        return result;
    }
    if (array(obj)) {
        NSMutableArray *result=[NSMutableArray array];
        for (id item in array(obj)) [result addObject:expand(item,params,budget,used)];
        return result;
    }
    if (!str(obj).length) return obj;
    NSString *text=obj;
    NSRegularExpression *re=[NSRegularExpression regularExpressionWithPattern:@"\\{([^{}]+)\\}" options:0 error:nullptr];
    NSArray *all=[re matchesInString:text options:0 range:NSMakeRange(0,text.length)];
    NSMutableString *out=text.mutableCopy;
    for (NSTextCheckingResult *match in all.reverseObjectEnumerator) {
        NSString *key=[text substringWithRange:[match rangeAtIndex:1]];
        bool integer=[key hasSuffix:@":int"];
        if (integer) key=[key substringToIndex:key.length-4];
        NSString *replacement=params[key];
        [used addObject:key];
        checkTask(replacement && (replacement.length || [key isEqual:@"query"]),@"占位符不可用，请核对当前用户、任务编号和参数模板。");
        if (integer) {
            checkTask(match.range.length==text.length && ![key isEqual:@"query"],invalidConfig);
            return integerID(replacement);
        }
        checkTask(replacement.length<=budget,invalidConfig);
        budget-=replacement.length;
        [out replaceCharactersInRange:match.range withString:replacement];
    }
    return out;
}
NSDictionary *arguments(NSString *text, NSDictionary *params, NSMutableSet *used=nil) {
    NSDictionary *obj=object(text);
    checkTask(safeKeys(obj),invalidConfig);
    NSUInteger budget=32768;
    return expand(obj,params,budget,used);
}
// Check the decoded values, including placeholders written with JSON escapes.
NSSet *parameters(NSString *text) {
    NSMutableSet *used=[NSMutableSet set];
    arguments(text,@{@"id":@"1",@"userId":@"1",@"query":@""},used);
    return used;
}
void validate(NSDictionary *config, NSArray *names, NSString *token) {
    if (!config) return;
    checkTask(dict(config),invalidConfig);
    for (NSString *k in config) checkTask([config[k] isKindOfClass:NSString.class] && ![config[k] containsString:token],invalidConfig);
    for (NSString *role in @[@"list",@"user",@"detail"]) {
        NSString *name=str(config[role]);
        if (!name.length && ![role isEqual:@"list"]) continue;
        checkTask([names containsObject:name],unavailable);
    }
    arguments(config[@"userArgs"],@{});
    NSMutableDictionary *sample=[@{@"query":@"示例"} mutableCopy];
    if (str(config[@"user"]).length) sample[@"userId"]=@"1";
    arguments(config[@"listArgs"],sample);
    if (str(config[@"detail"]).length) {
        [sample removeObjectForKey:@"query"];
        sample[@"id"]=@"1";
        NSMutableSet *used=[NSMutableSet set];
        arguments(config[@"detailArgs"],sample,used);
        checkTask([used containsObject:@"id"],@"详情工具需配置 {id} 或 {id:int}。");
    }
    NSDictionary *paths=object(config[@"fields"]);
    for (NSString *key in paths) {
        NSString *s=str(paths[key]);
        checkTask([@[@"items",@"id",@"title",@"assignee",@"assigneeId",@"status",@"priority",@"start",@"due",@"body"] containsObject:key] &&
            s.length && s.length<=256 && [s componentsSeparatedByString:@"."].count<=10 && !matches(s,@"^\\.|\\.$|\\.\\.|[\\p{Cc}]"),invalidConfig);
    }
}

NSString *detailKey(NSDictionary *schema) {
    NSDictionary *props=dict(schema[@"properties"]);
    NSArray *keys=@[@"requirementId",@"defectId",@"bugId",@"taskId",@"issueId",@"id",@"displayId",@"number",@"key",
                    @"ticketId",@"workItemId",@"storyId",@"issueKey",@"taskKey",@"requirementKey",@"defectKey"];
    for (NSString *key in array(schema[@"required"])) if ([keys containsObject:key]) return key;
    for (NSString *key in keys) if (dict(props[key])) return key;
    return schema && !props.count && !flag(schema[@"additionalProperties"],NO) ? @"id" : nil;
}
NSArray *unpack(id result, NSDictionary *paths, bool detail) {
    id obj=!detail && paths[@"items"] ? path(result,paths[@"items"]) : result;
    for (int i=0;i<8 && dict(obj);++i) {
        id next=field(obj,detail ? @[@"task",@"issue",@"ticket",@"item",@"defect",@"requirement",@"workItem",@"bug",@"story"] :
            @[@"items",@"rows",@"tasks",@"issues",@"tickets",@"records",@"results",@"nodes",@"list",@"defects",@"requirements",
              @"iterations",@"sprints",@"workItems",@"bugs",@"stories"]);
        if (!next && !field(obj,@[@"id",@"title",@"summary",@"subject",@"name"])) next=field(obj,@[@"data",@"result"]);
        if (!array(next) && !dict(next)) break;
        obj=next;
    }
    checkTask(dict(obj) || array(obj),@"未识别到结果，请检查列表字段映射。");
    return array(obj) ?: @[obj];
}
NSString *bounded(NSString *s, NSUInteger limit=256) {
    return s.length<=limit ? s : [[s substringToIndex:[s rangeOfComposedCharacterSequenceAtIndex:limit].location] stringByAppendingString:@"…"];
}
NSString *identifier(id obj) {
    NSString *s=value(obj);
    return s.length<=512 && !matches(s,@"[\\p{Cc}\\p{Cf}]") ? s : @"";
}
bool dueIn(NSString *s, EETaskDate filter) {
    if (filter==EETaskAny) return true;
    if (!s.length) return false;
    NSCalendar *calendar=[[NSCalendar alloc] initWithCalendarIdentifier:NSCalendarIdentifierGregorian];
    calendar.firstWeekday=2;
    NSDateFormatter *formatter=[NSDateFormatter new];
    formatter.locale=[NSLocale localeWithLocaleIdentifier:@"en_US_POSIX"];
    formatter.calendar=calendar;
    formatter.dateFormat=@"yyyy-MM-dd";
    NSDate *due=[formatter dateFromString:s], *today=[calendar startOfDayForDate:NSDate.date];
    if (!due) return false;
    if (filter==EETaskOverdue) return [due compare:today]==NSOrderedAscending;
    if (filter==EETaskToday) return [calendar isDate:due inSameDayAsDate:today];
    return [calendar isDate:due equalToDate:today toUnitGranularity:NSCalendarUnitWeekOfYear];
}

// Keep these rows in the workspace only. They can contain raw descriptions,
// internal IDs and names. Never pass them into Report or the model path.
NSDictionary *localRow(NSDictionary *row, NSString *kind, NSDictionary *paths, NSString *key, NSDictionary *target,
                       EETaskDate filter, NSString *keyword) {
    checkTask(row,invalid);
    auto get=[&](NSString *name, NSArray *aliases) -> id {
        return paths[name] ? path(row,paths[name]) : field(row,aliases);
    };
    NSString *due=day(get(@"due",@[@"dueAt",@"dueDate",@"deadline",@"endAt",@"endDate",@"endTime",@"due",@"endsAt"]));
    if (!dueIn(due,filter)) return nil;
    NSString *start=day(get(@"start",@[@"startAt",@"startDate",@"startTime"]));
    NSString *rid=identifier(get(@"id",@[@"id",@"taskId",@"requirementId",@"defectId",@"issueId",@"ticketId",@"bugId",@"iterationId",@"sprintId",@"key",@"displayId",@"number"]));
    NSString *display=identifier(field(row,@[@"displayId",@"number",@"key"]));
    NSString *selection=([@[@"displayId",@"number",@"key"] containsObject:key ?: @""] || [key hasSuffix:@"Key"]) ? display : rid;
    NSString *title=bounded(label(get(@"title",@[@"title",@"summary",@"subject",@"taskName",@"name",@"iterationName",@"sprintName"])));
    NSString *status=bounded(label(get(@"status",@[@"currentStateName",@"currentState",@"statusName",@"status",@"state",@"stage"])));
    NSString *priority=bounded(label(get(@"priority",@[@"priorityName",@"priority",@"severity"])));
    NSString *body=bounded(label(get(@"body",@[@"goal",@"description",@"body",@"content",@"note",@"noteHtml",@"descriptionHtml",@"objective",@"text",@"details",@"contentHtml"])),32768);
    body=[body stringByReplacingOccurrencesOfString:@"<[^<>]{1,512}>" withString:@" " options:NSRegularExpressionSearch range:NSMakeRange(0,body.length)];
    body=value(body);
    checkTask(title.length || rid.length || body.length,@"未识别到任务字段，请检查映射。");
    NSArray *owners=people(row,[kind isEqual:@"需求"]);
    if (paths[@"assignee"] || paths[@"assigneeId"]) {
        NSDictionary *owner=paths[@"assignee"] ? identity(path(row,paths[@"assignee"])) : [owners firstObject];
        NSString *uid=paths[@"assigneeId"] ? identifier(path(row,paths[@"assigneeId"])) : str(owner[@"id"]);
        owners=@[@{@"name":str(owner[@"name"]),@"id":uid}];
    }
    NSMutableArray *names=[NSMutableArray array];
    bool keep=!target;
    for (NSDictionary *person in owners) {
        NSString *uid=person[@"id"], *name=person[@"name"];
        if (name.length) [names addObject:bounded(name)];
        if (uid.length && str(target[@"id"]).length) keep |= [uid isEqual:target[@"id"]];
        else if (name.length) keep |= [name isEqual:target[@"name"]];
    }
    if (!keep) return nil;
    NSMutableArray *parts=[NSMutableArray arrayWithObject:kind];
    NSString *number=display.length ? display : rid;
    if (number.length) [parts addObject:[@"#" stringByAppendingString:number]];
    [parts addObject:title.length ? title : @"未命名"];
    NSString *heading=[parts componentsJoinedByString:@" · "];
    for (NSString *s in @[status,priority,[names componentsJoinedByString:@"、"]]) if (s.length) [parts addObject:s];
    if (start.length) [parts addObject:[@"开始 " stringByAppendingString:start]];
    if (due.length) [parts addObject:[@"截止 " stringByAppendingString:due]];
    NSString *summary=[parts componentsJoinedByString:@" · "];
    if (keyword.length && ![summary localizedCaseInsensitiveContainsString:keyword] &&
        ![body localizedCaseInsensitiveContainsString:keyword]) return nil;
    return @{@"kind":kind,@"title":heading,@"summary":summary,@"body":body,@"identifier":key.length ? selection : @"",
             @"parameter":key ?: @"",@"id":rid,@"display":display};
}

struct Report {
    NSDictionary *target;
    BOOL selfOnly;
    NSMutableArray *rows = [NSMutableArray array];
    NSMutableSet *names = [NSMutableSet set], *hidden = [NSMutableSet set];
    bool uncertain = false;

    void add(NSDictionary *row, BOOL req, bool mine, bool open) {
        checkTask(row,incomplete);
        id raw = field(row,req ? @[@"currentStateName",@"currentState",@"statusName",@"status",@"state",@"stage"] :
                                 @[@"statusName",@"status",@"state",@"stage"]);
        for (NSString *key in @[@"done",@"completed",@"closed",@"isDone",@"isClosed",@"isCompleted",@"isTerminal",@"isArchived"])
            if (flag(row[key],YES) || flag(dict(raw)[key],YES)) return;
        if (field(row,@[@"closedAt",@"completedAt",@"archivedAt"])) return;
        NSString *status = label(raw);
        NSString *state = [status stringByReplacingOccurrencesOfString:@"[\\s_-]" withString:@""
            options:NSRegularExpressionSearch range:NSMakeRange(0,status.length)].lowercaseString;
        if (matches(state,@"^(closed|resolved|fixed|completed|done|archived|cancelled|canceled|rejected|duplicate|invalid|"
                           "已?(完成|关闭|修复|解决|取消|上线|归档|作废|拒绝|废弃)|无效|重复|无需处理|无需修复|不予解决)$")) return;
        bool keep = false;
        for (NSDictionary *owner in people(row,req)) {
            NSString *uid = owner[@"id"], *name = owner[@"name"];
            [hidden addObjectsFromArray:@[uid,name]];
            if (name.length && [name isEqual:target[@"name"]] && uid.length) [names addObject:uid];
            if (uid.length && str(target[@"id"]).length) {
                keep |= [uid isEqual:target[@"id"]];
            } else if (name.length && str(target[@"name"]).length) {
                if ([name isEqual:target[@"name"]]) { keep = true; uncertain = true; }
            } else { checkTask(mine,unknownOwner); keep = true; }
        }
        if (!keep) return;
        checkTask(open || flag(row[@"isDone"],NO) ||
            matches(state,@"^(open|active|new|pending|assigned|inprogress|todo|reopened|backlog|doing|testing|"
                          "未(开始|完成|关闭|解决|处理)|待(办|处理|完成|确认|排期|开发|修复|解决|测试|验证|验收|上线|评审|跟进)|"
                          "(进行|处理|开发|评审|测试|验证|修复|验收|设计|联调)中|新建|已(分配|确认|激活|重开)|重新打开)$"),
            @"部分事项的完成状态不明确，请在原系统核对。");
        checkTask(rows.count<200,@"符合条件的事项过多，请分开查询需求和 Bug。");
        [rows addObject:@{@"类型":req ? @"需求" : @"Bug", @"编号":value(field(row,@[@"displayId",@"number"])),
            @"标题":str(field(row,@[@"title",@"summary",@"subject",@"name"])), @"状态":status,
            @"优先级":label(field(row,@[@"priorityName",@"priority",@"severity"])),
            @"开始日期":day(field(row,@[@"startAt",@"startDate",@"startTime"])),
            @"截止日期":day(field(row,@[@"dueAt",@"dueDate",@"deadline",@"endAt",@"endDate"]))}];
    }
    void load(Client &client, BOOL req) {
        NSString *tool = req ? @"requirement_list" : @"defect_list";
        NSDictionary *schema = client.tools[tool], *fields = dict(schema[@"properties"]);
        NSMutableDictionary *args = [NSMutableDictionary dictionary];
        NSString *role = req ? @"owned" : @"assigned", *key = req ? @"ownerId" : @"assigneeId";
        bool open = option(fields,@"scope",@"open"), mine = selfOnly && option(fields,@"mine",role);
        if (open) args[@"scope"] = @"open";
        if (req && option(fields,@"view",@"all")) args[@"view"] = @"all";
        if (mine) args[@"mine"] = role;
        else if (selfOnly && str(target[@"id"]).length) {
            NSString *type = str(dict(fields[key])[@"type"]);
            if ([type isEqual:@"string"]) args[key] = target[@"id"];
            if ([type isEqual:@"array"]) args[key] = @[target[@"id"]];
        }
        NSInteger limit = -1, count = 0;
        if (dict(fields[@"limit"])) {
            NSInteger top = number(dict(fields[@"limit"])[@"maximum"]);
            limit = top>0 ? MIN(top,200) : 100;
            args[@"limit"] = @(limit);
        }
        NSMutableSet *cursors = [NSMutableSet set], *ids = [NSMutableSet set];
        for (int page=0;page<20;page++) @autoreleasepool {
            id obj = client.call(tool,args);
            NSMutableDictionary *meta = [NSMutableDictionary dictionary];
            for (int i=0;i<6 && dict(obj);++i) {
                [meta addEntriesFromDictionary:obj];
                NSDictionary *info = dict(field(obj,@[@"pagination",@"pageInfo",@"page"]));
                if (info) [meta addEntriesFromDictionary:info];
                obj = field(obj,@[req ? @"requirements" : @"defects",@"items",@"rows",@"records",@"list",@"results",@"nodes",@"data",@"result"]);
            }
            NSArray *items = array(obj);
            count += items.count;
            checkTask(items && count<=2000,incomplete);
            for (id item in items) {
                NSString *uid = value(field(dict(item),@[@"id",@"requirementId",@"defectId"]));
                if (uid.length) [hidden addObject:uid];
                else uid = value(dict(item)[@"displayId"]);
                if (uid.length) { checkTask(![ids containsObject:uid],incomplete); [ids addObject:uid]; }
                add(dict(item),req,mine,open);
            }
            id next = field(meta,@[@"nextCursor",@"nextPageCursor",@"next_cursor"]);
            id more = field(meta,@[@"hasMore",@"hasNextPage",@"hasNext",@"truncated"]);
            NSInteger total = number(field(meta,@[@"total",@"totalCount"]));
            if (!next || [next isEqual:@""]) {
                NSInteger hint = number(field(meta,@[@"pageSize",@"limit"]));
                if (hint<=0) hint = limit;
                bool ended = flag(more,NO) || total==count || meta[@"nextCursor"] || meta[@"next_cursor"];
                checkTask(!flag(more,YES) && (total<0 || total==count) && !field(meta,@[@"nextPage",@"nextPageToken"]) &&
                    (ended || (hint>0 ? (NSInteger)items.count<hint : !field(fields,@[@"cursor",@"page",@"pageNumber",@"offset",@"pageSize"]))),incomplete);
                return;
            }
            checkTask(str(next).length && str(next).length<=4096 && dict(fields[@"cursor"]) && items.count &&
                    ![cursors containsObject:next] && !flag(more,NO),incomplete);
            [cursors addObject:next];
            args[@"cursor"] = next;
        }
        throw Failure{incomplete};
    }

    // Produce exactly six presentation fields. Never serialize raw records,
    // names, IDs, descriptions, tool metadata, endpoints or credentials.
    NSArray *render(BOOL req, BOOL bugs, NSString *token) {
        checkTask(names.count<=1 || (selfOnly && !uncertain),ambiguous);
        if (selfOnly && uncertain && str(target[@"id"]).length && names.count)
            checkTask([names containsObject:target[@"id"]],ambiguous);
        if (!rows.count) return @[@"本次返回的列表中未找到符合条件的未完成事项。",@""];
        [hidden addObjectsFromArray:target.allValues];
        NSRegularExpression *sensitive = [NSRegularExpression regularExpressionWithPattern:
            @"(?:[a-z][a-z0-9+.-]{0,24}://|//|www\\.|mailto:|[a-z]:\\\\|\\\\\\\\)[^\\s<>，。；]+|"
             "[a-z0-9._%+-]*@[^\\s，。；]+|(?:[a-z0-9-]{1,64}\\.)+[a-z]{2,24}\\b[^\\s，。；]*|(?:\\d{1,3}\\.){3}\\d{1,3}|"
             "Bearer\\s+\\S+|(?:token|secret|password|api[_-]?key)\\s*[:=]\\s*\\S+|[A-Za-z0-9_=-]{24,}|[0-9]{11,}|<[^<>]*>|[\\p{Cc}\\p{Cf}]"
            options:NSRegularExpressionCaseInsensitive error:nullptr];
        checkTask(sensitive);
        auto clean = [&](NSString *s, NSUInteger size) -> NSString * {
            checkTask(![s containsString:token] && s.length<=4096,@"返回字段可能含敏感信息，已停止处理。");
            s = [sensitive stringByReplacingMatchesInString:s options:0 range:NSMakeRange(0,s.length) withTemplate:@" "];
            for (NSString *word in hidden) if (word.length>=2 && [s containsString:word])
                s = [s stringByReplacingOccurrencesOfString:word withString:@"…"];
            s = value(s);
            return s.length<=size ? s : [[s substringToIndex:[s rangeOfComposedCharacterSequenceAtIndex:size].location] stringByAppendingString:@"…"];
        };
        NSMutableDictionary *output = [NSMutableDictionary dictionary];
        NSMutableArray *lines = [NSMutableArray array];
        for (NSString *kind in @[@"需求",@"Bug"]) {
            if ([kind isEqual:@"需求"] ? !req : !bugs) continue;
            NSMutableArray *cells = [NSMutableArray array], *summary = [NSMutableArray array];
            for (NSDictionary *row in rows) if ([row[@"类型"] isEqual:kind]) {
                NSMutableDictionary *cell = [NSMutableDictionary dictionary];
                NSMutableArray *parts = [NSMutableArray array];
                for (NSString *key in @[@"编号",@"标题",@"状态",@"优先级",@"开始日期",@"截止日期"]) {
                    NSString *s = row[key], *prefix = @"";
                    if ([key isEqual:@"编号"]) {
                        if (!matches(s,@"\\A(?:[A-Za-z]{1,8}[-_]?)?[0-9]{1,10}\\z")) continue;
                        prefix = @"#";
                    } else if ([key isEqual:@"开始日期"]) prefix = @"开始 ";
                    else if ([key isEqual:@"截止日期"]) prefix = @"截止 ";
                    else {
                        BOOL title = [key isEqual:@"标题"];
                        s = clean(s,title ? 128 : 24);
                        if (title && !s.length) s = @"未命名";
                    }
                    if (s.length) { cell[key] = s; [parts addObject:[prefix stringByAppendingString:s]]; }
                }
                [cells addObject:cell];
                [summary addObject:[@"• " stringByAppendingString:[parts componentsJoinedByString:@" · "]]];
            }
            output[kind] = cells;
            [lines addObject:[NSString stringWithFormat:@"未完成%@ %lu 项",kind,(unsigned long)cells.count]];
            [lines addObjectsFromArray:summary];
        }
        NSString *json = [[NSString alloc] initWithData:encode(output) encoding:NSUTF8StringEncoding];
        checkTask(json.length && json.length<=24000 && ![json containsString:token],@"请分开查询需求和 Bug，或在原系统中查看。");
        return @[[lines componentsJoinedByString:@"\n"],json];
    }
};

NSArray *browse(Client &client, NSDictionary *mapping, NSArray *kinds, NSString *person, NSString *keyword, EETaskDate date) {
    NSArray *names=client.tools.allKeys;
    NSDictionary *paths=object(mapping[@"fields"]);
    NSMutableArray *rows=[NSMutableArray array];
    bool mine=person && !person.length;
    NSDictionary *target=person ? @{@"id":@"",@"name":person} : nil;
    NSSet *listParameters=parameters(mapping[@"listArgs"]);
    bool needUser=mine || [listParameters containsObject:@"userId"];
    NSMutableDictionary *requiredIDs=[NSMutableDictionary dictionary];
    if (!mapping) for (NSString *kind in kinds) {
        NSString *list=toolFor(kind,names);
        checkTask(list.length,unavailable);
        for (NSString *key in array(client.tools[list][@"required"])) {
            if (![@[@"userId",@"ownerId",@"assigneeId",@"assignedToId"] containsObject:key]) continue;
            needUser=true;
            requiredIDs[list]=key;
            break;
        }
    }
    NSDictionary *account=nil;
    if (needUser) {
        NSString *user=mapping ? mapping[@"user"] : toolFor(@"当前用户",names);
        checkTask(user.length,@"没有当前用户工具，请选择不限负责人或指定姓名。");
        account=identity(client.call(user,arguments(mapping[@"userArgs"],@{})));
        checkTask(str(account[@"id"]).length || str(account[@"name"]).length,@"当前用户的姓名和编号均为空。");
        if (mine) target=account;
    }
    NSUInteger count=0;
    for (NSString *kind in kinds) {
        NSString *list=mapping ? mapping[@"list"] : toolFor(kind,names);
        NSString *detail=mapping ? mapping[@"detail"] : toolFor([kind stringByAppendingString:@"详情"],names);
        checkTask(list.length && (!mapping || [kind isEqual:@"任务"]),unavailable);
        NSString *key=detail.length ? (mapping ? @"id" : detailKey(client.tools[detail])) : nil;
        NSMutableDictionary *args=[NSMutableDictionary dictionary];
        bool remote=false;
        if (mapping) {
            [args addEntriesFromDictionary:arguments(mapping[@"listArgs"],@{@"query":keyword,@"userId":str(account[@"id"])})];
            remote=[listParameters containsObject:@"query"];
        } else {
            NSDictionary *props=dict(client.tools[list][@"properties"]);
            NSString *keyID=requiredIDs[list];
            if (keyID) {
                NSString *uid=identifier(account[@"id"]);
                checkTask(uid.length,@"列表需要当前用户编号，请检查当前用户工具。");
                NSString *type=str(dict(props[keyID])[@"type"]);
                args[keyID]=uid;
                if ([type isEqual:@"integer"] || [type isEqual:@"number"]) args[keyID]=integerID(uid);
                if ([type isEqual:@"array"]) args[keyID]=@[uid];
            }
            for (NSString *term in @[@"query",@"keyword",@"q",@"search",@"text",@"searchText",@"keywords",@"searchQuery",@"title"]) {
                if (!option(props,term,keyword)) continue;
                if (keyword.length || [array(client.tools[list][@"required"]) containsObject:term]) {
                    args[term]=keyword;
                    remote=true;
                }
                break;
            }
        }
        NSArray *items=unpack(client.call(list,args),paths,false);
        count+=items.count;
        checkTask(count<=500,@"本次结果超过 500 条，请缩小查询范围或调整参数。");
        for (id item in items) {
            NSDictionary *row=localRow(dict(item),kind,paths,key,target,date,remote ? @"" : keyword);
            if (row) [rows addObject:row];
        }
    }
    return rows;
}
NSString *details(Client &client, NSDictionary *mapping, NSDictionary *selection) {
    NSString *kind=str(selection[@"kind"]), *rid=identifier(selection[@"identifier"]);
    NSString *tool=mapping ? mapping[@"detail"] : toolFor([kind stringByAppendingString:@"详情"],client.tools.allKeys);
    checkTask(tool.length && rid.length && ![kind isEqual:@"迭代"],unavailable);
    NSDictionary *args;
    if (mapping) {
        NSMutableDictionary *params=[@{@"id":rid} mutableCopy];
        if ([parameters(mapping[@"detailArgs"]) containsObject:@"userId"])
            params[@"userId"]=identity(client.call(mapping[@"user"],arguments(mapping[@"userArgs"],@{})))[@"id"];
        args=arguments(mapping[@"detailArgs"],params);
    }
    else {
        NSDictionary *schema=client.tools[tool];
        NSString *key=detailKey(schema);
        checkTask(key.length && [key isEqual:selection[@"parameter"]],unavailable);
        NSString *type=str(dict(dict(schema[@"properties"])[key])[@"type"]);
        id param=rid;
        if ([type isEqual:@"integer"] || [type isEqual:@"number"]) param=integerID(rid);
        args=@{key:param};
    }
    NSDictionary *paths=object(mapping[@"fields"]);
    NSArray *items=unpack(client.call(tool,args),paths,true);
    checkTask(items.count==1,@"服务未返回唯一的任务详情。");
    NSDictionary *row=localRow(dict(items.firstObject),kind,paths,nil,nil,EETaskAny,@"");
    if (str(row[@"id"]).length && ![row[@"id"] isEqual:selection[@"id"]]) {
        checkTask(!mapping && str(selection[@"display"]).length && [selection[@"display"] isEqual:row[@"display"]] &&
                  ([row[@"id"] isEqual:row[@"display"]] || [selection[@"id"] isEqual:selection[@"display"]]),
                  @"返回的任务编号与选择不符，请检查详情工具和字段映射。");
    }
    return [NSString stringWithFormat:@"%@\n\n%@",row[@"summary"],str(row[@"body"]).length ? row[@"body"] : @"暂无正文。"];
}

typedef NSArray *(^TaskOperation)(Client &);
NSArray *perform(NSString *url, NSString *token, EETaskGrant *grant, NSArray *saved, NSDictionary *mapping, TaskOperation operation) {
    Client client{address(url,token),token,grant};
    for (int attempt=0;;++attempt) {
        try {
            client.discover();
            // Never pick up a newly advertised tool until the user retests.
            if (saved) for (NSString *key in client.tools.allKeys)
                if (![saved containsObject:key]) [client.tools removeObjectForKey:key];
            validate(mapping,client.tools.allKeys,token);
            return operation(client);
        } catch (const Expired &) {
            checkTask(!attempt,@"任务会话已过期，请重新查询。");
        }
    }
}
}

@implementation EETasks {
    NSString *_url, *_token;
    NSArray *_names;
    NSDictionary *_mapping;
    EETaskGrant *_grant;
}
- (instancetype)initWithEndpoint:(NSString *)url token:(NSString *)token {
    if ((self = [super init])) { _url = [url copy]; _token = [token copy]; }
    return self;
}
- (instancetype)initWithEndpoint:(NSString *)url token:(NSString *)token tools:(NSArray *)names mapping:(NSDictionary *)mapping {
    if ((self = [self initWithEndpoint:url token:token])) { _names=[names copy]; _mapping=[mapping copy]; }
    return self;
}
+ (NSString *)toolFor:(NSString *)role inNames:(NSArray *)names { return toolFor(role,names); }
+ (NSString *)validateMapping:(NSDictionary *)mapping names:(NSArray *)names token:(NSString *)token {
    try { validate(mapping,names,token); return @""; }
    catch (const Failure &failure) { return failure.message; }
}
- (void)cancel {
    _grant.cancelled = YES;
    [_grant.task cancel];
    _grant.valid = nil;
    _grant = nil;
}
- (void)dealloc { [self cancel]; }
- (void)run:(TaskOperation)operation valid:(BOOL (^)(void))valid finish:(void (^)(NSArray *, NSString *))finish {
    [self cancel];
    EETaskGrant *grant = [EETaskGrant new];
    grant.valid = valid;
    _grant = grant;
    NSString *url = _url, *token = _token;
    NSArray *saved=_names;
    NSDictionary *mapping=_mapping;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED,0), ^{
        @autoreleasepool {
            NSArray *result = nil;
            NSString *error = @"";
            try { result = perform(url,token,grant,saved,mapping,operation); }
            catch (const Failure &failure) { error = failure.message; }
            catch (...) { error = invalid; }
            dispatch_async(dispatch_get_main_queue(), ^{
                BOOL ok = approved(grant);
                grant.valid = nil;
                if (!grant.cancelled) finish(ok && result ? result : @[],ok ? error : revoked);
            });
        }
    });
}
- (void)discover:(void (^)(NSArray<NSString *> *, NSString *))completion {
    [self run:^NSArray *(Client &client) {
        return [client.tools.allKeys sortedArrayUsingSelector:@selector(compare:)];
    } valid:nil finish:completion];
}
- (void)queryPerson:(NSString *)name requirements:(BOOL)requirements bugs:(BOOL)bugs
              valid:(BOOL (^)(void))valid completion:(void (^)(NSString *, NSString *))completion {
    NSString *person=[name copy] ?: @"";
    BOOL automatic=!_mapping;
    [self run:^NSArray *(Client &client) {
        checkTask(automatic && (requirements || bugs) && (!requirements || client.tools[@"requirement_list"]) &&
                (!bugs || client.tools[@"defect_list"]),unavailable);
        BOOL mine = !person.length;
        NSDictionary *owner = mine ? identity(client.call(@"current_user",@{})) : @{@"name":value(person),@"id":@""};
        checkTask(str(owner[@"name"]).length || str(owner[@"id"]).length,@"无法识别查询对象，请明确指定负责人。");
        Report report{owner,mine};
        if (requirements) report.load(client,YES);
        if (bugs) report.load(client,NO);
        return report.render(requirements,bugs,client.token);
    } valid:valid ?: ^BOOL{ return NO; } finish:^(NSArray *result, NSString *error) {
        completion(result.firstObject ?: error,result.lastObject ?: @"");
    }];
}
- (void)browse:(NSArray<NSString *> *)kinds person:(NSString *)person keyword:(NSString *)keyword date:(EETaskDate)date
        valid:(BOOL (^)(void))valid completion:(void (^)(NSArray<NSDictionary *> *, NSString *))completion {
    NSDictionary *mapping=_mapping;
    [self run:^NSArray *(Client &client) {
        return browse(client,mapping,kinds,person,keyword,date);
    } valid:valid ?: ^BOOL{ return NO; } finish:^(NSArray *rows, NSString *error) {
        completion(rows,error);
    }];
}
- (void)detail:(NSDictionary *)selection valid:(BOOL (^)(void))valid completion:(void (^)(NSString *, NSString *))completion {
    NSDictionary *mapping=_mapping;
    [self run:^NSArray *(Client &client) {
        return @[details(client,mapping,selection)];
    } valid:valid ?: ^BOOL{ return NO; } finish:^(NSArray *result, NSString *error) {
        completion(result.firstObject ?: @"",error);
    }];
}
@end
