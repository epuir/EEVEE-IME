#pragma once
#import <Foundation/Foundation.h>
NS_ASSUME_NONNULL_BEGIN

NS_ASSUME_NONNULL_BEGIN
// Main thread. Pass the ordinary dictionary page before personal ranking.
// Do not feed reranked pages to the model or use them for locked fragments.
BOOL EELoadQuick(NSString *directory);
NSArray<NSString *> *EEQuickWords(NSString *spelling, BOOL initials, NSString * _Nullable locks,
                                 NSArray<NSString *> *standard);
NS_ASSUME_NONNULL_END
NS_ASSUME_NONNULL_END
