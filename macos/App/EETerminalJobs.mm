#import "EETerminalJobs.h"
#import "EECommandLimits.h"
#import <CoreFoundation/CoreFoundation.h>
#import "EETerminal.h"
#import "EEVault.h"
#import "EELogin.h"
#import "EEEffects.h"
#include <sys/stat.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <string.h>
#include <libproc.h>
#include <errno.h>
#include <fcntl.h>
#include <initializer_list>
#include <signal.h>
#include <spawn.h>
#include <sys/wait.h>
#include <unistd.h>

NSString *const EETerminalChanged = @"EEVEE.Terminal.Changed";
NSString *const EETerminalControlGuide =
    @"若生成需要实时调节的持续效果，除非用户要求独立设置窗口，在脚本中用至多十六行注释声明参数。"
    @"示例为 # EEVEE_PARAM speed number 1 100 20 或 # EEVEE_PARAM hue color #3399FF 或 "
    @"# EEVEE_PARAM glow switch 1 或 # EEVEE_PARAM mode choice day night。"
    @"参数名和模式使用英文字母开头的短标识，整数依次为最小、最大、初值，模式首项为默认值。"
    @"自行设好初值，在循环中用 if read -r -t 0.01 -u 3 update; then ...; fi 接收每次一行的 name=value。"
    @"只对已知参数分支赋值，禁止 eval 或执行输入。用户未要求调节且非持续效果时无需此功能。";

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
NSUInteger loginCount(NSArray *favorites) {
    NSUInteger count = 0;
    for (NSDictionary *item in favorites) if (item[@"login"]) ++count;
    return count;
}
// Keep the exact command and directory authorized at confirmation. A renamed
// favorite remains valid, a different command or replaced directory does not.
NSDictionary *loginBinding(NSDictionary *item) {
    if (!validEntry(item)) return nil;
    struct stat directory = {};
    const char *path = [item[@"directory"] fileSystemRepresentation];
    if (!path || stat(path,&directory)!=0 || !S_ISDIR(directory.st_mode)) return nil;
    NSURL *url = [NSURL fileURLWithPath:item[@"directory"] isDirectory:YES].URLByResolvingSymlinksInPath;
    NSString *volume = nil;
    [url getResourceValue:&volume forKey:NSURLVolumeUUIDStringKey error:nullptr];
    return @{@"id":item[@"id"],@"directory":item[@"directory"],@"command":item[@"command"],
             @"volume":volume ?: @(directory.st_dev).stringValue,
             @"inode":[NSString stringWithFormat:@"%llu",(unsigned long long)directory.st_ino]};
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

namespace {
BOOL shape(NSString *text,NSString *pattern) {
    return [text isKindOfClass:NSString.class] && text.length && text.length<=24 &&
        NSEqualRanges([text rangeOfString:pattern options:NSRegularExpressionSearch],NSMakeRange(0,text.length));
}
BOOL number(NSString *text) { return shape(text,@"-?(0|[1-9][0-9]{0,5})"); }
BOOL identifier(NSString *text) { return shape(text,@"[A-Za-z][A-Za-z0-9_]*"); }
BOOL accepts(NSDictionary *spec,NSString *value) {
    NSString *type=spec[@"type"];
    if (![value isKindOfClass:NSString.class]) return NO;
    if ([type isEqual:@"switch"]) return [value isEqual:@"0"] || [value isEqual:@"1"];
    if ([type isEqual:@"color"]) return shape(value,@"#[a-fA-F0-9]{6}");
    if ([type isEqual:@"choice"]) return [spec[@"choices"] containsObject:value];
    return [type isEqual:@"number"] && number(value) && value.integerValue>=[spec[@"min"] integerValue] &&
        value.integerValue<=[spec[@"max"] integerValue];
}
}

NSArray<NSDictionary *> *EETerminalControls(NSString *script) {
    if (![script containsString:@"# EEVEE_PARAM"]) return @[];
    NSMutableArray *controls=[NSMutableArray array];
    NSMutableSet *names=[NSMutableSet set];
    for (NSString *line in [script componentsSeparatedByString:@"\n"]) {
        NSString *trimmed=[line stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
        if (![trimmed hasPrefix:@"# EEVEE_PARAM "]) continue;
        if (controls.count>=16 || trimmed.length>384) return nil;
        NSArray<NSString *> *parts=[[trimmed substringFromIndex:14] componentsSeparatedByString:@" "];
        if (parts.count<3 || !identifier(parts[0]) || [names containsObject:parts[0]]) return nil;
        [names addObject:parts[0]];
        NSMutableDictionary *spec=[@{@"name":parts[0],@"type":parts[1],@"initial":parts[2]} mutableCopy];
        if ([parts[1] isEqual:@"number"]) {
            if (parts.count!=5 || !number(parts[2]) || !number(parts[3]) || parts[2].integerValue>=parts[3].integerValue)
                return nil;
            spec[@"min"]=parts[2];
            spec[@"max"]=parts[3];
            spec[@"initial"]=parts[4];
        } else if ([parts[1] isEqual:@"choice"]) {
            if (parts.count<4 || parts.count>14) return nil;
            NSArray *choices=[parts subarrayWithRange:NSMakeRange(2,parts.count-2)];
            if ([NSSet setWithArray:choices].count!=choices.count) return nil;
            for (NSString *item in choices) if (!identifier(item)) return nil;
            spec[@"choices"]=choices;
        } else if (parts.count!=3) return nil;
        if (!accepts(spec,spec[@"initial"])) return nil;
        [controls addObject:spec.copy];
    }
    return controls.copy;
}

namespace {
NSDictionary *hostRequest(NSDictionary *receipt,NSString *action,NSDictionary *arguments);
BOOL startHost(NSDictionary *receipt);
BOOL validHost(NSDictionary *record);
}
@interface EETerminalJob ()
@property(nonatomic,copy) NSDictionary *receipt;
@end

@implementation EETerminalJob {
    pid_t _pid;
    int _fd, _errorFD, _controlFD;
    NSMutableDictionary *_current;
    NSMutableData *_bytes, *_errorBytes;
    BOOL _clipped, _errorClipped;
    NSTimeInterval _deadline;
    BOOL _remoteActive, _remoteControlsChanged;
    NSTimeInterval _lastContact;
    NSString *_remoteOutput, *_remoteError;
}
- (instancetype)initWithEntry:(NSDictionary *)entry {
    if (!(self = [super init])) return nil;
    _entry = [entry copy];
    _fd = _errorFD = _controlFD = -1;
    _controls=EETerminalControls(_entry[@"command"]);
    _current=[NSMutableDictionary dictionary];
    _bytes = [NSMutableData data];
    _errorBytes = [NSMutableData data];
    _status = @"尚未启动";
    return self;
}
- (BOOL)active { return _receipt ? _remoteActive : _pid>1; }
- (void)attach:(NSDictionary *)receipt {
    self.receipt=receipt;
    _remoteActive=YES;
    _lastContact=NSProcessInfo.processInfo.systemUptime;
    _status=@"正在连接独立后台";
}
- (BOOL)sync:(NSString *)action arguments:(NSDictionary *)arguments {
    NSDictionary *reply=hostRequest(_receipt,action,arguments);
    if (!reply) {
        if (![action isEqual:@"state"]) return NO;
        if (NSProcessInfo.processInfo.systemUptime-_lastContact>=10) {
            _remoteActive=NO;
            _status=@"独立后台未连接，请检查菜单栏中的任务";
            return YES;
        }
        return NO;
    }
    _lastContact=NSProcessInfo.processInfo.systemUptime;
    NSString *status=[@"独立后台 · " stringByAppendingString:reply[@"status"]];
    _remoteControlsChanged=_paused!=[reply[@"paused"] boolValue] || _stopping!=[reply[@"stopping"] boolValue] ||
        ![_current isEqual:reply[@"values"]];
    BOOL redraw=![_remoteOutput isEqual:reply[@"output"]] || ![_current isEqual:reply[@"values"]] ||
        ![_status isEqual:status] || _remoteActive!=[reply[@"active"] boolValue];
    _remoteOutput=reply[@"output"];
    _remoteError=reply[@"error"];
    _current=[reply[@"values"] mutableCopy];
    _remoteActive=[reply[@"active"] boolValue];
    _paused=[reply[@"paused"] boolValue];
    _stopping=[reply[@"stopping"] boolValue];
    _succeeded=[reply[@"succeeded"] boolValue];
    _status=status;
    if ([action isEqual:@"state"]) return redraw;
    changed();
    return [reply[@"ok"] boolValue];
}
- (BOOL)remoteControlsChanged { return _remoteControlsChanged; }
- (NSDictionary *)snapshot:(BOOL)ok {
    return @{@"id":_entry[@"id"],@"active":@(self.active),@"paused":@(_paused),@"stopping":@(_stopping),
        @"succeeded":@(_succeeded),@"output":self.output,@"error":self.errorOutput,@"values":_current.copy,
        @"status":_status,@"ok":@(ok)};
}
- (BOOL)observedStopForTest {
    if (!EEVaultOffline() || !self.active || _receipt) return NO;
    siginfo_t info = {};
    return waitid(P_PID,_pid,&info,WSTOPPED|WNOWAIT|WNOHANG)==0 &&
        info.si_pid==_pid && info.si_code==CLD_STOPPED;
}
- (NSString *)valueForControl:(NSDictionary *)item { return _current[item[@"name"]] ?: item[@"initial"]; }
- (BOOL)sendControlLines:(NSString *)text {
    if (!self.active || _controlFD<0 || _stopping || _paused || !text.length) return NO;
    NSData *line=[text dataUsingEncoding:NSUTF8StringEncoding];
    ssize_t sent=send(_controlFD,line.bytes,line.length,MSG_DONTWAIT);
    if (sent!=(ssize_t)line.length) {
        if (sent>=0) { close(_controlFD); _controlFD=-1; }
        return NO;
    }
    return YES;
}
- (BOOL)changeControl:(NSDictionary *)item value:(NSString *)value {
    if ([_controls indexOfObjectIdenticalTo:item]==NSNotFound || !accepts(item,value)) return NO;
    if (_receipt) return [self sync:@"parameter" arguments:@{@"name":item[@"name"],@"value":value}];
    if (![self sendControlLines:[NSString stringWithFormat:@"%@=%@\n",item[@"name"],value]]) return NO;
    _current[item[@"name"]]=value.copy;
    changed();
    return YES;
}
- (BOOL)resetControls {
    if (_receipt) return [self sync:@"reset" arguments:@{}];
    NSMutableString *updates=[NSMutableString string];
    for (NSDictionary *spec in _controls) [updates appendFormat:@"%@=%@\n",spec[@"name"],spec[@"initial"]];
    if (![self sendControlLines:updates]) return NO;
    [_current removeAllObjects];
    changed();
    return YES;
}
- (BOOL)launch {
    if (_receipt || self.active || EETerminalProblem(_entry[@"command"],_entry[@"directory"]) ||
        [_entry[@"command"] length]>EECommandLimit()) return NO;
    int ends[2], errors[2], controls[2]={-1,-1};
    if (pipe(ends) != 0) return NO;
    if (pipe(errors) != 0) { close(ends[0]); close(ends[1]); return NO; }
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
    // Only opted-in scripts receive the private, one-way parameter channel.
    // Parent writes are nonblocking. No files, eval or shared input stream.
    int on=1;
    int error=0;
    if (_controls.count) error=socketpair(AF_UNIX,SOCK_STREAM,0,controls)!=0 ||
        setsockopt(controls[0],SOL_SOCKET,SO_NOSIGPIPE,&on,sizeof(on))!=0 ||
        ::shutdown(controls[0],SHUT_RD)!=0 || ::shutdown(controls[1],SHUT_WR)!=0;
    if (!error) error=posix_spawn_file_actions_init(&files);
    if (!error) {
        error = posix_spawnattr_init(&attrs);
        if (!error) {
            error = fcntl(ends[0],F_SETFL,O_NONBLOCK) < 0 ||
                fcntl(errors[0],F_SETFL,O_NONBLOCK) < 0 ||
                posix_spawnattr_setflags(&attrs, POSIX_SPAWN_CLOEXEC_DEFAULT | POSIX_SPAWN_SETPGROUP |
                    POSIX_SPAWN_SETSIGMASK | POSIX_SPAWN_SETSIGDEF) ||
                posix_spawnattr_setsigmask(&attrs,&mask) || posix_spawnattr_setsigdefault(&attrs,&defaults) ||
                posix_spawnattr_setpgroup(&attrs,0) ||
                posix_spawn_file_actions_addchdir_np(&files,[_entry[@"directory"] fileSystemRepresentation]) ||
                posix_spawn_file_actions_adddup2(&files,ends[1],STDOUT_FILENO) ||
                posix_spawn_file_actions_adddup2(&files,errors[1],STDERR_FILENO) ||
                (controls[1]>=0 && posix_spawn_file_actions_adddup2(&files,controls[1],3)) ||
                posix_spawn_file_actions_addopen(&files,STDIN_FILENO,"/dev/null",O_RDONLY,0) ||
                posix_spawn(&pid,argv[0],&files,&attrs,(char *const *)argv,(char *const *)env);
            posix_spawnattr_destroy(&attrs);
        }
        posix_spawn_file_actions_destroy(&files);
    }
    close(ends[1]);
    close(errors[1]);
    if (controls[1]>=0) close(controls[1]);
    if (error || pid <= 1) {
        close(ends[0]); close(errors[0]);
        if (controls[0]>=0) close(controls[0]);
        return NO;
    }
    _controlFD=controls[0];
    _pid = pid;
    _fd = ends[0];
    _errorFD = errors[0];
    _status = @"运行中";
    return YES;
}
- (BOOL)togglePause {
    if (_receipt) return [self sync:_paused ? @"resume" : @"pause" arguments:@{}];
    if (_stopping || !signalActive(_pid,_paused ? SIGCONT : SIGSTOP)) return NO;
    _paused = !_paused;
    _status = _paused ? @"已暂停" : @"运行中";
    changed();
    return YES;
}
- (BOOL)stop {
    if (_receipt) return [self sync:@"stop" arguments:@{}];
    if (_stopping || !signalActive(_pid,SIGTERM)) return NO;
    if (_paused) signalActive(_pid,SIGCONT);
    _paused = NO;
    _stopping = YES;
    _deadline = NSProcessInfo.processInfo.systemUptime + 1;
    _status = @"正在停止";
    changed();
    return YES;
}
- (NSString *)text:(NSData *)data clipped:(BOOL)clipped {
    if (!data.length) return @"";
    const uint8_t *bytes = (const uint8_t *)data.bytes;
    NSUInteger start = 0, end = data.length;
    if (clipped) while (start < end && (bytes[start] & 0xc0) == 0x80) ++start;
    // Ignore an incomplete trailing scalar until the next read.
    NSString *text = nil;
    for (NSUInteger n=0; n <= 3 && start+n <= end; ++n) {
        text = [[NSString alloc] initWithBytes:bytes+start length:end-start-n encoding:NSUTF8StringEncoding];
        if (text) break;
    }
    if (!text) text = @"输出包含二进制或非 UTF-8 数据。";
    return clipped ? [@"… 仅保留末尾 64 KiB …\n" stringByAppendingString:text] : text;
}
- (NSString *)output { return _remoteOutput ?: [self text:_bytes clipped:_clipped]; }
- (NSString *)errorOutput { return _remoteError ?: [self text:_errorBytes clipped:_errorClipped]; }
- (BOOL)drain:(int)fd {
    if (fd < 0) return NO;
    // Bound work per timer tick even if the process produces endless output.
    char chunk[16384];
    BOOL any = NO;
    for (int n=0; n<16; ++n) {
        ssize_t count = read(fd,chunk,sizeof(chunk));
        if (count <= 0) break;
        [_bytes appendBytes:chunk length:(NSUInteger)count];
        // The task center keeps its combined log. Only stderr is eligible for
        // the desktop repair form, so never infer errors from the combined log.
        if (fd==_errorFD) [_errorBytes appendBytes:chunk length:(NSUInteger)count];
        any = YES;
    }
    if (_bytes.length > maxOutput) {
        [_bytes replaceBytesInRange:NSMakeRange(0,_bytes.length-maxOutput) withBytes:nullptr length:0];
        _clipped = YES;
    }
    if (_errorBytes.length > maxOutput) {
        [_errorBytes replaceBytesInRange:NSMakeRange(0,_errorBytes.length-maxOutput) withBytes:nullptr length:0];
        _errorClipped = YES;
    }
    return any;
}
- (BOOL)drain {
    BOOL regular=[self drain:_fd];
    return [self drain:_errorFD] || regular;
}
- (void)finish:(NSString *)state {
    [self drain];
    if (_fd >= 0) close(_fd);
    if (_errorFD >= 0) close(_errorFD);
    if (_controlFD>=0) close(_controlFD);
    _fd = _errorFD = _controlFD = -1;
    _pid = 0;
    _paused = _stopping = NO;
    _status = state;
}
- (BOOL)poll:(BOOL)shutdown {
    if (!self.active) return NO;
    if (_receipt) return !shutdown && [self sync:@"state" arguments:@{}];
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
        _succeeded = !_stopping && code==0;
        state = [NSString stringWithFormat:code ? @"退出码 %d" : @"已完成 · 退出码 %d",code];
    } else if (child==_pid && WIFSIGNALED(status)) {
        state = [NSString stringWithFormat:@"信号 %d 终止",WTERMSIG(status)];
    }
    [self finish:_stopping ? @"已停止" : state];
    return YES;
}
@end

#include "EETerminalHost.inc"

@implementation EETerminalDesk {
    NSTimer *_timer;
    BOOL _unreadable, _ownsLogin;
    NSArray<NSDictionary *> *_effectGrants;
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
    NSArray *grants = state[@"effectLogins"] ?: @[];
    if (![grants isKindOfClass:NSArray.class] || grants.count>6) _unreadable = YES;
    if (!_unreadable) for (NSDictionary *grant in grants) {
        if (![grant isKindOfClass:NSDictionary.class] || ![grant[@"preset"] isKindOfClass:NSDictionary.class] ||
            ![grant[@"lastSession"] isKindOfClass:NSString.class] || ![grant[@"lastSession"] length]) _unreadable = YES;
    }
    _effectGrants = _unreadable ? @[] : grants;
    _recent = _unreadable ? @[] : (state[@"recent"] ?: @[]);
    _favorites = _unreadable ? @[] : (state[@"favorites"] ?: @[]);
    _ownsLogin = !_unreadable && [state[@"loginOwner"] isEqual:@YES];
    _problem = _unreadable ? @"本机记录读取失败，已暂停保存和运行。请检查资料库后重新打开输入法。" : @"";
    NSArray *records=EEVaultRead(@"terminal-hosts")[@"active"];
    if (!_unreadable && [records isKindOfClass:NSArray.class] && records.count<=maxActive) {
        NSMutableArray *restored=[NSMutableArray array];
        for (NSDictionary *receipt in records) {
            if (!validHost(receipt)) continue;
            EETerminalJob *job=[[EETerminalJob alloc] initWithEntry:receipt[@"entry"]];
            [job attach:receipt];
            [job poll:NO];
            [restored addObject:job];
        }
        _jobs=restored.copy;
        if (self.running) [self watch];
    }
    return self;
}
- (void)watch {
    if (_timer) return;
    _timer=[NSTimer timerWithTimeInterval:0.10 target:self selector:@selector(tick:) userInfo:nil repeats:YES];
    [NSRunLoop.mainRunLoop addTimer:_timer forMode:NSRunLoopCommonModes];
}
- (BOOL)storeHostsAdding:(NSDictionary *)receipt {
    NSMutableArray *active=[NSMutableArray array];
    NSArray *records=EEVaultRead(@"terminal-hosts")[@"active"];
    if (records && (![records isKindOfClass:NSArray.class] || records.count>maxActive)) return NO;
    for (NSDictionary *record in records) {
        if (!validHost(record)) return NO;
        if (![self jobForEntry:record[@"entry"]]) [active addObject:record];
    }
    for (EETerminalJob *job in _jobs) if (job.active && job.receipt) [active addObject:job.receipt];
    if (receipt) [active addObject:receipt];
    if (active.count>maxActive) return NO;
    return EEVaultWrite(@"terminal-hosts",@{@"active":active});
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
    BOOL removeService = _ownsLogin && !loginCount(favorites) && !_effectGrants.count;
    if (!EEVaultWrite(@"terminal",@{@"recent":recent,@"favorites":favorites,@"loginOwner":@(_ownsLogin && !removeService),
                                  @"effectLogins":_effectGrants})) {
        _problem = storeError;
        return NO;
    }
    _problem = @"";
    _recent = [recent copy];
    _favorites = [favorites copy];
    if (removeService) {
        _ownsLogin = NO;
        if (!EELoginUnregister()) _problem = @"任务自启已关闭，请在系统设置中核对 EEVEE 登录项。";
    }
    return YES;
}
- (BOOL)setLogin:(BOOL)enabled forFavorite:(NSDictionary *)entry {
    if (_unreadable) return NO;
    NSDictionary *current = [self favoriteForEntry:entry];
    if (!current || ![current isEqual:entry]) { _problem = @"收藏已变化，请重新选择。"; return NO; }
    NSMutableDictionary *copy = current.mutableCopy;
    BOOL created = NO;
    if (enabled) {
        if (!current[@"login"] && loginCount(_favorites)>=maxActive) {
            _problem = @"最多同时启用 4 条登录任务。"; return NO;
        }
        NSString *session = EELoginSession();
        NSDictionary *binding = loginBinding(current);
        if (!session.length || !binding) { _problem = @"无法确认工作目录或当前登录会话，未开启自启。"; return NO; }
        copy[@"login"] = @{@"binding":binding,@"lastSession":session};
        NSString *error = nil;
        if (!EELoginRegister(&created,&error)) { _problem = error; return NO; }
    } else {
        [copy removeObjectForKey:@"login"];
    }
    NSMutableArray *favorites = _favorites.mutableCopy;
    favorites[[_favorites indexOfObject:current]] = copy.copy;
    BOOL previous = _ownsLogin;
    _ownsLogin = previous || created;
    if (![self saveRecent:_recent favorites:favorites]) {
        _ownsLogin = previous;
        if (created) EELoginUnregister();
        return NO;
    }
    changed();
    return YES;
}
- (BOOL)loginForEffect:(NSDictionary *)preset {
    for (NSDictionary *grant in _effectGrants) if ([grant[@"preset"] isEqual:preset]) return YES;
    return NO;
}
- (BOOL)setLogin:(BOOL)enabled forEffect:(NSDictionary *)preset {
    if (_unreadable) return NO;
    if (![preset isKindOfClass:NSDictionary.class]) { _problem = @"找不到特效参数。"; return NO; }
    NSMutableArray *grants = _effectGrants.mutableCopy;
    for (NSDictionary *grant in _effectGrants) if ([grant[@"preset"] isEqual:preset]) [grants removeObject:grant];
    BOOL created = NO;
    if (enabled) {
        NSArray *presets = EEVaultRead(@"effects")[@"presets"];
        if (![presets isKindOfClass:NSArray.class] || ![presets containsObject:preset]) {
            _problem = @"收藏已变化，请重新选择特效。"; return NO;
        }
        if (grants.count>=6) { _problem = @"最多同时启用 6 个登录特效。"; return NO; }
        NSString *session = EELoginSession();
        if (!session.length) { _problem = @"无法确认当前登录会话，未开启自启。"; return NO; }
        NSString *error = nil;
        if (!EELoginRegister(&created,&error)) { _problem = error; return NO; }
        [grants addObject:@{@"preset":preset.copy,@"lastSession":session}];
    }
    BOOL previous = _ownsLogin;
    NSArray *old = _effectGrants;
    _effectGrants = grants.copy;
    _ownsLogin = previous || created;
    if (![self saveRecent:_recent favorites:_favorites]) {
        _effectGrants = old;
        _ownsLogin = previous;
        if (created) EELoginUnregister();
        return NO;
    }
    changed();
    return YES;
}
- (NSUInteger)startLoginFavorites:(NSString *)session {
    if (_unreadable || !session.length || !EELoginEnabled() || loginCount(_favorites)>maxActive) return 0;
    NSMutableArray *favorites = _favorites.mutableCopy;
    NSMutableArray *ready = [NSMutableArray array];
    NSUInteger skipped = 0;
    for (NSUInteger i=0;i<_favorites.count;++i) {
        NSDictionary *entry = _favorites[i], *grant = entry[@"login"];
        if (!grant) continue;
        if (![grant isKindOfClass:NSDictionary.class] ||
            ![grant[@"lastSession"] isKindOfClass:NSString.class] || ![grant[@"lastSession"] length] ||
            ![loginBinding(entry) isEqual:grant[@"binding"]]) { ++skipped; continue; }
        if ([session isEqual:grant[@"lastSession"]]) continue;
        NSMutableDictionary *item = entry.mutableCopy;
        item[@"login"] = @{@"binding":grant[@"binding"],@"lastSession":session};
        favorites[i] = item.copy;
        [ready addObject:entry];
    }
    NSMutableArray *effects = [NSMutableArray array], *grants = _effectGrants.mutableCopy;
    for (NSUInteger i=0;i<_effectGrants.count;++i) {
        NSDictionary *grant = _effectGrants[i];
        if ([session isEqual:grant[@"lastSession"]]) continue;
        [effects addObject:grant[@"preset"]];
        grants[i] = @{@"preset":grant[@"preset"],@"lastSession":session};
    }
    // Persist the session before spawning so reopening the IME cannot repeat a run.
    NSArray *old = _effectGrants;
    _effectGrants = grants.copy;
    if ((ready.count || effects.count) && ![self saveRecent:_recent favorites:favorites]) {
        _effectGrants = old; return 0;
    }
    NSUInteger started = 0;
    for (NSDictionary *entry in ready) {
        if (EELoginEnabled() && [loginBinding(entry) isEqual:entry[@"login"][@"binding"]] &&
            [self record:entry[@"command"] directory:entry[@"directory"] name:entry[@"name"] confirmedRun:YES]) ++started;
        else ++skipped;
    }
    for (NSDictionary *preset in effects) {
        if (EELoginEnabled() && EEStartFavoriteEffect(preset)) ++started;
        else ++skipped;
    }
    if (skipped) {
        _problem = [NSString stringWithFormat:@"跳过 %lu 条登录任务，请检查收藏、目录和系统权限。",(unsigned long)skipped];
        changed();
    }
    return started;
}
- (void)tick:(NSTimer *)timer {
    NSUInteger previous = self.running;
    BOOL redraw = NO;
    BOOL refreshHosts=NO, refreshControls=NO;
    for (EETerminalJob *job in _jobs) if ([job poll:NO]) {
        redraw=YES;
        if (job.receipt && !job.active) refreshHosts=YES;
        if (job.remoteControlsChanged) refreshControls=YES;
    }
    if (refreshHosts) [self storeHostsAdding:nil];
    if (!self.running) {
        [_timer invalidate];
        _timer = nil;
    }
    if (redraw) [NSNotificationCenter.defaultCenter postNotificationName:EETerminalChanged
        object:previous == self.running && !refreshControls ? self : nil];
}
- (BOOL)record:(NSString *)command directory:(NSString *)directory name:(NSString *)name confirmedRun:(BOOL)run {
    return [self record:command directory:directory name:name confirmedRun:run launched:nullptr];
}
- (BOOL)record:(NSString *)command directory:(NSString *)directory name:(NSString *)name confirmedRun:(BOOL)run
       launched:(EETerminalJob **)launched {
    return [self record:command directory:directory name:name confirmedRun:run independent:NO launched:launched];
}
- (BOOL)record:(NSString *)command directory:(NSString *)directory name:(NSString *)name confirmedRun:(BOOL)run
     independent:(BOOL)independent launched:(EETerminalJob **)launched {
    if (launched) *launched=nil;
    if (_unreadable) return NO;
    _problem = EETerminalProblem(command,directory) ?: @"";
    if (_problem.length) return NO;
    if (command.length>EECommandLimit()) { _problem=@"命令超过自定义长度上限，请缩短后重试。"; return NO; }
    if (!EETerminalControls(command)) { _problem=@"实时参数格式错误。"; return NO; }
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
        if (independent) {
            NSDictionary *receipt=@{@"entry":entry,@"endpoint":NSUUID.UUID.UUIDString,@"ticket":NSUUID.UUID.UUIDString};
            BOOL stored=[self storeHostsAdding:receipt];
            if (!stored || !startHost(receipt)) {
                if (stored) {
                    NSMutableArray *left=[EEVaultRead(@"terminal-hosts")[@"active"] mutableCopy];
                    [left removeObject:receipt];
                    if (left) EEVaultWrite(@"terminal-hosts",@{@"active":left});
                }
                _problem=@"无法启动独立后台，请核对菜单栏和系统权限。";
                changed();
                return NO;
            }
            [job attach:receipt];
        } else if (![job launch]) {
            _problem = @"已记录本次尝试，但启动失败。请检查工作目录和访问权限。";
            changed();
            return NO;
        }
        NSMutableArray *jobs = [_jobs mutableCopy];
        [jobs insertObject:job atIndex:0];
        NSUInteger finished = 0;
        for (EETerminalJob *old in _jobs) if (!old.active && ++finished > maxRecent) [jobs removeObject:old];
        _jobs = jobs;
        if (launched) *launched=job;
        [self watch];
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

static BOOL testIndependentHost(void) {
    if (!EEVaultOffline() || EEVaultRead(@"terminal-hosts").count) return NO;
    EETerminalDesk *original=[EETerminalDesk new], *restored=nil;
    NSString *command=@"# EEVEE_PARAM level number 1 8 3\nprintf ready; read -r -u 3 -t 12 event && printf '%s' \"$event\"; /bin/sleep 5";
    EETerminalJob *job=nil;
    if (![original record:command directory:@"/" name:@"离线后台" confirmedRun:YES independent:YES launched:&job])
        return NO;
    auto wait=^BOOL(EETerminalJob *proxy,NSString *text) {
        NSTimeInterval until=NSProcessInfo.processInfo.systemUptime+8;
        while (proxy.active && NSProcessInfo.processInfo.systemUptime<until) {
            [proxy poll:NO];
            if (text && [proxy.output containsString:text]) return YES;
            [NSThread sleepForTimeInterval:0.04];
        }
        return !text && !proxy.active && [proxy.status containsString:@"已停止"];
    };
    BOOL started=wait(job,@"ready");
    NSMutableDictionary *invalid=job.receipt.mutableCopy;
    invalid[@"ticket"]=NSUUID.UUID.UUIDString;
    BOOL secure=started && !hostRequest(invalid,@"stop",@{}) && !hostRequest(job.receipt,@"launch",@{});
    NSDictionary *identity=job.entry;
    [original shutdown];
    restored=[EETerminalDesk new];
    EETerminalJob *same=[restored jobForEntry:identity];
    BOOL ok=secure && same.active && same!=job && [same togglePause] && same.paused &&
        [same togglePause] && !same.paused && [same changeControl:same.controls.firstObject value:@"6"] &&
        wait(same,@"level=6");
    BOOL stopped=[same stop] && wait(same,nil);
    if (!ok || !stopped) NSLog(@"Independent terminal check failed (start %d, auth %d, reconnect %d, stop %d, status %@)",
        started,secure,ok,stopped,same.status);
    [restored shutdown];
    return EEVaultWrite(@"terminal-hosts",@{}) && ok && stopped;
}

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
        EETerminalJob *job=nil;
        if (![desk record:hello directory:@"/" name:@"测试" confirmedRun:YES launched:&job] ||
            !job || job!=desk.jobs.firstObject) return failed(__LINE__);
        if (!waitForExit(job) || ![job.output containsString:@"离线"] || ![job.output containsString:@"stderr"] ||
            ![job.errorOutput isEqual:@"stderr"] || job.succeeded ||
            ![job.status containsString:@"退出码 7"] || [job togglePause] || [job stop]) return failed(__LINE__);
        if (![desk record:@"printf '完成'" directory:@"/" name:@"短命令" confirmedRun:YES]) return failed(__LINE__);
        job = desk.jobs.firstObject;
        if (!waitForExit(job) || !job.succeeded || job.errorOutput.length || ![job.output isEqual:@"完成"] ||
            ![job.status containsString:@"已完成"]) return failed(__LINE__);
        NSString *tune=@"# EEVEE_PARAM speed number 1 20 5\n# EEVEE_PARAM theme choice light dark\n"
            @"# EEVEE_PARAM hue color #112233\n# EEVEE_PARAM glow switch 1\n"
            @"read -r -t 3 -u 3 update && printf '%s' \"$update\"";
        if (EETerminalControls(@"# EEVEE_PARAM limit number 2 1 1") ||
            EETerminalControls(@"# EEVEE_PARAM item choice a b;pwd") ||
            EETerminalControls(@"# EEVEE_PARAM glow switch 1\n# EEVEE_PARAM glow switch 0") ||
            EETerminalControls(@"# EEVEE_PARAM hue color red") ||
            ![desk record:tune directory:@"/" name:@"调节" confirmedRun:YES launched:&job] ||
            job.controls.count!=4 || [job changeControl:job.controls[1] value:@"bad"] ||
            [job changeControl:job.controls[0] value:@"21"] || [job changeControl:job.controls[0] value:@"3\n"] ||
            ![job changeControl:job.controls[0] value:@"11"] || !waitForExit(job) ||
            !job.succeeded || ![job.output isEqual:@"speed=11"] || [job changeControl:job.controls[0] value:@"8"])
            return failed(__LINE__);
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
        return desk.running == 0 && !desk.jobs.count && testIndependentHost();
    }();
    [desk shutdown];
    return EEVaultWrite(@"terminal",before) && ok;
}
