// Main-thread FIFO. Only an admitted request may start its model timeout.
// Keep a slot through all stages of a team run, never through script execution.
@interface EEDesktopGeneration : NSObject
@property(nonatomic,copy) dispatch_block_t start;
@property(nonatomic,copy) void (^waiting)(NSUInteger);
@property(nonatomic) BOOL admitted;
@end
@implementation EEDesktopGeneration
@end

@interface EEDesktopQueue : NSObject
- (void)enqueue:(EEDesktopGeneration *)job;
- (void)releaseSlot:(EEDesktopGeneration *)job;
- (void)invalidate;
+ (BOOL)test;
@end
@implementation EEDesktopQueue {
    NSMutableArray<EEDesktopGeneration *> *_jobs;
    BOOL _testing;
}
- (instancetype)init {
    if ((self=[super init])) _jobs=[NSMutableArray array];
    return self;
}
- (void)pump {
    NSUInteger i=0;
    for (EEDesktopGeneration *job in _jobs.copy) {
        if (++i>3) { job.waiting(i-3); continue; }
        if (job.admitted) continue;
        job.admitted=YES;
        // Run outside pump. A model may prompt synchronously or finish inline.
        dispatch_block_t launch=^{ if (job.start) job.start(); };
        if (_testing) launch(); else dispatch_async(dispatch_get_main_queue(),launch);
    }
}
- (void)enqueue:(EEDesktopGeneration *)job {
    [_jobs addObject:job];
    [self pump];
}
- (void)releaseSlot:(EEDesktopGeneration *)job {
    if (!job) return;
    job.start=nil;
    job.waiting=nil;
    [_jobs removeObjectIdenticalTo:job];
    [self pump];
}
- (void)invalidate {
    for (EEDesktopGeneration *job in _jobs) { job.start=nil; job.waiting=nil; }
    [_jobs removeAllObjects];
}
+ (BOOL)test {
    EEDesktopQueue *queue=[self new];
    queue->_testing=YES;
    NSMutableArray *jobs=[NSMutableArray array], *started=[NSMutableArray array];
    NSMutableDictionary *positions=[NSMutableDictionary dictionary];
    for (NSUInteger i=0;i<6;i++) {
        EEDesktopGeneration *job=[EEDesktopGeneration new];
        job.start=^{ [started addObject:@(i)]; };
        job.waiting=^(NSUInteger p){ positions[@(i)]=@(p); };
        [jobs addObject:job];
        [queue enqueue:job];
    }
    if (![started isEqual:@[@0,@1,@2]] || ![positions[@5] isEqual:@3]) return NO;
    [queue releaseSlot:jobs[4]];
    if (started.count!=3 || ![positions[@5] isEqual:@2]) return NO;
    [queue releaseSlot:jobs[1]];
    [queue releaseSlot:jobs[1]];
    if (![started isEqual:@[@0,@1,@2,@3]] || ![positions[@5] isEqual:@1]) return NO;
    [queue releaseSlot:jobs[0]];
    [queue invalidate];
    return [started isEqual:@[@0,@1,@2,@3,@5]] && !queue->_jobs.count;
}
@end
static EEDesktopQueue *generationQueue;
