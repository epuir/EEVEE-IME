#import "../App/EELexicon.h"
#include <cstdio>
#include <cstdlib>

#ifndef EE_LEXICON_TESTS
#error Must use an isolated defaults suite
#endif

#define CHECK(...) do { if (!(__VA_ARGS__)) { \
    std::fprintf(stderr, "Lexicon check failed at line %d\n",__LINE__); return 1; } } while (0)

static id part(NSView *page, Class type, NSString *identifier = nil) {
    for (NSView *v in page.subviews)
        if ([v isKindOfClass:type] && (!identifier || [v.identifier isEqual:identifier])) return v;
    return nil;
}
static NSButton *button(NSView *page, SEL action) {
    for (NSView *v in page.subviews)
        if ([v isKindOfClass:NSButton.class] && [(NSButton *)v action] == action) return (NSButton *)v;
    return nil;
}
static void invoke(NSControl *control) {
    [control sendAction:control.action to:control.target];
}

static int run(NSUserDefaults *defaults) {
    NSArray *base=@[@"项目",@"小米",@"下面",@"新梅",@"新"];
    CHECK([EERankPrefix(@"xm",@"小米的下面是新梅花",@"",base) isEqual:@[@"新梅",@"项目",@"小米",@"下面",@"新"]]);
    CHECK([EERankPrefix(@"xm",@"新梅和小米",@"",base).firstObject isEqual:@"小米"]);
    CHECK([EERankPrefix(@"xm",@"新",@"",base) isEqual:base] && EERankPrefix(@"xm",@"",@"",base)==base);
    [defaults setObject:@{@"xm":@"小米"} forKey:@"CustomWords"];
    [defaults setObject:@{@"xm":@"下面"} forKey:@"Picks"];
    [defaults setBool:YES forKey:@"Learn"];
    NSArray *personal=EEPreferredWords(@"xm",base);
    CHECK([EERankPrefix(@"xm",@"新梅",@"夏末",personal) isEqual:@[@"小米",@"下面",@"夏末",@"新梅",@"项目",@"新"]]);
    EERememberWord(@"xm",@"夏末");
    CHECK([[defaults dictionaryForKey:@"Picks"][@"xm"] isEqual:@"下面"] && [base.firstObject isEqual:@"项目"]);
    [defaults removeObjectForKey:@"CustomWords"];
    NSArray *standard = @[@"你",@"泥",@"拟"];
    [defaults setObject:@{@"ni":@"泥",@"old":@"过期"} forKey:@"Picks"];
    [defaults setBool:NO forKey:@"Learn"];
    CHECK([EEPreferredWords(@"ni",standard) isEqual:standard]);
    EERememberWord(@"ni",@"拟");
    CHECK([[defaults dictionaryForKey:@"Picks"][@"ni"] isEqual:@"泥"]);
    [defaults setBool:YES forKey:@"Learn"];
    CHECK([EEPreferredWords(@"ni",standard) isEqual:@[@"泥",@"你",@"拟"]]);
    EERememberWord(@"ni",@"模型回复");
    CHECK([[defaults dictionaryForKey:@"Picks"][@"ni"] isEqual:@"泥"]);
    CHECK([EEPreferredWords(@"old",standard) isEqual:standard]);
    EERememberWord(@"ni",@"拟");
    CHECK([[defaults dictionaryForKey:@"Picks"][@"ni"] isEqual:@"泥"]);
    EEPreferredWords(@"ni",standard);
    EERememberWord(@"ni",@"拟");
    CHECK([EEPreferredWords(@"ni",standard) isEqual:@[@"拟",@"你",@"泥"]]);
    [defaults setObject:@{@"ni":@"泥",@"nh":@"你好",@"bad":@123,@"newline":@"甲\n乙",@"tab":@"甲\t乙"} forKey:@"CustomWords"];
    CHECK([EEPreferredWords(@"ni",standard) isEqual:@[@"泥",@"拟",@"你"]]);
    CHECK([EEPreferredWords(@"bad",standard) isEqual:standard]);
    CHECK([EEPreferredWords(@"newline",standard) isEqual:standard]);
    CHECK([EEPreferredWords(@"tab",standard) isEqual:standard]);
    CHECK([EEPreferredWords(@"nh",@[]) isEqual:@[@"你好"]]);
    EERememberWord(@"nh",@"你好");
    CHECK(![defaults dictionaryForKey:@"Picks"][@"nh"]);
    [defaults setBool:NO forKey:@"Learn"];
    CHECK([EEPreferredWords(@"NI",standard) isEqual:@[@"泥",@"你",@"拟"]]);
    CHECK([EEPreferredWords(@"nhao",standard) isEqual:standard]);
    EERememberJoined(@"xingbaomao",@"星宝猫");
    CHECK(!EEPreferredWords(@"xingbaomao",@[]).count);
    [defaults setBool:YES forKey:@"Learn"];
    EERememberJoined(@"xingbaomao",@"星宝猫");
    EERememberJoined(@"xbm",@"星宝猫");
    EERememberJoined(@"nh",@"霓虹");
    EERememberJoined(@"badkey",@"无效1");
    CHECK([EEPreferredWords(@"xbm",@[@"小白猫"]) isEqual:@[@"星宝猫",@"小白猫"]]);
    CHECK(EELearnedWord(@"xingbaomao",@"星宝猫") && !EELearnedWord(@"nh",@"霓虹") &&
          !EELearnedWord(@"badkey",@"无效1"));
    EEForgetWord(@"xbm",@"星宝猫");
    CHECK(!EEPreferredWords(@"xingbaomao",@[]).count && !EELearnedWord(@"xbm",@"星宝猫"));
    CHECK([EEPreferredWords(@"nh",@[]) isEqual:@[@"你好"]]);
    EERememberJoined(@"xingbaomao",@"星宝猫");
    EEClearLearning();
    CHECK(![defaults objectForKey:@"EEJoinedSpellings"]);
    CHECK(![defaults objectForKey:@"Picks"] && [defaults dictionaryForKey:@"CustomWords"].count==5);

    // Make older learned rows available, then verify the existing 256-entry cap.
    [defaults setBool:YES forKey:@"Learn"];
    NSMutableDictionary *many = [NSMutableDictionary dictionary];
    for (int i=0; i<1024; ++i) {
        many[[NSString stringWithFormat:@"p%c%c%c",'a'+i/676,'a'+i/26%26,'a'+i%26]] = @"示例";
        if (i==255) [defaults setObject:[many copy] forKey:@"Picks"];
    }
    EEPreferredWords(@"xin",@[@"新"]);
    EERememberWord(@"xin",@"新");
    CHECK([defaults dictionaryForKey:@"Picks"].count==256 && [[defaults dictionaryForKey:@"Picks"][@"xin"] isEqual:@"新"]);
    EEClearLearning();
    [defaults setObject:@{@"ni":@"拟"} forKey:@"Picks"];
    [defaults removeObjectForKey:@"CustomWords"];

    NSView *page = EELexiconPage(NSMakeRect(0,0,620,460));
    NSTextField *spelling = part(page,NSTextField.class,@"LexiconSpelling");
    NSTextField *word = part(page,NSTextField.class,@"LexiconWord");
    NSSearchField *search = part(page,NSSearchField.class);
    NSSegmentedControl *tabs = part(page,NSSegmentedControl.class);
    NSScrollView *scroll = part(page,NSScrollView.class);
    NSTableView *table = (NSTableView *)scroll.documentView;
    NSButton *save = button(page,NSSelectorFromString(@"save:"));
    NSButton *remove = button(page,NSSelectorFromString(@"remove:"));
    NSButton *toggle = button(page,NSSelectorFromString(@"toggle:"));
    NSButton *continuation=button(page,NSSelectorFromString(@"continuation:"));
    CHECK(continuation);
    continuation.state=NSControlStateValueOn;
    invoke(continuation);
    CHECK([defaults boolForKey:@"EEContinuation"]);
    continuation.state=NSControlStateValueOff;
    invoke(continuation);
    CHECK(![defaults boolForKey:@"EEContinuation"]);
    CHECK(spelling && word && tabs && search && table && save && remove && toggle);
    CHECK(save.target==page && table.dataSource==(id)page && table.numberOfRows==0 && !remove.enabled);
    const CGFloat widths[] = {580,620,820};
    for (CGFloat width : widths) {
        [page setFrameSize:NSMakeSize(width,435)];
        page.needsLayout = YES;
        [page layoutSubtreeIfNeeded];
        CHECK(NSMaxX(spelling.frame)<NSMinX(word.frame) && NSMaxX(word.frame)<NSMinX(save.frame) &&
              NSMaxX(save.frame)<NSMinX(remove.frame) && NSMaxX(remove.frame)<=width && NSHeight(scroll.frame)>180);
    }
    word.stringValue = @"示例";
    for (NSString *bad in @[@"",@"ma1",@"'ni",@"ni''hao",@"wo'",@"n h",@"词语",
            [@"a" stringByPaddingToLength:129 withString:@"a" startingAtIndex:0]]) {
        spelling.stringValue = bad;
        invoke(save);
        CHECK(![defaults objectForKey:@"CustomWords"]);
    }
    spelling.stringValue = @"ws";
    for (NSString *bad in @[@"",@"   ",[@"甲" stringByPaddingToLength:241 withString:@"乙" startingAtIndex:0]]) {
        word.stringValue = bad;
        invoke(save);
        CHECK(![defaults objectForKey:@"CustomWords"]);
    }
    spelling.stringValue = @"  XI'An ";
    word.stringValue = @"西安";
    invoke(save);
    CHECK(table.numberOfRows==1 && [EEPreferredWords(@"xi'an",@[]) isEqual:@[@"西安"]]);
    spelling.stringValue = @"nh";
    word.stringValue = @"你好";
    invoke(save);
    CHECK(table.numberOfRows==2);
    search.stringValue = @"NH";
    invoke(search);
    CHECK(table.numberOfRows==1);
    [table selectRowIndexes:[NSIndexSet indexSetWithIndex:0] byExtendingSelection:NO];
    CHECK([spelling.stringValue isEqual:@"nh"] && [word.stringValue isEqual:@"你好"] && remove.enabled);
    word.stringValue = @"你好呀";
    invoke(save);
    CHECK([EEPreferredWords(@"nh",@[]) isEqual:@[@"你好呀"]] && table.numberOfRows==2);
    search.stringValue = @"西安";
    invoke(search);
    CHECK(table.numberOfRows==1);
    [table selectRowIndexes:[NSIndexSet indexSetWithIndex:0] byExtendingSelection:NO];
    invoke(remove);
    CHECK(!EEPreferredWords(@"xi'an",@[]).count && [defaults dictionaryForKey:@"Picks"].count==1);
    search.stringValue = @"";
    tabs.selectedSegment = 1;
    invoke(tabs);
    CHECK(spelling.hidden && table.numberOfRows==1);
    [table selectRowIndexes:[NSIndexSet indexSetWithIndex:0] byExtendingSelection:NO];
    invoke(remove);
    CHECK(![defaults objectForKey:@"Picks"] && [defaults dictionaryForKey:@"CustomWords"].count==1);
    toggle.state = NSControlStateValueOff;
    invoke(toggle);
    CHECK(![defaults boolForKey:@"Learn"]);
    [defaults setObject:many forKey:@"CustomWords"];
    tabs.selectedSegment = 0;
    invoke(tabs);
    spelling.stringValue = @"extra";
    word.stringValue = @"超额";
    invoke(save);
    CHECK(![defaults dictionaryForKey:@"CustomWords"][@"extra"]);
    spelling.stringValue = @"paaa";
    word.stringValue = @"更新";
    invoke(save);
    CHECK([EEPreferredWords(@"paaa",@[]) isEqual:@[@"更新"]]);
    return 0;
}

int main() {
    @autoreleasepool {
        [NSApplication sharedApplication];
        NSString *suite = [@"eevee.lexicon.test." stringByAppendingString:NSUUID.UUID.UUIDString];
        NSUserDefaults *isolated = [[NSUserDefaults alloc] initWithSuiteName:suite];
        EELexiconUseTestDefaults(isolated);
        int status = run(isolated);
        [isolated removePersistentDomainForName:suite];
        if (!status) std::puts("EEVEE offline lexicon checks passed");
        return status;
    }
}
