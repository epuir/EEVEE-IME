// Included by EETerminalJobs.mm. One explicitly authorized job per process.
// Only the initial inherited socket carries a script. The randomly addressed
// session port never accepts a command, path, PID, model request or new job.
namespace {
BOOL validHost(NSDictionary *row) {
    if (![row isKindOfClass:NSDictionary.class] || !validEntry(row[@"entry"]) ||
        ![row[@"entry"][@"run"] isEqual:@YES]) return NO;
    for (NSString *key in @[@"ticket",@"endpoint"])
        if (![row[key] isKindOfClass:NSString.class] || ![[NSUUID alloc] initWithUUIDString:row[key]]) return NO;
    return ![row[@"ticket"] isEqual:row[@"endpoint"]];
}
NSString *channel(NSDictionary *receipt) {
    return [@"com.epuir.EEVEE.terminal.v1." stringByAppendingString:receipt[@"endpoint"]];
}
NSData *packet(NSDictionary *record) {
    return [NSJSONSerialization dataWithJSONObject:record options:0 error:nullptr];
}
NSDictionary *unpack(NSData *data,NSUInteger limit) {
    if (!data.length || data.length>limit) return nil;
    id obj=[NSJSONSerialization JSONObjectWithData:data options:0 error:nullptr];
    return [obj isKindOfClass:NSDictionary.class] ? obj : nil;
}
NSDictionary *hostRequest(NSDictionary *receipt,NSString *action,NSDictionary *arguments) {
    CFMessagePortRef remote=CFMessagePortCreateRemote(nullptr,(__bridge CFStringRef)channel(receipt));
    if (!remote) return nil;
    NSData *payload=packet(@{@"ticket":receipt[@"ticket"],@"action":action,@"arguments":arguments});
    CFDataRef data=nullptr;
    SInt32 status=CFMessagePortSendRequest(remote,1,(__bridge CFDataRef)payload,0.025,0.075,
        CFSTR("com.epuir.EEVEE.terminal.reply"),&data);
    CFRelease(remote);
    NSData *bytes=CFBridgingRelease(data);
    if (status!=kCFMessagePortSuccess) return nil;
    NSDictionary *result=unpack(bytes,1024*1024);
    if (![result[@"id"] isEqual:receipt[@"entry"][@"id"]] ||
        ![result[@"values"] isKindOfClass:NSDictionary.class]) return nil;
    for (NSString *key in @[@"status",@"error",@"output"])
        if (![result[key] isKindOfClass:NSString.class]) return nil;
    for (NSString *key in @[@"active",@"paused",@"stopping",@"succeeded",@"ok"])
        if (![result[key] isKindOfClass:NSNumber.class]) return nil;
    for (id value in [result[@"values"] allValues]) if (![value isKindOfClass:NSString.class]) return nil;
    return result;
}
BOOL startHost(NSDictionary *receipt) {
    if (!validHost(receipt) || geteuid()==0 || getuid()!=geteuid()) return NO;
    NSData *data=packet(@{@"receipt":receipt,@"test":@(EEVaultOffline())});
    int fd[2];
    if (!data.length || data.length>256*1024 || socketpair(AF_UNIX,SOCK_STREAM,0,fd)!=0) return NO;
    NSFileHandle *input=[[NSFileHandle alloc] initWithFileDescriptor:fd[1] closeOnDealloc:YES];
    int on=1;
    struct timeval timeout={2,0};
    // Do not let the child inherit the writer. EOF ends the handoff.
    BOOL ok=fcntl(fd[0],F_SETFD,FD_CLOEXEC)==0 &&
        setsockopt(fd[0],SOL_SOCKET,SO_NOSIGPIPE,&on,sizeof(on))==0 &&
        setsockopt(fd[0],SOL_SOCKET,SO_SNDTIMEO,&timeout,sizeof(timeout))==0;
    NSTask *keeper=[NSTask new];
    keeper.executableURL=NSBundle.mainBundle.executableURL;
    keeper.arguments=@[@"--terminal-host"];
    keeper.standardInput=input;
    keeper.standardOutput=keeper.standardError=NSFileHandle.fileHandleWithNullDevice;
    keeper.terminationHandler=^(__unused NSTask *finished){};
    ok=ok && [keeper launchAndReturnError:nullptr];
    [input closeFile];
    NSUInteger offset=0;
    while (ok && offset<data.length) {
        ssize_t sent=send(fd[0],(const char *)data.bytes+offset,data.length-offset,0);
        if (sent<0 && errno==EINTR) continue;
        if (sent<=0) { ok=NO; break; }
        offset+=(NSUInteger)sent;
    }
    close(fd[0]);
    return ok;
}
volatile sig_atomic_t hostClosing=0;
void closeHost(int) { hostClosing=1; }
}

@interface EETerminalKeeper : NSObject
@property(nonatomic,strong) EETerminalJob *job;
@property(nonatomic,copy) NSString *ticket;
@property(nonatomic,strong) NSStatusItem *icon;
@property(nonatomic,strong) NSMenuItem *state, *pause, *stop;
@property(nonatomic) NSTimeInterval finishedAt;
@property(nonatomic) BOOL delivered;
- (void)installMenu;
- (void)tick:(NSTimer *)timer;
@end

@implementation EETerminalKeeper
- (void)installMenu {
    _icon=[NSStatusBar.systemStatusBar statusItemWithLength:NSSquareStatusItemLength];
    _icon.button.title=@"▶";
    _icon.button.toolTip=[@"EEVEE 独立后台 · " stringByAppendingString:_job.entry[@"name"]];
    NSMenu *menu=[NSMenu new];
    menu.autoenablesItems=NO;
    [menu addItemWithTitle:_icon.button.toolTip action:nullptr keyEquivalent:@""].enabled=NO;
    _state=[menu addItemWithTitle:@"正在启动" action:nullptr keyEquivalent:@""];
    _state.enabled=NO;
    [menu addItem:NSMenuItem.separatorItem];
    _pause=[menu addItemWithTitle:@"暂停任务" action:@selector(toggle:) keyEquivalent:@""];
    _stop=[menu addItemWithTitle:@"停止任务并退出…" action:@selector(end:) keyEquivalent:@""];
    _stop.target=_pause.target=self;
    _icon.menu=menu;
}
- (void)toggle:(id)sender { [_job togglePause]; }
- (void)end:(id)sender {
    NSAlert *a=[NSAlert new];
    a.messageText=@"停止独立后台任务？";
    a.informativeText=[_job.entry[@"name"] stringByAppendingString:@" 的进程组将被终止。已经写入的文件不会撤销。"];
    [a addButtonWithTitle:@"取消"];
    [a addButtonWithTitle:@"停止并退出"];
    if ([a runModal]==NSAlertSecondButtonReturn) [_job stop];
}
- (void)tick:(NSTimer *)timer {
    [_job poll:hostClosing!=0];
    _state.title=_job.status;
    _pause.title=_job.paused ? @"继续任务" : @"暂停任务";
    _pause.enabled=_stop.enabled=_job.active && !_job.stopping;
    if (_job.active) return;
    NSTimeInterval now=NSProcessInfo.processInfo.systemUptime;
    if (!_finishedAt) _finishedAt=now;
    if (_delivered || hostClosing || now-_finishedAt>6) {
        [timer invalidate];
        [NSApp stop:nil];
        [NSApp postEvent:[NSEvent otherEventWithType:NSEventTypeApplicationDefined location:NSZeroPoint
            modifierFlags:0 timestamp:0 windowNumber:0 context:nil subtype:0 data1:0 data2:0] atStart:NO];
    }
}
@end

static CFDataRef handleHost(CFMessagePortRef,SInt32 message,CFDataRef data,void *raw) {
    @autoreleasepool {
        EETerminalKeeper *owner=(__bridge EETerminalKeeper *)raw;
        NSDictionary *request=unpack((__bridge NSData *)data,4096);
        if (message!=1 || ![owner.ticket isEqual:request[@"ticket"]]) return nullptr;
        NSDictionary *args=request[@"arguments"];
        if (![args isKindOfClass:NSDictionary.class]) return nullptr;
        EETerminalJob *job=owner.job;
        NSString *op=request[@"action"];
        BOOL ok=NO;
        if ([op isEqual:@"state"]) ok=YES;
        else if ([op isEqual:@"stop"]) ok=[job stop];
        else if ([op isEqual:@"pause"] || [op isEqual:@"resume"])
            ok=job.paused==[op isEqual:@"pause"] || [job togglePause];
        else if ([op isEqual:@"reset"]) ok=[job resetControls];
        else if ([op isEqual:@"parameter"]) {
            for (NSDictionary *spec in job.controls) if ([spec[@"name"] isEqual:args[@"name"]]) {
                ok=[job changeControl:spec value:args[@"value"]]; break;
            }
        } else return nullptr;
        if (!job.active) owner.delivered=YES;
        return (__bridge_retained CFDataRef)packet([job snapshot:ok]);
    }
}

int EERunTerminalHost(void) {
    // Ignore shell invocations, external app requests and inherited files.
    char own[PROC_PIDPATHINFO_MAXSIZE]={};
    char parent[PROC_PIDPATHINFO_MAXSIZE]={};
    struct stat info={};
    if (!getuid() || getuid()!=geteuid() || getppid()<=1 || proc_pidpath(getpid(),own,sizeof(own))<=0 ||
        proc_pidpath(getppid(),parent,sizeof(parent))<=0 || strcmp(own,parent) ||
        fstat(STDIN_FILENO,&info)!=0 || !S_ISSOCK(info.st_mode)) return 2;
    NSMutableData *input=[NSMutableData data];
    char chunk[8192];
    while (input.length<=256*1024) {
        ssize_t count=read(STDIN_FILENO,chunk,sizeof(chunk));
        if (!count) break;
        if (count<0) { if (errno==EINTR) continue; return 2; }
        [input appendBytes:chunk length:count];
    }
    NSDictionary *envelope=unpack(input,256*1024);
    NSDictionary *record=envelope[@"receipt"];
    if (!validHost(record)) return 2;
    BOOL test=[envelope[@"test"] isEqual:@YES];
    if (test) EEStartOfflineVault();
    EETerminalKeeper *owner=[EETerminalKeeper new];
    owner.ticket=record[@"ticket"];
    owner.job=[[EETerminalJob alloc] initWithEntry:record[@"entry"]];
    CFMessagePortContext context={0,(__bridge void *)owner,nullptr,nullptr,nullptr};
    Boolean reused=false;
    CFMessagePortRef port=CFMessagePortCreateLocal(nullptr,(__bridge CFStringRef)channel(record),handleHost,&context,&reused);
    if (!port || reused) { if (port) CFRelease(port); return 3; }
    CFRunLoopSourceRef source=CFMessagePortCreateRunLoopSource(nullptr,port,0);
    if (!source) { CFRelease(port); return 3; }
    CFRunLoopAddSource(CFRunLoopGetMain(),source,kCFRunLoopCommonModes);
    signal(SIGTERM,closeHost);
    signal(SIGINT,closeHost);
    signal(SIGHUP,SIG_IGN);
    if (!test) {
        [NSApp setActivationPolicy:NSApplicationActivationPolicyAccessory];
        [owner installMenu];
    }
    BOOL launched=(test || owner.icon.button!=nil) && [owner.job launch];
    if (launched) {
        id quitting=[NSNotificationCenter.defaultCenter addObserverForName:NSApplicationWillTerminateNotification
            object:nil queue:nil usingBlock:^(__unused NSNotification *note){ [owner.job poll:YES]; }];
        NSTimer *timer=[NSTimer timerWithTimeInterval:0.08 target:owner selector:@selector(tick:) userInfo:nil repeats:YES];
        [NSRunLoop.mainRunLoop addTimer:timer forMode:NSRunLoopCommonModes];
        [NSApp run];
        [timer invalidate];
        [NSNotificationCenter.defaultCenter removeObserver:quitting];
        [owner.job poll:YES];
    }
    if (owner.icon) [NSStatusBar.systemStatusBar removeStatusItem:owner.icon];
    CFRunLoopRemoveSource(CFRunLoopGetMain(),source,kCFRunLoopCommonModes);
    CFMessagePortInvalidate(port);
    CFRelease(source);
    CFRelease(port);
    return launched ? 0 : 4;
}
