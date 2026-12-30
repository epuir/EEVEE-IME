#pragma once
#import <AppKit/AppKit.h>

@interface EEStickerImage : NSObject
@property(copy) NSData *bytes;
@property(copy) NSString *key, *kind;
@property BOOL animated;
@property(strong) NSImage *preview;
@end

namespace EEStickers {
NSString *parse(NSString *text); // nil = unrelated, * = recommend, empty = favorites
BOOL safe(NSString *term);
NSArray<NSString *> *reactions();
NSString *reaction(NSString *text);
NSArray<EEStickerImage *> *search(NSString *term, NSUInteger page, NSSet<NSString *> *seen, NSProgress *cancel,
    NSString **provider);
NSArray<NSString *> *favorites(NSURL *root);
NSArray<EEStickerImage *> *load(NSURL *root, NSArray<NSString *> *names);
BOOL toggle(NSURL *root, EEStickerImage *item);
BOOL testSearch();
}
