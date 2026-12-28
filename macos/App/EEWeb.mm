#import "EEWeb.h"
#import "EEVault.h"
#include <arpa/inet.h>
#include <curl/curl.h>
#include <fcntl.h>
#include <libxml/HTMLparser.h>
#include <unistd.h>
#include <cstring>
#include <initializer_list>

namespace {
constexpr NSUInteger byteLimit = 1024*1024, textLimit = 20000;
typedef BOOL (^Check)(void);
typedef void (^Reply)(NSString *,NSString *);
struct Transfer {
    NSMutableData *buffer;
    Check valid;
    size_t headers = 0;
};

BOOL match(NSString *input, NSString *expression) {
    return [input rangeOfString:expression options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound;
}

// Parse a deliberately narrow subset accepted identically by NSURL and curl.
// Build the actual request from these components, never from response data.
NSString *address(NSString *value) {
    if (![value isKindOfClass:NSString.class] || !value.length || value.length>2048 ||
        !match(value,@"\\Ahttps://[a-z0-9.-]{3,253}(?::443)?(?:/[^?#\\\\\\s]*)?\\z")) return nil;
    NSURLComponents *url = [NSURLComponents componentsWithString:value];
    NSString *host = url.host.lowercaseString, *path = url.path;
    if (!host.length || !url.URL || url.user || url.password || url.query || url.fragment ||
        !match(host,@"\\A(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\\.)+[a-z]{2,63}\\z") ||
        match(host,@"\\.(?:local|localhost|localdomain|internal|home|lan|intranet|arpa|onion|invalid|test)\\z") ||
        (path.length && !match(path,@"\\A[\\p{L}\\p{N}._~/-]*\\z")) || [path containsString:@"//"] ||
        match(path,@"(?:^|/)(?:\\.{1,2}|login|signin|oauth|logout|auth|account)(?:/|$)|"
              @"token|cookie|password|passwd|api[-_]?key|secret|credential|[a-z0-9_=-]{40,}") ||
        match(url.percentEncodedPath,@"%(?:2f|2e|5c)")) return nil;
    return [NSString stringWithFormat:@"https://%@%@",host,path.length ? url.percentEncodedPath : @"/"];
}

BOOL publicAddress(const sockaddr *sa) {
    if (sa->sa_family==AF_INET) {
        const sockaddr_in *ip = (const sockaddr_in *)sa;
        uint32_t n = ntohl(ip->sin_addr.s_addr);
        unsigned a = n>>24, b = (n>>16)&255, c = (n>>8)&255;
        return ntohs(ip->sin_port)==443 && a!=0 && a!=10 && a!=127 && a<224 &&
            !(a==100 && b>=64 && b<=127) && !(a==169 && b==254) && !(a==172 && b>=16 && b<=31) &&
            !(a==192 && (b==168 || (b==0 && (c==0 || c==2)) || (b==88 && c==99))) &&
            !(a==198 && (b==18 || b==19 || (b==51 && c==100))) && !(a==203 && b==0 && c==113) &&
            n!=0xa83f8110U;
    }
    if (sa->sa_family!=AF_INET6) return NO;
    const sockaddr_in6 *ip = (const sockaddr_in6 *)sa;
    const uint8_t *b = ip->sin6_addr.s6_addr;
    return ntohs(ip->sin6_port)==443 && !ip->sin6_scope_id && (b[0]&0xe0)==0x20 &&
        !(b[0]==0x20 && (b[1]==2 || (b[1]==1 && (b[2]<2 || (b[2]==0xd && b[3]==0xb8))))) &&
        !(b[0]==0x3f && b[1]==0xff);
}

// Validate the exact address used to open each socket, including retries and
// IPv6 fallback. No second DNS lookup can switch to a private address.
curl_socket_t openPublic(void *ctx, curlsocktype purpose, struct curl_sockaddr *dst) {
    if (!ctx || !((Transfer *)ctx)->valid() || purpose!=CURLSOCKTYPE_IPCXN || !dst || dst->socktype!=SOCK_STREAM ||
        (dst->family!=AF_INET && dst->family!=AF_INET6) ||
        dst->addrlen<(dst->family==AF_INET ? sizeof(sockaddr_in) : sizeof(sockaddr_in6)) ||
        dst->addr.sa_family!=dst->family || !publicAddress(&dst->addr)) return CURL_SOCKET_BAD;
    int fd = socket(dst->family,SOCK_STREAM,IPPROTO_TCP);
    if (fd>=0 && fcntl(fd,F_SETFD,FD_CLOEXEC)<0) { close(fd); return CURL_SOCKET_BAD; }
    return fd;
}

BOOL tag(const xmlNode *node, const char *name) {
    return xmlStrcasecmp(node->name,BAD_CAST name)==0;
}
BOOL hidden(xmlNode *node) {
    for (const char *name : {"head","script","style","template","noscript","nav","footer","aside","iframe","object",
                             "embed","form","input","button","textarea","select","svg","canvas","video","audio"})
        if (tag(node,name)) return YES;
    if (xmlHasProp(node,BAD_CAST "hidden")) return YES;
    xmlChar *aria = xmlGetProp(node,BAD_CAST "aria-hidden");
    BOOL hide = aria && !xmlStrcasecmp(aria,BAD_CAST "true");
    xmlFree(aria);
    xmlChar *style = xmlGetProp(node,BAD_CAST "style");
    if (style) {
        NSString *raw = [NSString stringWithUTF8String:(const char *)style];
        hide |= raw.length>2048 || match(raw,@"display\\s*:\\s*none|visibility\\s*:\\s*hidden");
        xmlFree(style);
    }
    return hide;
}
void collect(xmlNode *node, NSMutableString *text, NSUInteger depth, NSUInteger &remaining) {
    if (depth>64) return;
    for (;node && remaining && text.length<textLimit*3;node=node->next) {
        --remaining;
        if (node->type==XML_TEXT_NODE && node->content) {
            NSString *s = [NSString stringWithUTF8String:(const char *)node->content];
            if (s) [text appendString:s];
        } else if (node->type==XML_ELEMENT_NODE && !hidden(node)) {
            BOOL block = tag(node,"p") || tag(node,"li") || tag(node,"div") || tag(node,"br") || tag(node,"tr") ||
                         tag(node,"section") || tag(node,"article") || tag(node,"pre") ||
                         (node->name[0]=='h' && node->name[1]>='1' && node->name[1]<='6');
            if (block && text.length && ![text hasSuffix:@"\n"]) [text appendString:@"\n"];
            collect(node->children,text,depth+1,remaining);
            if (block && ![text hasSuffix:@"\n"]) [text appendString:@"\n"];
            if (tag(node,"td") || tag(node,"th")) [text appendString:@" "];
        }
    }
}

NSString *extract(NSData *data, long status, NSString *type) {
    if (status!=200 || !data.length || data.length>byteLimit || !type.length || type.length>256 ||
        memchr(data.bytes,0,data.length)) return nil;
    NSString *mime = [type.lowercaseString componentsSeparatedByString:@";"].firstObject;
    mime = [mime stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet];
    if (![mime isEqual:@"text/html"] && ![mime isEqual:@"text/plain"]) return nil;
    NSString *source = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
    if (!source || match(source,@"<!ENTITY\\b|<!DOCTYPE[^>]{0,200}\\b(?:SYSTEM|PUBLIC)\\b")) return nil;
    if ([mime isEqual:@"text/html"]) {
        // No browser, script engine, external entity expansion or subresource loads.
        htmlDocPtr doc = htmlReadMemory((const char *)data.bytes,(int)data.length,nullptr,"UTF-8",
            HTML_PARSE_NONET|HTML_PARSE_NOERROR|HTML_PARSE_NOWARNING|HTML_PARSE_COMPACT|HTML_PARSE_RECOVER);
        if (!doc) return nil;
        NSMutableString *visible = [NSMutableString string];
        NSUInteger budget = 35000;
        collect(xmlDocGetRootElement(doc),visible,0,budget);
        xmlFreeDoc(doc);
        source = visible;
    }
    NSString *clean = [source stringByReplacingOccurrencesOfString:@"[\\p{Cf}\\p{Zs}\\t]+" withString:@" "
        options:NSRegularExpressionSearch range:NSMakeRange(0,source.length)];
    clean = [clean stringByReplacingOccurrencesOfString:@"\\s*\\R[\\s\\r\\n]*" withString:@"\n"
        options:NSRegularExpressionSearch range:NSMakeRange(0,clean.length)];
    clean = [clean stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (clean.length>textLimit) {
        NSRange last = [clean rangeOfComposedCharacterSequenceAtIndex:textLimit];
        clean = [clean substringToIndex:last.location];
    }
    return clean.length ? clean : nil;
}

int progress(void *p, curl_off_t, curl_off_t, curl_off_t, curl_off_t) {
    return ((Transfer *)p)->valid() ? 0 : 1;
}
size_t body(char *ptr, size_t size, size_t count, void *p) {
    Transfer *t = (Transfer *)p;
    if (!t->valid() || !size || count>(byteLimit-t->buffer.length)/size) return 0;
    [t->buffer appendBytes:ptr length:count*size];
    return count*size;
}
size_t header(char *, size_t size, size_t count, void *p) {
    Transfer *t = (Transfer *)p;
    if (!size || count>(32768-t->headers)/size) return 0;
    t->headers += count*size;
    return count*size;
}
NSString *download(NSString *url, Check valid) {
    static const bool initialized = curl_global_init(CURL_GLOBAL_DEFAULT)==CURLE_OK;
    if (!initialized || !valid()) return nil;
    CURL *curl = curl_easy_init();
    if (!curl) return nil;
    Transfer t{[NSMutableData data],valid};
    // Fresh handle per request. No cookie engine, shared cache, proxy,
    // credentials, referrer or redirect processing.
    bool ok = true;
#define WEB_OPTION(name,value) ok = ok && curl_easy_setopt(curl,CURLOPT_##name,value)==CURLE_OK
    WEB_OPTION(URL,url.UTF8String);
    WEB_OPTION(HTTPGET,1L);
    WEB_OPTION(HTTP_VERSION,(long)CURL_HTTP_VERSION_1_1);
    WEB_OPTION(FOLLOWLOCATION,0L);
    WEB_OPTION(PROXY,"");
    WEB_OPTION(NETRC,(long)CURL_NETRC_IGNORED);
    WEB_OPTION(HTTPAUTH,(long)CURLAUTH_NONE);
    WEB_OPTION(SSL_VERIFYPEER,1L);
    WEB_OPTION(SSL_VERIFYHOST,2L);
    WEB_OPTION(SSLVERSION,(long)CURL_SSLVERSION_TLSv1_2);
    WEB_OPTION(NOSIGNAL,1L);
    WEB_OPTION(CONNECTTIMEOUT_MS,5000L);
    WEB_OPTION(TIMEOUT_MS,12000L);
    WEB_OPTION(MAXFILESIZE_LARGE,(curl_off_t)byteLimit);
    WEB_OPTION(USERAGENT,"EEVEE-LocalSnapshot/1.0");
    WEB_OPTION(OPENSOCKETDATA,&t);
    WEB_OPTION(OPENSOCKETFUNCTION,openPublic);
    WEB_OPTION(XFERINFOFUNCTION,progress);
    WEB_OPTION(XFERINFODATA,&t);
    WEB_OPTION(NOPROGRESS,0L);
    WEB_OPTION(WRITEFUNCTION,body);
    WEB_OPTION(WRITEDATA,&t);
    WEB_OPTION(HEADERFUNCTION,header);
    WEB_OPTION(HEADERDATA,&t);
#undef WEB_OPTION
    long status = 0;
    char *type = nullptr;
    NSString *text = nil;
    if (ok && valid() && curl_easy_perform(curl)==CURLE_OK && valid() &&
        curl_easy_getinfo(curl,CURLINFO_RESPONSE_CODE,&status)==CURLE_OK &&
        curl_easy_getinfo(curl,CURLINFO_CONTENT_TYPE,&type)==CURLE_OK && type)
        text = extract(t.buffer,status,[NSString stringWithUTF8String:type]);
    curl_easy_cleanup(curl);
    return text;
}
}

BOOL EEWebCanFetch(NSString *url) { return address(url)!=nil; }
void EEWebFetch(NSString *url, Check valid, Reply done) {
    NSString *target = address(url);
    if (EEVaultOffline() || !target || !valid()) { done(@"",@"仅支持直接打开的公开 HTTPS 正文。"); return; }
    static dispatch_queue_t queue = dispatch_queue_create("eevee.public-snapshots",DISPATCH_QUEUE_SERIAL);
    dispatch_async(queue,^{
        @autoreleasepool {
            NSString *text = download(target,valid);
            dispatch_async(dispatch_get_main_queue(),^{
                done(text ?: @"",text ? @"" : @"未取得正文。请检查公开网址、网络和网页格式，登录页请手动摘录。");
            });
        }
    });
}

BOOL EETestWeb(void) {
    if (!EEVaultOffline() || !EEWebCanFetch(@"https://example.org/guide") ||
        !EEWebCanFetch(@"https://docs.example.org:443/page.html")) return NO;
    for (NSString *s in @[@"http://example.org/",@"file:///tmp/doc",@"https://localhost/",@"https://example.local/",
        @"https://127.0.0.1/",@"https://[::1]/",@"https://example.org:8443/",@"https://example.org/#user",
        @"https://user@example.org/",@"https://example.org/?key=value",@"https://example.org/%2e%2e/other",
        @"https://example.org/credential",@"https://example.org/a%0Aother",@"https://example.org/a\\b"])
        if (EEWebCanFetch(s)) return NO;
    auto usable = [](const char *s) {
        sockaddr_in v4{}; v4.sin_family = AF_INET; v4.sin_port = htons(443);
        if (inet_pton(AF_INET,s,&v4.sin_addr)==1) return publicAddress((sockaddr *)&v4);
        sockaddr_in6 v6{}; v6.sin6_family = AF_INET6; v6.sin6_port = htons(443);
        return (BOOL)(inet_pton(AF_INET6,s,&v6.sin6_addr)==1 && publicAddress((sockaddr *)&v6));
    };
    if (!usable("93.184.216.34") || !usable("2606:4700:4700::1111")) return NO;
    for (const char *s : {"127.0.0.1","169.254.169.254","192.168.0.9","172.30.0.1","10.0.0.1","100.64.0.1",
                           "::ffff:10.0.0.1","fc00::1","fe80::1","2001:db8::1","::1","2002::1"})
        if (usable(s)) return NO;
    NSString *fixture = @"<html><head><title>skip</title></head><body><script>skip</script><style>skip</style>"
        @"<nav>skip</nav><div hidden>skip</div><p style=\"display: none\">skip</p><article>海风 &amp; 计划"
        @"<p>周三<b>排练</b></p><img src=\"https://example.org/image\"></article></body></html>";
    NSData *sample = [fixture dataUsingEncoding:NSUTF8StringEncoding];
    NSString *result = extract(sample,200,@"text/html; charset=utf-8");
    if (![result containsString:@"海风 & 计划"] || ![result containsString:@"周三排练"] ||
        [result containsString:@"skip"] || [result containsString:@"example.org"] ||
        extract(sample,302,@"text/html") || extract(sample,200,@"application/octet-stream") ||
        extract([NSMutableData dataWithLength:byteLimit+1],200,@"text/plain")) return NO;
    Transfer t{[NSMutableData data],^BOOL{ return YES; }};
    char value[] = "data";
    return body(value,1,4,&t)==4 && !body(value,1,byteLimit,&t) && !header(value,1,32769,&t);
}
