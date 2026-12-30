#import "EECandidates.h"
#import "EEScene.h"
#import "EESticker.h"
#import "EEComposer.h"
#import "EESites.h"
#import "EEVision.h"
#import "EECrop.h"
#import "EEPixelFilter.h"
#import "EEAudio.h"
#import "EEAddress.h"
#import "EEPublicLookup.h"
#import "EEAddressRecent.h"
#import "EEAttachments.h"
#import "EEDraftFrame.h"
#import "EETextEdit.h"
#import "EEContinuity.h"
#import "EEAnswerWindow.h"
#import "EESheets.h"
#import "EEScript.h"
#import "EEProfiles.h"
#import "EEShortcuts.h"
#import "EEDesktopShortcut.h"
#import "EEFieldHint.h"
#import "EECompanion.h"
#import "EEModel.h"
#import "EECompletion.h"
#import "EEControlCenter.h"
#import "EEPad.h"
#import "EEVault.h"
#import "EEProjects.h"
#import "EEMemory.h"
#import "EETerminal.h"
#import "EELogin.h"
#import "EEEffects.h"
#import "EEContext.h"
#import <Carbon/Carbon.h>
#include <cstdio>

#import "EEInputController.h"

@interface EETestClient : NSObject
@property(nonatomic, copy) NSString *marked;
@property(nonatomic, copy) NSString *inserted;
@property(nonatomic) NSUInteger writes;
@property(nonatomic, copy) NSString *before;
@property(nonatomic) NSUInteger reads;
@property(nonatomic) BOOL blocked;
@property(nonatomic) BOOL wrongRange, browser;
@end
@implementation EETestClient
- (NSString *)bundleIdentifier { return self.browser ? @"com.apple.Safari" : self.blocked ? @"com.apple.Terminal" : @"org.example.Offline"; }
- (NSRange)selectedRange { return NSMakeRange(self.before.length+self.marked.length,0); }
- (NSRange)markedRange { return NSMakeRange(self.before.length,self.marked.length); }
- (NSString *)stringFromRange:(NSRange)r actualRange:(NSRangePointer)actual {
    self.reads++;
    if (actual) *actual = self.wrongRange ? NSMakeRange(r.location+1,r.length) : r;
    return [self.before substringWithRange:r];
}
- (NSDictionary *)attributesForCharacterIndex:(NSUInteger)i lineHeightRectangle:(NSRectPointer)rect {
    *rect = NSMakeRect(60,60,0,18);
    return @{};
}
- (void)setMarkedText:(NSString *)text selectionRange:(NSRange)range replacementRange:(NSRange)replacement {
    self.marked = text;
}
- (void)insertText:(NSString *)text replacementRange:(NSRange)replacement {
    self.inserted = text;
    self.marked = @"";
    self.writes++;
}
@end

@interface EETestModel : EEModel
@property(nonatomic, copy) NSString *request;
@property(nonatomic, copy) void (^reply)(NSArray<NSString *> *, NSString *);
@property(nonatomic) NSUInteger completions;
@property(nonatomic, copy) NSString *context;
@property(nonatomic, copy) NSArray *local;
@property(nonatomic, copy) BOOL (^valid)(void);
@end
@implementation EETestModel
- (void)answer:(NSString *)prompt application:(NSString *)app images:(NSArray<NSData *> *)images
          valid:(BOOL (^)(void))valid completion:(void (^)(NSArray<NSString *> *, NSString *))completion {
    self.request = prompt;
    self.local = images;
    self.valid = valid;
    self.reply = completion;
}
- (void)completeSpelling:(NSString *)spelling context:(NSString *)context candidates:(NSArray<NSString *> *)candidates
                   valid:(BOOL (^)(void))valid completion:(void (^)(NSArray<NSString *> *, NSString *))completion {
    self.completions++;
    self.request = spelling;
    self.local = candidates;
    self.context = context;
    self.reply = completion;
    self.valid = valid;
}
- (void)answer:(NSString *)prompt application:(NSString *)app
    completion:(void (^)(NSArray<NSString *> *, NSString *))completion {
    self.request = prompt;
    self.reply = completion;
}
@end

@interface EEOfflineComposer : EEComposer
@property BOOL secure;
@end
@implementation EEOfflineComposer
- (BOOL)secureInput { return self.secure; }
- (BOOL)foreground:(NSString *)app { return YES; }
- (BOOL (^)(void))windowForApp:(NSString *)app { return ^BOOL{ return YES; }; }
@end

// IMKTextInput uses selectionRange:, while the NSTextInputClient protocol
// on the other end of the system connection uses selectedRange:.
@interface EETextView : NSTextView
@end
@implementation EETextView
- (void)setMarkedText:(id)text selectionRange:(NSRange)selection replacementRange:(NSRange)replacement {
    [self setMarkedText:text selectedRange:selection replacementRange:replacement];
}
- (NSDictionary *)attributesForCharacterIndex:(NSUInteger)i lineHeightRectangle:(NSRectPointer)rect {
    *rect = NSMakeRect(500,500,0,18);
    return @{};
}
- (NSString *)bundleIdentifier { return @"org.example.Offline"; }
@end

static BOOL key(EEComposer *c, NSString *text, unsigned short code = 0, NSEventModifierFlags flags = 0) {
    return [c handle:[NSEvent keyEventWithType:NSEventTypeKeyDown location:NSZeroPoint
        modifierFlags:flags timestamp:0 windowNumber:0 context:nil characters:text
        charactersIgnoringModifiers:text isARepeat:NO keyCode:code]];
}
static BOOL typeKeys(EEComposer *c, NSString *keys) {
    for (NSUInteger i = 0; i < keys.length; i++)
        if (!key(c, [keys substringWithRange:NSMakeRange(i,1)])) return NO;
    return YES;
}
#define VERIFY(condition) do { if (!(condition)) { fprintf(stderr,"Failed: %s at line %d\n", #condition, __LINE__); return 1; } } while (0)

static NSInteger visionButtons(void) {
    NSData *sample = [NSImage imageNamed:@"Skin0"].TIFFRepresentation;
    EEVision *preview = [EEVision new];
    for (int test=0; test<4; ++test) {
        __block BOOL valid = YES;
        __block NSInteger chosen = -2;
        [preview preview:sample details:@"拼音 nh" recipient:@"离线测试" deepSeek:test!=0
            valid:^BOOL{ return valid; } reply:^(BOOL send, EEWritingMode mode) {
                chosen = send ? (NSInteger)mode : -1;
            }];
        VERIFY(chosen == -2);
        NSButton *choice = nil;
        NSInteger tag = test==0 ? EEWritingSelected : test==1 ? EEWritingDeep : test==2 ? EEWritingFlash : -1;
        for (NSWindow *window in NSApp.windows) {
            for (NSView *view in window.contentView.subviews) {
                if (![view isKindOfClass:NSButton.class]) continue;
                NSButton *b = (NSButton *)view;
                if (b.target == preview && b.tag == tag && window.visible && !window.canBecomeKeyWindow) choice = b;
            }
        }
        VERIFY(choice);
        if (test==2) valid = NO;
        [choice sendAction:choice.action to:choice.target];
        VERIFY(chosen == (test==2 ? -1 : tag));
    }
    return 0;
}
static NSInteger writingTools(void) {
    EETestClient *field = [EETestClient new];
    EETestModel *model = [EETestModel new];
    EECandidates *panel = [EECandidates new];
    EEComposer *c = [[EEOfflineComposer alloc] initWithClient:field model:model panel:panel];
    VERIFY(key(c,@"<") && key(c,@"",kVK_ANSI_Semicolon,NSEventModifierFlagControl));
    VERIFY(typeKeys(c,@"nihao>") && [model.request isEqual:@"nihao"]);
    VERIFY(![NSUserDefaults.standardUserDefaults boolForKey:@"Latin"]);
    [c finish:NO];
    VERIFY([EEReadingKeys(@"nh",YES) isEqual:@"n'h"]);
    VERIFY(typeKeys(c,@"nh") && key(c,@"",kVK_Tab));
    VERIFY(key(c,@"g",kVK_ANSI_G,NSEventModifierFlagControl) && [model.request isEqual:@"n'h"]);
    VERIFY(key(c,@"",kVK_Tab) && key(c,@"",kVK_F2) && panel.focusRange.length == 1);
    VERIFY(key(c,@"",kVK_RightArrow,NSEventModifierFlagShift) && panel.focusRange.length == 2);
    VERIFY(key(c,@" ",kVK_Space) && panel.locks.length == 2 && !field.writes);
    NSString *locked = panel.locks;
    VERIFY(key(c,@"",kVK_Delete) && [panel.locks isEqual:[locked substringToIndex:1]]);
    VERIFY(typeKeys(c,@"h") && [panel.locks hasSuffix:@"."]);
    panel.page(1);
    VERIFY([panel.locks hasPrefix:[locked substringToIndex:1]]);
    VERIFY(key(c,@"",kVK_F3) && !panel.locks.length);
    panel.lockRange(0,NSMakeRange(0,1));
    VERIFY(panel.locks.length == 2 && key(c,@" ",kVK_Space) && field.writes==1);
    VERIFY(typeKeys(c,@"<AB>"));
    model.reply(@[@"甲",@"乙",@"丙",@"丁",@"戊",@"己"],@"");
    panel.togglePin();
    VERIFY(panel.pinned && key(c,@"2") && [field.inserted isEqual:@"乙"]);
    VERIFY(!key(c,@"1") && !key(c,@"",kVK_LeftArrow) && !key(c,@"",kVK_Return));
    VERIFY(typeKeys(c,@"nihao") && key(c,@" ",kVK_Space) && [field.inserted isEqual:@"你好"]);
    panel.page(1);
    panel.choose(5);
    VERIFY([field.inserted isEqual:@"己"] && panel.pinned);
    field.blocked = YES;
    panel.choose(1);
    VERIFY(!panel.pinned && field.writes==4);
    [c finish:NO];
    return 0;
}
static NSInteger deepPagesAndWindow(void) {
    EETestClient *field=[EETestClient new];
    EETestModel *model=[EETestModel new];
    EECandidates *panel=[EECandidates new];
    EEComposer *c=[[EEOfflineComposer alloc] initWithClient:field model:model panel:panel];
    VERIFY(typeKeys(c,@"shi") && key(c,@"",kVK_UpArrow));
    NSArray *initial=[c valueForKey:@"choices"];
    VERIFY(initial.count>5 && key(c,@"",kVK_PageDown));
    NSDate *until=[NSDate dateWithTimeIntervalSinceNow:3];
    while ([[c valueForKey:@"choices"] count]==initial.count && until.timeIntervalSinceNow>0)
        [NSRunLoop.mainRunLoop runMode:NSDefaultRunLoopMode beforeDate:[NSDate dateWithTimeIntervalSinceNow:.01]];
    NSArray *expanded=[c valueForKey:@"choices"];
    VERIFY(expanded.count>initial.count && [[expanded subarrayWithRange:NSMakeRange(0,initial.count)] isEqual:initial]);
    VERIFY(!field.writes && !model.request && key(c,@"",kVK_Escape));
    VERIFY(typeKeys(c,@"<X") && panel.effortTitle.length);
    panel.cycleEffort();
    VERIFY(key(c,@">") && panel.canDetach && [model.instructionThinkingOverride isEqual:@0]);
    panel.detachResult();
    model.reply(@[@"独立预览"],@"");
    VERIFY(!field.writes && !key(c,@" ",kVK_Space));
    [EEAnswerWindow closeAll];
    return 0;
}
static NSInteger layers(void) {
    EETestClient *field=[EETestClient new];
    EETestModel *model=[EETestModel new];
    EECandidates *panel=[EECandidates new];
    EEComposer *c=[[EEOfflineComposer alloc] initWithClient:field model:model panel:panel];
    VERIFY(typeKeys(c,@"<AB") && key(c,@"",kVK_LeftArrow,NSEventModifierFlagShift));
    VERIFY(key(c,@"<") && !model.request && key(c,@"",kVK_Escape));
    VERIFY(key(c,@"<") && key(c,@"",kVK_Return) && panel.child && !panel.canAttach);
    VERIFY(typeKeys(c,@"X>") && [model.request containsString:@"待替换选区"] && [model.request containsString:@"B"]);
    model.reply(@[@"乙",@"丙"],@"");
    VERIFY(key(c,@"2") && !field.writes && !panel.child);
    VERIFY(key(c,@">") && [model.request isEqual:@"A丙"]);
    model.reply(@[@"已完成",@"另一项"],@"");
    VERIFY(panel.canFollow && key(c,@"",kVK_Return,NSEventModifierFlagControl));
    VERIFY(key(c,@"",kVK_Escape) && panel.canFollow);
    panel.follow();
    VERIFY(typeKeys(c,@"Z>") && [model.request containsString:@"已完成"] && ![model.request containsString:@"另一项"]);
    model.reply(@[@"追问结果"],@"");
    VERIFY(!field.writes && key(c,@"",kVK_Return) && [field.inserted isEqual:@"追问结果"]);
    VERIFY(typeKeys(c,@"<A"));
    for (int i=0;i<4;++i) VERIFY(typeKeys(c,@"<1B"));
    VERIFY(key(c,@"<") && panel.child);
    for (int i=0;i<4;++i) VERIFY(key(c,@"",kVK_Return,NSEventModifierFlagControl));
    VERIFY(key(c,@">") && [model.request isEqual:@"ABBBB"] && field.writes==1);
    [c finish:NO];
    return 0;
}
static NSInteger commandMaterials(void) {
    EETestClient *field=[EETestClient new];
    EETestModel *model=[EETestModel new];
    EECandidates *panel=[EECandidates new];
    EEComposer *c=[[EEOfflineComposer alloc] initWithClient:field model:model panel:panel];
    NSPasteboard *board=[NSPasteboard pasteboardWithUniqueName];
    @try {
        VERIFY([board setString:@"离线附件内容" forType:NSPasteboardTypeString]);
        VERIFY(typeKeys(c,@"<X") && panel.canAttach);
        VERIFY(panel.attach(board) && panel.documents.count==1 && !model.request);
        panel.removeAttachment(NO,0);
        VERIFY(!panel.documents.count && panel.attach(board) && key(c,@">"));
        VERIFY([model.request containsString:@"离线附件内容"] && !model.local.count && model.valid() && !field.reads);
        VERIFY(key(c,@"",kVK_Escape) && !model.valid() && panel.documents.count==1);
        model.reply(@[@"过期结果"],@"");
        VERIFY(key(c,@">") && model.valid() && !field.writes);
        model.reply(@[@"新结果"],@"");
        VERIFY(!field.writes && key(c,@" ",kVK_Space) && [field.inserted isEqual:@"新结果"]);
        field.blocked=YES;
        VERIFY(typeKeys(c,@"<") && !panel.canAttach && !panel.attach(board));
        [c finish:NO];
        field.blocked=NO;
        model.request=nil;
        VERIFY(typeKeys(c,@"<给我刚才网页的链接>") && !model.request && !panel.documents.count);
        [c finish:NO];
        VERIFY(typeKeys(c,@"<Y>") && [model.request isEqual:@"Y"]);
        ((EEOfflineComposer *)c).secure=YES;
        model.reply(@[@"迟到的结果"],@"");
        VERIFY(!key(c,@"<") && !key(c,@" ",kVK_Space) && field.writes==1);
        ((EEOfflineComposer *)c).secure=NO;
        model.request=nil;
        field.browser=YES;
        NSUInteger writes=field.writes, reads=field.reads;
        VERIFY(typeKeys(c,@"<X") && !panel.canAttach && key(c,@"",kVK_Return,NSEventModifierFlagCommand));
        VERIFY(key(c,@"",kVK_Escape));
        VERIFY(typeKeys(c,@"<查项目 词条>") && key(c,@"",kVK_Escape));
        VERIFY(typeKeys(c,@"<X>") && !model.request && field.reads==reads && field.writes==writes);
        [c finish:NO];
    } @finally { [board releaseGlobally]; }
    return 0;
}
static NSInteger predictions(void) {
    EETestClient *field = [EETestClient new];
    field.before = @"我想去";
    EETestModel *model = [EETestModel new];
    EECandidates *panel = [EECandidates new];
    EEComposer *c = [[EEOfflineComposer alloc] initWithClient:field model:model panel:panel];
    NSUserDefaults *defaults = NSUserDefaults.standardUserDefaults;
    NSDictionary *saved = [defaults volatileDomainForName:NSArgumentDomain];
    auto configure = ^(BOOL automatic, BOOL context) {
        NSMutableDictionary *d = saved.mutableCopy;
        d[@"EEAutoTyping"] = automatic ? @"codex" : @"";
        d[@"EEContextPermission"] = context ? @"codex" : @"";
        d[@"EEPauseMillis"] = @300;
        d[@"CustomWords"] = @{@"ni":@"自定义词"};
        [defaults removeVolatileDomainForName:NSArgumentDomain];
        [defaults setVolatileDomain:d forName:NSArgumentDomain];
        EEPreferencesChanged();
    };
    auto pause = ^{ [NSRunLoop.mainRunLoop runUntilDate:[NSDate dateWithTimeIntervalSinceNow:0.45]]; };
    @try {
        VERIFY(!EEAutoEnabled(NO) && !EEAutoEnabled(YES) && !EEContextEnabled());
        VERIFY(!EECanPredict(@"n",NO) && !EECanPredict(@"a''b",YES) && EECanPredict(@"xi'an",NO));
        VERIFY(!EETrimContext(@"验证码 123456").length && !EEAllowedApp(@"com.apple.Terminal"));
        EETestClient *longField=[EETestClient new];
        longField.marked=@"ni";
        longField.before=[@"长" stringByPaddingToLength:2800 withString:@"字" startingAtIndex:0];
        VERIFY(EEPrefix(longField).length==512 && EEManualPrefix(longField,@"").length==2000 &&
               [EEManualPrefix(longField,longField.before) isEqual:longField.before] &&
               EEManualPrefix(longField,[longField.before stringByAppendingString:@"另"]).length==2000);
        longField.before=[longField.before substringFromIndex:800];
        VERIFY(EEManualPrefix(longField,[@"已删除" stringByAppendingString:longField.before]).length==2000);
        longField.wrongRange=YES;
        VERIFY(!EEManualPrefix(longField,longField.before).length);
        longField.wrongRange=NO;
        longField.before=@"验证码 123456";
        VERIFY(!EEManualPrefix(longField,@"").length);
        VERIFY(!EEAllowedApp(@"org.example.Excluded") && EEAllowedApp(@"org.example.Offline"));
        configure(NO,NO);
        VERIFY(typeKeys(c,@"ni"));
        pause();
        VERIFY(!model.completions && !field.reads && !field.writes);
        VERIFY(key(c,@"g",kVK_ANSI_G,NSEventModifierFlagControl));
        VERIFY(model.completions==1 && model.valid() && !model.context.length && !field.reads);
        VERIFY(![model.local containsObject:@"自定义词"]);
        model.reply(@[@"自定义词",@"甲乙",@"丙丁"],@"");
        VERIFY(!field.writes && panel.suggestions.count==2);
        VERIFY(key(c,@"7") && [field.inserted isEqual:@"丙丁"] && !panel.suggestions.count);
        configure(YES,YES);
        VERIFY(typeKeys(c,@"nihao") && model.completions==1);
        pause();
        VERIFY(model.completions==2 && model.valid() && [model.request isEqual:@"nihao"]);
        VERIFY(field.reads==1 && [model.context isEqual:field.before]);
        VERIFY(key(c,@"x") && !model.valid());
        model.reply(@[@"迟到结果"],@"");
        VERIFY(!panel.suggestions.count && key(c,@"",kVK_Escape));
        pause();
        VERIFY(model.completions==2 && field.writes==1);
        VERIFY(typeKeys(c,@"shi") && key(c,@"="));
        pause();
        VERIFY(model.completions==2 && key(c,@"",kVK_Escape));
        field.blocked = YES;
        VERIFY(typeKeys(c,@"ni") && key(c,@"g",kVK_ANSI_G,NSEventModifierFlagControl));
        pause();
        VERIFY(model.completions==2 && field.reads==1 && key(c,@"",kVK_Escape));
        field.blocked = NO;
        field.wrongRange = YES;
        VERIFY(typeKeys(c,@"ni") && key(c,@"g",kVK_ANSI_G,NSEventModifierFlagControl));
        VERIFY(!model.context.length && field.reads==2 && key(c,@"",kVK_Escape));
        field.wrongRange = NO;
        VERIFY(typeKeys(c,@"<ABni") && key(c,@"g",kVK_ANSI_G,NSEventModifierFlagControl));
        VERIFY([model.context isEqual:@"AB"] && field.reads==2);
        configure(NO,NO);
        VERIFY(!model.valid());
        model.reply(@[@"撤销授权"],@"");
        VERIFY(!panel.suggestions.count);
        [c finish:NO];
        VERIFY(typeKeys(c,@"ni") && key(c,@"g",kVK_ANSI_G,NSEventModifierFlagControl));
        model.reply(@[],@"离线");
        VERIFY(key(c,@" ",kVK_Space) && [field.inserted isEqual:@"自定义词"]);
        VERIFY(typeKeys(c,@"ni") && key(c,@"g",kVK_ANSI_G,NSEventModifierFlagControl));
        model.reply(@[@"模拟候选"],@"");
        panel.chooseSuggestion(0);
        VERIFY([field.inserted isEqual:@"模拟候选"]);
        configure(YES,YES);
        NSUInteger before = model.completions;
        for (NSString *draft in @[@"<查项目 ni",@"<终端任务 ni",@"<桌面特效 ni"]) {
            VERIFY(typeKeys(c,draft) && key(c,@"g",kVK_ANSI_G,NSEventModifierFlagControl));
            pause();
            VERIFY(model.completions==before);
            [c finish:NO];
        }
    } @finally {
        [c finish:NO];
        [defaults removeVolatileDomainForName:NSArgumentDomain];
        [defaults setVolatileDomain:saved forName:NSArgumentDomain];
    }
    puts("Pinyin pause, explicit completion, context boundaries, draft, consent and stale result checks passed.");
    return 0;
}

NSInteger EESelfTest(void) {
#if defined(__arm64__)
    puts("EEVEE offline self-test · arm64");
#elif defined(__x86_64__)
    puts("EEVEE offline self-test · x86_64");
#endif
    NSString *cls = [NSBundle.mainBundle objectForInfoDictionaryKey:@"InputMethodServerControllerClass"];
    VERIFY([NSClassFromString(cls) isSubclassOfClass:IMKInputController.class]);
    for (NSUInteger i = 0; i < EESkins().count; ++i) {
        NSString *name = [NSString stringWithFormat:@"Skin%lu", (unsigned long)i];
        VERIFY([NSImage imageNamed:name].size.width > 0);
    }
    NSUserDefaults *defaults = NSUserDefaults.standardUserDefaults;
    [defaults removeVolatileDomainForName:NSArgumentDomain];
    [defaults setVolatileDomain:@{@"Learn":@NO, @"Latin":@NO, @"EEWindowRecipient":@"", @"EEModel.UseAPI":@NO,
        @"EEAutoTyping":@"", @"EEAutoPad":@"", @"EEContextPermission":@"", @"EEExcludedApps":@[@"org.example.Excluded"],
        @"CustomWords":@{}, @"Picks":@{}, @"EEPauseMillis":@600}
        forName:NSArgumentDomain];
    EEStartOfflineVault();
    VERIFY(EETestVault());
    VERIFY(EETestShortcuts() && EETestDesktopShortcut() && EETestFieldHint());
    VERIFY(EETestCompanion());
    puts("Shortcut scopes, field classification, preferences and local ranking passed.");
    VERIFY([EEProjectTerms(@"查项目 商店入口") isEqual:@"商店入口"]);
    VERIFY([EEProjectTerms(@"/project demo") isEqual:@"demo"]);
    VERIFY(!EEProjectTerms(@"帮我写项目资料库的说明") && !EEProjectTerms(@"/projects"));
    VERIFY([EETerminalTerms(@"终端任务：统计当前目录大小") isEqual:@"统计当前目录大小"]);
    VERIFY(!EETerminalTerms(@"解释终端任务") && !EETerminalTerms(@"/terminally"));
    VERIFY([EEEffectTerms(@"桌面特效 飘雪") isEqual:@"飘雪"] && EEEffectTerms(@"我想要屏幕下雪"));
    VERIFY(EEEffectTerms(@"终端任务 星空") && [EEEffectTerms(@"/effects rain") isEqual:@"rain"]);
    VERIFY(EEEffectTerms(@"播放本地音乐") && EEEffectTerms(@"像素滤镜") && !EEEffectTerms(@"如何写一个像素滤镜"));
    VERIFY(!EEEffectTerms(@"查项目 飘雪") && !EEEffectTerms(@"明天下雨吗") && !EEEffectTerms(@"/effective"));
    VERIFY(EEIsTerminal(@"com.apple.Terminal") && !EEIsTerminal(@"org.example.Editor"));
    VERIFY([EEWithMemory(@"问题",@"") isEqual:@"问题"]);
    puts("Isolated workspace storage, separate access grants and instruction routing passed.");
    VERIFY(EETestProjects());
    VERIFY(EETestSites());
    VERIFY(EETestAddress());
    VERIFY(EETestPublicLookup());
    VERIFY(EETestRecentPages());
    VERIFY(EETestAttachments());
    VERIFY(EETestDraftFrame() && EETestProfiles());
    VERIFY(EETestTextEdit());
    VERIFY(EETestSheets());
    VERIFY(EETestScripts());
    VERIFY(EEScriptCommand(@" /Blender 本机检查\nprint(1)") && EEScriptCommand(@"/cocos：本机检查") &&
           !EEScriptCommand(@"/blender-extra") && !EEScriptCommand(@"说明 /cocos 的用法"));
    VERIFY(EETestContinuity());
    VERIFY(EETestAnswerWindow());
    VERIFY(EEEffectTerms(@"终端任务 窗沿接雨") && EEEffectTerms(@"屏幕双人舞") && EEEffectTerms(@"屏幕扫雪"));
    puts("Address field routing and offline website candidate verification passed.");
    puts("Project web snapshots, consent and offline parsing passed.");
    VERIFY(EETestMemory());
    puts("Task summaries and memory permissions passed.");
    VERIFY(EETestTerminal() && EETestTerminalEditor());
    VERIFY(EETestScene());
    VERIFY(EETestSticker());
    VERIFY(EETestLogin());
    puts("Simulated login, approval, revocation and duplicate prevention passed.");
    VERIFY(EETestEffects());
    VERIFY(EETestPixelFilter());
    VERIFY(EETestAudio());
    puts("Pixel conversion, audio levels and per-effect controls passed.");
    puts("Desktop effects and local rendering passed.");
    puts("Project library, cross-application memory and terminal tasks passed.");
    VERIFY(predictions() == 0);
    VERIFY(EETestPad());
    VERIFY(EETestCenter());
    VERIFY(visionButtons()==0);
    VERIFY(EETestCrop());
    VERIFY(writingTools()==0);
    VERIFY(commandMaterials()==0);
    VERIFY(layers()==0);
    VERIFY(deepPagesAndWindow()==0);
    puts("Website documents, locked initials and repeated insertion passed.");
    puts("Control center navigation, input pad and native page layout passed.");
    EETestClient *field = [EETestClient new];
    EETestModel *model = [EETestModel new];
    EECandidates *panel = [EECandidates new];
    EEComposer *c = [[EEComposer alloc] initWithClient:field model:model panel:panel];
    VERIFY(!key(c, @"c", kVK_ANSI_C, NSEventModifierFlagCommand));
    VERIFY(typeKeys(c, @"nihaosj") && [field.marked isEqual:@"nihaosj"]);
    VERIFY(key(c, @" ", kVK_Space) && [field.inserted isEqual:@"你好世界"]);
    VERIFY(typeKeys(c, @"shi"));
    VERIFY(key(c, @"", kVK_Escape) && !field.marked.length && field.writes == 1);
    VERIFY(typeKeys(c, @"<<") && [field.inserted isEqual:@"<"]);
    VERIFY(typeKeys(c, @"<nihao") && !model.request && !field.marked.length);
    VERIFY(key(c, @" ", kVK_Space) && field.writes == 2);
    VERIFY(key(c, @">") && [model.request isEqual:@"你好"]);
    model.reply(@[@"甲", @"乙", @"丙", @"丁", @"戊", @"第六项"], @"");
    VERIFY(field.writes == 2);
    VERIFY(typeKeys(c, @"=1") && [field.inserted isEqual:@"第六项"] && field.writes == 3);
    VERIFY(typeKeys(c, @"<wo>") && [model.request isEqual:@"我"]);
    VERIFY(key(c, @"", kVK_Escape));
    model.reply(@[@"过期结果"], @"");
    VERIFY(typeKeys(c, @"X>") && [model.request isEqual:@"我X"]);
    model.reply(@[], @"模拟错误");
    VERIFY(key(c, @">") && [model.request isEqual:@"我X"]);
    [c finish:YES];
    model.reply(@[@"旧输入框的结果"], @"");
    VERIFY(!key(c, @" ", kVK_Space) && field.writes == 3);
    VERIFY(typeKeys(c, @"<AB"));
    VERIFY(key(c, @"", kVK_LeftArrow) && key(c, @"🟣") && key(c, @"", kVK_Delete));
    VERIFY(typeKeys(c, @"C>") && [model.request isEqual:@"ACB"]);
    model.reply(@[@"这是一个很长的候选，需要能够查看完整内容，确认后才会写入当前输入框。"], @"");
    panel.choose(0);
    VERIFY([field.inserted hasSuffix:@"当前输入框。"] && field.writes == 4);
    [c finish:NO];
    // Also exercise real AppKit marked text, selection replacement and cancellation
    // without asking the user to enable this input source for the offline tests.
    EETextView *editor = [[EETextView alloc] initWithFrame:NSMakeRect(0,0,440,200)];
    editor.string = @"左侧 · 右侧";
    editor.selectedRange = NSMakeRange(3,1);
    EEComposer *native = [[EEComposer alloc] initWithClient:editor model:model panel:panel];
    VERIFY(typeKeys(native, @"nihao") && editor.hasMarkedText);
    VERIFY(key(native, @" ", kVK_Space) && [editor.string isEqual:@"左侧 你好 右侧"]);
    VERIFY(typeKeys(native, @"shi") && editor.hasMarkedText);
    VERIFY(key(native, @"", kVK_Escape) && !editor.hasMarkedText && [editor.string isEqual:@"左侧 你好 右侧"]);
    VERIFY(typeKeys(native, @"<wo>") && [model.request isEqual:@"我"]);
    model.reply(@[@"甲", @"乙"], @"");
    VERIFY([editor.string isEqual:@"左侧 你好 右侧"]);
    VERIFY(key(native, @"2") && [editor.string isEqual:@"左侧 你好乙 右侧"]);
    puts("NSTextView selected text replacement, cancellation and confirmed AI result passed.");
    // Never claim the live service's connection while exercising the packaged controller.
    NSString *name = [@"EEVEE_Offline_" stringByAppendingString:NSUUID.UUID.UUIDString];
    IMKServer *server = [[IMKServer alloc] initWithName:name bundleIdentifier:NSBundle.mainBundle.bundleIdentifier];
    VERIFY(server != nil);
    // Only macOS can create the client proxy accepted by IMKInputController.
    // Exercise its entry point via the separate system test after registration.
    VERIFY(NSClassFromString(cls) == EEInputController.class);
    VERIFY([EEInputController instancesRespondToSelector:@selector(handleEvent:client:)]);
    VERIFY(EEInputController.inputMenu.numberOfItems > 5);
    VERIFY([EEInputController.inputMenu itemWithTitle:@"控制中心…"]);
    VERIFY([EEInputController.inputMenu itemWithTitle:@"学习中心…"]);
    VERIFY([EEInputController.inputMenu itemWithTitle:@"项目资料库…"]);
    VERIFY([EEInputController.inputMenu itemWithTitle:@"网站管理器…"]);
    VERIFY([EEInputController.inputMenu itemWithTitle:@"跨应用记忆…"]);
    NSMenuItem *terminalItem = [EEInputController.inputMenu itemWithTitle:EETerminalMenuTitle()];
    VERIFY([terminalItem.title hasPrefix:@"终端任务中心…"] && terminalItem.action == NSSelectorFromString(@"terminal:"));
    VERIFY([EEInputController instancesRespondToSelector:terminalItem.action]);
    NSMenuItem *desktopItem = [EEInputController.inputMenu itemWithTitle:EEDesktopMenuTitle()];
    VERIFY([desktopItem.title hasPrefix:@"桌面 AI 指令…"] && desktopItem.action == NSSelectorFromString(@"desktopCommand:"));
    VERIFY([EEInputController instancesRespondToSelector:desktopItem.action]);
    VERIFY([EEInputController.inputMenu itemWithTitle:@"输入面板…"]);
    VERIFY([EEInputController.inputMenu itemWithTitle:@"新建独立聊天…"]);
    VERIFY([EEInputController.inputMenu itemWithTitle:@"指令附当前窗口"].state == NSControlStateValueOff);
    VERIFY([EEInputController.inputMenu itemWithTitle:@"外部连接…"]);
    puts("IMKServer startup, controller class and native menu passed.");
    puts("IMK metadata, AppKit presentation, pinyin, selection, draft, retry and cancellation passed.");
    return 0;
}
