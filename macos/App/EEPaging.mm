#import "EEPaging.h"
#include "EEPagingSearch.h"

namespace {
eevee::Engine localDictionary;
NSOperationQueue *searches() {
    static NSOperationQueue *queue;
    static dispatch_once_t once;
    dispatch_once(&once,^{
        queue = [NSOperationQueue new];
        queue.name = @"EEVEE.LocalPaging";
        queue.qualityOfService = NSQualityOfServiceUserInitiated;
        queue.maxConcurrentOperationCount = 1;
    });
    return queue;
}

NSString *identity(NSString *word) {
    static NSCharacterSet *separators;
    static dispatch_once_t once;
    dispatch_once(&once,^{ separators = NSCharacterSet.alphanumericCharacterSet.invertedSet; });
    NSString *letters = [[word.lowercaseString componentsSeparatedByCharactersInSet:separators] componentsJoinedByString:@""];
    return letters.length ? letters : word;
}

BOOL aligned(NSString *word,NSUInteger count,NSString *locks) {
    if (!count || word.length!=count || (locks.length && locks.length!=count)) return NO;
    for (NSUInteger i=0;i<count;++i) {
        unichar c = [word characterAtIndex:i];
        if (c<0x3400 || c>0x9fff) return NO;
        if (locks.length && [locks characterAtIndex:i]!='.' && [locks characterAtIndex:i]!=c) return NO;
    }
    return YES;
}
}

BOOL EEPagingUseEngine(const eevee::Engine &engine) {
    if (!NSThread.isMainThread) return NO;
    localDictionary = engine;
    return YES;
}

NSArray<NSString *> *EEPagingUnique(NSArray<NSString *> *items,NSArray<NSString *> *excluded,
                                   NSString *spelling,BOOL initials,NSString *locks) {
    NSMutableSet<NSString *> *seen = [NSMutableSet setWithCapacity:excluded.count+items.count];
    NSMutableArray<NSString *> *words = [NSMutableArray array];
    for (NSString *word in excluded) if (word.length) [seen addObject:identity(word)];
    for (NSString *word in items) {
        if (!word.length || ((initials || locks.length) && !aligned(word,spelling.length,locks))) continue;
        NSString *key = identity(word);
        if ([seen containsObject:key]) continue;
        [seen addObject:key];
        [words addObject:word];
    }
    return words.copy;
}

@implementation EEPaging {
    NSString *_spelling, *_locks;
    BOOL _initials;
    NSUInteger _ticket;
    size_t _width;
    NSBlockOperation *_work;
}
- (instancetype)initWithSpelling:(NSString *)spelling initials:(BOOL)initials locks:(NSString *)locks {
    if (!(self=[super init])) return nil;
    _spelling = spelling.lowercaseString.copy;
    _initials = initials;
    _locks = locks.copy;
    _exhausted = !_spelling.length || _spelling.length>128 ||
        (_locks.length && _locks.length!=_spelling.length);
    return self;
}
- (void)cancel {
    ++_ticket;
    [_work cancel];
    _work = nil;
    _busy = NO;
}
- (void)dealloc { [_work cancel]; }

- (void)expand:(NSArray<NSString *> *)known excluding:(NSArray<NSString *> *)excluded
    completion:(void (^)(NSArray<NSString *> *))completion {
    if (_busy || !NSThread.isMainThread) return;
    if (_exhausted) { completion(known); return; }
    _busy = YES;
    NSUInteger ticket = ++_ticket;
    NSArray *prefix = known.copy;
    NSArray *skip = excluded.count ? [prefix arrayByAddingObjectsFromArray:excluded] : prefix;
    const eevee::Engine engine = localDictionary;
    const size_t width = _width, limit = eevee::paging::ceiling(_spelling.length);
    NSString *raw = _spelling, *mask = _locks;
    BOOL initials = _initials;
    __weak EEPaging *weak = self;
    NSBlockOperation *operation = [NSBlockOperation new];
    __weak NSBlockOperation *task = operation;
    [operation addExecutionBlock:^{
        @autoreleasepool {
            size_t request = std::min(limit,std::max(size_t(120),width*2));
            NSArray<NSString *> *next = @[];
            BOOL end = NO;
            for (;;) {
                if (!task || task.cancelled) return;
                const auto batch = eevee::paging::lookup(engine,raw.UTF8String ?: "",initials || mask.length,request);
                if (!task || task.cancelled) return;
                NSMutableArray *rawWords = [NSMutableArray arrayWithCapacity:batch.words.size()];
                for (const auto &item : batch.words) {
                    NSString *word = [NSString stringWithUTF8String:item.c_str()];
                    if (word.length) [rawWords addObject:word];
                }
                next = EEPagingUnique(rawWords,skip,raw,initials,mask);
                end = !batch.truncated || request>=limit;
                if (end || next.count) break;
                request = std::min(limit,request*2);
            }
            dispatch_async(dispatch_get_main_queue(),^{
                EEPaging *owner = weak;
                if (!owner || owner->_ticket!=ticket) return;
                owner->_work = nil;
                owner->_busy = NO;
                owner->_width = request;
                owner->_exhausted = end;
                completion(next.count ? [prefix arrayByAddingObjectsFromArray:next] : prefix);
            });
        }
    }];
    _work = operation;
    [searches() addOperation:operation];
}
@end
