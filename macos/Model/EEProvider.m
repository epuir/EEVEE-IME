#import "EEProvider.h"

static NSDictionary *object(id value) {
    return [value isKindOfClass:NSDictionary.class] ? value : nil;
}
static NSArray *list(id value) {
    return [value isKindOfClass:NSArray.class] ? value : nil;
}
static NSString *string(id value) {
    return [value isKindOfClass:NSString.class] ? value : nil;
}
static BOOL present(id value) {
    return value && value != NSNull.null;
}
static BOOL boolean(id value) {
    // JSON numbers 0 and 1 are not a capability declaration.
    return [value isKindOfClass:[@YES class]];
}
static NSDictionary *decode(NSData *data) {
    if (!data.length || data.length > 2 * 1024 * 1024) return nil;
    NSDictionary *root = object([NSJSONSerialization JSONObjectWithData:data options:0 error:NULL]);
    return present(root[@"error"]) ? nil : root;
}
static BOOL echoesKey(NSString *value, NSString *key) {
    return key.length && ([value isEqual:key] || (key.length >= 8 && [value containsString:key]));
}
static BOOL validID(NSString *value, NSUInteger limit, NSString *key) {
    return value.length && value.length <= limit && !echoesKey(value, key) &&
        [value rangeOfCharacterFromSet:NSCharacterSet.whitespaceAndNewlineCharacterSet].location == NSNotFound &&
        [value rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location == NSNotFound;
}
static BOOL matches(NSString *text, NSString *pattern) {
    return text.length && [text rangeOfString:pattern options:NSRegularExpressionSearch].location != NSNotFound;
}
static BOOL aioa(NSDictionary *connection) {
    return [connection[@"provider"] isEqual:@"aioa"];
}
static BOOL validBusinessID(NSString *value, NSString *kind) {
    if (!validID(value, 128, nil)) return NO;
    if ([kind isEqual:@"experts"]) return matches(value, @"\\Aexpert_[0-9a-f]{32}\\z");
    return [kind isEqual:@"connectors"] &&
        matches(value, @"\\A(?:[a-z][a-z0-9-]*|team-mcp:[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12})\\z");
}

static void readCapabilities(NSDictionary *source, NSMutableDictionary *row, NSString *key) {
    NSDictionary *cap = object(source[@"capabilities"]);
    NSArray *modes = list(source[@"input_modalities"] ?: source[@"inputModalities"] ?: cap[@"input_modalities"]);
    BOOL valid = modes.count > 0, pictures = NO;
    for (id item in modes) {
        if (!string(item).length) { valid = NO; break; }
        if ([item caseInsensitiveCompare:@"image"] == NSOrderedSame) pictures = YES;
    }
    id declared = source[@"supports_vision"] ?: source[@"supportsVision"] ?: cap[@"vision"] ?: cap[@"images"];
    if (valid) row[@"images"] = @(pictures);
    else if (boolean(declared)) row[@"images"] = declared;

    NSDictionary *reasoning = object(source[@"effort"]) ?: object(source[@"reasoning"]);
    NSArray *levels = list(reasoning[@"supported_levels"] ?: reasoning[@"efforts"] ?:
        source[@"supported_reasoning_efforts"] ?: source[@"supportedReasoningEfforts"] ?:
        source[@"reasoning_efforts"] ?: cap[@"reasoning_efforts"]);
    if (!levels || levels.count > 20) return;
    NSMutableArray *names = [NSMutableArray array];
    for (id item in levels) {
        NSDictionary *param = object(item);
        NSString *name = string(item) ?: string(param[@"reasoningEffort"] ?: param[@"effort"] ?: param[@"id"]);
        if (!name || echoesKey(name, key)) return;
        [names addObject:name];
    }
    NSArray *checked = [EEProvider validatedEfforts:names];
    if (!checked) return;
    row[@"efforts"] = checked; // [] explicitly disables adjustment. Missing means unknown.
    NSString *preferred = string(reasoning[@"default_level"] ?: source[@"default_reasoning_effort"] ?:
                                 source[@"defaultReasoningEffort"]);
    if (preferred && [checked containsObject:preferred]) row[@"suggestedEffort"] = preferred;
}

static NSString *title(NSString *name, NSString *key) {
    name = [name stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (!name.length || name.length > 140 || echoesKey(name, key) ||
        [name rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location != NSNotFound) return nil;
    return name;
}

static BOOL hasToolsOrRefusal(NSDictionary *message);
static NSString *responsesText(NSDictionary *root, BOOL limited);
#include "EEAioaStream.inc"

@implementation EEProvider

+ (NSURL *)requestURL:(NSDictionary *)connection {
    NSString *endpoint=string(connection[@"endpoint"]);
    if (!validID(endpoint,4096,nil) || [endpoint containsString:@"\\"]) return nil;
    NSURLComponents *parts=[NSURLComponents componentsWithString:endpoint];
    if (!parts.host.length || parts.user || parts.password || parts.query || parts.fragment ||
        (parts.port && (parts.port.integerValue<1 || parts.port.integerValue>65535))) return nil;
    if (![parts.scheme.lowercaseString isEqual:@"https"]) {
        // Inspect the original authority, before URL normalization or DNS.
        // Numeric shorthand, suffixes, forwarded hosts and encoded aliases are not local.
        if (![connection[@"provider"] isEqual:@"compatible"] ||
            !matches(endpoint,@"(?i)\\Ahttp://(?:127\\.0\\.0\\.1|\\[::1\\])(?::[0-9]{1,5})?(?:/|\\z)")) return nil;
    }
    NSString *path=parts.percentEncodedPath;
    if ([path hasSuffix:@"/"]) path=[path substringToIndex:path.length-1];
    if (!aioa(connection) && [path hasSuffix:@"/v1"])
        parts.percentEncodedPath=[path stringByAppendingString:@"/chat/completions"];
    return parts.URL;
}

+ (NSURL *)catalogURL:(NSDictionary *)connection {
    return [self catalogURL:connection kind:@"models"];
}
+ (NSURL *)catalogURL:(NSDictionary *)connection kind:(NSString *)kind {
    if ([connection[@"provider"] isEqual:@"codex"]) return nil;
    if (![kind isEqual:@"models"] && !(aioa(connection) &&
        ([kind isEqual:@"connectors"] || [kind isEqual:@"experts"]))) return nil;
    NSURL *request=[self requestURL:connection];
    if (!request) return nil;
    NSURLComponents *parts=[NSURLComponents componentsWithURL:request resolvingAgainstBaseURL:NO];
    NSString *path = parts.percentEncodedPath;
    if ([path hasSuffix:@"/"]) path = [path substringToIndex:path.length-1];
    NSString *suffix = aioa(connection) ? @"/responses" : @"/chat/completions";
    if (![path.lowercaseString hasSuffix:suffix]) return nil;
    NSString *base = [path substringToIndex:path.length-suffix.length];
    parts.percentEncodedPath = [NSString stringWithFormat:@"%@/%@", base, kind];
    return parts.URL;
}

+ (NSArray<NSString *> *)validatedEfforts:(NSArray *)levels {
    if (!list(levels) || levels.count > 20) return nil;
    NSMutableSet *seen = [NSMutableSet set];
    for (id item in levels) {
        NSString *value = string(item);
        if (!value.length || value.length > 32 ||
            [value rangeOfString:@"[^A-Za-z0-9_.-]" options:NSRegularExpressionSearch].location != NSNotFound ||
            [seen containsObject:value.lowercaseString]) return nil;
        [seen addObject:value.lowercaseString];
    }
    return [levels copy];
}

static NSDictionary *readPage(NSDictionary *root, NSString *key, NSString *kind) {
    BOOL codex = [kind isEqual:@"codex"];
    BOOL business = [kind isEqual:@"connectors"] || [kind isEqual:@"experts"];
    if (!codex && !business && ![kind isEqual:@"models"]) return nil;
    if (codex && root[@"result"]) root = object(root[@"result"]); // Codex JSON-RPC envelope.
    NSArray *items = list(root[@"data"]);
    if (!items || items.count > 4096 || present(root[@"error"])) return nil;
    NSString *cursor = @"";
    if (root[@"has_more"]) {
        if (!boolean(root[@"has_more"])) return nil;
        if ([root[@"has_more"] boolValue]) {
            cursor = string(root[@"last_id"]);
            if (!validID(cursor, 128, key)) return nil;
        }
    }
    if (present(root[@"nextCursor"])) {
        if (root[@"has_more"]) return nil;
        cursor = string(root[@"nextCursor"]);
        if (!cursor || (cursor.length && !validID(cursor, 4096, key))) return nil;
    }
    NSMutableArray *rows = [NSMutableArray array];
    NSMutableSet *seen = [NSMutableSet set];
    for (id record in items) {
        NSDictionary *item = object(record);
        if ([item[@"hidden"] isEqual:@YES]) continue;
        // An expert can name its backing model. Only the expert's own id
        // identifies the tool the user has authorized.
        NSString *identifier = string(item[@"id"]);
        if (codex) identifier = string(item[@"model"]) ?: identifier;
        else if (business) {
            if (!validBusinessID(identifier, kind) || echoesKey(identifier, key) ||
                [seen containsObject:identifier] || (item[@"enabled"] && !boolean(item[@"enabled"]))) return nil;
        } else if (!item[@"id"]) identifier = string(item[@"model"]);
        if (!business && (!validID(identifier, 128, key) || [seen containsObject:identifier])) continue;
        [seen addObject:identifier];
        NSString *name = title(string(item[@"displayName"] ?: item[@"name"]), key);
        NSString *subtitle = title(string(item[@"title"]), key);
        if (subtitle && ![subtitle isEqual:name])
            name = name ? title([NSString stringWithFormat:@"%@ · %@", name, subtitle], key) : subtitle;
        NSMutableDictionary *row = [@{@"id":identifier, @"name":name ?: identifier} mutableCopy];
        if (boolean(item[@"enabled"])) row[@"enabled"] = item[@"enabled"];
        if (!business) readCapabilities(item, row, key);
        [rows addObject:row.copy];
    }
    if (!rows.count && items.count && !cursor.length) return nil;
    return @{@"rows":rows.copy, @"cursor":cursor};
}

+ (NSDictionary *)catalogPage:(NSData *)data excludingKey:(NSString *)key kind:(NSString *)kind {
    return readPage(decode(data), key, kind);
}
+ (NSDictionary *)catalogPage:(NSData *)data excludingKey:(NSString *)key {
    NSDictionary *root = decode(data);
    return readPage(root, key, (root[@"result"] || root[@"nextCursor"]) ? @"codex" : @"models");
}
+ (NSArray<NSDictionary *> *)parseCatalog:(NSData *)data excludingKey:(NSString *)key {
    NSDictionary *page = [self catalogPage:data excludingKey:key];
    return [page[@"cursor"] length] ? nil : page[@"rows"];
}
+ (NSArray<NSDictionary *> *)parseCatalog:(NSData *)data {
    return [self parseCatalog:data excludingKey:nil];
}
+ (void)authorize:(NSMutableURLRequest *)request key:(NSString *)key connection:(NSDictionary *)connection {
    request.HTTPShouldHandleCookies = NO;
    [request setValue:@"application/json" forHTTPHeaderField:@"Accept"];
    [request setValue:nil forHTTPHeaderField:@"Authorization"];
    if ([connection[@"provider"] isEqual:@"codex"] || !key.length || key.length > 4096 ||
        [key rangeOfString:@"[^!-~]" options:NSRegularExpressionSearch].location != NSNotFound) return;
    [request setValue:[@"Bearer " stringByAppendingString:key] forHTTPHeaderField:@"Authorization"];
}


// The Responses backend consumes a single user turn. Embed this turn's
// instructions in that message, without serializing prior turns or tool data.
static id responsesInput(NSArray *messages) {
    if (messages.count < 1 || messages.count > 2) return nil;
    NSDictionary *user = object(messages.lastObject);
    if (![user[@"role"] isEqual:@"user"]) return nil;
    NSString *rules = nil;
    if (messages.count == 2) {
        NSDictionary *system = object(messages.firstObject);
        rules = string(system[@"content"]);
        if (![system[@"role"] isEqual:@"system"] || !rules) return nil;
    }
    NSString *text = string(user[@"content"]);
    NSArray *parts = list(user[@"content"]);
    if (parts) {
        NSDictionary *first = object(parts.firstObject);
        if (![first[@"type"] isEqual:@"text"] || parts.count > 5) return nil;
        text = string(first[@"text"]);
    }
    if (!text.length) return nil;
    if (rules.length) text = [NSString stringWithFormat:
        @"EEVEE 输入法处理规则（适用于本轮所有输出）\n%@\n\n本轮输入（按上述规则处理）\n%@", rules, text];
    if (parts.count <= 1) return text;
    NSMutableArray *content = [NSMutableArray arrayWithObject:@{@"type":@"input_text", @"text":text}];
    for (NSUInteger i = 1; i < parts.count; ++i) {
        NSDictionary *part = object(parts[i]);
        NSString *url = string(object(part[@"image_url"])[@"url"]);
        if (![part[@"type"] isEqual:@"image_url"] || ![url hasPrefix:@"data:image/jpeg;base64,"]) return nil;
        [content addObject:@{@"type":@"input_image", @"image_url":url}];
    }
    return @[@{@"role":@"user", @"content":content.copy}];
}

+ (NSDictionary *)body:(NSDictionary *)connection model:(NSString *)model messages:(NSArray *)messages
                 effort:(NSString *)effort {
    if (!list(messages).count || (effort.length && ![self validatedEfforts:@[effort]])) return nil;
    if (aioa(connection)) {
        id input = responsesInput(messages);
        if (!input) return nil;
        NSArray *connectors = connection[@"connectors"] ?: @[];
        if (!list(connectors) || connectors.count > 4096 ||
            [NSSet setWithArray:connectors].count != connectors.count) return nil;
        for (id name in connectors) if (!validBusinessID(string(name), @"connectors")) return nil;
        // An absent connectors field may activate service defaults.
        NSMutableDictionary *body = [@{@"input":input, @"stream":connection[@"aioaStreaming"] ?: @YES,
            @"connectors":connectors.copy} mutableCopy];
        if ([connection[@"aioaShowSummary"] isEqual:@YES]) body[@"include_events"]=@YES;
        if (model.length && ![model isEqual:@"AIOA"]) body[@"model"] = model;
        if (effort.length) body[@"reasoning"] = @{@"effort":effort};
        if (connection[@"expert"] && ![connection[@"expert"] isEqual:@""]) {
            NSString *expert = string(connection[@"expert"]);
            if (!validBusinessID(expert, @"experts")) return nil;
            body[@"expert"] = expert;
        }
        return body.copy;
    }

    if (!model.length) return nil;
    NSMutableDictionary *body = [@{@"model":model, @"messages":messages} mutableCopy];
    if (effort.length) body[@"reasoning_effort"] = effort;
    NSString *provider = connection[@"provider"];
    if ([provider isEqual:@"deepseek"]) {
        body[@"thinking"] = @{@"type":effort.length ? @"enabled" : @"disabled"};
        if (effort.length) body[@"max_tokens"] = [effort isEqual:@"max"] ? @32768 : @4096;
    } else if ([provider isEqual:@"openai"]) {
        body[@"max_completion_tokens"] = @4096;
    }
    return body.copy;
}

+ (NSString *)pendingID:(NSData *)data connection:(NSDictionary *)connection {
    if (!aioa(connection)) return nil;
    NSDictionary *root = decode(data);
    NSString *identifier = string(root[@"id"]);
    return [root[@"status"] isEqual:@"in_progress"] &&
        matches(identifier, @"\\Aresp_[0-9a-f]{32}\\z") ? identifier : nil;
}

static BOOL hasToolsOrRefusal(NSDictionary *message) {
    id calls = message[@"tool_calls"];
    return (present(calls) && ![calls isEqual:@[]]) || present(message[@"function_call"]) ||
           present(message[@"refusal"]);
}

static NSString *responsesText(NSDictionary *root, BOOL limited) {
    if (hasToolsOrRefusal(root)) return nil;
    NSMutableString *text = [NSMutableString string];
    NSArray *items = list(root[@"output"]);
    if (present(root[@"output"]) && !items) return nil;
    for (id value in items) {
        NSDictionary *item = object(value);
        if (!item || [item[@"type"] isEqual:@"refusal"] || present(item[@"error"])) return nil;
        // Never expose tool arguments, raw reasoning or annotations as an answer.
        if (![item[@"type"] isEqual:@"message"]) continue;
        if (item[@"role"] && ![item[@"role"] isEqual:@"assistant"]) continue;
        if (item[@"status"] && ![item[@"status"] isEqual:@"completed"] &&
            !(limited && [item[@"status"] isEqual:@"incomplete"])) return nil;
        NSArray *parts = list(item[@"content"]);
        if (!parts || hasToolsOrRefusal(item)) return nil;
        for (id part in parts) {
            NSDictionary *fragment = object(part);
            if (!fragment || [fragment[@"type"] isEqual:@"refusal"]) return nil;
            if (![fragment[@"type"] isEqual:@"output_text"]) continue;
            NSString *piece = string(fragment[@"text"]);
            if (!piece) return nil;
            [text appendString:piece];
        }
    }
    if (!text.length) [text appendString:string(root[@"output_text"]) ?: @""];
    return text.copy;
}

+ (NSDictionary *)response:(NSData *)data connection:(NSDictionary *)connection {
    NSDictionary *root = decode(data);
    if (!root) return nil;
    NSString *text = nil;
    BOOL limited = NO;
    if (aioa(connection)) {
        EEAioaParts *summaries=[connection[@"aioaShowSummary"] isEqual:@YES] ? [EEAioaParts new] : nil;
        return completeResponse(root,nil,summaries);
    } else {
        NSDictionary *first = object(list(root[@"choices"]).firstObject);
        NSDictionary *message = object(first[@"message"]);
        NSString *reason = first[@"finish_reason"];
        limited = [reason isEqual:@"length"] || [reason isEqual:@"max_tokens"] || [reason isEqual:@"max_output_tokens"];
        if (!message || hasToolsOrRefusal(message) ||
            (message[@"role"] && ![message[@"role"] isEqual:@"assistant"]) ||
            (reason && !limited && ![reason isEqual:@"stop"])) return nil;
        text = string(message[@"content"]);
    }
    if (!text.length) return nil;
    return @{@"choices":@[@{@"finish_reason":limited ? @"length" : @"stop",
                         @"message":@{@"role":@"assistant", @"content":text}}]};
}
@end
