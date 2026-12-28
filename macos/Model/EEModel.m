#import "EEModel.h"
#import <Security/Security.h>
#import <signal.h>
#import <spawn.h>
#import <sys/socket.h>
#import <sys/wait.h>
#import <fcntl.h>
#import <unistd.h>
#import <errno.h>
#import <string.h>
#import <dispatch/dispatch.h>

static NSString *const EEEndpoint = @"EEModel.APIEndpoint";
static NSString *const EEModelName = @"EEModel.APIModel";
static NSString *const EEEnabled = @"EEModel.UseAPI";
static NSString *const EERules =
    @"你是输入法的纯文字生成模块。结合应用名和本条要求，给出按相关性排序、可以直接填入的单行文本。"
     "明确答案只给一项，有多种合理答案可给多项。不得执行操作、使用工具、访问网站或文件。"
     "只返回 JSON 对象，如 {\"choices\":[\"第一项\",\"第二项\"]}。不要说明、序号、换行或代码围栏。";
static const NSUInteger EEMaxBytes = 1024 * 1024;
typedef void (^EECompletion)(NSArray<NSString *> *, NSString *);

static NSString *stringValue(id value) {
    return [value isKindOfClass:NSString.class] ? value : @"";
}
static NSDictionary *dictionary(id value) {
    return [value isKindOfClass:NSDictionary.class] ? value : @{};
}
static NSString *trim(NSString *value) {
    return [value stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
}
static id decode(NSData *data) {
    return data.length ? [NSJSONSerialization JSONObjectWithData:data options:0 error:nil] : nil;
}
static NSData *encode(id object) {
    return [NSJSONSerialization dataWithJSONObject:object options:0 error:nil];
}
static NSString *input(NSString *prompt, NSString *app) {
    return [[NSString alloc] initWithData:encode(@{@"application":app, @"request":prompt})
                                 encoding:NSUTF8StringEncoding];
}

// Both transports use this parser. Never expose protocol fields, commentary,
// reasoning, or control characters (including paste-triggered line breaks).
static NSArray<NSString *> *parseChoices(NSString *reply) {
    NSString *text = trim(reply);
    if ([text hasPrefix:@"~~~"] || [text hasPrefix:@"```"]) {
        NSRange first = [text rangeOfString:@"\n"];
        if (first.location == NSNotFound || ![text hasSuffix:[text substringToIndex:3]] ||
            text.length < NSMaxRange(first)+3) return @[];
        text = trim([text substringWithRange:NSMakeRange(NSMaxRange(first), text.length-NSMaxRange(first)-3)]);
    }
    id value = decode([text dataUsingEncoding:NSUTF8StringEncoding]);
    if ([value isKindOfClass:NSDictionary.class]) value = value[@"choices"];
    if (![value isKindOfClass:NSArray.class]) return @[];
    NSMutableOrderedSet *choices = [NSMutableOrderedSet orderedSet];
    for (id candidate in value) {
        NSString *s = trim(stringValue(candidate));
        if (!s.length || [s rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location != NSNotFound ||
            [s rangeOfCharacterFromSet:NSCharacterSet.newlineCharacterSet].location != NSNotFound) continue;
        [choices addObject:s];
    }
    return choices.array;
}

static NSURL *apiURL(NSString *endpoint) {
    NSURLComponents *parts = [NSURLComponents componentsWithString:endpoint];
    if (![parts.scheme.lowercaseString isEqual:@"https"] || !parts.host.length ||
        parts.user || parts.password || parts.query || parts.fragment ||
        [endpoint rangeOfCharacterFromSet:NSCharacterSet.whitespaceAndNewlineCharacterSet].location != NSNotFound) return nil;
    return parts.URL;
}

// Keep exactly one endpoint-bound credential. Editing defaults cannot redirect
// the key to another host. No credential or prompt in defaults or process args.
static NSDictionary *keyQuery(void) {
    return @{(__bridge id)kSecClass:(__bridge id)kSecClassGenericPassword,
             (__bridge id)kSecAttrService:@"EEVEE-IME.macOS.ChatCompletions",
             (__bridge id)kSecAttrAccount:@"api"};
}
static NSString *readKey(NSString *endpoint) {
    NSMutableDictionary *query = [keyQuery() mutableCopy];
    query[(__bridge id)kSecReturnData] = @YES;
    CFTypeRef data = NULL;
    if (SecItemCopyMatching((__bridge CFDictionaryRef)query, &data) != errSecSuccess) return nil;
    NSDictionary *saved = dictionary(decode(CFBridgingRelease(data)));
    return [saved[@"endpoint"] isEqual:endpoint] ? stringValue(saved[@"key"]) : nil;
}
static BOOL writeKey(NSString *endpoint, NSString *key) {
    NSMutableDictionary *query = [keyQuery() mutableCopy];
    NSDictionary *attributes = @{(__bridge id)kSecValueData:encode(@{@"endpoint":endpoint, @"key":key})};
    OSStatus result = SecItemUpdate((__bridge CFDictionaryRef)query, (__bridge CFDictionaryRef)attributes);
    if (result == errSecItemNotFound) {
        [query addEntriesFromDictionary:attributes];
        result = SecItemAdd((__bridge CFDictionaryRef)query, NULL);
    }
    return result == errSecSuccess;
}

static NSArray<NSString *> *codexArguments(void) {
    NSMutableArray *args = [@[@"app-server", @"--stdio", @"-c", @"approval_policy=never",
        @"-c", @"sandbox_mode=read-only", @"-c", @"web_search=disabled",
        @"-c", @"model_reasoning_effort=low", @"-c", @"model_provider=openai",
        @"-c", @"project_doc_max_bytes=0", @"-c", @"history.persistence=none",
        @"-c", @"mcp_servers={}", @"-c", @"analytics.enabled=false"] mutableCopy];
    for (NSString *name in @[@"shell_tool", @"shell_snapshot", @"browser_use", @"computer_use",
         @"hooks", @"plugins", @"apps", @"image_generation", @"view_image", @"multi_agent",
         @"multi_agent_v2", @"memories", @"standalone_web_search", @"js_repl", @"in_app_browser"]) {
        [args addObjectsFromArray:@[@"-c", [NSString stringWithFormat:@"features.%@=false", name]]];
    }
    return args;
}

static NSDictionary *threadOptions(NSString *cwd) {
    return @{@"modelProvider":@"openai", @"cwd":cwd, @"ephemeral":@YES, @"sandbox":@"read-only",
             @"approvalPolicy":@"never", @"isolatedDynamicTools":@YES, @"dynamicTools":@[],
             @"environments":@[], @"useSearchMcp":@NO, @"baseInstructions":EERules};
}

static BOOL isIsolated(NSDictionary *result) {
    NSDictionary *thread = dictionary(result[@"thread"]);
    return [result[@"isolatedDynamicTools"] isEqual:@YES] && [thread[@"ephemeral"] isEqual:@YES] &&
           stringValue(thread[@"id"]).length > 0 && [result[@"modelProvider"] isEqual:@"openai"] &&
           [dictionary(result[@"sandbox"])[@"type"] isEqual:@"readOnly"] &&
           [result[@"approvalPolicy"] isEqual:@"never"] &&
           (!result[@"instructionSources"] || [result[@"instructionSources"] isEqual:@[]]);
}

// One private stdio server per command. A socket pair allows cancellation of
// both pending reads and writes without changing the IME's SIGPIPE disposition.
@interface EECodexSession : NSObject
- (NSString *)run:(NSString *)text error:(NSString **)message;
- (void)cancel;
@end

@implementation EECodexSession {
    int _fd;
    pid_t _pid;
    BOOL _cancelled;
    NSMutableData *_buffer;
}
- (instancetype)init {
    if ((self = [super init])) {
        _fd = -1;
        _buffer = [NSMutableData data];
    }
    return self;
}

- (void)cancel {
    @synchronized (self) {
        _cancelled = YES;
        if (_fd >= 0) shutdown(_fd, SHUT_RDWR);
    }
}

- (BOOL)launch:(NSString *)cwd error:(NSString **)message {
    @synchronized (self) {
        if (_cancelled) return NO;
    }
    NSString *home = NSHomeDirectory();
    NSArray *directories = @[@"/opt/homebrew/bin", @"/usr/local/bin",
        @"/Applications/Codex.app/Contents/Resources",
        [home stringByAppendingPathComponent:@"Applications/Codex.app/Contents/Resources"],
        [home stringByAppendingPathComponent:@".local/bin"],
        [home stringByAppendingPathComponent:@".npm-global/bin"],
        [home stringByAppendingPathComponent:@".volta/bin"], @"/usr/bin", @"/bin"];
#ifdef EE_MODEL_TESTS
    // The test binary doubles as a local fake server. No fallback to a real CLI.
    NSString *exe = [NSURL fileURLWithPath:NSProcessInfo.processInfo.arguments.firstObject].path;
#else
    NSString *exe = nil;
    for (NSString *directory in directories) {
        NSString *path = [directory stringByAppendingPathComponent:@"codex"];
        if ([NSFileManager.defaultManager isExecutableFileAtPath:path]) { exe = path; break; }
    }
    if (!exe) { *message = @"未找到 Codex，请安装 CLI 并登录"; return NO; }
#endif
    __attribute__((objc_precise_lifetime)) NSArray<NSString *> *args = codexArguments();
    const char *argv[args.count+2];
    argv[0] = exe.fileSystemRepresentation;
    for (NSUInteger i = 0; i < args.count; ++i) argv[i+1] = args[i].UTF8String;
    argv[args.count+1] = NULL;
    NSString *path = [@"PATH=" stringByAppendingString:[directories componentsJoinedByString:@":"]];
    __attribute__((objc_precise_lifetime)) NSArray<NSString *> *env = @[path, [@"HOME=" stringByAppendingString:home],
        [@"TMPDIR=" stringByAppendingString:NSTemporaryDirectory()], @"LANG=en_US.UTF-8"];
    const char *envp[] = {env[0].UTF8String, env[1].UTF8String, env[2].UTF8String, env[3].UTF8String, NULL};
    int fds[2];
    if (socketpair(AF_UNIX, SOCK_STREAM, 0, fds)) return NO;
    int on = 1;
    posix_spawn_file_actions_t actions;
    posix_spawnattr_t attrs;
    int err = posix_spawn_file_actions_init(&actions);
    if (!err) {
        err = posix_spawnattr_init(&attrs);
        if (!err) {
            // Own a process group so a node-based npm launcher cannot strand its native child.
            err = setsockopt(fds[0], SOL_SOCKET, SO_NOSIGPIPE, &on, sizeof(on)) ||
                  posix_spawnattr_setflags(&attrs, POSIX_SPAWN_CLOEXEC_DEFAULT | POSIX_SPAWN_SETPGROUP) ||
                  posix_spawnattr_setpgroup(&attrs, 0) ||
                  posix_spawn_file_actions_addchdir_np(&actions, cwd.fileSystemRepresentation) ||
                  posix_spawn_file_actions_adddup2(&actions, fds[1], STDIN_FILENO) ||
                  posix_spawn_file_actions_adddup2(&actions, fds[1], STDOUT_FILENO) ||
                  posix_spawn_file_actions_addopen(&actions, STDERR_FILENO, "/dev/null", O_WRONLY, 0) ||
                  posix_spawn(&_pid, argv[0], &actions, &attrs, (char *const *)argv, (char *const *)envp);
            posix_spawnattr_destroy(&attrs);
        }
        posix_spawn_file_actions_destroy(&actions);
    }
    close(fds[1]);
    if (err) { close(fds[0]); return NO; }
    @synchronized (self) {
        _fd = fds[0];
        return !_cancelled;
    }
}

- (void)stop {
    @synchronized (self) {
        if (_fd < 0) return;
        close(_fd);
        _fd = -1;
    }
    if (_pid > 0) {
        kill(-_pid, SIGTERM);
        for (int i = 0; i < 20; i++) {
            pid_t ended = waitpid(_pid, NULL, WNOHANG);
            if (ended == _pid || (ended < 0 && errno == ECHILD)) return;
            usleep(10000);
        }
        kill(-_pid, SIGKILL);
        while (waitpid(_pid, NULL, 0) == -1 && errno == EINTR) {}
    }
}

- (BOOL)sendFrame:(NSDictionary *)frame {
    NSMutableData *data = [encode(frame) mutableCopy];
    [data appendBytes:"\n" length:1];
    for (NSUInteger sent = 0; sent < data.length;) {
        ssize_t size = write(_fd, (const char *)data.bytes+sent, data.length-sent);
        if (size < 0 && errno == EINTR) continue;
        if (size <= 0) return NO;
        sent += size;
    }
    return YES;
}

- (NSDictionary *)readFrame {
    while (_buffer.length <= EEMaxBytes) {
        const char *start = _buffer.bytes;
        const char *lf = _buffer.length ? memchr(start, '\n', _buffer.length) : NULL;
        if (lf) {
            NSData *line = [_buffer subdataWithRange:NSMakeRange(0, lf-start)];
            [_buffer replaceBytesInRange:NSMakeRange(0, line.length+1) withBytes:NULL length:0];
            NSDictionary *frame = dictionary(decode(line));
            if (!frame.count || (frame[@"method"] && frame[@"id"])) return nil;
            return frame;
        }
        char bytes[8192];
        ssize_t count = read(_fd, bytes, sizeof(bytes));
        if (count < 0 && errno == EINTR) continue;
        if (count <= 0) return nil;
        [_buffer appendBytes:bytes length:count];
    }
    return nil;
}

- (NSDictionary *)rpc:(NSString *)method sequence:(NSNumber *)seq params:(NSDictionary *)params {
    if (![self sendFrame:@{@"method":method, @"id":seq, @"params":params}]) return nil;
    for (;;) {
        @autoreleasepool {
            NSDictionary *frame = [self readFrame];
            if (!frame || frame[@"error"]) return nil;
            if ([seq isEqual:frame[@"id"]]) return dictionary(frame[@"result"]);
        }
    }
}

- (NSString *)exchange:(NSString *)text cwd:(NSString *)cwd error:(NSString **)message {
    *message = @"无法连接 Codex，请检查登录状态和 CLI 版本";
    NSDictionary *intro = @{@"clientInfo":@{@"name":@"eevee_ime", @"version":@"1.0.0"},
                            @"capabilities":@{@"experimentalApi":@YES, @"requestAttestation":@NO}};
    if (![self rpc:@"initialize" sequence:@1 params:intro] ||
        ![self sendFrame:@{@"method":@"initialized", @"params":@{}}]) return nil;
    NSDictionary *account = [self rpc:@"account/read" sequence:@2 params:@{@"refreshToken":@NO}];
    if (![dictionary(account[@"account"])[@"type"] isEqual:@"chatgpt"]) {
        *message = @"请先在 Codex CLI 用 ChatGPT 登录"; return nil;
    }
    // Fail closed before the user's text is sent if the CLI lacks isolation.
    *message = @"Codex 未确认工具隔离，请更新 CLI 或检查配置";
    NSDictionary *config = [self rpc:@"config/read" sequence:@3 params:@{}];
    if (![dictionary(config[@"config"])[@"web_search"] isEqual:@"disabled"]) return nil;
    NSDictionary *ready = [self rpc:@"thread/start" sequence:@4 params:threadOptions(cwd)];
    if (!isIsolated(ready)) return nil;
    NSString *threadID = ready[@"thread"][@"id"];
    NSDictionary *body = @{@"type":@"text", @"text":text, @"text_elements":@[]};
    *message = @"Codex 请求未完成，请检查网络或额度";
    NSDictionary *reply = [self rpc:@"turn/start" sequence:@5
                               params:@{@"threadId":threadID, @"input":@[body], @"effort":@"low"}];
    NSString *turnID = stringValue(dictionary(reply[@"turn"])[@"id"]);
    if (!turnID.length) return nil;
    NSString *final = nil;
    for (;;) {
        @autoreleasepool {
            NSDictionary *frame = [self readFrame];
            if (!frame || frame[@"error"]) return nil;
            NSDictionary *params = dictionary(frame[@"params"]);
            if (![threadID isEqual:params[@"threadId"]]) continue;
            if ([frame[@"method"] isEqual:@"item/completed"] && [turnID isEqual:params[@"turnId"]]) {
                NSDictionary *item = dictionary(params[@"item"]);
                if ([item[@"type"] isEqual:@"agentMessage"] &&
                    (!item[@"phase"] || item[@"phase"] == NSNull.null || [item[@"phase"] isEqual:@"final_answer"])) {
                    final = stringValue(item[@"text"]);
                }
            }
            if ([frame[@"method"] isEqual:@"turn/completed"]) {
                NSDictionary *turn = dictionary(params[@"turn"]);
                if (![turnID isEqual:turn[@"id"]] || ![turn[@"status"] isEqual:@"completed"]) return nil;
                return final ?: @"";
            }
        }
    }
}

- (NSString *)run:(NSString *)text error:(NSString **)message {
    NSString *dir = [NSTemporaryDirectory() stringByAppendingPathComponent:NSUUID.UUID.UUIDString];
    NSFileManager *files = NSFileManager.defaultManager;
    *message = @"Codex 启动失败，请检查安装";
    if (![files createDirectoryAtPath:dir withIntermediateDirectories:NO
                            attributes:@{NSFilePosixPermissions:@0700} error:nil]) return nil;
    NSString *reply = nil;
    @try {
        if ([self launch:dir error:message]) reply = [self exchange:text cwd:dir error:message];
    } @finally {
        [self stop];
        [files removeItemAtPath:dir error:nil];
    }
    return reply;
}
@end

// State below is confined to the main queue. Responses and retries belong to
// the original provider and can never be redirected to a new provider.
@interface EEModelRequest : NSObject <NSURLSessionDataDelegate>
@property(copy) EECompletion completion;
@property(copy) NSString *endpoint, *model, *text;
@property(strong) EECodexSession *codex;
@property(strong) NSURLSession *session;
@property(strong) NSMutableData *data;
@property BOOL retried;
@end

@implementation EEModelRequest
- (void)cancel {
    self.completion = nil;
    [self.codex cancel];
    self.codex = nil;
    [self.session invalidateAndCancel];
    self.session = nil;
    self.data = nil;
    self.text = nil;
}

- (void)finish:(NSArray *)choices message:(NSString *)message {
    EECompletion callback = self.completion;
    [self cancel];
    if (callback) callback(choices, message);
}

- (void)received:(NSString *)reply error:(NSString *)message {
    if (!self.completion) return;
    if (!reply) { [self finish:@[] message:message]; return; }
    NSArray *choices = parseChoices(reply);
    if (choices.count) {
        [self finish:choices message:@""];
    } else if (!self.retried) {
        self.retried = YES;
        [self request];
    } else {
        [self finish:@[] message:@"没有可用的单行候选，请换个说法"];
    }
}

- (void)request {
    NSString *text = self.text;
    if (self.retried) text = [@"请严格按 choices 字符串数组 JSON 格式重新回答以下要求。\n" stringByAppendingString:text];
    NSString *endpoint = self.endpoint;
    EECodexSession *server = endpoint ? nil : [EECodexSession new];
    self.codex = server;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        if (server) {
            NSString *error = nil;
            NSString *result = [server run:text error:&error];
            dispatch_async(dispatch_get_main_queue(), ^{ [self received:result error:error]; });
        } else {
            NSString *key = readKey(endpoint);
            dispatch_async(dispatch_get_main_queue(), ^{
                if (self.completion) [self sendAPI:text key:key];
            });
        }
    });
}

- (void)sendAPI:(NSString *)text key:(NSString *)key {
    NSURL *url = apiURL(self.endpoint);
    if (!url || !self.model.length || !key.length) {
        [self finish:@[] message:@"请检查 API 设置和钥匙串密钥"]; return;
    }
    NSMutableURLRequest *request = [NSMutableURLRequest requestWithURL:url];
    request.HTTPMethod = @"POST";
    [request setValue:@"application/json" forHTTPHeaderField:@"Content-Type"];
    [request setValue:[@"Bearer " stringByAppendingString:key] forHTTPHeaderField:@"Authorization"];
    request.HTTPBody = encode(@{@"model":self.model, @"messages":@[
        @{@"role":@"system", @"content":EERules}, @{@"role":@"user", @"content":text}]});
    NSURLSessionConfiguration *config = NSURLSessionConfiguration.ephemeralSessionConfiguration;
    config.HTTPCookieStorage = nil;
    config.URLCache = nil;
    config.URLCredentialStorage = nil;
    self.session = [NSURLSession sessionWithConfiguration:config delegate:self
                                          delegateQueue:NSOperationQueue.mainQueue];
    self.data = [NSMutableData data];
    [[self.session dataTaskWithRequest:request] resume];
}

- (void)URLSession:(NSURLSession *)session task:(NSURLSessionTask *)task
 willPerformHTTPRedirection:(NSHTTPURLResponse *)response newRequest:(NSURLRequest *)request
 completionHandler:(void (^)(NSURLRequest *))completionHandler {
    completionHandler(nil);
}

- (void)URLSession:(NSURLSession *)session dataTask:(NSURLSessionDataTask *)task didReceiveData:(NSData *)data {
    if (session != self.session) return;
    if (self.data.length + data.length > EEMaxBytes) {
        [self finish:@[] message:@"API 返回内容过长，请缩短要求"]; return;
    }
    [self.data appendData:data];
}

- (void)URLSession:(NSURLSession *)session task:(NSURLSessionTask *)task didCompleteWithError:(NSError *)error {
    if (session != self.session) return;
    [session finishTasksAndInvalidate];
    self.session = nil;
    NSInteger code = [(NSHTTPURLResponse *)task.response statusCode];
    if (error || code < 200 || code >= 300) {
        [self finish:@[] message:error ? @"API 网络请求失败" :
            [NSString stringWithFormat:@"API 请求失败（HTTP %ld）", (long)code]];
        return;
    }
    id choices = dictionary(decode(self.data))[@"choices"];
    self.data = nil;
    NSDictionary *first = [choices isKindOfClass:NSArray.class] ? dictionary([choices firstObject]) : nil;
    if (!first || (first[@"finish_reason"] && ![first[@"finish_reason"] isEqual:@"stop"])) {
        [self finish:@[] message:@"API 未返回完整回答，请检查模型"]; return;
    }
    [self received:stringValue(dictionary(first[@"message"])[@"content"]) error:nil];
}
@end

@implementation EEModel {
    EEModelRequest *_current;
}

+ (BOOL)usesAPI { return [NSUserDefaults.standardUserDefaults boolForKey:EEEnabled]; }
+ (NSString *)apiEndpoint { return [NSUserDefaults.standardUserDefaults stringForKey:EEEndpoint] ?: @""; }
+ (NSString *)apiModel { return [NSUserDefaults.standardUserDefaults stringForKey:EEModelName] ?: @""; }
+ (void)useCodex { [NSUserDefaults.standardUserDefaults removeObjectForKey:EEEnabled]; }

+ (BOOL)forgetAPIKey {
    OSStatus status = SecItemDelete((__bridge CFDictionaryRef)keyQuery());
    if (status != errSecSuccess && status != errSecItemNotFound) return NO;
    [self useCodex];
    [NSUserDefaults.standardUserDefaults removeObjectForKey:EEEndpoint];
    [NSUserDefaults.standardUserDefaults removeObjectForKey:EEModelName];
    return YES;
}

+ (BOOL)configureAPIEndpoint:(NSString *)endpoint model:(NSString *)model key:(NSString *)key error:(NSError **)error {
    endpoint = trim(endpoint); model = trim(model); key = trim(key);
    NSString *problem = nil;
    if (!apiURL(endpoint)) problem = @"请输入完整 HTTPS 接口地址，不含登录信息、查询串或片段";
    else if (!model.length) problem = @"请填写模型名称";
    else if (!key.length) {
        if (![endpoint isEqual:self.apiEndpoint] || !readKey(endpoint).length) problem = @"请填写此接口的密钥";
    } else if (key.length > 4096 || [key rangeOfString:@"[^!-~]" options:NSRegularExpressionSearch].location != NSNotFound) {
        problem = @"密钥需为可打印 ASCII 字符，无空格，最长 4096 字节";
    } else if (!writeKey(endpoint, key)) problem = @"无法将密钥保存到登录钥匙串";
    if (problem) {
        if (error) *error = [NSError errorWithDomain:@"EEModel" code:1 userInfo:@{NSLocalizedDescriptionKey:problem}];
        return NO;
    }
    [NSUserDefaults.standardUserDefaults setObject:endpoint forKey:EEEndpoint];
    [NSUserDefaults.standardUserDefaults setObject:model forKey:EEModelName];
    [NSUserDefaults.standardUserDefaults setBool:YES forKey:EEEnabled];
    return YES;
}

- (void)answer:(NSString *)prompt application:(NSString *)application completion:(EECompletion)completion {
    [self cancel];
    if (!trim(prompt).length) { completion(@[], @"请输入要求"); return; }
    EEModelRequest *request = [EEModelRequest new];
    _current = request;
    request.completion = completion;
    request.text = input(prompt, application ?: @"");
#ifndef EE_MODEL_TESTS
    if (EEModel.usesAPI) {
        request.endpoint = EEModel.apiEndpoint;
        request.model = EEModel.apiModel;
    }
#endif
    __weak EEModelRequest *pending = request;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 90 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        [pending finish:@[] message:@"请求超时，请重试"];
    });
    [request request];
}

- (void)cancel {
    [_current cancel];
    _current = nil;
}
- (void)dealloc { [_current cancel]; }
@end
