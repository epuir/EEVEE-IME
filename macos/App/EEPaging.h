#pragma once
#import <Foundation/Foundation.h>
#include "Engine.hpp"

NS_ASSUME_NONNULL_BEGIN

// Same immutable dictionary used by EEComposer. Copies the shared handle,
// never opens another dictionary and never reads the user lexicon.
BOOL EEPagingUseEngine(const eevee::Engine &engine);
NSArray<NSString *> *EEPagingUnique(NSArray<NSString *> *items, NSArray<NSString *> * _Nullable excluded,
                                   NSString *spelling, BOOL initials, NSString * _Nullable locks);

// One instance per spelling and lock mask. All methods and completion blocks
// run on the main thread. Discard or cancel when the composition changes.
@interface EEPaging : NSObject
@property(nonatomic,readonly) BOOL busy;
@property(nonatomic,readonly) BOOL exhausted;
- (instancetype)initWithSpelling:(NSString *)spelling initials:(BOOL)initials locks:(nullable NSString *)locks;
- (void)expand:(NSArray<NSString *> *)known excluding:(nullable NSArray<NSString *> *)excluded
    completion:(void (^)(NSArray<NSString *> *all))completion;
- (void)cancel;
@end

NS_ASSUME_NONNULL_END
