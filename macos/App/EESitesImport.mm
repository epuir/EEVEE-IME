#import "EESitesDocument.h"
#import "EEVault.h"
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#include <fcntl.h>
#include <sys/stat.h>
#include <unistd.h>

namespace EESites {
namespace {
constexpr NSUInteger limit = 2*1024*1024;

// Read one explicitly selected local regular file. Check the opened descriptor
// and cap the read independently of the size returned by the file picker.
NSData *readFile(NSURL *file) {
    if (EEVaultOffline() || !file.isFileURL || file.host.length ||
        ![file.pathExtension.lowercaseString isEqual:@"html"]) return nil;
    NSNumber *local = nil;
    if (![file getResourceValue:&local forKey:NSURLVolumeIsLocalKey error:nullptr] || !local.boolValue) return nil;
    int flags = O_RDONLY|O_CLOEXEC|O_NONBLOCK;
#ifdef O_NOFOLLOW_ANY
    flags |= O_NOFOLLOW_ANY;
#else
    flags |= O_NOFOLLOW;
#endif
    int fd = open(file.fileSystemRepresentation,flags);
    if (fd<0) return nil;
    struct stat info{};
    NSMutableData *bytes = nil;
    if (fstat(fd,&info)==0 && S_ISREG(info.st_mode) && info.st_size>0 && info.st_size<=(off_t)limit) {
        bytes = [NSMutableData dataWithLength:(NSUInteger)info.st_size];
        NSUInteger offset = 0;
        while (offset<bytes.length) {
            ssize_t got = read(fd,(char *)bytes.mutableBytes+offset,bytes.length-offset);
            if (got<=0) { bytes = nil; break; }
            offset += (NSUInteger)got;
        }
        char extra;
        if (bytes && read(fd,&extra,1)!=0) bytes = nil;
    }
    close(fd);
    return bytes;
}

// Extract a deliberately narrow set of renderer-owned markers. No HTML engine,
// scripts, embedded resources, general-purpose href collection or URL fetching.
NSArray *parse(NSData *data) {
    if (!data.length || data.length>limit) return @[];
    NSString *s = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
    if ([s hasPrefix:@"\uFEFF"]) s = [s substringFromIndex:1];
    s = [s stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (![s hasPrefix:@"<!doctype html><html lang='zh-CN'>"] || ![s hasSuffix:@"</body></html>"]) return @[];
    NSString *pattern = nil;
    NSUInteger body = [s rangeOfString:@"<body"].location;
    NSUInteger script = [s rangeOfString:@"<(?:script|template|!--|textarea|noscript)"
                                 options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location;
    NSRange start = [s rangeOfString:@"<footer id='sources'>"];
    NSRange end = [s rangeOfString:@"</footer>"];
    if (start.location!=NSNotFound && end.location!=NSNotFound &&
        start.location<end.location && [s containsString:@" · EEVEE</title>"]) {
        s = [s substringWithRange:NSMakeRange(start.location,end.location-start.location)];
        pattern = @"<a href='(https://[^'<>\\s]{1,2048})' rel='noopener noreferrer' target='_blank'><strong>";
    } else if ([s containsString:@"<title>网页拼接 · EEVEE</title>"]) {
        start = [s rangeOfString:@"<main data-count='"];
        end = [s rangeOfString:@"</main>"];
        if (start.location==NSNotFound || end.location==NSNotFound || end.location<=start.location) return @[];
        s = [s substringWithRange:NSMakeRange(start.location,end.location-start.location)];
        pattern = @"<iframe src='(https://[^'<>\\s]{1,2048})' title='[^'<>]{1,320}' referrerpolicy='no-referrer'";
    } else if ([s containsString:@"<small>EEVEE · "] && [s containsString:@"<meta name='referrer' content='no-referrer'>"]) {
        start = [s rangeOfString:@"<div class='grid'>"];
        if (start.location==NSNotFound) start = [s rangeOfString:@"<h2>来源"];
        if (start.location==NSNotFound) return @[];
        s = [s substringFromIndex:start.location];
        pattern = @"<a rel='noopener noreferrer' target='_blank' href=\"(https://[^\"<>\\s]{1,2048})\">";
    } else return @[];
    if (body==NSNotFound || body>=start.location || script<start.location ||
        [s rangeOfString:@"<(?:script|style|template|!--|textarea|noscript)" options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound) return @[];
    NSRegularExpression *expression = [NSRegularExpression regularExpressionWithPattern:pattern options:0 error:nullptr];
    NSMutableOrderedSet *out = [NSMutableOrderedSet orderedSet];
    [expression enumerateMatchesInString:s options:0 range:NSMakeRange(0,s.length)
        usingBlock:^(NSTextCheckingResult *hit, NSMatchingFlags flags, BOOL *stop) {
            (void)flags;
            if (!hit || hit.numberOfRanges!=2) return;
            NSString *value = [s substringWithRange:[hit rangeAtIndex:1]];
            NSString *url = address(value);
            if (url) [out addObject:url];
            if (out.count==30) *stop = YES;
        }];
    return out.array;
}

}

NSArray<NSString *> *importSources(void) {
    if (EEVaultOffline()) return nil;
    NSOpenPanel *open = NSOpenPanel.openPanel;
    open.title = @"导入 EEVEE 保存的网页来源";
    open.allowedContentTypes = @[UTTypeHTML];
    open.allowsMultipleSelection = NO;
    open.resolvesAliases = NO;
    open.canChooseDirectories = NO;
    open.canChooseFiles = YES;
    if ([open runModal]!=NSModalResponseOK) return nil;
    NSArray *urls = parse(readFile(open.URL));
    if (!urls.count) return @[];
    NSAlert *alert = [NSAlert new];
    alert.messageText = @"请勾选要导入的原站";
    alert.informativeText = @"仅将勾选的公开网址加入本机网站管理器。不会执行 HTML、访问网站或自动收藏。";
    NSScrollView *scroll = [[NSScrollView alloc] initWithFrame:NSMakeRect(0,0,502,MIN(305,urls.count*33+12))];
    scroll.hasVerticalScroller = YES;
    scroll.borderType = NSBezelBorder;
    NSView *content = [[NSView alloc] initWithFrame:NSMakeRect(0,0,480,urls.count*33+8)];
    NSMutableArray *checks = [NSMutableArray array];
    for (NSString *url in urls) {
        NSButton *check = [NSButton checkboxWithTitle:url target:nil action:nullptr];
        check.frame = NSMakeRect(8,NSHeight(content.bounds)-33*(checks.count+1),467,27);
        check.state = NSControlStateValueOff;
        check.lineBreakMode = NSLineBreakByTruncatingMiddle;
        check.toolTip = url;
        [content addSubview:check];
        [checks addObject:check];
    }
    scroll.documentView = content;
    [content scrollPoint:NSMakePoint(0,MAX(0,NSHeight(content.bounds)-scroll.contentSize.height))];
    alert.accessoryView = scroll;
    [alert addButtonWithTitle:@"取消"];
    [alert addButtonWithTitle:@"导入选中"];
    if ([alert runModal]!=NSAlertSecondButtonReturn) return nil;
    NSMutableArray *chosen = [NSMutableArray array];
    for (NSButton *check in checks) if (check.state==NSControlStateValueOn) [chosen addObject:check.title];
    return chosen.count ? chosen : nil;
}

BOOL testImport(void) {
    NSString *header = @"<!doctype html><html lang='zh-CN'><head><title>";
    NSString *research = [header stringByAppendingString:@"资料页 · EEVEE</title></head><body><footer id='sources'><ol>"
        @"<li id='s1'><a href='https://example.org/help' rel='noopener noreferrer' target='_blank'><strong>帮助</strong></a></li>"
        @"<li id='s2'><a href='https://127.0.0.1/' rel='noopener noreferrer' target='_blank'><strong>跳过</strong></a></li>"
        @"</ol></footer></body></html>"];
    NSString *split = [header stringByAppendingString:@"网页拼接 · EEVEE</title></head><body><main data-count='2'>"
        @"<iframe src='https://example.net/a' title='示例' referrerpolicy='no-referrer'></iframe>"
        @"<iframe src='https://example.net/a' title='重复' referrerpolicy='no-referrer'></iframe></main>"
        @"<script>ignored()</script></body></html>"];
    NSString *spoof = [research stringByReplacingOccurrencesOfString:@"<ol>" withString:@"<script>"];
    NSArray *urls = @[@"https://example.org/help",@"https://example.net/a"];
    NSDictionary *local = entry(@"split",@"示例",urls);
    return [parse([research dataUsingEncoding:NSUTF8StringEncoding]) isEqual:@[urls[0]]] &&
        [parse([split dataUsingEncoding:NSUTF8StringEncoding]) isEqual:@[urls[1]]] &&
        [parse([html(local) dataUsingEncoding:NSUTF8StringEncoding]) isEqual:urls] &&
        !parse([spoof dataUsingEncoding:NSUTF8StringEncoding]).count &&
        !parse([@"<a href='https://example.org/help'>普通网页</a>" dataUsingEncoding:NSUTF8StringEncoding]).count &&
        !parse([NSMutableData dataWithLength:limit+1]).count;
}
}
