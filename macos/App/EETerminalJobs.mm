#import "EETerminalJobs.h"
#import "EETerminal.h"
#import "EEVault.h"
#include <errno.h>
#include <fcntl.h>
#include <initializer_list>
#include <signal.h>
#include <spawn.h>
#include <sys/wait.h>
#include <unistd.h>

NSString *const EETerminalChanged = @"EEVEE.Terminal.Changed";

namespace {
constexpr NSUInteger maxActive = 4, maxRecent = 20, maxFavorites = 50;
constexpr NSUInteger maxOutput = 64 * 1024;
NSString *const storeError = @"无法保存本机记录，请检查本地资料库后重试。";
EETerminalDesk *sharedDesk;

// WNOWAIT keeps an exited leader's PID reserved until we reap it. If the
// process is no longer our child, no signal may be sent using this number.
int childState(pid_t pid, siginfo_t *info) {
    int result;
    do {
        *info = {};
        result = waitid(P_PID,pid,info,WEXITED|WNOWAIT|WNOHANG);
    } while (result < 0 && errno == EINTR);
    return result;
}
BOOL exited(pid_t pid, const siginfo_t &info) {
    return info.si_pid == pid && (info.si_code == CLD_EXITED ||
        info.si_code == CLD_KILLED || info.si_code == CLD_DUMPED);
}
BOOL signalActive(pid_t pid, int sig) {
    siginfo_t info = {};
    if (pid <= 1 || childState(pid,&info) < 0 || exited(pid,info) || getpgid(pid)!=pid) {
        if (EEVaultOffline()) NSLog(@"Terminal signal %d skipped (pid=%d, code=%d, errno=%d)",sig,info.si_pid,info.si_code,errno);
        return NO;
    }
    int error;
    do { error = kill(-pid,sig); } while (error && errno==EINTR);
    if (error && EEVaultOffline()) NSLog(@"Terminal signal %d failed (errno=%d)",sig,errno);
    return !error;
}
BOOL plain(NSString *s, BOOL multiline) {
    if (![s isKindOfClass:NSString.class] || !s.length || ![s canBeConvertedToEncoding:NSUTF8StringEncoding]) return NO;
    if (multiline) {
        s = [s stringByReplacingOccurrencesOfString:@"\n" withString:@""];
        s = [s stringByReplacingOccurrencesOfString:@"\t" withString:@""];
    }
    return [s stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet].length &&
        [s rangeOfString:@"[\\p{Cc}\\p{Cf}\\p{Zl}\\p{Zp}]" options:NSRegularExpressionSearch].location == NSNotFound;
}
BOOL validEntry(NSDictionary *entry) {
    if (![entry isKindOfClass:NSDictionary.class] || !plain(entry[@"id"],NO) ||
        !plain(entry[@"name"],NO) || [entry[@"name"] length] > 32 ||
        ![entry[@"time"] isKindOfClass:NSNumber.class] || ![entry[@"run"] isKindOfClass:NSNumber.class]) return NO;
    return !EETerminalProblem(entry[@"command"],entry[@"directory"]);
}
BOOL validList(NSArray *list, NSUInteger limit) {
    if (![list isKindOfClass:NSArray.class] || list.count > limit) return NO;
    for (NSDictionary *entry in list) if (!validEntry(entry)) return NO;
    return YES;
}
void changed(void) {
    [NSNotificationCenter.defaultCenter postNotificationName:EETerminalChanged object:nil];
}
}

NSString *EETerminalProblem(NSString *command, NSString *directory) {
    if (![command isKindOfClass:NSString.class] || !command.length) return @"请先填写命令。";
    if ([command lengthOfBytesUsingEncoding:NSUTF8StringEncoding] > 32768) return @"命令超过 32 KiB，请缩短后重试。";
    if (!plain(command,YES)) return @"命令为空，或包含不可见的控制字符。请核对原文。";
    if (!plain(directory,NO) || ![directory hasPrefix:@"/"] || directory.length > 4096)
        return @"请重新选择完整的工作目录。";
    return nil;
}

NSString *EETerminalName(NSString *text) {
    NSString *name = [text stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    return name.length <= 32 && plain(name,NO) ? name : nil;
}

@implementation EETerminalJob {
    pid_t _pid;
    int _fd;
    NSMutableData *_bytes;
    BOOL _clipped;
    NSTimeInterval _deadline;
}
- (instancetype)initWithEntry:(NSDictionary *)entry {
    if (!(self = [super init])) return nil;
    _entry = [entry copy];
    _fd = -1;
    _bytes = [NSMutableData data];
    _status = @"尚未启动";
    return self;
}
- (BOOL)active { return _pid > 1; }
- (BOOL)observedStopForTest {
    if (!EEVaultOffline() || !self.active) return NO;
    siginfo_t info = {};
    return waitid(P_PID,_pid,&info,WSTOPPED|WNOWAIT|WNOHANG)==0 &&
        info.si_pid==_pid && info.si_code==CLD_STOPPED;
}
- (BOOL)launch {
    if (self.active || EETerminalProblem(_entry[@"command"],_entry[@"directory"])) return NO;
    int ends[2];
    if (pipe(ends) != 0) return NO;
    // Do not pass through the input method's open files, keys or environment.
    // Pass one script argument. A leading option-like token must stay script text.
    NSString *script __attribute__((objc_precise_lifetime)) = _entry[@"command"];
    if ([script hasPrefix:@"-"] || [script hasPrefix:@"+"]) script = [@"\n" stringByAppendingString:script];
    const char *argv[] = {"/bin/zsh", "-f", "-c", script.UTF8String, nullptr};
    NSString *home __attribute__((objc_precise_lifetime)) = [@"HOME=" stringByAppendingString:NSHomeDirectory()];
    const char *env[] = {home.UTF8String, "LANG=en_US.UTF-8", "TERM=dumb",
        "PATH=/usr/bin:/bin:/usr/sbin:/sbin:/opt/homebrew/bin:/usr/local/bin", nullptr};
    posix_spawn_file_actions_t files;
    posix_spawnattr_t attrs;
    sigset_t mask, defaults;
    sigemptyset(&mask);
    sigemptyset(&defaults);
    for (int signal : {SIGINT,SIGTERM,SIGPIPE,SIGCHLD,SIGHUP}) sigaddset(&defaults,signal);
    pid_t pid = 0;
    int error = posix_spawn_file_actions_init(&files);
    if (!error) {
        error = posix_spawnattr_init(&attrs);
        if (!error) {
            error = fcntl(ends[0],F_SETFL,O_NONBLOCK) < 0 ||
                posix_spawnattr_setflags(&attrs, POSIX_SPAWN_CLOEXEC_DEFAULT | POSIX_SPAWN_SETPGROUP |
                    POSIX_SPAWN_SETSIGMASK | POSIX_SPAWN_SETSIGDEF) ||
                posix_spawnattr_setsigmask(&attrs,&mask) || posix_spawnattr_setsigdefault(&attrs,&defaults) ||
                posix_spawnattr_setpgroup(&attrs,0) ||
                posix_spawn_file_actions_addchdir_np(&files,[_entry[@"directory"] fileSystemRepresentation]) ||
                posix_spawn_file_actions_adddup2(&files,ends[1],STDOUT_FILENO) ||
                posix_spawn_file_actions_adddup2(&files,ends[1],STDERR_FILENO) ||
                posix_spawn_file_actions_addopen(&files,STDIN_FILENO,"/dev/null",O_RDONLY,0) ||
                posix_spawn(&pid,argv[0],&files,&attrs,(char *const *)argv,(char *const *)env);
            posix_spawnattr_destroy(&attrs);
        }
        posix_spawn_file_actions_destroy(&files);
    }
    close(ends[1]);
    if (error || pid <= 1) { close(ends[0]); return NO; }
    _pid = pid;
    _fd = ends[0];
    _status = @"运行中";
    return YES;
}
- (BOOL)togglePause {
    if (_stopping || !signalActive(_pid,_paused ? SIGCONT : SIGSTOP)) return NO;
    _paused = !_paused;
    _status = _paused ? @"已暂停" : @"运行中";
    changed();
    return YES;
}
- (BOOL)stop {
    if (_stopping || !signalActive(_pid,SIGTERM)) return NO;
    if (_paused) signalActive(_pid,SIGCONT);
    _paused = NO;
    _stopping = YES;
    _deadline = NSProcessInfo.processInfo.systemUptime + 1;
    _status = @"正在停止";
    changed();
    return YES;
}
- (NSString *)output {
    if (!_bytes.length) return @"";
    const uint8_t *bytes = (const uint8_t *)_bytes.bytes;
    NSUInteger start = 0, end = _bytes.length;
    if (_clipped) while (start < end && (bytes[start] & 0xc0) == 0x80) ++start;
    // Ignore an incomplete trailing scalar until the next read.
    NSString *text = nil;
    for (NSUInteger n=0; n <= 3 && start+n <= end; ++n) {
        text = [[NSString alloc] initWithBytes:bytes+start length:end-start-n encoding:NSUTF8StringEncoding];
        if (text) break;
    }
    if (!text) text = @"输出包含二进制或非 UTF-8 数据。";
    return _clipped ? [@"… 仅保留末尾 64 KiB …\n" stringByAppendingString:text] : text;
}
- (BOOL)drain {
    if (_fd < 0) return NO;
    // Bound work per timer tick even if the process produces endless output.
    char chunk[16384];
    BOOL any = NO;
    for (int n=0; n<16; ++n) {
        ssize_t count = read(_fd,chunk,sizeof(chunk));
        if (count <= 0) break;
        [_bytes appendBytes:chunk length:(NSUInteger)count];
        any = YES;
    }
    if (_bytes.length > maxOutput) {
        [_bytes replaceBytesInRange:NSMakeRange(0,_bytes.length-maxOutput) withBytes:nullptr length:0];
        _clipped = YES;
    }
    return any;
}
- (void)finish:(NSString *)state {
    [self drain];
    if (_fd >= 0) close(_fd);
    _fd = -1;
    _pid = 0;
    _paused = _stopping = NO;
    _status = state;
}
- (BOOL)poll:(BOOL)shutdown {
    if (!self.active) return NO;
    BOOL output = [self drain];
    siginfo_t info = {};
    if (childState(_pid,&info) < 0) {
        if (errno != ECHILD) return output;
        [self finish:@"进程已结束"];
        return YES;
    }
    if (!exited(_pid,info)) {
        if (!shutdown && (!_stopping || NSProcessInfo.processInfo.systemUptime < _deadline)) return output;
        _stopping = YES;
        kill(-_pid,SIGKILL);
        kill(_pid,SIGKILL);
        if (!shutdown) return output;
    } else {
        kill(-_pid,SIGKILL);
    }
    int status = 0;
    pid_t child;
    do { child = waitpid(_pid,&status,0); } while (child<0 && errno==EINTR);
    NSString *state = @"进程已结束";
    if (child==_pid && WIFEXITED(status)) {
        int code = WEXITSTATUS(status);
        state = [NSString stringWithFormat:code ? @"退出码 %d" : @"已完成 · 退出码 %d",code];
    } else if (child==_pid && WIFSIGNALED(status)) {
        state = [NSString stringWithFormat:@"信号 %d 终止",WTERMSIG(status)];
    }
    [self finish:_stopping ? @"已停止" : state];
    return YES;
}
@end

@implementation EETerminalDesk {
    NSTimer *_timer;
    BOOL _unreadable;
}
+ (instancetype)shared {
    if (!sharedDesk) sharedDesk = [self new];
    return sharedDesk;
}
+ (void)shutdownShared {
    [sharedDesk shutdown];
    sharedDesk = nil;
}
- (instancetype)init {
    if (!(self = [super init])) return nil;
    NSDictionary *state = EEVaultRead(@"terminal");
    _jobs = @[];
    _unreadable = !state || (state.count && (!validList(state[@"recent"],maxRecent) ||
                                              !validList(state[@"favorites"],maxFavorites)));
    _recent = _unreadable ? @[] : (state[@"recent"] ?: @[]);
    _favorites = _unreadable ? @[] : (state[@"favorites"] ?: @[]);
    _problem = _unreadable ? @"本机记录读取失败，已暂停保存和运行。请检查资料库后重新打开输入法。" : @"";
    return self;
}
- (NSUInteger)running {
    NSUInteger count = 0;
    for (EETerminalJob *job in _jobs) if (job.active) ++count;
    return count;
}
- (EETerminalJob *)jobForEntry:(NSDictionary *)entry {
    for (EETerminalJob *job in _jobs) if ([job.entry[@"id"] isEqual:entry[@"id"]]) return job;
    return nil;
}
- (NSDictionary *)favoriteForEntry:(NSDictionary *)entry {
    for (NSDictionary *item in _favorites)
        if ([item[@"command"] isEqual:entry[@"command"]] && [item[@"directory"] isEqual:entry[@"directory"]]) return item;
    return nil;
}
- (BOOL)saveRecent:(NSArray *)recent favorites:(NSArray *)favorites {
    if (_unreadable) return NO;
    if (!EEVaultWrite(@"terminal",@{@"recent":recent,@"favorites":favorites})) {
        _problem = storeError;
        return NO;
    }
    _problem = @"";
    _recent = [recent copy];
    _favorites = [favorites copy];
    return YES;
}
- (void)tick:(NSTimer *)timer {
    NSUInteger previous = self.running;
    BOOL redraw = NO;
    for (EETerminalJob *job in _jobs) if ([job poll:NO]) redraw = YES;
    if (!self.running) {
        [_timer invalidate];
        _timer = nil;
    }
    if (redraw) [NSNotificationCenter.defaultCenter postNotificationName:EETerminalChanged
        object:previous == self.running ? self : nil];
}
- (BOOL)record:(NSString *)command directory:(NSString *)directory name:(NSString *)name confirmedRun:(BOOL)run {
    if (_unreadable) return NO;
    _problem = EETerminalProblem(command,directory) ?: @"";
    if (_problem.length) return NO;
    if (run && self.running >= maxActive) { _problem = @"最多同时运行 4 条任务，含已暂停的任务。"; return NO; }
    if (name.length && !EETerminalName(name)) { _problem = @"标题限制为 1 至 32 个字符。"; return NO; }
    NSDictionary *entry = @{@"id":NSUUID.UUID.UUIDString, @"name":EETerminalName(name) ?: @"终端任务",
        @"time":@(NSDate.date.timeIntervalSince1970), @"run":@(run),
        @"command":[command copy], @"directory":[directory copy]};
    NSMutableArray *recent = [_recent mutableCopy];
    [recent insertObject:entry atIndex:0];
    if (recent.count > maxRecent) [recent removeLastObject];
    if (![self saveRecent:recent favorites:_favorites]) return NO;
    if (run) {
        EETerminalJob *job = [[EETerminalJob alloc] initWithEntry:entry];
        if (![job launch]) {
            _problem = @"已记录本次尝试，但启动失败。请检查工作目录和访问权限。";
            changed();
            return NO;
        }
        NSMutableArray *jobs = [_jobs mutableCopy];
        [jobs insertObject:job atIndex:0];
        NSUInteger finished = 0;
        for (EETerminalJob *old in _jobs) if (!old.active && ++finished > maxRecent) [jobs removeObject:old];
        _jobs = jobs;
        if (!_timer) {
            _timer = [NSTimer timerWithTimeInterval:0.10 target:self selector:@selector(tick:) userInfo:nil repeats:YES];
            [NSRunLoop.mainRunLoop addTimer:_timer forMode:NSRunLoopCommonModes];
        }
    }
    changed();
    return YES;
}
- (BOOL)favorite:(NSDictionary *)entry name:(NSString *)name {
    if (_unreadable || !validEntry(entry)) return NO;
    NSDictionary *old = [self favoriteForEntry:entry];
    NSMutableArray *items = [_favorites mutableCopy];
    if (old) [items removeObject:old];
    if (name.length) {
        if (items.count >= maxFavorites) { _problem = @"最多收藏 50 条，请先移除不再使用的收藏。"; return NO; }
        if (!EETerminalName(name)) { _problem = @"请填写 1 至 32 个字符的收藏名。"; return NO; }
        NSMutableDictionary *item = [(old ?: entry) mutableCopy];
        item[@"name"] = EETerminalName(name);
        [items insertObject:[item copy] atIndex:0];
    }
    if (![self saveRecent:_recent favorites:items]) return NO;
    changed();
    return YES;
}
- (BOOL)removeRecent:(NSDictionary *)entry {
    NSMutableArray *items = [_recent mutableCopy];
    if (entry) [items removeObject:entry]; else [items removeAllObjects];
    if (![self saveRecent:items favorites:_favorites]) return NO;
    changed();
    return YES;
}
- (void)clearFinished {
    NSMutableArray *items = [NSMutableArray array];
    for (EETerminalJob *job in _jobs) if (job.active) [items addObject:job];
    _jobs = items;
    changed();
}
- (void)shutdown {
    [_timer invalidate];
    _timer = nil;
    for (EETerminalJob *job in _jobs) [job poll:YES];
    _jobs = @[];
}
@end

NSUInteger EETerminalRunning(void) { return sharedDesk.running; }

// Called only from --self-test, with the vault redirected to memory. The
// scripts below are fixed literals, never loaded from the saved task list.
BOOL EETestTerminal(void) {
    if (!EEVaultOffline() || !NSThread.isMainThread) return NO;
    NSDictionary *before = EEVaultRead(@"terminal");
    if (!before || before.count) return NO;
    EETerminalDesk *desk = [EETerminalDesk new];
    BOOL (^waitForExit)(EETerminalJob *) = ^BOOL(EETerminalJob *job) {
        NSTimeInterval until = NSProcessInfo.processInfo.systemUptime + 4;
        while (job.active && NSProcessInfo.processInfo.systemUptime < until) {
            [desk tick:nil];
            if (job.active) [NSThread sleepForTimeInterval:0.01];
        }
        return !job.active;
    };
    auto failed = ^BOOL(int line) {
        EETerminalJob *job = desk.jobs.firstObject;
        NSLog(@"Terminal check failed at line %d (status=%@, bytes=%lu, error=%@)",line,
              job.status,(unsigned long)[job.output lengthOfBytesUsingEncoding:NSUTF8StringEncoding],desk.problem);
        return NO;
    };
    BOOL ok = ^BOOL {
        NSString *hello = @"printf '离线\\n'; printf 'stderr' >&2; exit 7";
        if (!EETerminalProblem(@" \n",@"/") || !EETerminalProblem(@"echo \u202ereversed",@"/") ||
            !EETerminalProblem(hello,@"relative") ||
            [desk record:@" " directory:@"/" name:@"空" confirmedRun:YES]) return failed(__LINE__);
        if (![desk record:hello directory:@"/" name:@"草稿" confirmedRun:NO] || desk.jobs.count ||
            ![desk favorite:desk.recent.firstObject name:@"收藏"] ||
            ![desk favorite:desk.recent.firstObject name:@"重命名"] || desk.favorites.count != 1 ||
            ![desk removeRecent:nil] || desk.recent.count) return failed(__LINE__);
        EETerminalDesk *loaded = [EETerminalDesk new];
        NSDictionary *favorite = loaded.favorites.firstObject;
        if (![favorite[@"name"] isEqual:@"重命名"] || ![favorite[@"command"] isEqual:hello] ||
            ![desk favorite:favorite name:@""] || desk.favorites.count || loaded.running) return failed(__LINE__);
        if (![desk record:hello directory:@"/" name:@"测试" confirmedRun:YES]) return failed(__LINE__);
        EETerminalJob *job = desk.jobs.firstObject;
        if (!waitForExit(job) || ![job.output isEqual:@"离线\nstderr"] ||
            ![job.status containsString:@"退出码 7"] || [job togglePause] || [job stop]) return failed(__LINE__);
        if (![desk record:@"printf '完成'" directory:@"/" name:@"短命令" confirmedRun:YES]) return failed(__LINE__);
        job = desk.jobs.firstObject;
        if (!waitForExit(job) || ![job.output isEqual:@"完成"] || ![job.status containsString:@"已完成"]) return failed(__LINE__);
        if (![desk record:@"for i in {1..1025}; do printf '%064d' 0; done; printf tail" directory:@"/"
                    name:@"输出上限" confirmedRun:YES]) return failed(__LINE__);
        job = desk.jobs.firstObject;
        if (!waitForExit(job) || ![job.output hasSuffix:@"tail"] || ![job.output hasPrefix:@"… 仅保留"] ||
            job.output.length > maxOutput+64) return failed(__LINE__);
        NSString *heartbeat = @"for i in {1..8}; do printf '.'; /bin/sleep 1; done";
        if (![desk record:heartbeat directory:@"/" name:@"暂停测试" confirmedRun:YES]) return failed(__LINE__);
        job = desk.jobs.firstObject;
        [desk clearFinished];
        if (desk.jobs.count != 1 || desk.running != 1) return failed(__LINE__);
        auto observe = ^BOOL(BOOL (^condition)(void)) {
            NSTimeInterval deadline = NSProcessInfo.processInfo.systemUptime+3;
            while (job.active && NSProcessInfo.processInfo.systemUptime<deadline) {
                [desk tick:nil];
                if (condition()) return YES;
                [NSThread sleepForTimeInterval:0.01];
            }
            return NO;
        };
        if (!observe(^BOOL{ return job.output.length>0; })) return failed(__LINE__);
        if (![job togglePause] || !job.paused) return failed(__LINE__);
        if (!observe(^BOOL{ return [job observedStopForTest]; })) return failed(__LINE__);
        NSUInteger pausedAt = job.output.length;
        if (![job togglePause] || job.paused) return failed(__LINE__);
        if (!observe(^BOOL{ return job.output.length>pausedAt; })) return failed(__LINE__);
        if (![job stop]) return failed(__LINE__);
        if (!waitForExit(job) || ![job.status isEqual:@"已停止"]) return failed(__LINE__);
        NSString *sleep = @"/bin/sleep 8 & wait";
        for (NSUInteger i=0; i<maxActive; i++)
            if (![desk record:sleep directory:@"/" name:@"并发测试" confirmedRun:YES]) return failed(__LINE__);
        if ([desk record:sleep directory:@"/" name:@"超限" confirmedRun:YES]) return failed(__LINE__);
        [desk shutdown];
        return desk.running == 0 && !desk.jobs.count;
    }();
    [desk shutdown];
    return EEVaultWrite(@"terminal",before) && ok;
}
