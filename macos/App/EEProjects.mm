#import "EEProjects.h"
#import "EEModel.h"
#import "EEPageCapture.h"
#import "EEProjectAssets.h"
#import "EEProjectDocuments.h"
#import "EEProjectPeople.h"
#import "EEProjectGit.h"
#import "EEProjectResearch.h"
#import "EEWork.h"
#import <CommonCrypto/CommonDigest.h>
#import "EEWeb.h"
#import "EEVault.h"
#import "EEMemory.h"
#import "EEControlCenter.h"
#include <atomic>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <dirent.h>
#include <fcntl.h>
#include <sys/param.h>
#include <sys/mount.h>
#include <sys/stat.h>
#include <unistd.h>

namespace {
NSString *const area = @"projects";
constexpr NSUInteger projectLimit = 96, taskLimit = 16, sourceLimit = 16;
constexpr NSUInteger maxFile = 512*1024, maxNote = 20000;
std::atomic<NSUInteger> revision{1};
constexpr NSTimeInterval refreshPeriod = 6*60*60;
NSString *const autoFlag = @"EEAutomaticProjectLinks";
NSNotificationName const webChanged = @"EEProjectWebChanged";
NSTimer *webTimer;
std::atomic<NSUInteger> job{0};
BOOL fetching;
void cancelWeb() { ++job; fetching = NO; }
void pruneScopes(NSArray *items);
typedef BOOL (^Check)(void);
typedef void (^Reply)(NSString *);

NSString *trim(NSString *s) { return [s stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet]; }
BOOL titleOK(NSString *s, NSUInteger limit = 60) {
    return [s isKindOfClass:NSString.class] && s.length && s.length<=limit && [trim(s) isEqual:s] &&
        [s rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location==NSNotFound &&
        [s rangeOfCharacterFromSet:NSCharacterSet.newlineCharacterSet].location==NSNotFound;
}
NSRegularExpression *pattern(NSString *text) {
    return [NSRegularExpression regularExpressionWithPattern:text options:NSRegularExpressionCaseInsensitive error:nullptr];
}
BOOL matches(NSRegularExpression *re, NSString *text) {
    return [re firstMatchInString:text options:0 range:NSMakeRange(0,text.length)] != nil;
}
BOOL sensitive(NSString *s) {
    static NSRegularExpression *re = pattern(@"密钥|密码|验证码|口令|证书|身份证|银行卡|authorization|bearer\\s|api[ _-]?key|"
        @"passwd|password|private[ _-]?key|access[ _-]?key|secret|token|cookie|credential|connectionstring|"
        @"sk-[a-z0-9_-]{8,}|[a-z0-9_+=-]{40,}|[\\w.+-]+@[\\w.-]+\\.[a-z]{2,}|1[3-9]\\d{9}|"
        @"(?:/Users/|/Volumes/|/private/|/home/|/tmp/|/etc/|/var/|~/|[a-z]:[\\\\/]|https?://|\\p{Cf})");
    return !re || matches(re,s);
}
BOOL linkOK(NSString *url) {
    if (!titleOK(url,2048) || [url rangeOfCharacterFromSet:NSCharacterSet.whitespaceCharacterSet].location!=NSNotFound) return NO;
    NSURLComponents *u = [NSURLComponents componentsWithString:url];
    return [@[@"https",@"http"] containsObject:u.scheme.lowercaseString ?: @""] && u.host.length && u.URL &&
        !u.user && !u.password && !u.query && !u.fragment;
}
BOOL skip(NSString *leaf) {
    static NSSet *ignored = [NSSet setWithArray:[@"library cache logs node_modules __pycache__ build builds dist target bin obj vendor packages coverage generated keychains vault"
        componentsSeparatedByString:@" "]];
    static NSRegularExpression *re = pattern(@"^([.~]|id_(rsa|ed25519|dsa)|env[.-])|\\.min\\.|auth[._-]|service[._-]?account|"
        @"\\.env(?:\\.|$)|\\.(?:app|bundle|framework|photoslibrary|keychain|p12|pfx|pem|cer|key|lock)$");
    return !titleOK(leaf,255) || [leaf containsString:@"/"] || [ignored containsObject:leaf.lowercaseString] ||
        !re || matches(re,leaf) || sensitive(leaf);
}
BOOL readableName(NSString *leaf) {
    static NSSet *types = [NSSet setWithArray:[@"txt md markdown rst csv tsv json jsonc yaml yml toml xml html css sql proto ts tsx js jsx vue cs c cpp cc h hpp m mm swift py java kt lua go rs rb shader prefab scene fire docx xlsx skel atlas"
        componentsSeparatedByString:@" "]];
    return [types containsObject:leaf.pathExtension.lowercaseString];
}
NSUInteger fileLimit(NSString *name) {
    if (EEProjectOffice(name)) return 8*1024*1024;
    if ([EEProjectAssets nameOnly:name]) return 64*1024*1024; // path checks only
    if ([EEProjectAssets art:name]) return 4*1024*1024;
    return maxFile;
}
BOOL gitPath(NSString *path) {
    if (!titleOK(path,180) || path.isAbsolutePath || [path containsString:@"//"] || [path containsString:@"\\"] ||
        !readableName(path) || EEProjectOffice(path) || [@[@"skel",@"atlas"] containsObject:path.pathExtension.lowercaseString]) return NO;
    for (NSString *part in path.pathComponents) if (skip(part)) return NO;
    return YES;
}
BOOL validPath(NSString *path, BOOL folder) {
    if (!titleOK(path,1024) || ![path hasPrefix:@"/"] || [path containsString:@"//"] || [path hasSuffix:@"/"] ||
        [path containsString:@"/../"] || [path containsString:@"/./"]) return NO;
    NSArray<NSString *> *parts = path.pathComponents;
    if (parts.count<4 || parts.count>64 || [path caseInsensitiveCompare:NSHomeDirectory()]==NSOrderedSame) return NO;
    if ([@[@"system",@"volumes",@"network",@"net",@"home",@"dev",@"applications",@"cores",@"usr"]
         containsObject:parts[1].lowercaseString]) return NO;
    for (NSUInteger i=1; i<parts.count; ++i) if (skip(parts[i])) return NO;
    return folder || readableName(parts.lastObject);
}

BOOL sourceOK(NSDictionary *s) {
    if (![s isKindOfClass:NSDictionary.class]) return NO;
    NSString *kind = s[@"kind"];
    if (s[@"git"] && (![kind isEqual:@"folder"] || ![s[@"git"] isEqual:@YES])) return NO;
    if ([kind isEqual:@"file"] || [kind isEqual:@"folder"]) return validPath(s[@"path"],[kind isEqual:@"folder"]);
    NSString *body = s[@"body"];
    if (s[@"path"] || !titleOK(s[@"name"]) || ![body isKindOfClass:NSString.class] || body.length>maxNote) return NO;
    if (![kind isEqual:@"link"]) return [kind isEqual:@"note"] && trim(body).length;
    if (!linkOK(s[@"url"]) || !EEPageCaptureValid(s)) return NO;
    for (NSString *key in @[@"automatic",@"updated",@"checked",@"failed"])
        if (s[key] && ![s[key] isKindOfClass:NSNumber.class]) return NO;
    NSString *snapshot = s[@"snapshot"];
    return !snapshot || ([snapshot isKindOfClass:NSString.class] && snapshot.length<=maxNote && s[@"updated"]);
}
// Group zero holds common material. The other groups are independently
// editable subtasks. Files are referenced by path. Their contents are not saved.
NSDictionary *makeGroup(NSString *name) { return @{@"name":name,@"sources":@[]}; }
NSDictionary *project(NSString *name) { return @{@"name":name,@"enabled":@NO,@"groups":@[makeGroup(@"")]}; }
NSArray *library() {
    NSDictionary *book = EEVaultRead(area);
    if (!book.count) return book ? @[] : nil;
    NSArray *items = book[@"library"];
    if (![items isKindOfClass:NSArray.class] || items.count>projectLimit) return nil;
    NSMutableSet *sessions = [NSMutableSet set];
    for (NSDictionary *item in items) {
        if (![item isKindOfClass:NSDictionary.class] || !titleOK(item[@"name"]) ||
            ![item[@"enabled"] isKindOfClass:NSNumber.class]) return nil;
        if (item[@"contacts"] && !EEProjectContactsValid(item[@"contacts"])) return nil;
        NSArray *links=item[@"topics"];
        if (links && (![links isKindOfClass:NSArray.class] || links.count>96)) return nil;
        for (NSString *uuid in links)
            if (![uuid isKindOfClass:NSString.class] || ![[NSUUID alloc] initWithUUIDString:uuid]) return nil;
        if (item[@"webID"]) {
            if (![item[@"webID"] isKindOfClass:NSString.class] || ![[NSUUID alloc] initWithUUIDString:item[@"webID"]] ||
                [sessions containsObject:item[@"webID"]]) return nil;
            [sessions addObject:item[@"webID"]];
        }
        NSArray *groups = item[@"groups"];
        if (![groups isKindOfClass:NSArray.class] || !groups.count || groups.count>taskLimit+1) return nil;
        for (NSDictionary *g in groups) {
            if (![g isKindOfClass:NSDictionary.class] ||
                (g==groups.firstObject ? ![g[@"name"] isEqual:@""] : !titleOK(g[@"name"]))) return nil;
            if (g[@"topic"] && (g==groups.firstObject || ![g[@"topic"] isKindOfClass:NSString.class] ||
                ![[NSUUID alloc] initWithUUIDString:g[@"topic"]])) return nil;
            NSArray *sources = g[@"sources"];
            if (![sources isKindOfClass:NSArray.class] || sources.count>sourceLimit) return nil;
            for (NSDictionary *s in sources) if (!sourceOK(s)) return nil;
        }
    }
    return items;
}
BOOL store(NSArray *items) {
    NSArray *before = library();
    if (!before) return NO;
    NSUInteger automatic = 0;
    for (NSDictionary *p in items) for (NSDictionary *g in p[@"groups"]) for (NSDictionary *s in g[@"sources"])
        if ([s[@"kind"] isEqual:@"link"] && [s[@"automatic"] isEqual:@YES]) ++automatic;
    NSDictionary *data = @{@"library":items};
    if (automatic>24 || [NSJSONSerialization dataWithJSONObject:data options:0 error:nullptr].length>4*1024*1024 ||
        !EEVaultWrite(area,data)) return NO;
    if (!EEVaultOffline()) [NSUserDefaults.standardUserDefaults setBool:automatic!=0 forKey:autoFlag];
    cancelWeb();
    ++revision;
    EEPageCapturePrune(before,items);
    pruneScopes(items);
    return YES;
}
NSArray *prioritize(NSArray *eligible, NSString *topic) {
    if (!topic.length) return eligible;
    NSMutableArray *first = [NSMutableArray array], *rest = [NSMutableArray array];
    for (NSDictionary *p in eligible) {
        NSMutableArray *linked = [NSMutableArray array], *other = [NSMutableArray array];
        for (NSDictionary *group in p[@"groups"]) {
            NSMutableArray *target = [group[@"topic"] isEqual:topic] ? linked : other;
            [target addObject:group];
        }
        if (linked.count || [p[@"topics"] containsObject:topic]) {
            [linked addObjectsFromArray:other];
            [first addObject:@{@"name":p[@"name"],@"groups":[linked copy],@"contacts":p[@"contacts"] ?: @[]}];
        } else [rest addObject:p];
    }
    [first addObjectsFromArray:rest];
    return [first copy];
}
NSArray *enabledProjects() {
    if (!EEAccessOn(area)) return @[];
    NSMutableArray *result = [NSMutableArray array];
    for (NSDictionary *p in library()) if ([p[@"enabled"] boolValue]) {
        for (NSDictionary *g in p[@"groups"]) if ([g[@"sources"] count]) { [result addObject:p]; break; }
    }
    return result;
}

// Walk every component by descriptor, without following aliases or symlinks.
// Re-check the entry after opening it and never descend into another volume.
int childFD(int parent, NSString *name, BOOL folder, dev_t volume, BOOL ancestor = NO) {
    struct stat before, st;
    const char *leaf = name.fileSystemRepresentation;
    if (!leaf || fstatat(parent,leaf,&before,AT_SYMLINK_NOFOLLOW) ||
        !(folder ? S_ISDIR(before.st_mode) : S_ISREG(before.st_mode)) ||
        (volume && before.st_dev!=volume) || (!ancestor && (before.st_flags & UF_HIDDEN))) return -1;
#ifdef SF_DATALESS
    if (before.st_flags & SF_DATALESS) return -1;
#endif
    if (!folder && (before.st_nlink!=1 || before.st_size<1 || before.st_size>(off_t)fileLimit(name))) return -1;
    int fd = openat(parent,leaf,O_RDONLY|O_NONBLOCK|O_NOFOLLOW|O_CLOEXEC|(folder?O_DIRECTORY:0));
    if (fd<0) return -1;
    struct statfs fs;
    if (fstat(fd,&st) || st.st_dev!=before.st_dev || st.st_ino!=before.st_ino ||
        (!volume && (fstatfs(fd,&fs) || !(fs.f_flags & MNT_LOCAL)))) {
        close(fd);
        return -1;
    }
    return fd;
}
int openSource(NSString *path, BOOL folder) {
    if (!validPath(path,folder)) return -1;
    int fd = open("/",O_RDONLY|O_DIRECTORY|O_CLOEXEC);
    NSArray *parts = path.pathComponents;
    for (NSUInteger i=1; fd>=0 && i<parts.count; ++i) {
        BOOL parent = i+1<parts.count;
        int next = childFD(fd,parts[i],parent || folder,0,parent && i==1 && [parts[i] isEqual:@"private"]);
        close(fd);
        fd = next;
    }
    return fd;
}

NSArray *terms(NSString *query) {
    static NSRegularExpression *re = pattern(@"[a-z0-9_][a-z0-9_-]{0,55}\\.[a-z]{1,8}|[a-z0-9_]{2,64}|[\\u3400-\\u9fff]{2,}");
    static NSSet *stop = [NSSet setWithArray:[@"项目 资料 文件 查找 这个 内容 查询 帮我 一下 什么 相关 有关 里面 介绍 告诉 哪些 代码 需求 现在 是否 the for and how what from"
        componentsSeparatedByString:@" "]];
    NSMutableOrderedSet *out = [NSMutableOrderedSet orderedSet];
    if (query.length>2048) return @[];
    NSString *idQuery=[EEProjectAssets uuid:query];
    if (idQuery) [out addObject:idQuery.lowercaseString];
    for (NSTextCheckingResult *m in [re matchesInString:query options:0 range:NSMakeRange(0,query.length)]) {
        NSString *w = [query substringWithRange:m.range].lowercaseString;
        if ([stop containsObject:w] || ([w hasPrefix:@"_"] && w.length<3)) continue;
        if ([w characterAtIndex:0]<128 || w.length<=4) [out addObject:w];
        if ([w characterAtIndex:0]>=128 && w.length>2)
            for (NSUInteger n=2; n<=4 && n<w.length; ++n)
                for (NSUInteger i=0; i+n<=w.length && out.count<32; ++i) {
                    NSString *part = [w substringWithRange:NSMakeRange(i,n)];
                    if (![stop containsObject:part]) [out addObject:part];
                }
        if (out.count>=32) break;
    }
    return out.array;
}
NSInteger score(NSString *text, NSArray *words) {
    NSInteger total = 0;
    for (NSString *w in words) if ([text containsString:w]) total += MIN((NSInteger)w.length,10);
    return total;
}

// A search has one shared budget, including nested directories and all
// projects. Keep just the best matching lines, never append a whole file.
struct Scan {
    NSArray *words;
    Check valid;
    NSMutableArray *hits = [NSMutableArray array];
    EEProjectAssets *assets = nil;
    NSString *target=nil;
    NSUInteger first=0, copies=0;
    NSUInteger visits = 6000, files = 640, bytes = 12*1024*1024;
    NSTimeInterval start = NSProcessInfo.processInfo.systemUptime;
    BOOL active() {
        if (NSProcessInfo.processInfo.systemUptime-start>7) visits = files = 0;
        return valid();
    }
    void consider(NSString *label, NSString *body, BOOL readable=NO) {
        if (label.length>240 || sensitive(label)) return;
        if (target) {
            if (!readable || ![label isEqual:target] || !body.length || ++copies>1) return;
            NSMutableString *lines=[NSMutableString string];
            __block NSUInteger number=0;
            [body enumerateLinesUsingBlock:^(NSString *line,BOOL *stop) {
                if (++number<first) return;
                if (number-first>=48 || lines.length>=5000) { *stop=YES; return; }
                if (!line.length || line.length>768 || sensitive(line)) return;
                [lines appendFormat:@"%lu  %@\n",(unsigned long)number,line];
            }];
            if (lines.length) [hits addObject:@{@"text":[NSString stringWithFormat:@"%@\n%@",label,lines]}];
            return;
        }
        NSInteger nameScore = score(label.lastPathComponent.lowercaseString,words);
        __block NSInteger best = 0;
        __block NSString *excerpt = @"";
        __block NSUInteger lineNo = 0, line = 0;
        [body enumerateLinesUsingBlock:^(NSString *s, BOOL *stop) {
            if (++line>6000) { *stop = YES; return; }
            if (!s.length || s.length>4096) return;
            NSInteger rank = score(s.lowercaseString,words);
            if (rank<=best || sensitive(s)) return;
            NSString *part = trim(s);
            if (part.length>360) {
                NSUInteger at = NSNotFound;
                for (NSString *w in words) at = MIN(at,[part rangeOfString:w options:NSCaseInsensitiveSearch].location);
                NSUInteger from = at!=NSNotFound && at>100 ? at-100 : 0;
                NSRange r = [part rangeOfComposedCharacterSequencesForRange:NSMakeRange(from,MIN((NSUInteger)360,part.length-from))];
                if (r.length>380) return;
                part = [NSString stringWithFormat:@"%@%@%@",from?@"…":@"",[part substringWithRange:r],NSMaxRange(r)<part.length?@"…":@""];
            }
            best = rank; excerpt = part; lineNo = line;
        }];
        if (!best && !nameScore) return;
        NSString *result = best ? [NSString stringWithFormat:@"%@ · 第 %lu 行\n%@",label,(unsigned long)lineNo,excerpt] : label;
        NSInteger points = best*3 + nameScore;
        NSUInteger i = 0;
        for (NSDictionary *hit in hits) {
            if ([hit[@"text"] isEqual:result]) return;
            if ([hit[@"rank"] integerValue]>=points) ++i;
        }
        if (i<6) {
            [hits insertObject:@{@"rank":@(points),@"text":result,@"label":readable?label:@""} atIndex:i];
            if (hits.count>6) [hits removeLastObject];
        }
    }
    void file(int fd, NSString *label) {
        if (target && ![label isEqual:target]) return;
        struct stat st;
        if (!files || fstat(fd,&st) || st.st_size<1 || st.st_nlink!=1 || label.length>240 || sensitive(label)) return;
        --files;
        if ([EEProjectAssets nameOnly:label]) {
            [assets found:label];
            consider(label,@"");
            return;
        }
        if (st.st_size>(off_t)MIN(bytes,fileLimit(label))) return;
        NSUInteger size = (NSUInteger)st.st_size;
        bytes -= size;
        NSMutableData *data = [NSMutableData dataWithLength:size];
        if (read(fd,data.mutableBytes,size)!=(ssize_t)size) return;
        if (EEProjectOffice(label)) {
            NSString *body=EEProjectOfficeText(data,label);
            if (body.length) consider(label,body,YES);
            return;
        }
        if ([assets index:label data:data] || memchr(data.bytes,0,size)) return;
        NSString *body = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
        if (body.length) consider(label,body,YES);
    }
    void folder(int fd, NSString *label, NSUInteger depth = 0) {
        struct stat st;
        if (depth>=10 || fstat(fd,&st)) return;
        int copy = dup(fd);
        if (copy<0) return;
        DIR *stream = fdopendir(copy);
        if (!stream) { close(copy); return; }
        while (active() && visits && files && bytes) {
            struct dirent *entry = readdir(stream);
            if (!entry) break;
            --visits;
            @autoreleasepool {
                NSString *leaf = [NSString stringWithUTF8String:entry->d_name];
                if (skip(leaf)) continue;
                BOOL dir = entry->d_type==DT_DIR;
                if (!dir && !readableName(leaf) && ![EEProjectAssets nameOnly:leaf] &&
                    ![leaf.pathExtension.lowercaseString isEqual:@"meta"]) continue;
                int child = childFD(fd,leaf,dir,st.st_dev);
                if (child<0) continue;
                NSString *path = [label stringByAppendingPathComponent:leaf];
                if (dir) folder(child,path,depth+1);
                else file(child,path);
                close(child);
            }
        }
        closedir(stream);
    }
};

void gitResults(Scan& scan,int fd,NSString *label,NSString *query,NSDictionary *contact) {
    Scan *sink=&scan;
    NSArray *records=EEProjectGit(fd,query,^BOOL{
        return sink->active() && sink->files>0;
    },^BOOL(NSString *path){ return gitPath(path); });
    for (NSDictionary *r in records) {
        NSString *author=r[@"author"], *subject=r[@"subject"];
        if (!titleOK(author,80) || sensitive(author) || !titleOK(subject,240) || sensitive(subject)) continue;
        if (contact && [author caseInsensitiveCompare:contact[@"author"]]!=NSOrderedSame) continue;
        NSString *hash=[r[@"sha"] substringToIndex:12];
        NSMutableString *details=[NSMutableString stringWithFormat:@"Git 提交 %@ · %@ · %@%@ · %@ · %@",
            hash,r[@"date"],author,contact ? [NSString stringWithFormat:@"（%@）",contact[@"name"]] : @"",
            subject,[r[@"files"] componentsJoinedByString:@"、"]];
        NSMutableString *delta=[NSMutableString string];
        [r[@"patch"] enumerateLinesUsingBlock:^(NSString *line,BOOL *stop){
            if (delta.length>220) { *stop=YES; return; }
            if (([line hasPrefix:@"+"] || [line hasPrefix:@"-"]) && ![line hasPrefix:@"+++"] && ![line hasPrefix:@"---"] &&
                line.length<=160 && !sensitive(line)) [delta appendFormat:@"  %@",line];
        }];
        if (delta.length) [details insertString:[@"补丁 " stringByAppendingString:delta] atIndex:0];
        sink->consider([NSString stringWithFormat:@"%@ · Git %@",label,hash],details);
    }
}

NSString *scan(NSArray *items, NSString *query, Check valid, NSString *target=nil, NSUInteger first=0,
               NSMutableSet *readable=nil) {
    Scan s{terms(query ?: @""),valid};
    if (target && (!target.length || !first || first>100000 || target.length>240 || sensitive(target))) return @"";
    s.target=target;
    s.first=first;
    if (!target && !s.words.count) return @"";
    static NSRegularExpression *history=pattern(@"\\bgit\\b|提交|贡献|历史|分支|作者|补丁|差异|改动|谁做|相关人员|\\bdiff\\b");
    static NSRegularExpression *people=pattern(@"联系人|账号|作者|提交|贡献|相关人员|\\bgit\\b");
    BOOL logs=!target && matches(history,query);
    // Give manually curated text and explicit files priority over directories.
    for (int folders=0; folders<=1; ++folders) for (NSDictionary *p in items) {
        NSDictionary *contact=!target && matches(people,query) ? EEProjectMatchContact(p[@"contacts"],query) : nil;
        if (!folders && contact) s.consider([p[@"name"] stringByAppendingString:@" · 联系人"],
            [NSString stringWithFormat:@"%@ · 本项目绑定的 Git 作者 %@，不代表当前负责人",contact[@"name"],contact[@"author"]]);
        for (NSDictionary *g in p[@"groups"]) for (NSDictionary *src in g[@"sources"]) @autoreleasepool {
            if (!s.active()) return @"";
            BOOL dir = [src[@"kind"] isEqual:@"folder"];
            if (dir!=folders) continue;
            NSString *path = src[@"path"];
            NSString *name = path ? path.lastPathComponent : src[@"name"];
            NSString *task = g[@"name"];
            NSString *label = [NSString stringWithFormat:@"%@/%@%@",p[@"name"],task.length?[task stringByAppendingString:@"/"]:@"",name];
            if (!path) {
                s.consider(label,src[@"body"],YES);
                if ([src[@"kind"] isEqual:@"link"] && [src[@"summary"] length])
                    s.consider([label stringByAppendingString:@" · 任务概览"],src[@"summary"],YES);
                if ([src[@"kind"] isEqual:@"link"] && [src[@"snapshot"] length])
                    s.consider([label stringByAppendingString:@" · 网页正文"],src[@"snapshot"],YES);
                continue;
            }
            if (!s.files || !s.bytes) continue;
            int fd = openSource(path,dir);
            if (fd<0) continue;
            s.assets=[EEProjectAssets new];
            if (dir && logs && [src[@"git"] isEqual:@YES]) gitResults(s,fd,label,query,contact);
            if (dir) s.folder(fd,label);
            else s.file(fd,label);
            close(fd);
            Scan *sink=&s;
            [s.assets emit:^(NSString *name,NSString *body){ sink->consider(name,body); }];
            s.assets=nil;
        }
    }
    if (target && s.copies!=1) return @"";
    if (readable) for (NSDictionary *row in s.hits) if ([row[@"label"] length]) [readable addObject:row[@"label"]];
    return [[s.hits valueForKey:@"text"] componentsJoinedByString:@"\n\n"];
}

void search(NSArray *items, NSString *query, Check valid, Reply done, NSString *target=nil, NSUInteger first=0,
            NSMutableSet *readable=nil) {
    static dispatch_queue_t queue = dispatch_queue_create("eevee.projects",DISPATCH_QUEUE_SERIAL);
    NSUInteger ticket = revision.load();
    NSString *text = [query copy];
    dispatch_async(queue, ^{
        @autoreleasepool {
            __block NSTimeInterval next = 0;
            NSString *excerpt = scan(items,text,^BOOL{
                if (revision.load()!=ticket) return NO;
                NSTimeInterval now = NSProcessInfo.processInfo.systemUptime;
                if (now<next) return YES;
                next = now+0.1;
                __block BOOL ok = NO;
                dispatch_sync(dispatch_get_main_queue(),^{ ok = valid(); });
                return ok;
            },target,first,readable);
            dispatch_async(dispatch_get_main_queue(),^{ done(revision.load()==ticket && valid() ? excerpt : @""); });
        }
    });
}
}

BOOL EEProjectsEnabled(void) { return enabledProjects().count>0; }
NSUInteger EEProjectsRevision(void) { return revision.load(); }

NSArray<NSDictionary *> *EEProjectMemoryChoices(NSString *topic) {
    NSArray *items=library();
    if (!items || ![[NSUUID alloc] initWithUUIDString:topic]) return nil;
    NSMutableArray *choices=[NSMutableArray array];
    for (NSDictionary *item in items) {
        BOOL child=NO;
        for (NSDictionary *g in item[@"groups"]) if ([g[@"topic"] isEqual:topic]) child=YES;
        [choices addObject:@{@"name":item[@"name"],@"enabled":item[@"enabled"],@"child":@(child),
            @"linked":@([item[@"topics"] containsObject:topic])}];
    }
    return choices.copy;
}

BOOL EEProjectSetMemoryLinks(NSString *topic, NSIndexSet *selected, NSUInteger version) {
    if (!NSThread.isMainThread || !selected || version!=revision.load() ||
        ![[NSUUID alloc] initWithUUIDString:topic]) return NO;
    NSArray *items=library(), *active=EEMemoryTopics();
    if (!items || !active || (selected.count && (selected.lastIndex>=items.count ||
        ![[active valueForKey:@"id"] containsObject:topic]))) return NO;
    NSMutableArray *next=items.mutableCopy;
    for (NSUInteger i=0;i<items.count;++i) {
        NSMutableDictionary *item=[items[i] mutableCopy];
        NSMutableArray *links=[item[@"topics"] mutableCopy] ?: [NSMutableArray array];
        [links removeObject:topic];
        if ([selected containsIndex:i]) [links addObject:topic];
        if (links.count>96) return NO;
        item[@"topics"]=links.count ? links.copy : nil;
        next[i]=item.copy;
    }
    if ([next isEqual:items]) return YES;
    if (version!=revision.load() || !store(next.copy)) return NO;
    [NSNotificationCenter.defaultCenter postNotificationName:webChanged object:nil];
    return YES;
}

namespace {
// A remembered choice is a permission to search locally, not to transmit.
// Scope identity includes the exact bindings and their Git opt-ins. Changing
// them or removing the project expires the grant. Automatic refresh timestamps
// and cached web text do not alter the set of bindings.
NSString *const scopeArea=@"project-scopes";
NSString *fingerprint(id values) {
    NSData *payload=[NSJSONSerialization dataWithJSONObject:values options:NSJSONWritingSortedKeys error:nullptr];
    if (!payload.length) return nil;
    unsigned char bytes[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256(payload.bytes,(CC_LONG)payload.length,bytes);
    return [[NSData dataWithBytes:bytes length:sizeof(bytes)] base64EncodedStringWithOptions:0];
}
NSString *scopeKey(NSDictionary *p,NSDictionary *g) {
    if (!p || !g || ![g[@"sources"] count]) return nil;
    NSMutableArray *bindings=[NSMutableArray array];
    for (NSDictionary *s in g[@"sources"]) {
        if ([s[@"kind"] isEqual:@"link"]) [bindings addObject:@[s[@"kind"],s[@"name"],s[@"url"]]];
        else [bindings addObject:s];
    }
    return fingerprint(@[p[@"name"],g[@"name"],bindings,[g[@"name"] length]?@[]:(p[@"contacts"] ?: @[])]);
}
NSDictionary *grants() {
    NSDictionary *all=EEVaultRead(scopeArea);
    if (!all || all.count>2048) return nil;
    for (NSString *key in all) {
        NSArray *owners=all[key];
        if (key.length!=44 || ![owners isKindOfClass:NSArray.class] || owners.count>64) return nil;
        for (NSString *owner in owners) if (![owner isKindOfClass:NSString.class] || owner.length!=44) return nil;
    }
    return all;
}
void pruneScopes(NSArray *items) {
    NSDictionary *saved=grants();
    if (!saved.count) return;
    NSMutableDictionary *keep=[NSMutableDictionary dictionary];
    for (NSDictionary *p in items) if ([p[@"enabled"] boolValue]) for (NSDictionary *g in p[@"groups"]) {
        NSString *key=scopeKey(p,g);
        if (key && saved[key]) keep[key]=saved[key];
    }
    if (keep.count!=saved.count) EEVaultWrite(scopeArea,keep);
}
BOOL rememberScopes(NSArray *chosen, NSString *owner) {
    NSMutableDictionary *next=grants().mutableCopy;
    if (!next || !owner.length) return NO;
    for (NSDictionary *p in chosen) for (NSDictionary *g in p[@"groups"]) {
        NSString *key=scopeKey(p,g);
        if (!key) return NO;
        NSArray *apps=next[key] ?: @[];
        if (![apps containsObject:owner]) {
            if (apps.count>=64) return NO;
            next[key]=[apps arrayByAddingObject:owner];
        }
    }
    return next.count<=2048 && EEVaultWrite(scopeArea,next.copy);
}
BOOL revokeScope(NSString *key) {
    NSMutableDictionary *next=grants().mutableCopy;
    if (!next || !key) return NO;
    [next removeObjectForKey:key];
    if (!EEVaultWrite(scopeArea,next.copy)) return NO;
    ++revision;
    [NSNotificationCenter.defaultCenter postNotificationName:webChanged object:nil];
    return YES;
}
NSArray *selectedRanges(NSArray *projects,NSIndexSet *indexes) {
    NSMutableArray *chosen=[NSMutableArray array];
    NSUInteger index=0, tasks=0;
    for (NSDictionary *p in projects) {
        NSMutableArray *groups=[NSMutableArray array];
        BOOL common=NO;
        for (NSDictionary *group in p[@"groups"]) {
            if (![group[@"sources"] count]) continue;
            if (![indexes containsIndex:index++]) continue;
            if (![group[@"name"] length]) common=YES;
            else if (++tasks>1) return nil;
            [groups addObject:group];
        }
        if (groups.count) [chosen addObject:@{@"name":p[@"name"],@"groups":groups.copy,
            @"contacts":common ? (p[@"contacts"] ?: @[]) : @[]}];
    }
    return chosen.copy;
}
NSArray *pickRanges(NSArray *items,NSDictionary *initial,BOOL local,NSString *source=nil,NSString *query=nil,Check valid=nil) {
    NSMutableArray<NSButton *> *rows=[NSMutableArray array];
    NSString *owner=source.length ? fingerprint(@[source,EERecipient()]) : nil;
    NSDictionary *saved=owner ? grants() : nil;
    NSMutableIndexSet *known=[NSMutableIndexSet indexSet], *matches=[NSMutableIndexSet indexSet];
    NSUInteger longest=0;
    for (NSDictionary *p in items) for (NSDictionary *g in p[@"groups"]) if ([g[@"sources"] count]) {
        NSString *title=[NSString stringWithFormat:@"%@　/　%@",p[@"name"],[g[@"name"] length] ? g[@"name"] : @"公共资料"];
        if (owner) {
            NSString *key=scopeKey(p,g);
            if (key && [saved[key] containsObject:owner]) {
                [known addIndex:rows.count];
                title=[@"已授权 · " stringByAppendingString:title];
            }
            NSString *name=[g[@"name"] length] ? g[@"name"] : p[@"name"];
            if (name.length>=2 && name.length>=longest && [query localizedCaseInsensitiveContainsString:name]) {
                if (name.length>longest) [matches removeAllIndexes];
                longest=name.length;
                [matches addIndex:rows.count];
            }
        }
        NSButton *check=[NSButton checkboxWithTitle:title target:nil action:nullptr];
        check.toolTip=title;
        check.lineBreakMode=NSLineBreakByTruncatingTail;
        check.state=(initial ? initial==g : !rows.count) ? NSControlStateValueOn : NSControlStateValueOff;
        [rows addObject:check];
    }
    if (!rows.count) return @[];
    if (owner) {
        if (rows.count==1 && known.count==1) return selectedRanges(items,known);
        if (matches.count==1) {
            for (NSUInteger i=0;i<rows.count;++i)
                rows[i].state=[matches containsIndex:i] ? NSControlStateValueOn : NSControlStateValueOff;
        }
    } else if (!local && rows.count==1) return items;
    NSAlert *a=[NSAlert new];
    a.window.sharingType=NSWindowSharingNone;
    a.messageText=local ? @"选择本机搜索范围" : @"允许本次指令在本机检索哪些范围？";
    a.informativeText=local ? @"仅在本机查看，可对比多个项目的公共资料，最多同时查一个子任务。" :
        @"仅列出已启用的项目。可多选公共资料和一个子任务，发送匹配片段前还会请你确认。";
    if (owner) a.informativeText=[NSString stringWithFormat:
        @"来源为 %@，服务为 %@。仅在勾选范围内多次只读查证，最多一个子任务。「记住」只免除单一范围的读取提示，发送文字和图片仍需确认。可在「项目资料库」撤销。",source,EEProviderLabel()];
    NSScrollView *scroll=[[NSScrollView alloc] initWithFrame:NSMakeRect(0,0,446,MIN(330,rows.count*28+8))];
    scroll.hasVerticalScroller=YES;
    scroll.borderType=NSBezelBorder;
    NSView *list=[[NSView alloc] initWithFrame:NSMakeRect(0,0,414,rows.count*28+4)];
    for (NSUInteger i=0;i<rows.count;++i) {
        rows[i].frame=NSMakeRect(5,(rows.count-1-i)*28+2,406,26);
        [list addSubview:rows[i]];
    }
    scroll.documentView=list;
    [list scrollRectToVisible:rows.firstObject.frame];
    a.accessoryView=scroll;
    [a addButtonWithTitle:@"取消"];
    [a addButtonWithTitle:@"仅本次检索"];
    if (owner && saved && known.count!=rows.count) [a addButtonWithTitle:@"允许并记住"];
    for (;;) {
        NSInteger answer=[a runModal];
        if ((answer!=NSAlertSecondButtonReturn && answer!=NSAlertThirdButtonReturn) || (valid && !valid())) break;
        NSMutableIndexSet *indexes=[NSMutableIndexSet indexSet];
        for (NSUInteger i=0;i<rows.count;++i) if (rows[i].state==NSControlStateValueOn) [indexes addIndex:i];
        NSArray *chosen=selectedRanges(items,indexes);
        if (chosen.count) {
            if (answer==NSAlertThirdButtonReturn && !rememberScopes(chosen,owner)) {
                a.informativeText=@"未能保存授权，可选「仅本次检索」或取消。";
                continue;
            }
            return chosen;
        }
        a.informativeText=@"请至少选择一项，每次最多选择一个子任务。";
    }
    return nil;
}
}

#include "EEProjectPeer.inc"

void EEProjectAnswer(NSWindow *window, EEModel *model, NSString *source, NSString *query, Check valid,
                     Reply progress, void (^done)(NSString *,NSString *)) {
    if (!NSThread.isMainThread || EEVaultOffline() || !window || !model || !valid || !query.length ||
        query.length>2048 || sensitive(query)) {
        done(@"",@"请使用 2048 字以内的查询，移除网址、绝对路径和疑似敏感信息。");
        return;
    }
    NSUInteger access=EEAccessRevision(), version=revision.load();
    NSString *recipient=EERecipient();
    Check allowed=^BOOL{
        return valid() && version==revision.load() && access==EEAccessRevision() &&
            [recipient isEqual:EERecipient()] && EEAccessAllowed(area,source);
    };
    if (!allowed()) { done(@"",@"项目权限已变化，请重新核对。"); return; }
    NSArray *items=prioritize(enabledProjects(),EEMemoryTopicForSearch(source,query));
    NSArray *chosen=pickRanges(items,nil,NO,source,query,allowed);
    if (!chosen.count || !allowed()) { done(@"",@"未选择可用范围，已取消查证。"); return; }
    NSMutableArray *pictures=[NSMutableArray array];
    for (NSDictionary *p in chosen) for (NSDictionary *g in p[@"groups"]) for (NSDictionary *s in g[@"sources"]) {
        if (![s[@"manual"] isEqual:@YES] || ![s[@"pictures"] count]) continue;
        NSString *label=[NSString stringWithFormat:@"%@ / %@ / %@",p[@"name"],[g[@"name"] length]?g[@"name"]:@"公共资料",s[@"name"]];
        if (sensitive(label)) continue;
        NSUInteger i=0;
        for (NSString *key in s[@"pictures"])
            [pictures addObject:@{@"key":key,@"name":[label stringByAppendingFormat:@" · 图 %lu",(unsigned long)++i]}];
    }
    EEProjectLookup lookup=^(NSString *terms,NSString *target,NSUInteger first,void (^found)(NSString *,NSSet<NSString *> *)){
        NSMutableSet *readable=[NSMutableSet set];
        search(chosen,terms,allowed,^(NSString *excerpt){
            found(excerpt,readable.copy);
        },target,first,readable);
    };
    EEProjectResearch(window,model,query,pictures.copy,lookup,allowed,progress,done);
}

void EEProjectSearch(NSString *source, NSString *query, Check valid, Reply done) {
    if (!NSThread.isMainThread) {
        dispatch_async(dispatch_get_main_queue(),^{ EEProjectSearch(source,query,valid,done); });
        return;
    }
    NSUInteger consent = EEAccessRevision();
    Check allowed = ^BOOL{ return valid && valid() && consent==EEAccessRevision() && EEAccessAllowed(area,source); };
    NSArray *items = allowed() ? enabledProjects() : @[];
    NSString *topic = items.count ? EEMemoryTopicForSearch(source,query) : nil;
    // Only reorder projects already eligible for this query. No memory
    // text, identifiers or linked task names are added to an excerpt.
    NSArray *selected=prioritize(items,topic);
    NSUInteger version=revision.load();
    if (!EEVaultOffline() && items.count) selected=pickRanges(selected,nil,NO,source,query,allowed);
    if (!selected.count || version!=revision.load() || !allowed()) { done(@""); return; }
    search(selected,query,allowed,done);
}

namespace {
NSScrollView *textPane(BOOL edit) {
    NSScrollView *scroll = [NSTextView scrollableTextView];
    scroll.borderType = NSBezelBorder;
    scroll.autohidesScrollers = YES;
    NSTextView *view = (NSTextView *)scroll.documentView;
    view.richText = NO;
    view.editable = edit;
    view.selectable = YES;
    view.automaticTextCompletionEnabled = NO;
    view.automaticTextReplacementEnabled = NO;
    view.automaticDataDetectionEnabled = NO;
    view.automaticLinkDetectionEnabled = NO;
    view.continuousSpellCheckingEnabled = NO;
    view.allowsUndo = edit;
    view.textContainerInset = NSMakeSize(7,6);
    view.font = [NSFont systemFontOfSize:13];
    view.textColor = NSColor.labelColor;
    [view setAccessibilityLabel:edit ? @"手动填写的正文" : @"本机检索结果"];
    return scroll;
}
NSAlert *dialog(NSString *title, NSString *message) {
    NSAlert *a = [NSAlert new];
    a.messageText = title;
    a.informativeText = message;
    a.window.sharingType = NSWindowSharingNone;
    return a;
}
BOOL confirm(NSString *title, NSString *detail, NSString *action=@"删除") {
    NSAlert *a = dialog(title,detail);
    [a addButtonWithTitle:@"取消"];
    [a addButtonWithTitle:action].hasDestructiveAction = YES;
    return [a runModal]==NSAlertSecondButtonReturn;
}
NSString *askName(NSString *action, NSString *old, NSArray *siblings) {
    NSAlert *a = dialog(action,@"名称最多 60 个字符，查询时会显示在匹配片段旁。");
    NSTextField *input = [NSTextField textFieldWithString:old ?: @""];
    input.frame = NSMakeRect(0,0,330,25);
    input.placeholderString = @"名称";
    a.accessoryView = input;
    a.window.initialFirstResponder = input;
    [a addButtonWithTitle:@"保存"];
    [a addButtonWithTitle:@"取消"];
    while ([a runModal]==NSAlertFirstButtonReturn) {
        NSString *name = trim(input.stringValue);
        BOOL duplicate = NO;
        for (NSDictionary *row in siblings)
            if (![row[@"name"] isEqual:old] && [row[@"name"] caseInsensitiveCompare:name]==NSOrderedSame) duplicate = YES;
        if (!duplicate && titleOK(name) && ![name containsString:@"/"] && !sensitive(name)) return name;
        a.informativeText = duplicate ? @"同名项目或子任务已存在，请换一个名称。" :
            @"请输入 1 至 60 个字符，避免斜杠、完整路径和敏感信息。";
    }
    return nil;
}
NSDictionary *editLink(NSDictionary *base, NSDictionary *previous, BOOL automatic) {
    NSMutableDictionary *item = [base mutableCopy];
    if ([base[@"url"] isEqual:previous[@"url"]]) {
        for (NSString *key in @[@"snapshot",@"updated",@"checked",@"failed",@"manual",@"pictures",@"summary"])
            if (previous[key]) item[key] = previous[key];
    }
    if (automatic && !item[@"manual"]) item[@"automatic"] = @YES;
    return item.copy;
}
NSDictionary *clearLink(NSDictionary *previous) {
    NSMutableDictionary *item = [previous mutableCopy];
    [item removeObjectsForKeys:@[@"automatic",@"snapshot",@"updated",@"checked",@"failed",@"manual",@"pictures",@"summary"]];
    return item.copy;
}
BOOL authorize(NSString *url, BOOL automatic) {
    NSAlert *a = dialog(automatic ? @"允许自动读取这个公开网址？" : @"仅刷新这一个公开网址？",
        [NSString stringWithFormat:@"%@\n\n%@\n网站会收到请求和 IP 地址。无登录信息，不跟随跳转。正文最多 20,000 字，加密保存在本机，抓取时不调用模型。",
            url,automatic ? @"保存后读取，应用运行期间每 6 小时更新。与指令查询权限分开，可在编辑里关闭。" : @"仅本次读取。"]);
    [a addButtonWithTitle:@"取消"];
    [a addButtonWithTitle:automatic ? @"允许并保存" : @"立即刷新"];
    return [a runModal]==NSAlertSecondButtonReturn;
}
NSDictionary *askText(BOOL link, NSDictionary *previous) {
    NSAlert *a = dialog(link ? @"网页链接" : @"手动笔记",link ?
        @"保存后，可从「快照」打开 HTTPS 网页并登录。自动读取仅支持公开 HTTPS。改网址会清除旧快照。" :
        @"正文最多 20,000 字。请勿填写密码、密钥等敏感信息。");
    NSView *pane = [[NSView alloc] initWithFrame:NSMakeRect(0,0,398,link?296:232)];
    NSTextField *name = [NSTextField textFieldWithString:previous[@"name"] ?: @""];
    name.placeholderString = @"资料名称";
    name.frame = NSMakeRect(0,NSHeight(pane.frame)-26,398,24);
    [pane addSubview:name];
    NSTextField *url = [NSTextField textFieldWithString:previous[@"url"] ?: @""];
    NSButton *automatic = [NSButton checkboxWithTitle:@"自动读取此网址并每 6 小时更新，仅存本机" target:nil action:nullptr];
    if (link) {
        url.frame = NSMakeRect(0,238,398,24);
        url.placeholderString = @"https://example.org/guide";
        [pane addSubview:url];
        automatic.frame = NSMakeRect(0,205,398,24);
        automatic.state = [previous[@"automatic"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
        [pane addSubview:automatic];
    }
    NSTextField *label = [NSTextField labelWithString:link ? @"手动摘录（可选）" : @"笔记正文"];
    label.frame = NSMakeRect(0,175,398,20);
    [pane addSubview:label];
    NSScrollView *scroll = textPane(YES);
    scroll.frame = NSMakeRect(0,0,398,170);
    [pane addSubview:scroll];
    NSTextView *body = (NSTextView *)scroll.documentView;
    body.string = previous[@"body"] ?: @"";
    [a addButtonWithTitle:@"保存"];
    [a addButtonWithTitle:@"取消"];
    a.accessoryView = pane;
    a.window.initialFirstResponder = name;
    while ([a runModal]==NSAlertFirstButtonReturn) {
        NSMutableDictionary *item = [@{@"kind":link?@"link":@"note",@"name":trim(name.stringValue),@"body":trim(body.string)} mutableCopy];
        if (link) item[@"url"] = trim(url.stringValue);
        if (sourceOK(item) && ![item[@"name"] containsString:@"/"] && !sensitive(item[@"name"])) {
            if (!link) return item.copy;
            BOOL want = automatic.state==NSControlStateValueOn;
            if (want && previous[@"manual"] && [previous[@"url"] isEqual:item[@"url"]]) {
                a.informativeText = @"此网址有手动图文快照。启用公开自动更新前，请先清除快照。";
                continue;
            }
            if (want && !EEWebCanFetch(item[@"url"])) {
                a.informativeText = @"自动读取需要不含登录信息、参数或片段的公开 HTTPS 地址。其他地址请取消勾选，手动填写摘录。";
                continue;
            }
            if (want && (![previous[@"automatic"] boolValue] || ![previous[@"url"] isEqual:item[@"url"]]) &&
                !authorize(item[@"url"],YES)) continue;
            return editLink(item,previous,want);
        }
        a.informativeText = link && !linkOK(item[@"url"]) ? @"请使用完整的 HTTP(S) 地址，去掉登录信息、查询参数和片段。" :
            @"请填写不含敏感信息或斜杠的名称（最多 60 字）。笔记正文不能为空，正文上限 20,000 字。";
    }
    return nil;
}
NSArray *replacing(NSArray *rows, NSInteger index, id item) {
    NSMutableArray *copy = [rows mutableCopy];
    if (!item) [copy removeObjectAtIndex:index];
    else if (index<0) [copy addObject:item];
    else copy[index] = item;
    return [copy copy];
}

struct WebSlot { NSUInteger project, group, row; };
NSDictionary *sourceAt(NSArray *items, WebSlot at) {
    if (at.project>=items.count) return nil;
    NSArray *groups = items[at.project][@"groups"];
    if (at.group>=groups.count) return nil;
    NSArray *sources = groups[at.group][@"sources"];
    return at.row<sources.count ? sources[at.row] : nil;
}
NSArray *withSource(NSArray *items, WebSlot at, NSDictionary *expected, NSDictionary *updated) {
    if (![sourceAt(items,at) isEqual:expected] || ![expected[@"kind"] isEqual:@"link"] ||
        ![expected[@"url"] isEqual:updated[@"url"]] || !sourceOK(updated)) return nil;
    NSMutableDictionary *p = [items[at.project] mutableCopy];
    NSMutableDictionary *g = [p[@"groups"][at.group] mutableCopy];
    g[@"sources"] = replacing(g[@"sources"],at.row,updated);
    p[@"groups"] = replacing(p[@"groups"],at.group,g.copy);
    return replacing(items,at.project,p.copy);
}
BOOL due(NSDictionary *item, NSTimeInterval now) {
    if (![item[@"kind"] isEqual:@"link"] || item[@"manual"] || ![item[@"automatic"] isEqual:@YES]) return NO;
    return now-MAX([item[@"checked"] doubleValue],[item[@"updated"] doubleValue])>=refreshPeriod &&
           EEWebCanFetch(item[@"url"]);
}
void changed(WebSlot at, NSString *message, BOOL error) {
    [NSNotificationCenter.defaultCenter postNotificationName:webChanged object:nil
        userInfo:@{@"project":@(at.project),@"group":@(at.group),@"row":@(at.row),@"message":message,@"error":@(error)}];
}
NSDictionary *finished(NSDictionary *expected, NSString *text, NSTimeInterval now) {
    if (expected[@"manual"]) return expected;
    NSMutableDictionary *s = [expected mutableCopy];
    if (text.length && text.length<=maxNote) {
        s[@"snapshot"] = text;
        s[@"updated"] = @(now);
        [s removeObjectForKey:@"failed"];
    } else s[@"failed"] = @YES;
    return s.copy;
}
void finishWeb(NSUInteger ticket, WebSlot at, NSDictionary *expected, NSString *text, NSString *error) {
    if (job.load()!=ticket || EEVaultOffline()) return;
    // Let a modal editor close first. Its save cancels the old job, even if
    // the replacement happens to have the same URL, title and row number.
    if (NSApp.modalWindow) {
        [NSTimer scheduledTimerWithTimeInterval:0.4 repeats:NO block:^(__unused NSTimer *timer) {
            finishWeb(ticket,at,expected,text,error);
        }];
        return;
    }
    fetching = NO;
    NSArray *current = library();
    if (at.project>=current.count || EEPageCaptureEditing(current[at.project][@"webID"],expected)) return;
    NSDictionary *updated = finished(expected,text,NSDate.date.timeIntervalSince1970);
    NSArray *items = withSource(current,at,expected,updated);
    if (!items || ticket!=job.load()) return;
    if (!store(items)) {
        changed(at,@"快照未保存。请检查资料总量和钥匙串，原资料未改动。",YES);
        return;
    }
    changed(at,error.length ? error : @"已更新本机网页快照。手动摘录未改动。",error.length>0);
}
void beginWeb(WebSlot at, NSDictionary *binding, BOOL automatic) {
    if (EEVaultOffline() || binding[@"manual"] || ![binding[@"kind"] isEqual:@"link"] || !EEWebCanFetch(binding[@"url"])) return;
    NSTimeInterval now = NSDate.date.timeIntervalSince1970;
    if (automatic && (!due(binding,now) || fetching || !webTimer)) return;
    // Persist the attempt before network I/O, so relaunching, sleeping or a
    // failed response cannot cause a tight series of automatic retries.
    NSMutableDictionary *stamp = [binding mutableCopy];
    stamp[@"checked"] = @(now);
    NSDictionary *expected = stamp.copy;
    NSArray *current = library();
    if (at.project<current.count && EEPageCaptureEditing(current[at.project][@"webID"],binding)) {
        changed(at,@"正在编辑图文快照，请先关闭快照窗口。",YES);
        return;
    }
    NSArray *items = withSource(current,at,binding,expected);
    if (!items || !store(items)) {
        changed(at,@"无法确认当前绑定或保存更新时间，未访问网页。",YES);
        return;
    }
    fetching = YES;
    NSUInteger ticket = job.load();
    changed(at,@"正在读取此公开网址的正文…",NO);
    EEWebFetch(expected[@"url"],^BOOL{ return ticket==job.load(); },
               ^(NSString *text,NSString *error){ finishWeb(ticket,at,expected,text,error); });
}
void refreshDue() {
    if (!webTimer || fetching || NSApp.modalWindow || EEVaultOffline() ||
        ![NSUserDefaults.standardUserDefaults boolForKey:autoFlag]) return;
    NSArray *items = library();
    if (!items) { webTimer.fireDate = [NSDate dateWithTimeIntervalSinceNow:refreshPeriod]; return; }
    NSTimeInterval now = NSDate.date.timeIntervalSince1970, next = now+refreshPeriod;
    for (NSUInteger p=0; p<items.count; ++p) {
        NSArray *groups = items[p][@"groups"];
        for (NSUInteger g=0; g<groups.count; ++g) {
            NSArray *sources = groups[g][@"sources"];
            for (NSUInteger i=0; i<sources.count; ++i) {
                NSDictionary *s = sources[i];
                if (due(s,now) && !EEPageCaptureEditing(items[p][@"webID"],s)) { beginWeb({p,g,i},s,YES); return; }
                if ([s[@"automatic"] isEqual:@YES])
                    next = MIN(next,MAX([s[@"checked"] doubleValue],[s[@"updated"] doubleValue])+refreshPeriod);
            }
        }
    }
    webTimer.fireDate = [NSDate dateWithTimeIntervalSince1970:MAX(now+60,next)];
}
}

void EEStartProjectWeb(void) {
    if (EEVaultOffline() || webTimer) return;
    webTimer = [NSTimer scheduledTimerWithTimeInterval:60 repeats:YES block:^(__unused NSTimer *timer){ refreshDue(); }];
    webTimer.fireDate = [NSDate dateWithTimeIntervalSinceNow:15];
}
void EEStopProjectWeb(void) {
    EEStopPageCapture();
    [webTimer invalidate];
    webTimer = nil;
    cancelWeb();
}

@interface EEProjectsView : NSView <NSTableViewDelegate,NSTableViewDataSource,NSTextFieldDelegate>
@end

@implementation EEProjectsView {
    NSPopUpButton *_projects, *_groups;
    NSButton *_create, *_rename, *_delete, *_access, *_allow, *_addTask, *_dropTask, *_link;
    NSButton *_addFile, *_addNote, *_addLink, *_snapshot, *_edit, *_remove, *_go;
    NSButton *_ranges, *_people, *_git, *_revoke;
    NSScrollView *_list, *_result;
    NSTableView *_table;
    NSTextField *_empty, *_query, *_status, *_help;
    NSTextView *_preview;
    NSArray *_items, *_sources;
    NSUInteger _version, _ticket;
    BOOL _busy;
}
- (BOOL)isFlipped { return YES; }
- (NSDictionary *)current {
    NSUInteger i = _projects.indexOfSelectedItem;
    return i<_items.count ? _items[i] : nil;
}
- (NSDictionary *)scope {
    NSArray *groups = [self current][@"groups"];
    NSUInteger i = _groups.indexOfSelectedItem;
    return i<groups.count ? groups[i] : nil;
}
- (NSDictionary *)selected {
    NSUInteger i = _table.selectedRow;
    return i<_sources.count ? _sources[i] : nil;
}
- (instancetype)initWithFrame:(NSRect)frame {
    if (!(self = [super initWithFrame:frame])) return nil;
    self.autoresizingMask = NSViewWidthSizable|NSViewHeightSizable;
    _projects = [[NSPopUpButton alloc] initWithFrame:NSZeroRect pullsDown:NO];
    _groups = [[NSPopUpButton alloc] initWithFrame:NSZeroRect pullsDown:NO];
    for (NSPopUpButton *menu in @[_projects,_groups]) {
        menu.target = self;
        menu.action = @selector(selectScope:);
    }
    [_projects setAccessibilityLabel:@"当前项目"];
    [_groups setAccessibilityLabel:@"公共资料或子任务"];
    _create = [NSButton buttonWithTitle:@"新建项目…" target:self action:@selector(nameItem:)];
    _create.bezelColor = NSColor.controlAccentColor;
    _rename = [NSButton buttonWithTitle:@"改名…" target:self action:@selector(nameItem:)];
    _delete = [NSButton buttonWithTitle:@"删除…" target:self action:@selector(drop:)];
    _delete.toolTip = @"删除当前项目及其子任务、笔记和资料绑定";
    _access = [NSButton buttonWithTitle:@"使用权限…" target:self action:@selector(access:)];
    _allow = [NSButton checkboxWithTitle:@"允许指令查询" target:self action:@selector(toggle:)];
    _allow.toolTip = @"已授权的指令可选择本项目公共资料及子任务。下方的本机搜索独立于此权限。";
    _addTask = [NSButton buttonWithTitle:@"新建子任务…" target:self action:@selector(nameItem:)];
    _dropTask = [NSButton buttonWithTitle:@"删除子任务…" target:self action:@selector(drop:)];
    _link = [NSButton buttonWithTitle:@"关联记忆…" target:self action:@selector(linkTopic:)];
    _addFile = [NSButton buttonWithTitle:@"＋ 文件或目录…" target:self action:@selector(addFiles:)];
    _addFile.toolTip = @"本机文本、源码限 512 KiB，DOCX/XLSX 限 8 MiB。绑定目录可查 Cocos 资源。";
    _addNote = [NSButton buttonWithTitle:@"＋ 笔记…" target:self action:@selector(textItem:)];
    _addLink = [NSButton buttonWithTitle:@"＋ 链接…" target:self action:@selector(textItem:)];
    _snapshot = [NSButton buttonWithTitle:@"快照…" target:self action:@selector(snapshot:)];
    _snapshot.toolTip = @"查看正文、手动刷新或清除当前链接的本机快照";
    _edit = [NSButton buttonWithTitle:@"编辑…" target:self action:@selector(textItem:)];
    _remove = [NSButton buttonWithTitle:@"移除…" target:self action:@selector(drop:)];
    _table = [[NSTableView alloc] initWithFrame:NSMakeRect(0,0,frame.size.width,126)];
    _table.usesAlternatingRowBackgroundColors = YES;
    _table.allowsColumnReordering = NO;
    _table.rowHeight = 24;
    _table.columnAutoresizingStyle = NSTableViewLastColumnOnlyAutoresizingStyle;
    NSTableColumn *kind = [[NSTableColumn alloc] initWithIdentifier:@"kind"];
    kind.title = @"类型";
    kind.width = 82;
    kind.resizingMask = NSTableColumnNoResizing;
    [_table addTableColumn:kind];
    NSTableColumn *name = [[NSTableColumn alloc] initWithIdentifier:@"name"];
    name.title = @"已绑定资料";
    name.resizingMask = NSTableColumnAutoresizingMask;
    [_table addTableColumn:name];
    _table.delegate = self;
    _table.dataSource = self;
    _table.target = self;
    _table.doubleAction = @selector(textItem:);
    _list = [NSScrollView new];
    _list.hasVerticalScroller = YES;
    _list.autohidesScrollers = YES;
    _list.borderType = NSBezelBorder;
    _list.documentView = _table;
    _empty = [NSTextField labelWithString:@""];
    _empty.alignment = NSTextAlignmentCenter;
    _query = [NSTextField textFieldWithString:@""];
    _query.placeholderString = @"在当前资料列表中找关键词、文件名或编号";
    _query.delegate = self;
    _query.target = self;
    _query.action = @selector(find:);
    _go = [NSButton buttonWithTitle:@"本机搜索" target:self action:@selector(find:)];
    _ranges=[NSButton buttonWithTitle:@"跨项目…" target:self action:@selector(find:)];
    _ranges.toolTip=@"输入关键词后，选择多个项目公共资料和一个子任务。仅在本机搜索。";
    _people=[NSButton buttonWithTitle:@"联系人…" target:self action:@selector(people:)];
    _people.toolTip=@"管理本项目的姓名与 Git 作者关系。选择已启用历史查询的目录可以读取本地作者。";
    _git=[NSButton buttonWithTitle:@"启用 Git…" target:self action:@selector(git:)];
    _git.toolTip=@"选中仓库根目录后单独授权。搜索「Git 提交 关键词」或「Git 补丁 提交号」。";
    _revoke=[NSButton buttonWithTitle:@"撤销授权…" target:self action:@selector(revoke:)];
    _revoke.toolTip=@"移除本范围为所有来源应用和模型服务记住的本机检索许可。";
    _result = textPane(NO);
    _preview = (NSTextView *)_result.documentView;
    _help = [NSTextField labelWithString:@""];
    _status = [NSTextField labelWithString:@""];
    for (NSTextField *label in @[_empty,_status,_help]) {
        label.font = [NSFont systemFontOfSize:12];
        label.lineBreakMode = NSLineBreakByTruncatingTail;
        label.textColor = NSColor.secondaryLabelColor;
    }
    for (NSView *v in @[_projects,_create,_rename,_delete,_access,_allow,_groups,_addTask,_dropTask,_link,
        _addFile,_addNote,_addLink,_snapshot,_edit,_remove,_list,_empty,_query,_go,_ranges,_people,_git,_revoke,_result,_status,_help]) [self addSubview:v];
    [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(permissions:) name:EEAccessChanged object:nil];
    [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(webChanged:) name:webChanged object:nil];
    _items = library();
    _version = revision.load();
    [self reload:0 group:0];
    [self permissions:nil];
    return self;
}
- (void)layout {
    [super layout];
    CGFloat w = NSWidth(self.bounds), h = NSHeight(self.bounds);
    _projects.frame = NSMakeRect(0,0,w-374,29);
    _create.frame = NSMakeRect(w-370,0,101,29);
    _rename.frame = NSMakeRect(w-265,0,70,29);
    _delete.frame = NSMakeRect(w-191,0,70,29);
    _access.frame = NSMakeRect(w-112,0,112,29);
    _allow.frame = NSMakeRect(0,38,122,24);
    _groups.frame = NSMakeRect(126,35,w-446,29);
    _addTask.frame = NSMakeRect(w-316,35,106,29);
    _dropTask.frame = NSMakeRect(w-208,35,106,29);
    _link.frame = NSMakeRect(w-100,35,100,29);
    _addFile.frame = NSMakeRect(0,71,133,29);
    _addNote.frame = NSMakeRect(137,71,91,29);
    _addLink.frame = NSMakeRect(232,71,91,29);
    _snapshot.frame = NSMakeRect(w-243,71,80,29);
    _edit.frame = NSMakeRect(w-159,71,77,29);
    _remove.frame = NSMakeRect(w-78,71,78,29);
    CGFloat top = 107 + floor((h-211)*0.51);
    _list.frame = NSMakeRect(0,107,w,top-107);
    [_table sizeLastColumnToFit];
    _empty.frame = NSMakeRect(6,NSMidY(_list.frame)+2,w-12,20);
    _query.frame = NSMakeRect(0,top+11,w-377,25);
    _git.frame = NSMakeRect(w-373,top+9,99,29);
    _people.frame = NSMakeRect(w-274,top+9,86,29);
    _ranges.frame = NSMakeRect(w-188,top+9,86,29);
    _go.frame = NSMakeRect(w-102,top+9,102,29);
    _result.frame = NSMakeRect(0,top+45,w,h-top-95);
    _status.frame = NSMakeRect(0,h-44,w,19);
    _help.frame = NSMakeRect(0,h-22,w-112,19);
    _revoke.frame=NSMakeRect(w-108,h-27,108,27);
}
- (void)permissions:(NSNotification *)notification {
    if (notification && ![notification.object isEqual:area]) return;
    _help.stringValue = EEAccessOn(area) ? @"可问「查项目 商店入口」或「这个节点的骨骼文件在哪」。发送前核对片段。" :
        @"指令查询已关闭。本机搜索不联网，开启「使用权限」并勾选项目后才可在指令中查询。";
}
- (void)message:(NSString *)text error:(BOOL)error {
    _status.stringValue = _status.toolTip = text;
    _status.textColor = error ? NSColor.systemRedColor : NSColor.secondaryLabelColor;
}
- (void)cancel {
    ++_ticket;
    _busy = NO;
    _go.title = @"本机搜索";
    _preview.string = @"";
}
- (void)viewWillMoveToWindow:(NSWindow *)window {
    if (self.window && self.window!=window) [self cancel];
    [super viewWillMoveToWindow:window];
}
- (void)reload:(NSInteger)index group:(NSInteger)scope {
    [self cancel];
    [_projects removeAllItems];
    for (NSDictionary *item in _items) [_projects addItemWithTitle:item[@"name"]];
    if (!_items.count) [_projects addItemWithTitle:_items ? @"暂无项目" : @"资料库不可用"];
    [_projects selectItemAtIndex:MAX(0,MIN(index,_projects.numberOfItems-1))];
    NSDictionary *p = [self current];
    _projects.enabled = _rename.enabled = _delete.enabled = _allow.enabled = p!=nil;
    _create.enabled = _items && _items.count<projectLimit;
    _allow.state = [p[@"enabled"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
    [_groups removeAllItems];
    [_groups addItemWithTitle:@"项目公共资料"];
    for (NSDictionary *g in p[@"groups"]) if ([g[@"name"] length])
        [_groups addItemWithTitle:[@"子任务 · " stringByAppendingString:g[@"name"]]];
    [_groups selectItemAtIndex:MAX(0,MIN(scope,_groups.numberOfItems-1))];
    _groups.enabled = p!=nil;
    _dropTask.enabled = _groups.indexOfSelectedItem>0;
    _link.enabled = _dropTask.enabled;
    _link.title = [self scope][@"topic"] ? @"已关联…" : @"关联记忆…";
    _addTask.enabled = p && _groups.numberOfItems<=(NSInteger)taskLimit;
    _sources = [self scope][@"sources"];
    _revoke.enabled=_sources.count>0;
    _addFile.enabled = _addNote.enabled = _addLink.enabled = p && _sources.count<sourceLimit;
    _query.enabled = _ranges.enabled = _items.count!=0;
    _go.enabled = _sources.count!=0;
    _people.enabled = [p[@"groups"][0][@"sources"] count]>0;
    _git.enabled=NO;
    _git.title=@"启用 Git…";
    [_table deselectAll:nil];
    [_table reloadData];
    _remove.enabled = _edit.enabled = _snapshot.enabled = NO;
    _empty.hidden = _sources.count!=0;
    _empty.stringValue = !p ? (_items ? @"先新建一个项目，再添加文件、笔记或链接。" : @"无法读取本机资料库") :
        @"向当前范围添加资料，每个范围最多 16 项。";
    [self message:_items ? @"仅查本地。DOCX/XLSX 限 8 MiB，文本 512 KiB。选目录可授权 Git，选网页可查看快照。" :
          @"读取失败。请检查登录钥匙串后重新打开本页，原资料不会被覆盖。" error:!_items];
}

- (void)selectScope:(id)sender {
    [self reload:_projects.indexOfSelectedItem group:sender==_projects?0:_groups.indexOfSelectedItem];
}
- (void)access:(id)sender {
    EEManageAccess(area);
    [self permissions:nil];
}
- (void)save:(NSArray *)items project:(NSInteger)p group:(NSInteger)g {
    if (!_items || _version!=revision.load() || !store(items)) {
        _allow.state = [[self current][@"enabled"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
        [self message:@"未保存。请检查钥匙串、资料总量（4 MiB）和自动更新数量（24 条），或重新打开本页。" error:YES];
        return;
    }
    _items = items;
    _version = revision.load();
    [self reload:p group:g];
}
- (void)update:(NSString *)key value:(id)value group:(NSInteger)index {
    NSMutableDictionary *p = [[self current] mutableCopy];
    p[key] = value;
    NSInteger i = _projects.indexOfSelectedItem;
    [self save:replacing(_items,i,[p copy]) project:i group:index];
}
- (void)saveSources:(NSArray *)sources {
    NSInteger i = _groups.indexOfSelectedItem;
    NSMutableDictionary *updated = [[self scope] mutableCopy];
    updated[@"sources"] = sources;
    NSMutableDictionary *project=[[self current] mutableCopy];
    project[@"groups"]=replacing(project[@"groups"],i,updated.copy);
    if (!i && !sources.count) [project removeObjectForKey:@"contacts"];
    NSInteger p=_projects.indexOfSelectedItem;
    [self save:replacing(_items,p,project.copy) project:p group:i];
}
- (void)revoke:(id)sender {
    NSString *key=scopeKey([self current],[self scope]);
    NSDictionary *all=grants();
    if (!all) { [self message:@"无法读取范围授权，请检查本机钥匙串。" error:YES]; return; }
    if (!key || ![all[key] count]) { [self message:@"当前范围没有记住的授权。" error:NO]; return; }
    if (!confirm(@"撤销当前范围的检索授权？",@"下次检索前会重新询问。项目资料、图片和应用权限不变。",@"撤销")) return;
    if (![key isEqual:scopeKey([self current],[self scope])] || !revokeScope(key)) {
        [self message:@"未能撤销，请检查范围和钥匙串后重试。" error:YES]; return;
    }
    [self message:@"当前范围的检索授权已撤销。" error:NO];
}
- (void)git:(id)sender {
    NSDictionary *source=[self selected];
    if (![source[@"kind"] isEqual:@"folder"]) return;
    NSInteger index=_table.selectedRow;
    NSUInteger before=_version;
    NSMutableDictionary *row=source.mutableCopy;
    if (source[@"git"]) [row removeObjectForKey:@"git"];
    else {
        int fd=openSource(source[@"path"],YES);
        BOOL available=fd>=0 && EEProjectGitAvailable(fd);
        if (fd>=0) close(fd);
        if (!available) { [self message:@"请绑定含本地 .git 目录的仓库根目录。工作树链接不受支持。" error:YES]; return; }
        NSAlert *a=dialog(@"允许只读查询该仓库的 Git 历史？",[NSString stringWithFormat:
            @"%@\n仅搜索本地分支及已同步的远端跟踪分支，最多 96 条非合并提交。可查看作者、日期、标题、文件名和补丁摘录。"
            @"不拉取、不改文件。授权的项目指令仍会在发送片段前请你确认。",source[@"path"]]);
        [a addButtonWithTitle:@"取消"];
        [a addButtonWithTitle:@"启用 Git 查询"];
        if ([a runModal]!=NSAlertSecondButtonReturn || before!=_version) return;
        row[@"git"]=@YES;
    }
    [self saveSources:replacing(_sources,index,row.copy)];
    if (index>=0 && (NSUInteger)index<_sources.count)
        [_table selectRowIndexes:[NSIndexSet indexSetWithIndex:index] byExtendingSelection:NO];
    if (before!=_version) [self message:row[@"git"] ? @"可输入「Git 提交 关键词」或「Git 补丁 提交号」，本机需已安装 Git。" :
        @"此目录已停止读取 Git 历史。" error:NO];
}
- (void)people:(id)sender {
    NSDictionary *p=[self current], *s=[self selected];
    if (![p[@"groups"][0][@"sources"] count]) return;
    NSUInteger before=_version;
    NSArray *(^load)(void)=nil;
    if ([s[@"git"] isEqual:@YES]) load=^NSArray *{
        int fd=openSource(s[@"path"],YES);
        if (fd<0) return @[];
        NSArray *rows=EEProjectGit(fd,@"",^BOOL{ return revision.load()==before; },^BOOL(NSString *path){return gitPath(path);});
        close(fd);
        NSMutableSet *authors=[NSMutableSet set];
        for (NSDictionary *row in rows) if (titleOK(row[@"author"],80) && !sensitive(row[@"author"])) [authors addObject:row[@"author"]];
        return [authors.allObjects sortedArrayUsingSelector:@selector(compare:)];
    };
    NSArray *contacts=EEProjectEditContacts(p[@"contacts"],load);
    if (contacts && before==_version) [self update:@"contacts" value:contacts group:_groups.indexOfSelectedItem];
}
- (void)linkTopic:(id)sender {
    NSInteger index = _groups.indexOfSelectedItem;
    if (index<=0 || ![self scope]) return;
    NSArray *topics = EEMemoryTopics();
    if (!topics) { [self message:@"无法读取任务，请检查本机钥匙串。" error:YES]; return; }
    NSString *old = [self scope][@"topic"];
    NSAlert *a = dialog(@"关联跨应用记忆",
        @"关联仅用于本机排序，不改变任务名称或权限。若任务被归档或删除，关联会失效。可在「跨应用记忆」中新建任务。");
    NSPopUpButton *list = [[NSPopUpButton alloc] initWithFrame:NSMakeRect(0,0,340,28) pullsDown:NO];
    [list addItemWithTitle:@"不关联"];
    for (NSDictionary *topic in topics) {
        [list addItemWithTitle:[@"任务 · " stringByAppendingString:topic[@"title"]]];
        list.lastItem.representedObject = topic[@"id"];
        if ([old isEqual:topic[@"id"]]) [list selectItem:list.lastItem];
    }
    a.accessoryView = list;
    [a addButtonWithTitle:@"保存"];
    [a addButtonWithTitle:@"取消"];
    [a addButtonWithTitle:@"保存并固定任务"];
    NSInteger action = [a runModal];
    if (action!=NSAlertFirstButtonReturn && action!=NSAlertThirdButtonReturn) return;
    NSString *chosen = list.selectedItem.representedObject;
    if (!chosen && action==NSAlertThirdButtonReturn) {
        [self message:@"请先选择要固定的任务。" error:YES]; return;
    }
    NSMutableDictionary *g = [[self scope] mutableCopy];
    g[@"topic"] = chosen;
    [self update:@"groups" value:replacing([self current][@"groups"],index,g.copy) group:index];
    if (action!=NSAlertThirdButtonReturn || ![chosen isEqual:[self scope][@"topic"]]) return;
    if (EEPinMemoryTopic(chosen)) EEOpenMemory();
    else [self message:@"未能固定任务，请检查任务是否已归档或删除。" error:YES];
}
- (void)toggle:(id)sender {
    [self update:@"enabled" value:@(_allow.state==NSControlStateValueOn) group:_groups.indexOfSelectedItem];
}
- (void)nameItem:(NSButton *)sender {
    BOOL task = sender==_addTask, rename = sender==_rename;
    NSArray *rows = task ? [self current][@"groups"] : _items;
    NSString *name = askName(task ? @"新建子任务" : (rename ? @"项目改名" : @"新建项目"),
                             rename?[self current][@"name"]:nil,rows);
    if (!name) return;
    if (task) [self update:@"groups" value:replacing(rows,-1,makeGroup(name)) group:rows.count];
    else if (rename) [self update:@"name" value:name group:_groups.indexOfSelectedItem];
    else [self save:replacing(_items,-1,project(name)) project:rows.count group:0];
}
- (void)drop:(id)sender {
    NSInteger p = _projects.indexOfSelectedItem, g = _groups.indexOfSelectedItem;
    if (sender==_delete) {
        if (confirm([NSString stringWithFormat:@"删除项目「%@」？",[self current][@"name"]],
                    @"此项目、子任务、手填内容和资料绑定将被删除，原文件不受影响。"))
            [self save:replacing(_items,p,nil) project:p group:0];
    } else if (sender==_dropTask) {
        if (g>0 && confirm([NSString stringWithFormat:@"删除子任务「%@」？",[self scope][@"name"]],
                          @"此子任务的资料绑定及手填内容会一并删除，原文件不受影响。"))
            [self update:@"groups" value:replacing([self current][@"groups"],g,nil) group:0];
    } else if ([self selected] && confirm(@"从当前列表移除资料？",!g && _sources.count==1 && [[self current][@"contacts"] count] ?
        @"移除最后一项公共资料也将清除本项目联系人绑定。原文件和网页不受影响。" :
        @"绑定和手动保存的内容会被删除，原文件和网页不受影响。")) {
        [self saveSources:replacing(_sources,_table.selectedRow,nil)];
    }
}
- (void)addFiles:(id)sender {
    NSOpenPanel *panel = [NSOpenPanel openPanel];
    panel.canChooseDirectories = YES;
    panel.canChooseFiles = YES;
    panel.allowsMultipleSelection = YES;
    panel.resolvesAliases = NO;
    panel.showsHiddenFiles = NO;
    panel.message = @"绑定本机文本、源码、DOCX、XLSX 或项目目录。仅查看已保存内容，不执行宏或脚本。";
    panel.prompt = @"绑定";
    if ([panel runModal]!=NSModalResponseOK) return;
    NSMutableArray *rows = [_sources mutableCopy];
    NSUInteger skipped = 0;
    for (NSURL *url in panel.URLs) {
        NSString *path = url.path;
        BOOL dir = url.hasDirectoryPath;
        if (!url.isFileURL || !path || rows.count>=sourceLimit || [[rows valueForKey:@"path"] containsObject:path]) {
            ++skipped; continue;
        }
        int fd = openSource(path,dir);
        if (fd<0) { ++skipped; continue; }
        close(fd);
        [rows addObject:@{@"kind":dir ? @"folder" : @"file",@"path":path}];
    }
    if (rows.count!=_sources.count) {
        [self saveSources:[rows copy]];
        if (_sources.count!=rows.count) return;
    }
    if (skipped) [self message:[NSString stringWithFormat:@"跳过 %lu 项。请检查文件类型、权限、是否重复或超过每组 16 项的上限。",(unsigned long)skipped] error:YES];
}
- (void)textItem:(id)sender {
    BOOL edit = sender==_table || sender==_edit;
    NSDictionary *row = edit ? [self selected] : nil;
    if (edit && (!row || row[@"path"])) return;
    NSUInteger before = _version, index = edit ? (NSUInteger)_table.selectedRow : _sources.count;
    NSDictionary *item = askText(sender==_addLink || [row[@"kind"] isEqual:@"link"],row);
    if (!item || before!=_version) return;
    [self saveSources:replacing(_sources,edit?(NSInteger)index:-1,item)];
    if (_version==before || index>=_sources.count) return;
    [_table selectRowIndexes:[NSIndexSet indexSetWithIndex:index] byExtendingSelection:NO];
    [_table scrollRowToVisible:index];
    if (due(item,NSDate.date.timeIntervalSince1970))
        beginWeb({(NSUInteger)_projects.indexOfSelectedItem,(NSUInteger)_groups.indexOfSelectedItem,index},item,YES);
}
- (void)webChanged:(NSNotification *)note {
    NSInteger p = _projects.indexOfSelectedItem, g = _groups.indexOfSelectedItem, row = _table.selectedRow;
    if (_version!=revision.load()) {
        _items = library();
        _version = revision.load();
        [self reload:p group:g];
        if ((NSUInteger)row<_sources.count)
            [_table selectRowIndexes:[NSIndexSet indexSetWithIndex:row] byExtendingSelection:NO];
    }
    NSDictionary *info = note.userInfo;
    if (info && p==[info[@"project"] integerValue] && g==[info[@"group"] integerValue] && row==[info[@"row"] integerValue])
        [self message:info[@"message"] error:[info[@"error"] boolValue]];
}
- (void)openCapture:(NSDictionary *)s at:(WebSlot)slot {
    NSDictionary *p = [self current];
    if (!p || _version!=revision.load()) return;
    NSString *projectID = p[@"webID"];
    if (!projectID) {
        projectID = NSUUID.UUID.UUIDString;
        [self update:@"webID" value:projectID group:slot.group];
        if (![[self current][@"webID"] isEqual:projectID]) return;
        [_table selectRowIndexes:[NSIndexSet indexSetWithIndex:slot.row] byExtendingSelection:NO];
    }
    NSString *group = p[@"groups"][slot.group][@"name"];
    auto current = ^BOOL(NSDictionary *expected) {
        NSArray *items = library();
        return [sourceAt(items,slot) isEqual:expected] &&
            [items[slot.project][@"webID"] isEqual:projectID] && [items[slot.project][@"groups"][slot.group][@"name"] isEqual:group];
    };
    EEOpenPageCapture(projectID,s,current,^BOOL(NSDictionary *expected, NSDictionary *updated) {
        NSArray *next = withSource(library(),slot,expected,updated);
        if (!next || !store(next)) return NO;
        changed(slot,@"图文快照已更新。",NO);
        return YES;
    });
}
- (void)snapshot:(id)sender {
    NSDictionary *s = [self selected];
    if (![s[@"kind"] isEqual:@"link"]) return;
    NSUInteger version = _version, row = _table.selectedRow;
    NSString *url = s[@"url"], *text = s[@"snapshot"];
    NSString *date = text ? [NSDateFormatter localizedStringFromDate:[NSDate dateWithTimeIntervalSince1970:[s[@"updated"] doubleValue]]
        dateStyle:NSDateFormatterMediumStyle timeStyle:NSDateFormatterShortStyle] : @"尚无正文快照";
    BOOL allowed = !s[@"manual"] && EEWebCanFetch(url);
    NSAlert *a = dialog(s[@"name"],[NSString stringWithFormat:@"%@\n%@ · %@\n%@",url,date,
        [s[@"automatic"] boolValue]?@"自动更新已开启":@"仅手动更新",
        s[@"manual"] ? [NSString stringWithFormat:@"已保存 %lu 张图片。打开「图文快照」可查看图片和摘要。",
            (unsigned long)[s[@"pictures"] count]] : @"「图文快照」可打开 HTTPS 网页并登录、框选图片。刷新仅用于公开网址。"]);
    NSScrollView *pane = textPane(NO);
    pane.frame = NSMakeRect(0,0,432,240);
    ((NSTextView *)pane.documentView).string = text.length ? text : @"未保存网页正文。";
    a.accessoryView = pane;
    [a addButtonWithTitle:@"完成"];
    [a addButtonWithTitle:@"图文快照…"];
    [a addButtonWithTitle:@"刷新…"].enabled = allowed;
    [a addButtonWithTitle:@"清除…"].enabled = text || [s[@"automatic"] boolValue] || s[@"checked"];
    NSInteger choice = [a runModal];
    if (_version!=version || ![[self selected] isEqual:s]) return;
    WebSlot slot{(NSUInteger)_projects.indexOfSelectedItem,(NSUInteger)_groups.indexOfSelectedItem,row};
    if (choice==NSAlertFirstButtonReturn+3 && confirm(@"清除快照并停止自动更新？",@"删除此快照的正文、图片和摘要，保留网址、手动摘录及本次登录。")) {
        [self saveSources:replacing(_sources,row,clearLink(s))];
    } else if (choice==NSAlertThirdButtonReturn && allowed && authorize(url,NO)) {
        beginWeb(slot,s,NO);
    } else if (choice==NSAlertSecondButtonReturn) [self openCapture:s at:slot];
}
- (NSInteger)numberOfRowsInTableView:(NSTableView *)table { return _sources.count; }
- (NSView *)tableView:(NSTableView *)table viewForTableColumn:(NSTableColumn *)column row:(NSInteger)i {
    NSDictionary *s = _sources[i];
    NSTextField *label = (NSTextField *)[table makeViewWithIdentifier:column.identifier owner:self];
    if (!label) {
        label = [NSTextField labelWithString:@""];
        label.identifier = column.identifier;
        label.lineBreakMode = NSLineBreakByTruncatingMiddle;
    }
    NSDictionary *kinds = @{@"file":@"文件",@"folder":@"文件夹",@"note":@"笔记",@"link":@"网页"};
    label.stringValue = [column.identifier isEqual:@"kind"] ? kinds[s[@"kind"]] : (s[@"name"] ?: [s[@"path"] lastPathComponent]);
    if (s[@"git"] && [column.identifier isEqual:@"kind"]) label.stringValue=@"目录 + Git";
    if ([column.identifier isEqual:@"name"] && [s[@"kind"] isEqual:@"link"])
        label.stringValue = [NSString stringWithFormat:@"%@%@%@",s[@"name"],[s[@"automatic"] boolValue]?@"  ·  自动":@"",
            [s[@"failed"] boolValue]?@"  ·  刷新失败":(s[@"snapshot"]?@"  ·  有快照":@"")];
    label.toolTip = s[@"path"] ?: s[@"url"] ?: label.stringValue;
    return label;
}
- (void)tableViewSelectionDidChange:(NSNotification *)note {
    NSDictionary *source = [self selected];
    _remove.enabled = source!=nil;
    _edit.enabled = source && !source[@"path"];
    _snapshot.enabled = [source[@"kind"] isEqual:@"link"];
    _git.enabled=[source[@"kind"] isEqual:@"folder"];
    _git.title=source[@"git"] ? @"关闭 Git" : @"启用 Git…";
}
- (void)controlTextDidChange:(NSNotification *)notification {
    if (notification.object==_query) {
        [self cancel];
        [self message:@"本机搜索只读当前列表，不发送给模型。" error:NO];
    }
}
- (void)find:(id)sender {
    BOOL cancel = _busy;
    [self cancel];
    if (cancel) { [self message:@"已取消本机搜索。" error:NO]; return; }
    if ((!_sources.count && sender!=_ranges) || ![self scope]) return;
    NSString *query = trim(_query.stringValue);
    if (!terms(query).count) { [self message:@"请填写至少两个字的关键词、文件名或编号。" error:YES]; return; }
    NSDictionary *p=[self current];
    NSDictionary *scope=@{@"name":p[@"name"],@"groups":@[[self scope]],
        @"contacts":_groups.indexOfSelectedItem>0 ? @[] : (p[@"contacts"] ?: @[])};
    NSArray *selected=sender==_ranges ? pickRanges(_items,[self scope],YES) : @[scope];
    if (!selected.count || _version!=revision.load()) return;
    _busy = YES;
    _go.title = @"取消";
    [self message:@"正在本机搜索所选资料…" error:NO];
    NSUInteger ticket = _ticket;
    __weak EEProjectsView *weak = self;
    search(selected,query,^BOOL{
        EEProjectsView *owner = weak;
        return owner && owner->_ticket==ticket && owner.window.isVisible && !owner.isHiddenOrHasHiddenAncestor;
    },^(NSString *text){
        EEProjectsView *owner = weak;
        if (!owner || ticket!=owner->_ticket) return;
        [owner cancel];
        owner->_preview.string = text;
        [owner->_preview scrollRangeToVisible:NSMakeRange(0,0)];
        [owner message:text.length ? @"按相关度显示最多 6 条。只在本页预览，未发送给模型。" :
            @"没有匹配项。请更换关键词，或检查文件是否可读且未超过大小限制。" error:NO];
    });
}
@end

NSView *EEProjectsPage(NSRect frame) { return [[EEProjectsView alloc] initWithFrame:frame]; }

// The app's offline self-test runs this on the main thread after EETestVault.
// Never create, open or clean up a user's project directory from a test.
BOOL EETestProjects(void) {
    if (!EEVaultOffline() || !NSThread.isMainThread || !EEAccessOn(area) || EEVaultRead(area).count) return NO;
    char directory[] = "/private/tmp/eevee-projects.XXXXXX";
    if (!mkdtemp(directory)) return NO;
    NSFileManager *fm = NSFileManager.defaultManager;
    NSString *root = [NSString stringWithUTF8String:directory];
    NSString *folder = [root stringByAppendingPathComponent:@"docs"];
    auto path = ^NSString *(NSString *leaf){ return [folder stringByAppendingPathComponent:leaf]; };
    auto write = ^BOOL(NSString *file, NSString *body) {
        return [body writeToFile:file atomically:NO encoding:NSUTF8StringEncoding error:nullptr];
    };
    auto run = ^NSString *(NSString *query, BOOL keep, BOOL mutate) {
        __block NSString *answer = nil;
        __block BOOL onMain = YES;
        EEProjectSearch(@"org.example.Editor",query,^BOOL{
            if (!NSThread.isMainThread) onMain = NO;
            return keep;
        },^(NSString *text) {
            answer = onMain && NSThread.isMainThread ? text : @"thread-error";
        });
        if (mutate && !store(@[])) return nil;
        NSDate *limit = [NSDate dateWithTimeIntervalSinceNow:4];
        while (!answer && limit.timeIntervalSinceNow>0)
            [NSRunLoop.mainRunLoop runUntilDate:[NSDate dateWithTimeIntervalSinceNow:0.01]];
        return answer;
    };
#define PROJECT_CHECK(...) do { if (!(__VA_ARGS__)) { std::fprintf(stderr,"Project check failed at line %d\n",__LINE__); return NO; } } while (0)
    @try {
        PROJECT_CHECK(EETestWeb() && EETestPageCapture());
        PROJECT_CHECK(EETestProjectDocuments() && EETestProjectAssets());
        PROJECT_CHECK(EETestProjectPeople() && EETestProjectGit() && EETestProjectResearch() && testPeerHistory());
        PROJECT_CHECK(gitPath(@"src/index.cpp") && !gitPath(@"../outside.cpp") &&
            !gitPath(@"project/.env") && !gitPath(@"config/token.json") && !gitPath(@"images/data.skel"));
        EEStartProjectWeb();
        PROJECT_CHECK(!webTimer && !fetching);
        PROJECT_CHECK([fm createDirectoryAtPath:folder withIntermediateDirectories:NO attributes:nil error:nullptr]);
        NSString *elsewhere = [root stringByAppendingPathComponent:@"other.txt"];
        PROJECT_CHECK(write(path(@"index.md"),@"未命中的行\n海风计划将在周五启动\n海风计划 密码 隐去此行\n"));
        PROJECT_CHECK(write(elsewhere,@"海风计划 禁止越界") && write(path(@".private.md"),@"海风计划 禁止隐藏"));
        PROJECT_CHECK(write(path(@"credentials.json"),@"海风计划 禁止凭据") &&
            write(path(@"other.bin"),@"海风计划 禁止二进制"));
        PROJECT_CHECK(write(path(@"large.txt"),[@"海风计划 禁止超限" stringByPaddingToLength:maxFile+1 withString:@" " startingAtIndex:0]));
        PROJECT_CHECK(symlink(elsewhere.fileSystemRepresentation,path(@"shortcut.txt").fileSystemRepresentation)==0);
        PROJECT_CHECK(symlink(root.fileSystemRepresentation,path(@"cycle").fileSystemRepresentation)==0);
        PROJECT_CHECK(link(elsewhere.fileSystemRepresentation,path(@"hard.txt").fileSystemRepresentation)==0);
        PROJECT_CHECK(openSource(path(@"shortcut.txt"),NO)<0 && openSource(path(@"cycle/other.txt"),NO)<0 &&
            openSource(path(@"../other.txt"),NO)<0 && openSource(path(@"hard.txt"),NO)<0);
        PROJECT_CHECK(!linkOK(@"file:///tmp/notes") && !linkOK(@"https://example.org/?q=1") &&
            !linkOK(@"https://user@example.org/") && !sourceOK(@{@"kind":@"note",@"name":@"空白",@"body":@" "}));
        NSDictionary *note = @{@"kind":@"note",@"name":@"安排",@"body":@"海风计划 需要三人"};
        NSDictionary *web = @{@"kind":@"link",@"name":@"说明",@"url":@"https://example.org/help",@"body":@"海风计划 摘录"};
        NSDictionary *docs = @{@"kind":@"folder",@"path":folder};
        NSDictionary *p = @{@"name":@"样例",@"enabled":@YES,@"groups":@[
            @{@"name":@"",@"sources":@[docs]},@{@"name":@"测试",@"sources":@[note,web]}]};
        PROJECT_CHECK(write(path(@"sail.png"),@"图像字节不进入资料") &&
            write(path(@"sail.png.meta"),@"{\"uuid\":\"11111111-2222-3333-4444-555555555555\",\"private\":\"禁止元数据原文\"}"));
        NSString *hit=scan(@[p],@"11111111-2222-3333-4444-555555555555",^BOOL{ return YES; });
        PROJECT_CHECK([hit containsString:@"sail.png"] && ![hit containsString:@"禁止元数据原文"] &&
            ![scan(@[p],@"图像字节",^BOOL{ return YES; }) length]);
        NSIndexSet *publicOnly=[NSIndexSet indexSetWithIndex:0];
        NSArray *subset=selectedRanges(@[p],publicOnly);
        PROJECT_CHECK(subset.count==1 && [subset[0][@"groups"] count]==1 &&
            ![scan(subset,@"海风计划",^BOOL{ return YES; }) containsString:@"需要三人"]);
        NSMutableSet *readable=[NSMutableSet set];
        auto yes=^BOOL{ return YES; };
        NSString *label=@"样例/docs/index.md";
        PROJECT_CHECK(scan(subset,@"海风计划",yes,nil,0,readable).length && [readable containsObject:label]);
        NSString *rows=scan(subset,@"",yes,label,1);
        PROJECT_CHECK([rows containsString:@"1  未命中的行"] && [rows containsString:@"2  海风计划"] &&
            ![rows containsString:@"隐去此行"] && !scan(subset,@"",yes,@"样例/测试/安排",1).length &&
            !scan(@[p,p],@"",yes,label,1).length && !scan(subset,@"",yes,label,0).length);
        NSString *owner=fingerprint(@[@"org.example.Editor",@"本机模拟"]);
        NSString *scope=scopeKey(p,p[@"groups"][0]);
        PROJECT_CHECK(!grants().count && rememberScopes(subset,owner) && [grants()[scope] containsObject:owner] &&
            ![grants()[scope] containsObject:fingerprint(@[@"org.example.Other",@"本机模拟"])] &&
            !grants()[scopeKey(p,p[@"groups"][1])]);
        PROJECT_CHECK(revokeScope(scope) && !grants().count && rememberScopes(subset,owner));
        pruneScopes(@[p]);
        PROJECT_CHECK(grants().count==1);
        pruneScopes(@[]);
        PROJECT_CHECK(!grants().count);
        NSMutableIndexSet *both=[NSMutableIndexSet indexSetWithIndex:1];
        [both addIndex:3];
        PROJECT_CHECK(!selectedRanges(@[p,p],both));
        [both removeAllIndexes]; [both addIndex:0]; [both addIndex:2];
        PROJECT_CHECK(selectedRanges(@[p,p],both).count==2);
        NSDictionary *off = @{@"name":@"已停用",@"enabled":@NO,@"groups":@[
            @{@"name":@"",@"sources":@[@{@"kind":@"note",@"name":@"内部",@"body":@"海风计划 禁止停用"}]}]};
        NSDictionary *opted = editLink(web,nil,YES);
        NSTimeInterval now = 100000;
        PROJECT_CHECK(!due(web,now) && due(opted,now));
        NSDictionary *fresh = finished(opted,@"航线规划已经完成。",now);
        PROJECT_CHECK(!due(fresh,now+refreshPeriod-1) && due(fresh,now+refreshPeriod));
        NSMutableDictionary *failed = [finished(fresh,@"",now+refreshPeriod) mutableCopy];
        failed[@"checked"] = @(now+refreshPeriod);
        PROJECT_CHECK(!due(failed,now+refreshPeriod+1) && [failed[@"snapshot"] isEqual:fresh[@"snapshot"]]);
        NSDictionary *paused = editLink(web,fresh,NO);
        PROJECT_CHECK(!due(paused,now+refreshPeriod) && [paused[@"snapshot"] isEqual:fresh[@"snapshot"]]);
        NSMutableDictionary *newAddress = [web mutableCopy];
        newAddress[@"url"] = @"https://example.org/new";
        PROJECT_CHECK(!editLink(newAddress,fresh,NO)[@"snapshot"] && [clearLink(fresh) isEqual:web]);
        NSArray *isolated = withSource(@[p,p],{0,1,1},web,fresh);
        PROJECT_CHECK([sourceAt(isolated,{0,1,1}) isEqual:fresh] && [sourceAt(isolated,{1,1,1}) isEqual:web]);
        PROJECT_CHECK(!withSource(@[],{0,1,1},web,fresh) && !withSource(isolated,{0,1,1},web,fresh));
        PROJECT_CHECK(store(@[isolated[0]]));
        NSUInteger stamp = job.load();
        beginWeb({0,1,1},fresh,YES);
        PROJECT_CHECK(stamp==job.load() && !fetching);
        NSString *snapshot = run(@"航线规划",YES,NO);
        PROJECT_CHECK([snapshot containsString:@"航线规划已经完成"] && [snapshot containsString:@"网页正文"] &&
            ![snapshot containsString:@"example.org"] && [run(@"海风计划",YES,NO) containsString:@"摘录"]);
        PROJECT_CHECK(store(@[p]) && stamp!=job.load() && [run(@"航线规划",YES,NO) isEqual:@""]);
        NSMutableDictionary *manual = [web mutableCopy];
        [manual addEntriesFromDictionary:@{@"snapshot":@"行程安排已确定",@"updated":@(now),@"manual":@YES,
            @"pictures":@[],@"summary":@"远洋方案需要复核"}];
        PROJECT_CHECK(sourceOK(manual) && !due(manual,now+refreshPeriod) &&
            [finished(manual,@"自动更新",now) isEqual:manual] && [editLink(web,manual,YES) isEqual:manual]);
        PROJECT_CHECK([clearLink(manual) isEqual:web] && !editLink(newAddress,manual,NO)[@"summary"]);
        PROJECT_CHECK(store(withSource(@[p],{0,1,1},web,manual)) && [run(@"行程安排",YES,NO) containsString:@"网页正文"] &&
            [run(@"远洋方案",YES,NO) containsString:@"任务概览"]);
        manual[@"pictures"] = @[@"projects"];
        PROJECT_CHECK(!sourceOK(manual));
        manual[@"pictures"] = @[];
        manual[@"automatic"] = @YES;
        PROJECT_CHECK(!sourceOK(manual) && !due(manual,now+refreshPeriod));
        NSString *topic = NSUUID.UUID.UUIDString;
        NSDictionary *linked = @{@"name":@"联动",@"groups":@[makeGroup(@""),@{@"name":@"目标",@"sources":@[note],@"topic":topic}]};
        NSArray *order = prioritize(@[p,linked],topic);
        PROJECT_CHECK(order.count==2 && [order.firstObject[@"name"] isEqual:@"联动"] &&
            [order.firstObject[@"groups"][0][@"name"] isEqual:@"目标"] && [prioritize(@[p,linked],nil).firstObject isEqual:p]);
        NSUInteger before = EEProjectsRevision();
        PROJECT_CHECK(store(@[off,project(@"空项目")]) && !EEProjectsEnabled());
        PROJECT_CHECK(store(@[p,off]) && EEProjectsEnabled() && EEProjectsRevision()>before);
        PROJECT_CHECK(EEProjectMemoryChoices(topic).count==2 &&
            !EEProjectSetMemoryLinks(topic,[NSIndexSet indexSetWithIndex:0],before));
        NSMutableDictionary *priority=off.mutableCopy;
        priority[@"topics"]=@[topic];
        PROJECT_CHECK([prioritize(@[p,priority],topic).firstObject[@"name"] isEqual:off[@"name"]]);
        NSString *found = run(@"海风计划",YES,NO);
        PROJECT_CHECK([found containsString:@"样例/docs/index.md"] && [found containsString:@"周五启动"] &&
            [found containsString:@"样例/测试/安排"] && [found containsString:@"需要三人"] && [found containsString:@"摘录"]);
        for (NSString *forbidden in @[@"禁止",@"隐去此行",@"未命中的行",@"example.org",root,@"已停用"])
            PROJECT_CHECK(![found containsString:forbidden]);
        PROJECT_CHECK([run(@"notfound",YES,NO) isEqual:@""] && [run(@"海风计划",NO,NO) isEqual:@""]);
        NSView *page = EEProjectsPage(NSMakeRect(0,0,580,435));
        [page layoutSubtreeIfNeeded];
        for (NSView *v in page.subviews)
            PROJECT_CHECK(NSMinX(v.frame)>=0 && NSMaxX(v.frame)<=580 && NSMinY(v.frame)>=0 && NSMaxY(v.frame)<=435);
        PROJECT_CHECK([run(@"海风计划",YES,YES) isEqual:@""] && !EEProjectsEnabled());
        PROJECT_CHECK([[NSString stringWithContentsOfFile:elsewhere encoding:NSUTF8StringEncoding error:nullptr] isEqual:@"海风计划 禁止越界"]);
        return YES;
    } @finally {
        store(@[]);
        [fm removeItemAtPath:root error:nullptr];
    }
#undef PROJECT_CHECK
}
