#import "EEQuick.h"
#import "EELexicon.h"
#include "EEQuickEngine.h"

namespace {
eevee::quick::Engine quick;
NSCache<NSString *,NSArray<NSString *> *> *recent;
}

BOOL EELoadQuick(NSString *directory) {
    if (!directory.length || !quick.load(directory.fileSystemRepresentation)) return NO;
    recent=[NSCache new];
    recent.countLimit=96;
    return YES;
}

BOOL EEUsesLocalPrefix(NSString *spelling) {
    return spelling.length>=2 && spelling.length<=40 && ![spelling containsString:@"'"] &&
        [NSUserDefaults.standardUserDefaults boolForKey:@"EELocalPrefix"];
}

NSString *EEJoinedInitials(NSString *spelling,NSString *word) {
    auto key=quick.abbreviation(spelling.UTF8String,word.UTF8String);
    return [NSString stringWithUTF8String:key.c_str()];
}

NSArray<NSString *> *EEContextWords(NSString *spelling,NSString *prefix,NSArray<NSString *> *standard,BOOL strict) {
    if (!prefix.length || !EEUsesLocalPrefix(spelling)) return standard;
    std::string word=eevee::quick::contextWord(spelling.UTF8String,prefix.UTF8String);
    if (word.empty()) word=quick.linked(spelling.UTF8String,prefix.UTF8String,strict);
    return EERankPrefix(spelling,prefix,[NSString stringWithUTF8String:word.c_str()],standard);
}

NSArray<NSString *> *EEContinuationWords(NSString *prefix) {
    if (!prefix.length || ![NSUserDefaults.standardUserDefaults boolForKey:@"EEContinuation"]) return @[];
    NSMutableOrderedSet *items=[NSMutableOrderedSet orderedSet];
    for (const auto& value:quick.predict(prefix.UTF8String)) {
        NSString *word=[NSString stringWithUTF8String:value.c_str()];
        if (word.length) [items addObject:word];
        if (items.count==5) break;
    }
    return items.array;
}

NSArray<NSString *> *EEQuickWords(NSString *spelling, BOOL initials, NSString *locks, NSArray<NSString *> *standard) {
    if (!recent || locks.length || spelling.length<2 || spelling.length>40 || [spelling containsString:@"'"]) return standard;
    NSString *key=initials ? [@"'" stringByAppendingString:spelling] : spelling;
    NSArray *cached=[recent objectForKey:key];
    if (cached) return cached;
    eevee::quick::Engine::Page page;
    page.reserve(standard.count+3);
    for (NSString *word in standard) page.emplace_back(word.UTF8String);
    page=quick.rank(spelling.UTF8String,initials,false,std::move(page));
    NSMutableArray *words=[NSMutableArray arrayWithCapacity:page.size()];
    for (auto& item:page) {
        NSString *word=[NSString stringWithUTF8String:item.c_str()];
        if (word.length) [words addObject:word];
    }
    NSArray *result=words.copy;
    [recent setObject:result forKey:key.copy];
    return result;
}
