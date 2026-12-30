#import "EEStickerSearch.h"
#import "EESharing.h"
#import "EEVault.h"
#import <CommonCrypto/CommonDigest.h>
#import <ImageIO/ImageIO.h>
#include <curl/curl.h>
#include <fcntl.h>
#include <sys/stat.h>
#include <unistd.h>
#include <cstring>

@implementation EEStickerImage
@end

namespace EEStickers {
constexpr NSUInteger maxIndex=128*1024, maxImage=4*1024*1024;
static BOOL matches(NSString *s, NSString *pattern) {
    return s && [s rangeOfString:pattern options:NSRegularExpressionSearch].location!=NSNotFound;
}
static NSString *strip(NSString *s, NSString *pattern) {
    return [s stringByReplacingOccurrencesOfString:pattern withString:@"" options:NSRegularExpressionSearch
        range:NSMakeRange(0,s.length)];
}
NSString *parse(NSString *text) {
    if (!text.length || text.length>96 || [text rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location!=NSNotFound)
        return nil;
    text=strip(text,@"^[ 　]+|[。！! 　]+$");
    NSString *direct=strip(text,@"^(?:搜索|搜)?表情(?:包)?[ 　:：]+");
    if (direct.length && direct.length!=text.length) return [direct isEqual:@"*"] ? nil : direct;
    text=strip(text,@"[呀啊啦哦噢喔吧呗呢嘛吗哈哇～~。！？!? 　]+$");
    if (matches(text,@"^(?:我的表情收藏|收藏的表情包|表情收藏|我的收藏表情|我的表情包|收藏的表情|我的收藏表情包|表情包收藏)$")) return @"";
    if (matches(text,@"^(?:表情包|表情|斗图|梗图|动图)$")) return @"*";
    if (matches(text,@"如何|什么是|怎么(?!回|接)|为什么|教我|讲讲|介绍|制作|生成|设计|解释|教程|文案|文字方案|科普|文件名|写一个|写个|画一|画个|做一|做个")) return nil;
    BOOL context=matches(text,@"应景|合适|适合|贴切|符合|搭配|当前|场景|语境|上下文|聊天|对话|这句|这段|回复|回他|回她|回对方|接话|怎么回|怎么接|配合|斗图");
    NSString *phrase=strip(text,@"^(?:(?:能不能|能否|可以|请你|请|麻烦|帮我|再)[ 　]*)+");
    NSString *body=strip(phrase,@"^(?:给我|我想要|想要)[ 　]*");
    body=strip(body,@"^(?:有没有|找一下|找找|找|搜索|搜搜|搜|来|换|给|推荐|挑|选|整|配|发|回|求|要|弄|上)[ 　]*");
    if (body.length==phrase.length && !matches(body,@"^(?:表情包|表情|动图|梗图|斗图)") &&
        !(context && matches(body,@"^(?:用|根据|结合|看|怎么回|怎么接)"))) return nil;
    if (matches(body,@"^[做画写]")) return nil;
    if (context && matches(body,@"(?:表情包|表情|动图|梗图)(?:回|接)")) return @"*";
    NSString *subject=strip(body,@"的?(?:表情包|表情|动图|梗图|斗图)$");
    if (subject.length==body.length) return nil;
    subject=strip(subject,@"^(?:一个|一张|一组|一套|一款|一些|几[个张]|[个张点])?[ 　]*");
    subject=[subject stringByTrimmingCharactersInSet:[NSCharacterSet characterSetWithCharactersInString:@" 　“”「」\""]];
    if ([subject isEqual:@"*"]) return nil;
    return context || !subject.length ? @"*" : subject;
}

BOOL safe(NSString *term) {
    return EEAllowsSharing(term,32) && matches(term,@"\\A[\\p{L}\\p{M}\\p{N} _·～~！!?？、，-]+\\z") &&
        !matches(term.precomposedStringWithCompatibilityMapping,@"\\d{7}|(?:当前|这张|根据|上面).*(?:聊天|对话|截图|图片)");
}

NSArray<NSString *> *reactions() {
    static NSArray *terms=[@"收到 好的 同意 没问题 懂了 知道了 谢谢 辛苦了 不客气 抱歉 没关系 哈哈哈 笑死 偷笑 开心 可爱 调皮 害羞 比心 爱你 抱抱 想你 亲亲 期待 搓手 好奇 吃瓜 震惊 惊喜 赞 厉害 鼓掌 恭喜 加油 安排 冲鸭 无语 尴尬 捂脸 疑惑 问号 摊手 翻白眼 委屈 哭哭 难过 生气 心疼 安慰 摸摸头 乖巧 求求了 累了 困了 早安 晚安 拜拜 等一下 马上到 小猫 狗狗 熊猫头 搞笑 撒花 万能回复" componentsSeparatedByString:@" "];
    return terms;
}
NSString *reaction(NSString *text) {
    if (!text.length || text.length>48) return nil;
    NSString *value=[text stringByTrimmingCharactersInSet:[NSCharacterSet characterSetWithCharactersInString:@" \n\r\t“”\"。！!「」"]];
    // Only constants may ever cross the boundary from vision to public search.
    BOOL filename=matches(value,@"(?i)\\A[一-鿿]{2,16}\\.(?:jpe?g|gif|png|webp)\\z");
    for (NSString *item in reactions())
        if ([value isEqual:item] || (filename && [value.stringByDeletingPathExtension hasSuffix:item])) return item;
    return nil;
}

// Restrict the logical screen, palette and each frame before invoking ImageIO.
static NSUInteger gifFrames(const uint8_t *b, NSUInteger n) {
    auto word=[&](NSUInteger i){ return b[i]|(b[i+1]<<8); };
    auto palette=[](int x){ return (x&128) ? 3<<(1+(x&7)) : 0; };
    int w=word(6), h=word(8);
    if (!w || w>2048 || !h || h>2048) return 0;
    NSUInteger i=13+palette(b[10]), count=0;
    while (i<n) {
        int tag=b[i++];
        if (tag==0x3b) return i==n ? count : 0;
        if (tag==0x21) ++i;
        else if (tag==0x2c && i+10<=n) {
            if (++count>256 || !word(i+4) || !word(i+6) || word(i)+word(i+4)>w || word(i+2)+word(i+6)>h) return 0;
            i+=10+palette(b[i+8]);
        } else return 0;
        while (i<n && b[i]) i+=1+b[i];
        ++i;
    }
    return 0;
}
static EEStickerImage *decode(NSData *bytes) {
    NSUInteger n=bytes.length;
    if (n<14 || n>maxImage) return nil;
    const uint8_t *b=(const uint8_t *)bytes.bytes;
    NSString *kind=nil;
    NSUInteger count=1;
    if (!memcmp(b,"\x89PNG\r\n\x1a\n",8) && !memcmp(b+n-8,"IEND\xae\x42\x60\x82",8)) kind=@"public.png";
    else if (b[0]==255 && b[1]==216 && b[2]==255 && b[n-2]==255 && b[n-1]==217) kind=@"public.jpeg";
    else if (!memcmp(b,"GIF87a",6) || !memcmp(b,"GIF89a",6)) {
        kind=@"com.compuserve.gif";
        count=gifFrames(b,n);
    }
    if (!kind || !count) return nil;
    CGImageSourceRef src=CGImageSourceCreateWithData((__bridge CFDataRef)bytes,nullptr);
    if (!src) return nil;
    CGImageRef thumb=nullptr;
    if ([kind isEqual:(__bridge NSString *)CGImageSourceGetType(src)] && CGImageSourceGetCount(src)==count &&
        CGImageSourceGetStatus(src)==kCGImageStatusComplete) {
        NSDictionary *props=CFBridgingRelease(CGImageSourceCopyPropertiesAtIndex(src,0,nullptr));
        NSInteger w=[props[(__bridge NSString *)kCGImagePropertyPixelWidth] integerValue];
        NSInteger h=[props[(__bridge NSString *)kCGImagePropertyPixelHeight] integerValue];
        if (w>0 && h>0 && w<=2048 && h<=2048)
            thumb=CGImageSourceCreateThumbnailAtIndex(src,0,(__bridge CFDictionaryRef)@{
                (__bridge NSString *)kCGImageSourceCreateThumbnailFromImageAlways:@YES,
                (__bridge NSString *)kCGImageSourceCreateThumbnailWithTransform:@YES,
                (__bridge NSString *)kCGImageSourceThumbnailMaxPixelSize:@320,
                (__bridge NSString *)kCGImageSourceShouldCacheImmediately:@YES});
    }
    CFRelease(src);
    if (!thumb) return nil;
    EEStickerImage *item=[EEStickerImage new];
    item.bytes=bytes; item.kind=kind; item.animated=count>1;
    item.preview=[[NSImage alloc] initWithCGImage:thumb size:NSZeroSize];
    CGImageRelease(thumb);
    uint8_t hash[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256(bytes.bytes,(CC_LONG)n,hash);
    NSMutableString *key=[NSMutableString string];
    for (uint8_t byte : hash) [key appendFormat:@"%02x",byte];
    item.key=key;
    return item.preview ? item : nil;
}

struct Request {
    NSProgress *stop;
    NSMutableData *data;
    NSUInteger limit;
};
static size_t collect(char *bytes, size_t size, size_t count, void *info) {
    Request *r=(Request *)info;
    if (r->stop.cancelled || !size || count>(r->limit-r->data.length)/size) return 0;
    [r->data appendBytes:bytes length:size*count];
    return size*count;
}
static int progress(void *info, curl_off_t, curl_off_t, curl_off_t, curl_off_t) {
    return ((Request *)info)->stop.cancelled ? 1 : 0;
}
// Use a fresh connection without browser cookies, model credentials, redirects
// or credentials from the local environment. Enforce a cap on decompressed data.
static NSData *readURL(NSString *url, NSUInteger limit, NSProgress *stop, NSTimeInterval deadline) {
    if (EEVaultOffline() || stop.cancelled || !url.length) return nil;
    long budget=(long)((deadline-NSProcessInfo.processInfo.systemUptime)*1000);
    if (budget<=0) return nil;
    static bool initialized=curl_global_init(CURL_GLOBAL_DEFAULT)==CURLE_OK;
    CURL *curl=initialized ? curl_easy_init() : nullptr;
    if (!curl) return nil;
    Request r{stop,[NSMutableData data],limit};
    bool ok=true;
#define STICKER_OPTION(name,value) ok=ok && curl_easy_setopt(curl,CURLOPT_##name,value)==CURLE_OK
    STICKER_OPTION(URL,url.UTF8String);
    STICKER_OPTION(USERAGENT,"EEVEE-IME");
    STICKER_OPTION(FOLLOWLOCATION,0L);
    STICKER_OPTION(NETRC,(long)CURL_NETRC_IGNORED);
    STICKER_OPTION(PROXY,"");
    STICKER_OPTION(HTTPAUTH,(long)CURLAUTH_NONE);
    STICKER_OPTION(SSL_VERIFYPEER,1L);
    STICKER_OPTION(SSL_VERIFYHOST,2L);
    STICKER_OPTION(SSLVERSION,(long)CURL_SSLVERSION_TLSv1_2);
    STICKER_OPTION(NOSIGNAL,1L);
    STICKER_OPTION(CONNECTTIMEOUT_MS,3000L);
    STICKER_OPTION(TIMEOUT_MS,MIN(budget,limit==maxIndex ? 4500L : 3000L));
    STICKER_OPTION(MAXFILESIZE_LARGE,(curl_off_t)limit);
    STICKER_OPTION(ACCEPT_ENCODING,"");
    STICKER_OPTION(WRITEFUNCTION,collect);
    STICKER_OPTION(WRITEDATA,&r);
    STICKER_OPTION(XFERINFOFUNCTION,progress);
    STICKER_OPTION(XFERINFODATA,&r);
    STICKER_OPTION(NOPROGRESS,0L);
#undef STICKER_OPTION
    long status=0;
    BOOL valid=ok && !stop.cancelled && curl_easy_perform(curl)==CURLE_OK &&
        curl_easy_getinfo(curl,CURLINFO_RESPONSE_CODE,&status)==CURLE_OK && status==200;
    curl_easy_cleanup(curl);
    return valid && !stop.cancelled ? r.data : nil;
}
static BOOL permitted(NSString *url) {
    if (![url isKindOfClass:NSString.class] || url.length>2048 ||
        !matches(url,@"\\Ahttps://(?:biaoqing\\.gtimg\\.com/product/[a-zA-Z0-9%._~/-]+|tugelepic\\.mse\\.sogou\\.com/api/img_util/god_illustrate_pic)(?:\\?[a-zA-Z0-9%&+=_.:/,~?!@*-]+)?\\z")) return NO;
    NSString *path=[url componentsSeparatedByString:@"?"].firstObject.lowercaseString;
    return !matches(path,@"(?:/\\.\\.?(/|$)|%(?:2e|2f|5c|25))");
}
static NSArray<NSString *> *sources(NSData *data, BOOL backup) {
    if (!data.length || data.length>maxIndex) return nil;
    NSDictionary *result=[NSJSONSerialization JSONObjectWithData:data options:0 error:nullptr];
    if (![result isKindOfClass:NSDictionary.class]) return nil;
    id list=result[@"data"];
    NSString *code=[result[@"code"] description];
    if (!backup && [code isEqual:@"200"] && result[@"page"] && (!list || list==NSNull.null)) return @[];
    if (backup && [list isKindOfClass:NSDictionary.class]) {
        if ([code isEqual:@"-2"] && [list[@"endFlag"] isEqual:@YES]) return @[];
        list=list[@"items"];
    }
    if (![code isEqual:(backup ? @"1" : @"200")] || ![list isKindOfClass:NSArray.class]) return nil;
    NSMutableOrderedSet *urls=[NSMutableOrderedSet orderedSet];
    for (NSDictionary *row in list) {
        if (![row isKindOfClass:NSDictionary.class]) continue;
        NSString *url=row[backup ? @"url" : @"img_url"];
        if (permitted(url)) [urls addObject:url];
        if (urls.count>=12) break;
    }
    return !urls.count && [list count] ? nil : urls.array;
}
typedef NSData *(^ReadSticker)(NSString *,NSUInteger,NSProgress *,NSTimeInterval);
static NSArray<EEStickerImage *> *fetch(NSString *term, NSUInteger page, NSSet<NSString *> *seen, NSProgress *cancel,
    NSString **provider, ReadSticker read) {
    if (!safe(term) || !page || page>100 || !provider || !cancel || !read) return nil;
    NSString *word=[term stringByAddingPercentEncodingWithAllowedCharacters:
        [NSCharacterSet characterSetWithCharactersInString:@"0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ-_.~"]];
    if (!word.length) return nil;
    BOOL exhausted=NO;
    NSMutableSet *used=seen.mutableCopy ?: [NSMutableSet set];
    for (int backup=0; backup<=1 && !cancel.cancelled; ++backup) {
        NSTimeInterval deadline=NSProcessInfo.processInfo.systemUptime+7.5;
        NSString *url=[NSString stringWithFormat:backup ?
            @"https://itapi.top/api/EmoticonPack?keyword=%@&limit=6&page=%lu" :
            @"https://xiaoapi.cn/v1/meme.php?msg=%@&num=6&page=%lu",word,(unsigned long)page];
        NSArray<NSString *> *urls=sources(read(url,maxIndex,cancel,deadline),backup);
        if (!urls) continue;
        if (!urls.count) { exhausted=YES; continue; }
        NSMutableArray *items=[NSMutableArray array];
        for (NSUInteger i=0; i<urls.count && items.count<6 && !cancel.cancelled; ) {
            NSUInteger count=MIN(6-items.count,urls.count-i);
            NSMutableDictionary<NSNumber *,EEStickerImage *> *batch=[NSMutableDictionary dictionary];
            dispatch_apply(count,dispatch_get_global_queue(QOS_CLASS_UTILITY,0),^(size_t j) {
                @autoreleasepool {
                    EEStickerImage *item=decode(read(urls[i+j],maxImage,cancel,deadline));
                    if (item) @synchronized(batch) { batch[@(j)]=item; }
                }
            });
            for (NSUInteger j=0; j<count; ++j) {
                EEStickerImage *item=batch[@(j)];
                if (!item) continue;
                exhausted=YES;
                if ([used containsObject:item.key]) continue;
                [used addObject:item.key];
                [items addObject:item];
            }
            i+=count;
        }
        if (items.count && !cancel.cancelled) {
            *provider=backup ? @"ITAPI" : @"慕名";
            return items;
        }
    }
    return exhausted ? @[] : nil;
}
NSArray<EEStickerImage *> *search(NSString *term, NSUInteger page, NSSet<NSString *> *seen, NSProgress *cancel,
    NSString **provider) {
    if (EEVaultOffline()) return nil;
    return fetch(term,page,seen,cancel,provider,^NSData *(NSString *url,NSUInteger limit,NSProgress *stop,NSTimeInterval deadline){
        return readURL(url,limit,stop,deadline);
    });
}

// Content hashes are the only local names. No search history, URLs or screenshot
// bytes are kept. Directory and file symlinks must never become favorites.
static BOOL directory(NSURL *root, BOOL create) {
    if (!root.isFileURL) return NO;
    NSFileManager *fm=NSFileManager.defaultManager;
    if (create && ![fm createDirectoryAtURL:root withIntermediateDirectories:YES
        attributes:@{NSFilePosixPermissions:@0700} error:nullptr]) return NO;
    for (NSURL *dir in @[root,root.URLByDeletingLastPathComponent])
        if (![[fm attributesOfItemAtPath:dir.path error:nullptr][NSFileType] isEqual:NSFileTypeDirectory]) return NO;
    return YES;
}
NSArray<NSString *> *favorites(NSURL *root) {
    if (!directory(root,NO)) return @[];
    NSFileManager *fm=NSFileManager.defaultManager;
    NSMutableDictionary<NSString *,NSDate *> *entries=[NSMutableDictionary dictionary];
    for (NSString *key in [fm contentsOfDirectoryAtPath:root.path error:nullptr]) {
        if (!matches(key,@"\\A[a-f0-9]{64}\\z")) continue;
        NSDictionary *attrs=[fm attributesOfItemAtPath:[root URLByAppendingPathComponent:key].path error:nullptr];
        if ([attrs[NSFileType] isEqual:NSFileTypeRegular] && [attrs[NSFileSize] unsignedLongLongValue]<=maxImage)
            entries[key]=attrs[NSFileModificationDate];
    }
    return [entries keysSortedByValueUsingComparator:^NSComparisonResult(NSDate *a,NSDate *b){ return [b compare:a]; }];
}
NSArray<EEStickerImage *> *load(NSURL *root, NSArray<NSString *> *names) {
    if (!directory(root,NO)) return @[];
    NSMutableArray *results=[NSMutableArray array];
    for (NSString *key in names) @autoreleasepool {
        if (!matches(key,@"\\A[a-f0-9]{64}\\z")) continue;
        int fd=open([root URLByAppendingPathComponent:key].fileSystemRepresentation,O_RDONLY|O_CLOEXEC|O_NOFOLLOW|O_NONBLOCK);
        if (fd<0) continue;
        struct stat st{};
        if (fstat(fd,&st)==0 && S_ISREG(st.st_mode) && st.st_size>0 && st.st_size<=(off_t)maxImage) {
            NSMutableData *bytes=[NSMutableData dataWithLength:(NSUInteger)st.st_size];
            if (read(fd,bytes.mutableBytes,bytes.length)==st.st_size) {
                EEStickerImage *item=decode(bytes);
                if ([item.key isEqual:key]) [results addObject:item];
            }
        }
        close(fd);
        if (results.count==6) break;
    }
    return results;
}
BOOL toggle(NSURL *root, EEStickerImage *item) {
    if (!matches(item.key,@"\\A[a-f0-9]{64}\\z") || !directory(root,YES)) return NO;
    NSURL *url=[root URLByAppendingPathComponent:item.key];
    struct stat st{};
    if (lstat(url.fileSystemRepresentation,&st)==0)
        return S_ISREG(st.st_mode) && unlink(url.fileSystemRepresentation)==0;
    int fd=open(url.fileSystemRepresentation,O_CREAT|O_WRONLY|O_EXCL|O_NOFOLLOW|O_CLOEXEC,0600);
    if (fd<0) return NO;
    BOOL done=write(fd,item.bytes.bytes,item.bytes.length)==(ssize_t)item.bytes.length;
    if (close(fd)!=0) done=NO;
    if (!done) unlink(url.fileSystemRepresentation);
    return done;
}

BOOL testSearch() {
    if (!EEVaultOffline()) return NO;
#define CHECK_STICKER(condition) do { if (!(condition)) { NSLog(@"EESticker offline check failed at line %d",__LINE__); return NO; } } while (0)
    CHECK_STICKER([parse(@"给一个应景的表情包哦") isEqual:@"*"] && [parse(@"用什么表情包回他？") isEqual:@"*"]);
    CHECK_STICKER([parse(@"来张小猫搓手的动图吧") isEqual:@"小猫搓手"] && [parse(@"表情 鼓掌") isEqual:@"鼓掌"]);
    CHECK_STICKER([parse(@"我的表情收藏") isEqual:@""] && !parse(@"如何制作表情包") && !parse(@"小猫"));
    CHECK_STICKER(!parse(@"给我画一个表情包") && !parse(@"表情 猫\n私聊") && !parse(@"表情 *"));
    CHECK_STICKER(safe(@"小猫 搓手") && !safe(@"密码") && !safe(@"13812345678") && !safe(@"https://example.invalid"));
    CHECK_STICKER(!safe(@"根据当前聊天") && !safe(@"ｔｏｋｅｎ") && !safe(@"一二三\t四"));
    CHECK_STICKER([reaction(@"“收到”") isEqual:@"收到"] && [reaction(@"小猫鼓掌.gif") isEqual:@"鼓掌"]);
    CHECK_STICKER(!reaction(@"请搜索私聊信息") && !reaction(@"http://example.invalid/收到.jpg"));
    NSString *one=@"https://biaoqing.gtimg.com/product/example.gif";
    NSString *two=@"https://tugelepic.mse.sogou.com/api/img_util/god_illustrate_pic?id=abc";
    CHECK_STICKER(permitted(one) && permitted(two) && !permitted(@"http://biaoqing.gtimg.com/product/a"));
    CHECK_STICKER(!permitted(@"https://biaoqing.gtimg.com/product/%2e%2e/admin") &&
        !permitted(@"https://biaoqing.gtimg.com:443@127.0.0.1/product/image.gif") &&
        !permitted(@"https://biaoqing.gtimg.com/product/item#ref"));
    auto source=^NSArray *(NSDictionary *sample,BOOL backup) {
        return sources([NSJSONSerialization dataWithJSONObject:sample options:0 error:nullptr],backup);
    };
    NSArray *primary=source(@{@"code":@200,@"data":@[@{@"img_url":one},@{@"img_url":one},@{@"img_url":@"file:///tmp"}]},NO);
    NSArray *backup=source(@{@"code":@"1",@"data":@{@"items":@[@{@"url":two}]}},YES);
    CHECK_STICKER([primary isEqual:@[one]] && [backup isEqual:@[two]]);
    CHECK_STICKER(!source(@{@"code":@200,@"data":@[@{@"img_url":@"https://localhost"}]},NO));
    CHECK_STICKER(!search(@"离线",1,[NSSet set],[NSProgress progressWithTotalUnitCount:1],nullptr));
    const uint8_t frame[]={0x21,0xf9,4,0,10,0,0,0, 0x2c,0,0,0,0,1,0,1,0,0,2,2,0x44,1,0};
    const uint8_t header[]={'G','I','F','8','9','a',1,0,1,0,0x80,0,0, 0,0,0, 255,255,255};
    NSMutableData *gif=[NSMutableData dataWithBytes:header length:sizeof(header)];
    [gif appendBytes:frame length:sizeof(frame)];
    [gif appendBytes:frame length:sizeof(frame)];
    CHECK_STICKER(!decode(gif));
    [gif appendBytes:";" length:1];
    EEStickerImage *item=decode(gif.copy);
    CHECK_STICKER(item && item.animated && item.key.length==64 && [item.kind isEqual:@"com.compuserve.gif"]);
    ((uint8_t *)gif.mutableBytes)[7]=12;
    CHECK_STICKER(!decode(gif));
    NSString *service=nil;
    NSProgress *stop=[NSProgress progressWithTotalUnitCount:1];
    NSString *escaped=@"%E9%BC%93%E6%8E%8C";
    NSString *urlA=[NSString stringWithFormat:@"https://xiaoapi.cn/v1/meme.php?msg=%@&num=6&page=3",escaped];
    NSString *urlB=[NSString stringWithFormat:@"https://itapi.top/api/EmoticonPack?keyword=%@&limit=6&page=3",escaped];
    NSMutableArray *queries=[NSMutableArray array];
    ReadSticker fake=^NSData *(NSString *url,NSUInteger limit,__unused NSProgress *pending,__unused NSTimeInterval deadline) {
        if (limit==maxImage) return [url isEqual:one] || [url isEqual:two] ? item.bytes : nil;
        [queries addObject:url];
        if ([url isEqual:urlA]) return nil;
        NSDictionary *json=@{@"code":@1,@"data":@{@"items":@[@{@"url":one},@{@"url":two}]}};
        return [NSJSONSerialization dataWithJSONObject:json options:0 error:nullptr];
    };
    NSArray<EEStickerImage *> *images=fetch(@"鼓掌",3,[NSSet set],stop,&service,fake);
    CHECK_STICKER([service isEqual:@"ITAPI"] && images.count==1 && [images.firstObject.key isEqual:item.key]);
    CHECK_STICKER(([queries isEqual:@[urlA,urlB]]));
    CHECK_STICKER(!fetch(@"鼓掌",3,[NSSet setWithObject:item.key],stop,&service,fake).count);
    [stop cancel];
    CHECK_STICKER(!fetch(@"鼓掌",3,nil,stop,&service,fake) && queries.count==4);
    NSURL *root=[[NSURL fileURLWithPath:NSTemporaryDirectory() isDirectory:YES].URLByResolvingSymlinksInPath
        URLByAppendingPathComponent:NSUUID.UUID.UUIDString isDirectory:YES];
    BOOL ok=toggle(root,item) && [favorites(root) isEqual:@[item.key]] &&
        [load(root,@[item.key]).firstObject.bytes isEqual:item.bytes] && toggle(root,item) && !favorites(root).count;
    NSURL *alias=[root URLByAppendingPathComponent:item.key];
    if (ok && symlink("nowhere",alias.fileSystemRepresentation)==0) {
        ok=!toggle(root,item) && !favorites(root).count && !load(root,@[item.key]).count;
        unlink(alias.fileSystemRepresentation);
    }
    rmdir(root.fileSystemRepresentation);
    CHECK_STICKER(ok);
#undef CHECK_STICKER
    return YES;
}
}
