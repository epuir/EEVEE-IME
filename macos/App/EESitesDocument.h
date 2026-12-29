#pragma once
#import <AppKit/AppKit.h>

namespace EESites {
NSString *clip(NSString *value, NSUInteger length);
NSString *address(NSString *value);
NSDictionary *entry(NSString *kind, NSString *title, NSArray *urls);
NSDictionary *article(NSString *reply, NSArray *urls);
NSString *html(NSDictionary *item);
// nil excerpts renders an article or an offline directory. Empty entries mark
// individual pages where fetching or extraction failed.
NSData *pdf(NSDictionary *item, NSArray<NSString *> *excerpts);
BOOL openContent(NSDictionary *item);
NSArray<NSString *> *importSources(void);
BOOL testImport(void);
BOOL testDocument(void);
}
