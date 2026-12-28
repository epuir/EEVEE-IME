#import "EECandidates.h"
#import "EEComposer.h"
#import "EEModel.h"
#import <Carbon/Carbon.h>
#include <cstdio>

@interface EETestClient : NSObject
@property(nonatomic, copy) NSString *marked;
@property(nonatomic, copy) NSString *inserted;
@property(nonatomic) NSUInteger writes;
@end
@implementation EETestClient
- (NSString *)bundleIdentifier { return @"org.example.Offline"; }
- (NSRange)selectedRange { return NSMakeRange(0,0); }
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
@end
@implementation EETestModel
- (void)answer:(NSString *)prompt application:(NSString *)app
    completion:(void (^)(NSArray<NSString *> *, NSString *))completion {
    self.request = prompt;
    self.reply = completion;
}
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

NSInteger EESelfTest(void) {
    NSString *cls = [NSBundle.mainBundle objectForInfoDictionaryKey:@"InputMethodServerControllerClass"];
    VERIFY([NSClassFromString(cls) isSubclassOfClass:IMKInputController.class]);
    for (NSUInteger i = 0; i < EESkins().count; ++i) {
        NSString *name = [NSString stringWithFormat:@"Skin%lu", (unsigned long)i];
        VERIFY([NSImage imageNamed:name].size.width > 0);
    }
    NSUserDefaults *defaults = NSUserDefaults.standardUserDefaults;
    [defaults removeVolatileDomainForName:NSArgumentDomain];
    [defaults setVolatileDomain:@{@"Learn":@NO, @"Latin":@NO} forName:NSArgumentDomain];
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
    IMKInputController *ime = [[NSClassFromString(cls) alloc] initWithServer:server delegate:nil client:editor];
    VERIFY(ime != nil && ime.menu.numberOfItems > 5);
    VERIFY(([ime recognizedEvents:editor] & NSEventMaskKeyDown) != 0);
    editor.string = @"";
    NSString *letters = @"nihao ";
    unsigned short codes[] = {kVK_ANSI_N, kVK_ANSI_I, kVK_ANSI_H, kVK_ANSI_A, kVK_ANSI_O, kVK_Space};
    for (NSUInteger i=0; i<letters.length; ++i) {
        NSString *letter = [letters substringWithRange:NSMakeRange(i,1)];
        NSEvent *event = [NSEvent keyEventWithType:NSEventTypeKeyDown location:NSZeroPoint
            modifierFlags:0 timestamp:0 windowNumber:0 context:nil characters:letter
            charactersIgnoringModifiers:letter isARepeat:NO keyCode:codes[i]];
        VERIFY([ime handleEvent:event client:editor]);
    }
    VERIFY(!editor.hasMarkedText && [editor.string isEqual:@"你好"]);
    [ime inputControllerWillClose];
    puts("IMKServer, input menu and packaged IMKInputController -> NSTextView: nihao -> 你好 passed.");
    puts("IMK metadata, AppKit presentation, pinyin, selection, draft, retry and cancellation passed.");
    return 0;
}
