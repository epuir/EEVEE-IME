#import "EEProjectGit.h"
#import "EEVault.h"
#include <dirent.h>
#include <fcntl.h>
#include <limits.h>
#include <sys/stat.h>
#include <unistd.h>
#include <cerrno>
#include <cstdlib>
#include <cstring>

namespace {
struct FD {
    int n;
    explicit FD(int value):n(value){}
    FD(const FD&)=delete;
    ~FD(){ if (n>=0) close(n); }
};
int child(int parent,const char *name,BOOL folder) {
    if (parent<0 || !name || !name[0] || strchr(name,'/') || !strcmp(name,".") || !strcmp(name,"..")) return -1;
    struct stat a,b;
    if (fstat(parent,&a) || fstatat(parent,name,&b,AT_SYMLINK_NOFOLLOW) || a.st_dev!=b.st_dev ||
        (folder?!S_ISDIR(b.st_mode):(!S_ISREG(b.st_mode) || b.st_nlink!=1))) return -1;
#ifdef SF_DATALESS
    if (b.st_flags&SF_DATALESS) return -1;
#endif
    int fd=openat(parent,name,O_CLOEXEC|O_RDONLY|O_NOFOLLOW|O_NONBLOCK|(folder?O_DIRECTORY:0));
    if (fd<0) return -1;
    struct stat now;
    if (fstat(fd,&now) || now.st_dev!=b.st_dev || now.st_ino!=b.st_ino) { close(fd); return -1; }
    return fd;
}
NSString *small(int parent,const char *file,NSInteger cap) {
    FD fd(child(parent,file,NO));
    struct stat st;
    if (fd.n<0 || fstat(fd.n,&st) || st.st_size<=0 || st.st_size>cap) return nil;
    NSMutableData *data=[NSMutableData dataWithLength:st.st_size];
    if (read(fd.n,data.mutableBytes,data.length)!=st.st_size) return nil;
    return [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
}
BOOL matches(NSString *s,NSString *re) {
    return s.length && [s rangeOfString:re options:NSRegularExpressionSearch].location!=NSNotFound;
}
BOOL sha(NSString *s) { return s.length==40 && matches(s,@"\\A[0-9a-f]{40}\\z"); }
BOOL ref(NSString *s) {
    return s.length<=180 && matches(s,@"\\Arefs/(heads|remotes)/[A-Za-z0-9._/-]+\\z") && ![s containsString:@".."];
}
void refs(int fd,NSString *prefix,NSMutableDictionary *results,int& budget,int depth=0) {
    if (fd<0 || depth>=10 || budget<=0) return;
    FD copy(dup(fd));
    DIR *d=copy.n<0 ? nullptr : fdopendir(copy.n);
    if (!d) return;
    copy.n=-1;
    while (budget>0) {
        auto *item=readdir(d);
        if (!item) break;
        --budget;
        const char *name=item->d_name;
        if (name[0]=='.') continue;
        NSString *component=[NSString stringWithUTF8String:name];
        if (!component.length) continue;
        NSString *key=[prefix stringByAppendingPathComponent:component];
        if (!ref(key)) continue;
        if (item->d_type==DT_DIR) {
            FD sub(child(fd,name,YES));
            refs(sub.n,key,results,budget,depth+1);
        } else {
            NSString *value=[small(fd,name,100) stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
            if (sha(value)) results[key]=value;
        }
    }
    closedir(d);
}
NSDictionary *branches(int git) {
    NSMutableDictionary *heads=[NSMutableDictionary dictionary];
    NSString *packed=small(git,"packed-refs",1024*1024);
    [packed enumerateLinesUsingBlock:^(NSString *s,BOOL *stop){
        if (s.length<42 || [s characterAtIndex:40]!=' ') return;
        NSString *hash=[s substringToIndex:40], *key=[s substringFromIndex:41];
        if (ref(key) && sha(hash)) heads[key]=hash;
        if (heads.count>2048) *stop=YES;
    }];
    FD root(child(git,"refs",YES));
    int budget=4096;
    for (NSString *kind in @[@"heads",@"remotes"]) {
        FD scope(child(root.n,kind.UTF8String,YES));
        refs(scope.n,[@"refs/" stringByAppendingString:kind],heads,budget);
    }
    return heads;
}

// Validate only the object store. The source repository's configuration,
// hooks, index, worktree, replace refs and alternates are never used by Git.
BOOL safeObjects(int fd,int& budget,BOOL (^valid)(void),int depth=0) {
    if (fd<0 || depth>2 || budget<=0) return NO;
    FD copy(dup(fd));
    DIR *stream=copy.n<0 ? nullptr : fdopendir(copy.n);
    if (!stream) return NO;
    copy.n=-1;
    BOOL ok=YES;
    struct stat parent{}, st{};
    if (fstat(fd,&parent)) ok=NO;
    while (ok) {
        errno=0;
        auto *entry=readdir(stream);
        if (!entry) { ok=!errno; break; }
        const char *name=entry->d_name;
        if (!strcmp(name,".") || !strcmp(name,"..")) continue;
        if (--budget<0 || (!(budget&255) && !valid()) || fstatat(fd,name,&st,AT_SYMLINK_NOFOLLOW) ||
            st.st_dev!=parent.st_dev || strstr(name,"alternates") || strstr(name,".promisor")) { ok=NO; break; }
#ifdef SF_DATALESS
        if (st.st_flags&SF_DATALESS) { ok=NO; break; }
#endif
        if (S_ISDIR(st.st_mode)) {
            FD sub(child(fd,name,YES));
            ok=safeObjects(sub.n,budget,valid,depth+1);
        } else if (!S_ISREG(st.st_mode) || st.st_nlink!=1) ok=NO;
    }
    closedir(stream);
    return ok;
}

// Use a private, empty bare directory for Git discovery. Its only file is
// a constant HEAD. Source paths, history and patches never go into it.
NSString *run(NSString *objects,NSArray *args,BOOL (^valid)(void)) {
    if (EEVaultOffline() || !valid()) return nil;
    NSString *path=[NSTemporaryDirectory() stringByAppendingPathComponent:@"eevee-read.XXXXXX"];
    char pattern[PATH_MAX];
    if (![path getFileSystemRepresentation:pattern maxLength:sizeof(pattern)] || !mkdtemp(pattern)) return nil;
    NSString *dir=[NSFileManager.defaultManager stringWithFileSystemRepresentation:pattern length:strlen(pattern)];
    NSFileManager *fm=NSFileManager.defaultManager;
    NSTask *process=[NSTask new];
    @try {
        for (NSString *folder in @[@"refs",@"objects"])
            if (![fm createDirectoryAtPath:[dir stringByAppendingPathComponent:folder] withIntermediateDirectories:NO
                attributes:nil error:nullptr]) return nil;
        if (![@"ref: refs/heads/empty\n" writeToFile:[dir stringByAppendingPathComponent:@"HEAD"] atomically:NO
            encoding:NSUTF8StringEncoding error:nullptr]) return nil;
        NSPipe *pipe=[NSPipe pipe];
        process.executableURL=[NSURL fileURLWithPath:@"/usr/bin/git"];
        process.currentDirectoryURL=[NSURL fileURLWithPath:dir isDirectory:YES];
        process.environment=@{@"HOME":dir,@"PATH":@"/usr/bin:/bin",@"LANG":@"C",@"GIT_DIR":dir,
            @"GIT_OBJECT_DIRECTORY":objects,@"GIT_CONFIG_NOSYSTEM":@"1",@"GIT_CONFIG_GLOBAL":@"/dev/null",
            @"GIT_OPTIONAL_LOCKS":@"0",@"GIT_NO_LAZY_FETCH":@"1",@"GIT_TERMINAL_PROMPT":@"0",
            @"GIT_NO_REPLACE_OBJECTS":@"1",@"GIT_ALLOW_PROTOCOL":@"",@"GIT_LITERAL_PATHSPECS":@"1",
            @"GIT_ATTR_NOSYSTEM":@"1"};
        process.arguments=[@[@"--no-pager",@"-c",@"core.bare=true",@"-c",@"core.quotePath=false",
            @"-c",@"core.hooksPath=/dev/null",@"-c",@"core.fsmonitor=false",@"-c",@"log.showSignature=false"]
            arrayByAddingObjectsFromArray:args];
        process.standardInput=NSFileHandle.fileHandleWithNullDevice;
        process.standardOutput=pipe;
        process.standardError=NSFileHandle.fileHandleWithNullDevice;
        int fd=pipe.fileHandleForReading.fileDescriptor;
        if (fcntl(fd,F_SETFL,O_NONBLOCK)<0 || !valid() || ![process launchAndReturnError:nullptr]) return nil;
        NSTimeInterval deadline=NSProcessInfo.processInfo.systemUptime+2.5;
        NSMutableData *out=[NSMutableData data];
        while (NSProcessInfo.processInfo.systemUptime<deadline && valid() && out.length<=2*1024*1024) {
            uint8_t buf[16384];
            ssize_t n=read(fd,buf,sizeof(buf));
            if (n>0) { [out appendBytes:buf length:n]; continue; }
            if (!n && !process.running) return process.terminationStatus ? nil :
                [[NSString alloc] initWithData:out encoding:NSUTF8StringEncoding];
            if (n<0 && errno!=EAGAIN && errno!=EINTR) return nil;
            usleep(12000);
        }
    } @finally {
        if (process.running) [process terminate];
        [fm removeItemAtPath:dir error:nullptr];
    }
    return nil;
}

NSArray *parse(NSString *output,BOOL (^fileAllowed)(NSString *)) {
    NSMutableArray *records=[NSMutableArray array];
    for (NSString *block in [output componentsSeparatedByString:@"\x1e"]) {
        if (!block.length || records.count>=96) continue;
        NSArray *lines=[block componentsSeparatedByString:@"\n"];
        NSArray *header=[lines.firstObject componentsSeparatedByString:@"\x1f"];
        if (header.count!=4 || !sha(header[0]) || !matches(header[1],@"\\A[0-9]{4}-[0-9]{2}-[0-9]{2}\\z") ||
            ![header[2] length] || [header[2] length]>96 || [header[3] length]>256) continue;
        NSMutableArray *files=[NSMutableArray array];
        for (NSUInteger i=1;i<lines.count && files.count<12;++i)
            if ([lines[i] length] && fileAllowed(lines[i])) [files addObject:lines[i]];
        if (files.count) [records addObject:@{@"sha":header[0],@"date":header[1],@"author":header[2],
            @"subject":header[3],@"files":files}];
    }
    return records;
}
}

BOOL EEProjectGitAvailable(int root) {
    FD git(child(root,".git",YES)), objects(child(git.n,"objects",YES)), refs(child(git.n,"refs",YES));
    return objects.n>=0 && refs.n>=0 && small(git.n,"HEAD",512).length;
}

NSArray<NSDictionary *> *EEProjectGit(int root,NSString *query,BOOL (^valid)(void),BOOL (^fileAllowed)(NSString *)) {
    if (EEVaultOffline() || !valid()) return @[];
    FD git(child(root,".git",YES)), objects(child(git.n,"objects",YES));
    int budget=30000;
    char rawPath[PATH_MAX];
    if (!safeObjects(objects.n,budget,valid) || fcntl(objects.n,F_GETPATH,rawPath)<0) return @[];
    NSString *path=[NSFileManager.defaultManager stringWithFileSystemRepresentation:rawPath length:strlen(rawPath)];
    if (![path hasSuffix:@"/.git/objects"]) return @[];
    NSDictionary *heads=branches(git.n);
    NSMutableOrderedSet *all=[NSMutableOrderedSet orderedSet], *specific=[NSMutableOrderedSet orderedSet];
    for (NSString *key in [heads.allKeys sortedArrayUsingSelector:@selector(compare:)]) {
        NSString *branch=[key substringFromIndex:[key hasPrefix:@"refs/heads/"]?11:13];
        if (branch.length>=2 && [query containsString:branch]) [specific addObject:heads[key]];
        if (all.count<96) [all addObject:heads[key]];
    }
    NSArray *tips=specific.count ? specific.array : all.array;
    if (!tips.count || tips.count>96) return @[];
    NSMutableArray *args=[@[@"log",@"--no-ext-diff",@"--no-textconv",@"--no-color",@"--no-renames",@"--no-merges",
        @"-96",@"--name-only",@"--date=short",@"--format=%x1e%H%x1f%ad%x1f%an%x1f%s"] mutableCopy];
    [args addObjectsFromArray:tips];
    [args addObject:@"--"];
    NSArray *records=parse(run(path,args,valid),fileAllowed);
    NSRange hash=[query rangeOfString:@"(?i)\\b[0-9a-f]{7,40}\\b" options:NSRegularExpressionSearch];
    if (hash.location==NSNotFound || !matches(query,@"(?i)补丁|差异|diff|改动|修改|变化")) return records;
    NSString *prefix=[query substringWithRange:hash].lowercaseString;
    NSDictionary *hit=nil;
    for (NSDictionary *record in records) if ([record[@"sha"] hasPrefix:prefix]) {
        if (hit) return records;
        hit=record;
    }
    if (!hit) return records;
    NSMutableArray *patch=[@[@"show",@"--no-ext-diff",@"--no-textconv",@"--no-color",@"--no-renames",
        @"--format=",@"-U1",hit[@"sha"],@"--"] mutableCopy];
    [patch addObjectsFromArray:hit[@"files"]];
    NSString *delta=run(path,patch,valid);
    if (!delta.length) return @[hit];
    NSMutableDictionary *result=hit.mutableCopy;
    result[@"patch"]=delta;
    return @[result];
}

BOOL EETestProjectGit(void) {
    if (!EEVaultOffline() || !ref(@"refs/remotes/origin/main") || ref(@"refs/tags/release") ||
        ref(@"refs/heads/../other") || sha(@"zz")) return NO;
    NSString *sample=@"\x1e" @"1234567890abcdef1234567890abcdef12345678\x1f" @"2026-01-03\x1f" @"Sample\x1f" @"Update\nsrc/demo.cpp\n.env\n";
    NSArray *rows=parse(sample,^BOOL(NSString *s){ return [s hasSuffix:@".cpp"]; });
    return rows.count==1 && [rows[0][@"author"] isEqual:@"Sample"] && [rows[0][@"files"] isEqual:@[@"src/demo.cpp"]];
}
