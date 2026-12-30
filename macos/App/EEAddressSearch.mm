#import "EEAddress.h"
#import "EEAddressSearch.h"
#import "EESitesDocument.h"
#import "EEVault.h"
#import "EEWeb.h"
#import <libxml/parser.h>

namespace EEAddress {
namespace {
constexpr NSUInteger byteLimit = 512*1024;
NSString *const memoryArea = @"official-sites";

BOOL matches(NSString *s, NSString *pattern) {
    return s.length && [s rangeOfString:pattern options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound;
}
NSString *clean(NSString *s) {
    return [s stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
}
NSDictionary *object(NSString *reply) {
    if (!reply.length || reply.length>4096) return nil;
    NSData *data = [reply dataUsingEncoding:NSUTF8StringEncoding];
    id result = data ? [NSJSONSerialization JSONObjectWithData:data options:0 error:nullptr] : nil;
    return [result isKindOfClass:NSDictionary.class] ? result : nil;
}

NSURL *indexURL(NSString *query, NSUInteger page) {
    if (!safe(query) || query.length>100 || page>=10) return nil;
    NSURLComponents *parts = [NSURLComponents componentsWithString:@"https://cn.bing.com/search"];
    parts.queryItems = @[[NSURLQueryItem queryItemWithName:@"format" value:@"rss"],
        [NSURLQueryItem queryItemWithName:@"first" value:@(page*10+1).stringValue],
        [NSURLQueryItem queryItemWithName:@"q" value:query]];
    parts.percentEncodedQuery = [parts.percentEncodedQuery stringByReplacingOccurrencesOfString:@"+" withString:@"%2B"];
    return parts.URL;
}

BOOL tag(xmlNodePtr node, const char *name) {
    return node && node->type==XML_ELEMENT_NODE && !node->ns && xmlStrEqual(node->name,BAD_CAST name);
}
xmlNodePtr child(xmlNodePtr parent, const char *name) {
    for (xmlNodePtr n=parent->children; n; n=n->next) if (tag(n,name)) return n;
    return nullptr;
}
NSString *field(xmlNodePtr item, const char *name) {
    xmlNodePtr n = child(item,name);
    if (!n) return @"";
    xmlChar *bytes = xmlNodeGetContent(n);
    NSString *s = bytes ? [NSString stringWithUTF8String:(const char *)bytes] : nil;
    xmlFree(bytes);
    return clean(s) ?: @"";
}
BOOL destination(NSString *s) {
    if (!EEWebCanFetch(s) || ![s hasPrefix:@"https://"]) return NO;
    NSURL *u = [NSURL URLWithString:s];
    if (([u.host.lowercaseString isEqual:@"bing.com"] || [u.host.lowercaseString hasSuffix:@".bing.com"]) &&
        matches(u.path,@"^/(search|ck|aclick|alink|url)(?:/|$)")) return NO;
    return !matches(u.path,@"\\.(exe|pkg|dmg|bat|msi|apk|app|sh|js|zip|jar)$|[\\p{C}]") &&
           !matches(u.host,@"(?:^|\\.)(?:login|account|intranet|internal|localhost|local|admin|private)(?:\\.|$)");
}

// Decode strictly as UTF-8 before parsing. Reject all DTDs and entity declarations
// before libxml sees them. Never resolve external resources or visit a result.
NSArray *readIndex(NSData *data, NSInteger status) {
    if (status!=200 || !data.length || data.length>byteLimit) return @[];
    NSString *xml = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
    if (!xml || matches(xml,@"<!DOCTYPE|<!ENTITY|\\x00")) return @[];
    xmlDocPtr doc = xmlReadMemory((const char *)data.bytes,(int)data.length,nullptr,"UTF-8",
        XML_PARSE_NONET|XML_PARSE_NOERROR|XML_PARSE_NOWARNING);
    if (!doc) return @[];
    xmlNodePtr root = xmlDocGetRootElement(doc);
    xmlNodePtr channel = tag(root,"rss") && !doc->intSubset && !doc->extSubset ? child(root,"channel") : nullptr;
    NSMutableArray *list = [NSMutableArray array];
    NSMutableSet *seen = [NSMutableSet set];
    for (xmlNodePtr node=channel ? channel->children : nullptr; node && list.count<10; node=node->next) {
        if (!tag(node,"item")) continue;
        NSString *url = field(node,"link"), *title = field(node,"title");
        if (!destination(url) || !title.length || matches(title,@"[\\p{C}]")) continue;
        NSString *key = EESites::address(url);
        if (!key || [seen containsObject:key]) continue;
        [seen addObject:key];
        NSString *summary = EESites::clip(field(node,"description"),320);
        [list addObject:@{@"url":url,@"title":EESites::clip(title,120),@"summary":summary}];
    }
    xmlFreeDoc(doc);
    return list;
}

NSDictionary *memory() {
    NSDictionary *data = EEVaultRead(memoryArea);
    if (!data) return nil;
    if (!data.count) return @{@"enabled":@YES,@"rows":@[]};
    if (![data[@"enabled"] isKindOfClass:NSNumber.class] || ![data[@"rows"] isKindOfClass:NSArray.class] ||
        [data[@"rows"] count]>128) return nil;
    for (NSDictionary *row in data[@"rows"]) {
        if (![row isKindOfClass:NSDictionary.class] || ![row[@"title"] isKindOfClass:NSString.class] ||
            !destination(row[@"url"]) || ![[NSURL URLWithString:row[@"url"]].path isEqual:@"/"]) return nil;
    }
    return data;
}
NSArray *learned(NSArray *old, NSString *name, NSString *url) {
    NSMutableArray *rows = [NSMutableArray arrayWithObject:@{@"title":name,@"url":url}];
    for (NSDictionary *row in old) {
        if (![row[@"title"] isEqual:name] && ![row[@"url"] isEqual:url]) [rows addObject:row];
        if (rows.count==128) break;
    }
    return rows;
}
}

BOOL safe(NSString *query) {
    return [query isKindOfClass:NSString.class] && clean(query).length && query.length<=600 &&
        !matches(query,@"[\\p{C}@＝=]|https?[:：]|www\\.|密码|口令|令牌|验证码|私钥|密钥|账号|内部资料|"
                        @"(?:不(?:要|许|必|用|想|可)?|别|禁止|取消|避免|关闭|无需)\\s*(?:再|进行)?\\s*(?:联网|上网|搜|查网)|"
                        @"本地回答|仅本地|只用本地|离线|\\b(?:offline|no (?:web|search|browsing)|do not (?:search|browse))\\b|"
                        @"\\b(?:password|passwd|token|cookie|bearer|secret|api[ _-]?key)\\b|"
                        @"[a-z0-9_-]{28,}|[0-9]{7,}|(?:[0-9]{1,3}\\.){3}[0-9]{1,3}");
}
NSString *keywords(NSString *reply) {
    id value = object(reply)[@"keywords"];
    if (![value isKindOfClass:NSString.class]) return nil;
    NSString *s = clean(value);
    return safe(s) && s.length<=100 && !matches(s,@"\\A(?:none|null)\\z|[:：/?&#%<>\\[\\]]") ? s : nil;
}
NSString *menu(NSString *query, NSArray *rows) {
    NSMutableArray *entries = [NSMutableArray array];
    for (NSDictionary *row in rows) {
        [entries addObject:@{@"id":@(entries.count+1),@"title":row[@"title"],
            @"host":[NSURL URLWithString:row[@"url"]].host,@"summary":row[@"summary"] ?: @""}];
    }
    NSData *data = [NSJSONSerialization dataWithJSONObject:@{@"keywords":query,@"results":entries}
        options:NSJSONWritingPrettyPrinted error:nullptr];
    return data ? [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding] : nil;
}
NSArray *ranked(NSString *reply, NSArray *rows) {
    NSDictionary *obj = object(reply);
    NSArray *ids = obj[@"ids"];
    if (obj.count!=1 || ![ids isKindOfClass:NSArray.class] || ids.count>10) return @[];
    NSMutableOrderedSet *results = [NSMutableOrderedSet orderedSet];
    for (NSNumber *n in ids) {
        if (![n isKindOfClass:NSNumber.class] || CFGetTypeID((__bridge CFTypeRef)n)==CFBooleanGetTypeID() ||
            n.doubleValue!=n.integerValue || n.integerValue<1 || n.integerValue>(NSInteger)rows.count) continue;
        [results addObject:rows[n.integerValue-1]];
    }
    return results.array;
}
NSArray *batch(NSArray *selected, NSArray *fresh, NSArray *excluded) {
    NSMutableArray *out = [selected mutableCopy];
    NSMutableSet *seen = [NSMutableSet set];
    for (NSDictionary *row in [selected arrayByAddingObjectsFromArray:excluded]) [seen addObject:EESites::address(row[@"url"])];
    for (NSDictionary *row in fresh) {
        if (out.count>=5) break;
        NSString *key = EESites::address(row[@"url"]);
        if (!key || [seen containsObject:key]) continue;
        [seen addObject:key];
        [out addObject:row];
    }
    return out;
}
NSString *siteName(NSString *query) {
    if (!safe(query)) return nil;
    NSString *name = [query.lowercaseString stringByReplacingOccurrencesOfString:@" " withString:@""];
    NSString *prefix = @"\\A(?:请|帮我)?(?:打开|访问|进入|我想看|我想去|去看|去|我要看|上)";
    BOOL named = matches(name,prefix) || matches(name,@"(?:官网|首页|官方网站)[。！!]?\\z");
    if (!named) return nil;
    name = [name stringByReplacingOccurrencesOfString:prefix withString:@"" options:NSRegularExpressionSearch range:NSMakeRange(0,name.length)];
    name = [name stringByReplacingOccurrencesOfString:@"(?:官方网站|官网|首页)?(?:了|吧)?[。！!]?\\z" withString:@""
        options:NSRegularExpressionSearch range:NSMakeRange(0,name.length)];
    if (matches(name,@"教程|视频|的|文章|攻略|怎么|搜索|对比|电影|链接|网页|新闻") ||
        !matches(name,@"\\A[\\p{L}\\p{N}]{1,24}\\z")) return nil;
    return [name isEqual:@"b站"] || [name isEqual:@"bilibili"] ? @"哔哩哔哩" : name;
}
NSDictionary *direct(NSString *name, BOOL allowMemory) {
    if (!name.length) return nil;
    NSString *builtIn = @{@"哔哩哔哩":@"https://www.bilibili.com/",@"豆瓣":@"https://www.douban.com/",
        @"知乎":@"https://www.zhihu.com/",@"github":@"https://github.com/",@"小红书":@"https://www.xiaohongshu.com/"}[name];
    if (builtIn) return @{@"url":builtIn,@"title":name,@"origin":@"官网直达"};
    if (!allowMemory) return nil;
    NSDictionary *data = memory();
    if ([data[@"enabled"] boolValue])
        for (NSDictionary *row in data[@"rows"]) if ([row[@"title"] isEqual:name])
            return @{@"url":row[@"url"],@"title":name,@"origin":@"本机记忆"};
    return nil;
}
void remember(NSString *name, NSDictionary *row) {
    if (!name.length || row[@"origin"] || ![row[@"title"] localizedCaseInsensitiveContainsString:name]) return;
    NSString *url = EESites::address(row[@"url"]);
    if (!destination(url) || ![[NSURL URLWithString:url].path isEqual:@"/"]) return;
    NSDictionary *data = memory();
    if ([data[@"enabled"] boolValue])
        EEVaultWrite(memoryArea,@{@"enabled":@YES,@"rows":learned(data[@"rows"],name,url)});
}

NSArray *codexResults(NSArray *evidence) {
    // Use the same public HTTPS and download checks as the fixed RSS index.
    // Never accept a link extracted from the model's free-form answer.
    NSMutableArray *rows=[NSMutableArray array];
    NSMutableSet *seen=[NSMutableSet set];
    for (NSDictionary *item in evidence) {
        if (rows.count>=10) break;
        if (![item isKindOfClass:NSDictionary.class]) continue;
        NSString *url=item[@"url"], *title=item[@"title"], *excerpt=item[@"summary"];
        if (![url isKindOfClass:NSString.class] || ![title isKindOfClass:NSString.class] ||
            !clean(title).length || matches(title,@"[\\p{C}]") || !destination(url)) continue;
        NSString *key=EESites::address(url);
        if (!key.length || [seen containsObject:key]) continue;
        [seen addObject:key];
        if (![excerpt isKindOfClass:NSString.class] || matches(excerpt,@"[\\p{Cf}]")) excerpt=@"";
        [rows addObject:@{@"url":url,@"title":EESites::clip(clean(title),120),@"summary":EESites::clip(excerpt,320) ?: @"",
                          @"origin":@"Codex"}];
    }
    return rows.copy;
}

BOOL testSearch(void) {
    if (!EEVaultOffline()) return NO;
    NSArray *approved=codexResults(@[@{@"url":@"http://127.0.0.1/",@"title":@"local"},
        @{@"url":@"https://example.org/download.pkg",@"title":@"package"},
        @{@"url":@"https://example.org/",@"title":@"原始结果",@"summary":@"摘要"},
        @{@"url":@"https://example.org/",@"title":@"duplicate"}]);
    if (approved.count!=1 || ![approved.firstObject[@"origin"] isEqual:@"Codex"] ||
        ![approved.firstObject[@"summary"] isEqual:@"摘要"]) return NO;
    NSString *text = @"<rss><channel><item><title>甲站</title><link>https://example.org/</link><description>资料</description></item>"
        @"<item><title>乙站</title><link>https://example.net/guide</link></item>"
        @"<item><title>重复</title><link>https://example.org/</link></item>"
        @"<item><title>无效</title><link>https://127.0.0.1/</link></item>"
        @"<item><title>跳转</title><link>https://cn.bing.com/ck/a</link></item>"
        @"<item><title>带参数</title><link>https://example.net/?q=sample</link></item></channel></rss>";
    NSData *fixture = [text dataUsingEncoding:NSUTF8StringEncoding];
    NSArray *rows = readIndex(fixture,200);
    if (rows.count!=2 || readIndex(fixture,302).count ||
        readIndex([[@"<!DOCTYPE rss>" stringByAppendingString:text] dataUsingEncoding:NSUTF8StringEncoding],200).count ||
        ![keywords(@"{\"keywords\":\"旅行 路线\"}") isEqual:@"旅行 路线"] || keywords(@"{\"keywords\":\"https://example.org\"}") ||
        safe(@"abc@example.org") || safe(@"密码") || safe(@"这是官网吗？不要联网") || safe(@"别搜网页") ||
        ![indexURL(@"C++ 入门",1).absoluteString containsString:@"C%2B%2B"] ||
        ![menu(@"旅行",rows) containsString:@"资料"] || [menu(@"旅行",rows) containsString:@"guide"] ||
        ![ranked(@"{\"ids\":[2,2,99,true,1.25,0]}",rows) isEqual:@[rows[1]]] ||
        ranked(@"{\"ids\":[1],\"url\":\"https://example.net/\"}",rows).count ||
        ![batch(@[rows[1]],rows,@[]) isEqual:@[rows[1],rows[0]]] || batch(@[],rows,rows).count ||
        ![siteName(@"我想看 B 站了") isEqual:@"哔哩哔哩"] || siteName(@"打开知乎的教程") ||
        !direct(@"哔哩哔哩",NO) || direct(@"甲站",NO)) return NO;
    NSDictionary *old = EEVaultRead(memoryArea);
    if (!old || !EEVaultWrite(memoryArea,@{})) return NO;
    remember(@"甲站",rows[0]);
    remember(@"乙站",rows[1]);
    BOOL ok = [direct(@"甲站",YES)[@"url"] isEqual:rows[0][@"url"]] && !direct(@"乙站",YES) && !direct(@"甲站",NO);
    NSArray *list = @[];
    for (NSUInteger i=0; i<132; ++i) list = learned(list,@(i).stringValue,[NSString stringWithFormat:@"https://site%lu.example.org/",(unsigned long)i]);
    return EEVaultWrite(memoryArea,old) && ok && list.count==128;
}
}

void EEManageAddressMemory(void) {
    if (EEVaultOffline()) return;
    NSDictionary *data = EEAddress::memory();
    if (!data) { NSBeep(); return; }
    NSArray *rows = data[@"rows"];
    NSAlert *alert = [NSAlert new];
    alert.messageText = @"官网记忆";
    alert.informativeText = @"只在确认是普通浏览窗口且回填首页时加密记录，最多 128 条。关闭后暂停学习和使用已记住的网址。";
    NSView *box = [[NSView alloc] initWithFrame:NSMakeRect(0,0,420,72)];
    NSButton *enabled = [NSButton checkboxWithTitle:@"开启官网记忆" target:nil action:nullptr];
    enabled.state = [data[@"enabled"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
    enabled.frame = NSMakeRect(0,40,280,26);
    [box addSubview:enabled];
    NSPopUpButton *menu = [[NSPopUpButton alloc] initWithFrame:NSMakeRect(0,3,418,28) pullsDown:NO];
    for (NSDictionary *row in rows) [menu addItemWithTitle:[NSString stringWithFormat:@"%@ · %@",row[@"title"],row[@"url"]]];
    if (!rows.count) { [menu addItemWithTitle:@"暂无记录"]; menu.enabled = NO; }
    [box addSubview:menu];
    alert.accessoryView = box;
    [alert addButtonWithTitle:@"取消"];
    [alert addButtonWithTitle:@"保存"];
    if (rows.count) { [alert addButtonWithTitle:@"忘记选中"]; [alert addButtonWithTitle:@"清空"]; }
    NSModalResponse result = [alert runModal];
    if (result<NSAlertSecondButtonReturn) return;
    NSMutableArray *updated = [rows mutableCopy];
    if (result==NSAlertThirdButtonReturn && menu.indexOfSelectedItem>=0) [updated removeObjectAtIndex:menu.indexOfSelectedItem];
    if (result==NSAlertThirdButtonReturn+1) [updated removeAllObjects];
    if (!EEVaultWrite(EEAddress::memoryArea,@{@"enabled":@(enabled.state==NSControlStateValueOn),@"rows":updated})) NSBeep();
}

@implementation EEAddressIndex {
    NSURLSession *_session;
    NSMutableData *_data;
    void (^_reply)(NSArray *);
    NSInteger _status;
}
- (void)cancel {
    _reply = nil;
    [_session invalidateAndCancel];
    _session = nil;
    _data = nil;
}
- (void)search:(NSString *)query page:(NSUInteger)page completion:(void (^)(NSArray *))completion {
    [self cancel];
    NSURL *url = EEAddress::indexURL(query,page);
    if (!url || EEVaultOffline()) { completion(@[]); return; }
    _reply = [completion copy];
    _status = 0;
    _data = [NSMutableData data];
    NSURLSessionConfiguration *config = NSURLSessionConfiguration.ephemeralSessionConfiguration;
    config.URLCache = nil;
    config.HTTPCookieStorage = nil;
    config.URLCredentialStorage = nil;
    config.HTTPShouldSetCookies = NO;
    config.timeoutIntervalForRequest = 10;
    config.timeoutIntervalForResource = 16;
    config.requestCachePolicy = NSURLRequestReloadIgnoringLocalCacheData;
    _session = [NSURLSession sessionWithConfiguration:config delegate:self delegateQueue:NSOperationQueue.mainQueue];
    NSMutableURLRequest *request = [NSMutableURLRequest requestWithURL:url];
    [request setValue:@"application/rss+xml, application/xml" forHTTPHeaderField:@"Accept"];
    [request setValue:@"EEVEE-IME/macOS" forHTTPHeaderField:@"User-Agent"];
    [[_session dataTaskWithRequest:request] resume];
}
- (void)URLSession:(NSURLSession *)session task:(NSURLSessionTask *)task willPerformHTTPRedirection:(NSHTTPURLResponse *)response
        newRequest:(NSURLRequest *)request completionHandler:(void (^)(NSURLRequest *))completionHandler {
    completionHandler(nil);
}
- (void)URLSession:(NSURLSession *)session task:(NSURLSessionTask *)task didReceiveChallenge:(NSURLAuthenticationChallenge *)challenge
    completionHandler:(void (^)(NSURLSessionAuthChallengeDisposition, NSURLCredential *))completionHandler {
    completionHandler([challenge.protectionSpace.authenticationMethod isEqual:NSURLAuthenticationMethodServerTrust] ?
        NSURLSessionAuthChallengePerformDefaultHandling : NSURLSessionAuthChallengeCancelAuthenticationChallenge,nil);
}
- (void)URLSession:(NSURLSession *)session dataTask:(NSURLSessionDataTask *)task didReceiveResponse:(NSURLResponse *)response
    completionHandler:(void (^)(NSURLSessionResponseDisposition))completionHandler {
    BOOL ok = session==_session && [response isKindOfClass:NSHTTPURLResponse.class] &&
        [(NSHTTPURLResponse *)response statusCode]==200 && response.expectedContentLength<=(long long)EEAddress::byteLimit &&
        [response.URL isEqual:task.originalRequest.URL];
    if (ok) _status = 200;
    completionHandler(ok ? NSURLSessionResponseAllow : NSURLSessionResponseCancel);
}
- (void)URLSession:(NSURLSession *)session dataTask:(NSURLSessionDataTask *)task didReceiveData:(NSData *)data {
    if (session!=_session) return;
    if (data.length>EEAddress::byteLimit-_data.length) { _status = 0; [task cancel]; }
    else [_data appendData:data];
}
- (void)URLSession:(NSURLSession *)session task:(NSURLSessionTask *)task didCompleteWithError:(NSError *)error {
    if (session!=_session) return;
    void (^reply)(NSArray *) = _reply;
    NSArray *rows = error ? @[] : EEAddress::readIndex(_data,_status);
    [self cancel];
    if (reply) reply(rows);
}
@end
