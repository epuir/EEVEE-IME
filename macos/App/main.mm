#import "EEComposer.h"
#import "EEAddress.h"
#import "EEAddressRecent.h"
#import "EEContinuity.h"
#import "EEAnswerWindow.h"
#import "EEShortcuts.h"
#import "EEFieldHint.h"
#import "EECompanion.h"
#import "EEPad.h"
#import "EEInputController.h"
#import "EECandidates.h"
#import "EEModel.h"
#import "EEProfiles.h"
#import "EESheets.h"
#import "EEActivation.h"
#import "EEChat.h"
#import "EEWork.h"
#import "EEControlCenter.h"
#import "EEEffects.h"
#import "EELogin.h"
#import "EEProjects.h"
#import "EECompletion.h"
#import "EELexicon.h"
#import <Carbon/Carbon.h>
#include <cstdio>
#include <cstring>

NSInteger EESelfTest(void);

namespace {
NSUserDefaults *settings() { return NSUserDefaults.standardUserDefaults; }
NSMenuItem *option(NSMenu *menu, NSString *title, SEL action, BOOL checked = NO) {
    NSMenuItem *item = [menu addItemWithTitle:title action:action keyEquivalent:@""];
    item.state = checked ? NSControlStateValueOn : NSControlStateValueOff;
    return item;
}
void notice(NSString *message) {
    NSAlert *alert = [NSAlert new];
    alert.messageText = message;
    [alert runModal];
}
// The accessory app has no storyboard. Supply the standard responder-chain
// commands so settings fields and the chat editor accept keyboard shortcuts.
void editingCommands() {
    NSMenu *bar = [[NSMenu alloc] initWithTitle:@"EEVEE"];
    NSMenu *edit = [[NSMenu alloc] initWithTitle:@"编辑"];
    [edit addItemWithTitle:@"剪切" action:@selector(cut:) keyEquivalent:@"x"];
    [edit addItemWithTitle:@"拷贝" action:@selector(copy:) keyEquivalent:@"c"];
    [edit addItemWithTitle:@"粘贴" action:@selector(paste:) keyEquivalent:@"v"];
    [edit addItemWithTitle:@"全选" action:@selector(selectAll:) keyEquivalent:@"a"];
    [edit addItem:NSMenuItem.separatorItem];
    [edit addItemWithTitle:@"关闭窗口" action:@selector(performClose:) keyEquivalent:@"w"];
    [bar addItemWithTitle:@"编辑" action:nullptr keyEquivalent:@""].submenu = edit;
    NSApp.mainMenu = bar;
}
}
void EEConfigureAPI(void) {
    [NSApp activateIgnoringOtherApps:YES];
    NSAlert *alert = [NSAlert new];
    alert.messageText = @"AI 指令 · 兼容 API";
    alert.informativeText = @"指令、聊天、手动补全及主动附加的图片会发送到下方服务。自动补全、参考前文、截图和查单需另行开启。密钥存入本机钥匙串，地址不变时可留空沿用。";
    NSView *form = [[NSView alloc] initWithFrame:NSMakeRect(0,0,390,112)];
    NSTextField *url = [NSTextField textFieldWithString:[EEModel apiEndpoint] ?: @""];
    url.placeholderString = @"https://…/v1/chat/completions";
    NSTextField *model = [NSTextField textFieldWithString:[EEModel apiModel] ?: @""];
    model.placeholderString = @"服务商提供的模型名称";
    NSSecureTextField *secret = [[NSSecureTextField alloc] initWithFrame:NSZeroRect];
    secret.placeholderString = @"API Key";
    NSArray *labels = @[@"完整地址", @"模型", @"密钥"];
    NSArray<NSTextField *> *fields = @[url, model, secret];
    for (NSUInteger i=0; i<fields.count; ++i) {
        CGFloat y = 80 - i * 36;
        NSTextField *label = [NSTextField labelWithString:labels[i]];
        label.frame = NSMakeRect(0,y+3,69,20);
        [form addSubview:label];
        fields[i].frame = NSMakeRect(72,y,315,26);
        [form addSubview:fields[i]];
    }
    alert.accessoryView = form;
    [alert addButtonWithTitle:@"保存并启用"];
    [alert addButtonWithTitle:@"取消"];
    alert.window.initialFirstResponder = url;
    while ([alert runModal] == NSAlertFirstButtonReturn) {
        NSError *error = nil;
        if ([EEModel configureAPIEndpoint:url.stringValue model:model.stringValue
                                      key:secret.stringValue error:&error]) break;
        alert.informativeText = error.localizedDescription;
    }
    secret.stringValue = @"";
    EEPreferencesChanged();
}

@implementation EEInputController {
    EEComposer *_composer;
}
- (NSUInteger)recognizedEvents:(id)sender { return NSEventMaskKeyDown; }
- (BOOL)handleEvent:(NSEvent *)event client:(id)sender {
    if (!sender || event.type != NSEventTypeKeyDown || NSApp.modalWindow) return NO;
    EEHideFieldHint();
    if (IsSecureEventInputEnabled()) {
        EEComposer *old=_composer;
        _composer=nil;
        @try { [old finish:NO]; } @catch (NSException *exception) {}
        return NO;
    }
    BOOL pad = EEShortcutMatches(EEShortcutPad,event);
    BOOL projects = EEShortcutMatches(EEShortcutProjects,event);
    BOOL terminal = EEShortcutMatches(EEShortcutTerminal,event);
    BOOL sites = EEShortcutMatches(EEShortcutSites,event);
    BOOL memory = EEShortcutMatches(EEShortcutMemory,event);
    if ((pad || projects || terminal || sites || memory || EEShortcutMatches(EEShortcutCenter,event)) &&
        ![settings() boolForKey:@"EEDisableCenterKeys"]) {
        if (!event.isARepeat) {
            NSRunningApplication *origin = pad ? NSWorkspace.sharedWorkspace.frontmostApplication : nil;
            [self endSession];
            dispatch_async(dispatch_get_main_queue(), ^{
                if (projects) EEOpenProjects();
                else if (terminal) EEOpenTerminal(nil);
                else if (sites) EEOpenSites();
                else if (memory) EEOpenMemory();
                else {
                    if (pad) EEPadBindFocusedTarget(origin);
                    EEOpenCenter(pad);
                }
            });
        }
        return YES;
    }
    if (!_composer) {
        _composer = [[EEComposer alloc] initWithClient:sender model:[EEModel new] panel:[EECandidates new]];
    }
    @try {
        return [_composer handle:event];
    } @catch (NSException *exception) {
        // A client can disappear between an IMK event and a text operation.
        _composer = nil;
        return NO;
    }
}
- (void)endSession {
    EEComposer *old = _composer;
    _composer = nil;
    @try { [old finish:YES]; } @catch (NSException *exception) {}
}
- (void)deactivateServer:(id)sender {
    [self endSession];
    [super deactivateServer:sender];
}
- (void)inputControllerWillClose {
    [self endSession];
    [super inputControllerWillClose];
}
- (void)commitComposition:(id)sender { [self endSession]; }
- (void)hidePalettes {
    [self endSession];
    [super hidePalettes];
}
+ (NSMenu *)inputMenu {
    NSMenu *menu = [[NSMenu alloc] initWithTitle:@"EEVEE"];
    menu.autoenablesItems = NO;
    option(menu, @"控制中心…", @selector(center:));
    option(menu, @"输入面板…", @selector(pad:));
    option(menu, @"项目资料库…", @selector(projects:));
    option(menu, @"表格与公式…", @selector(sheets:));
    option(menu, @"网站管理器…", @selector(sites:));
    option(menu, @"官网记忆…", @selector(officialSites:));
    option(menu, @"记住当前网页…", @selector(rememberPage:));
    option(menu, @"网页短期记忆…", @selector(recentPages:));
    option(menu, @"同一输入框续问", @selector(continuity:), EESameFieldEnabled());
    option(menu, @"手动补全参考较长前文", @selector(longPrefix:), EELongPrefixEnabled());
    option(menu, @"清空临时记录…", @selector(clearTemporary:));
    option(menu, @"主人记忆与偏好…", @selector(companion:));
    option(menu, @"快捷键…", @selector(shortcuts:));
    option(menu, @"跨应用记忆…", @selector(memory:));
    option(menu, @"终端任务中心…", @selector(terminal:));
    option(menu, @"桌面特效…", @selector(effects:));
    option(menu, @"系统拼音自动补全", @selector(toggleAuto:), EEAutoEnabled(NO));
    [menu addItem:NSMenuItem.separatorItem];
    option(menu, @"英文直通", @selector(toggleLatin:), [settings() boolForKey:@"Latin"]);
    option(menu, @"中文标点", @selector(togglePunctuation:), [settings() boolForKey:@"ChinesePunctuation"]);
    option(menu, @"记住本机选词", @selector(toggleLearning:), [settings() boolForKey:@"Learn"]);
    option(menu, @"清空选词记录…", @selector(clearLearning:));
    NSMenu *skins = [[NSMenu alloc] initWithTitle:@"外观"];
    skins.autoenablesItems = NO;
    NSInteger idx = 0;
    for (NSString *name in EESkins()) {
        NSMenuItem *s = option(skins, name, @selector(skin:), EESkinIndex() == idx);
        s.tag = idx++;
    }
    option(menu, @"外观", nullptr).submenu = skins;
    [menu addItem:NSMenuItem.separatorItem];
    option(menu, @"新建独立聊天…", @selector(openChat:));
    option(menu, @"指令附当前窗口", @selector(toggleWindow:), EEAttachWindow());
    option(menu, @"外部连接…", @selector(workSettings:));
    [menu addItem:NSMenuItem.separatorItem];
    option(menu, @"使用 Codex", @selector(codex:), ![EEModel usesAPI]);
    option(menu, @"模型配置与思考强度…", @selector(profiles:));
    option(menu, @"联通 Codex 对话…", @selector(codexLinks:));
    option(menu, @"设置兼容 API…", @selector(apiSettings:), [EEModel usesAPI]);
    if ([EEModel apiEndpoint].length) option(menu, @"移除 API 配置…", @selector(forget:));
    [menu addItem:NSMenuItem.separatorItem];
    option(menu, @"输入帮助…", @selector(help:));
    return menu;
}
- (NSMenu *)menu { return [EEInputController inputMenu]; }
- (void)center:(id)sender { [self endSession]; EEOpenCenter(NO); }
- (void)pad:(id)sender { [self endSession]; EEOpenCenter(YES); }
- (void)projects:(id)sender { [self endSession]; EEOpenProjects(); }
- (void)sheets:(id)sender { [self endSession]; EEOpenSheets(@""); }
- (void)sites:(id)sender { [self endSession]; EEOpenSites(); }
- (void)officialSites:(id)sender { [self endSession]; EEManageAddressMemory(); }
- (void)rememberPage:(id)sender { [self endSession]; EERememberCurrentPage(); }
- (void)recentPages:(id)sender { [self endSession]; EEManageRecentPages(); }
- (void)continuity:(id)sender { [self endSession]; EEToggleSameField(); }
- (void)longPrefix:(id)sender { [self endSession]; EEToggleLongPrefix(); }
- (void)clearTemporary:(id)sender {
    [self endSession];
    [NSApp activateIgnoringOtherApps:YES];
    NSAlert *a=[NSAlert new];
    a.messageText=@"关闭独立预览，清空补全前文、同框问答和网页短期记忆？";
    a.informativeText=@"已保存的任务问答和独立聊天窗口仍会保留。";
    [a addButtonWithTitle:@"取消"]; [a addButtonWithTitle:@"清空"];
    if ([a runModal]==NSAlertSecondButtonReturn) {
        [EEAnswerWindow closeAll]; EEClearTemporaryHistory();
    }
}
- (void)companion:(id)sender { [self endSession]; EEManageCompanion(); }
- (void)shortcuts:(id)sender { [self endSession]; EEOpenShortcuts(); }
- (void)memory:(id)sender { [self endSession]; EEOpenMemory(); }
- (void)terminal:(id)sender { [self endSession]; EEOpenTerminal(nil); }
- (void)effects:(id)sender { [self endSession]; EEOpenEffects(@""); }
- (void)toggleAuto:(id)sender { [self endSession]; EEToggleAuto(NO); }
- (void)openChat:(id)sender { [self endSession]; [EEChat open]; }
- (void)toggleWindow:(id)sender { [self endSession]; EEToggleWindow(); }
- (void)workSettings:(id)sender { [self endSession]; [EEWork settings]; }
- (void)toggleLatin:(id)sender {
    [self endSession];
    [settings() setBool:![settings() boolForKey:@"Latin"] forKey:@"Latin"];
}
- (void)togglePunctuation:(id)sender {
    [settings() setBool:![settings() boolForKey:@"ChinesePunctuation"] forKey:@"ChinesePunctuation"];
}
- (void)toggleLearning:(id)sender {
    [settings() setBool:![settings() boolForKey:@"Learn"] forKey:@"Learn"];
    EEPreferencesChanged();
}
- (void)clearLearning:(id)sender {
    [NSApp activateIgnoringOtherApps:YES];
    NSAlert *alert = [NSAlert new];
    alert.messageText = @"清空本机所有拼音选词记录？";
    [alert addButtonWithTitle:@"取消"];
    [alert addButtonWithTitle:@"清空"];
    if ([alert runModal] == NSAlertSecondButtonReturn) { EEClearLearning(); EEPreferencesChanged(); }
}
- (void)skin:(id)sender {
    NSMenuItem *item = [sender isKindOfClass:NSDictionary.class] ?
        [(NSDictionary *)sender objectForKey:(NSString *)kIMKCommandMenuItemName] : sender;
    if (![item isKindOfClass:NSMenuItem.class] || item.tag < 0 || item.tag >= (NSInteger)EESkins().count) return;
    [settings() setInteger:item.tag forKey:@"Skin"];
    [_composer refresh];
}
- (void)codex:(id)sender { [self endSession]; [EEModel useCodex]; EEPreferencesChanged(); }
- (void)profiles:(id)sender { [self endSession]; EEOpenProfiles(); }
- (void)codexLinks:(id)sender { [self endSession]; EEOpenCodexLinks(); }
- (void)showPreferences:(id)sender { [self center:sender]; }
- (void)apiSettings:(id)sender { [self endSession]; EEConfigureAPI(); }
- (void)forget:(id)sender { [self endSession]; EEForgetAPI(); }
- (void)help:(id)sender { EEShowHelp(); }
@end

void EEForgetAPI(void) {
    [NSApp activateIgnoringOtherApps:YES];
    NSAlert *alert = [NSAlert new];
    alert.messageText = @"移除 API 配置和钥匙串密钥，切回 Codex？";
    [alert addButtonWithTitle:@"取消"];
    [alert addButtonWithTitle:@"移除"];
    if ([alert runModal] == NSAlertSecondButtonReturn && ![EEModel forgetAPIKey]) notice(@"钥匙串密钥未能移除。");
    EEPreferencesChanged();
}
void EEShowHelp(void) {
    [NSApp activateIgnoringOtherApps:YES];
    notice(@"EEVEE 输入法 · macOS 预览版\n\n⌃, 打开控制中心，⌃⌥J 打开输入面板，⌃⌥M 打开项目资料库，⌃⌥T 打开终端任务中心。全拼、简拼可以混用。空格或 1–5 选词，回车保留拼音，− 和 = 翻页。\n\n拼音默认本地处理。F2 锁定简拼中的字，F3 全部解锁。⌃G 发送拼音、标准候选和锁定字。⌃⇧G 预览当前窗口，确认后发送图文。6、7 选择 AI 建议。停顿自动补全和参考前文请在「AI 能力」分别开启。\n\n输入 < 开始 AI 指令，按 > 生成候选或按 ⌘↩ 进入独立聊天。输入 << 可打出 <。\n\n<查项目 关键词> 预览本机资料，<终端任务 需求> 打开草稿。<桌面特效 飘雪> 打开本机预览。收藏命令或特效后可设置登录自启。\n\n项目网页自动读取和跨应用记忆的 AI 自动整理都需要另行授权。\n\n「工作空间」可查需求、Bug、迭代和详情。授权 AI 查单和指令截图后，可在单聊中问「他还有什么任务」。");
}

int main(int argc, const char *argv[]) {
    @autoreleasepool {
        [NSApplication sharedApplication];
        if (argc == 2 && !strcmp(argv[1], "--check-selected")) {
            [NSApp finishLaunching];
            return EECheckSelected();
        }
        if (argc == 2 && (!strcmp(argv[1], "--enable-input-source") ||
                          !strcmp(argv[1], "--check-input-source"))) {
            [NSApp finishLaunching];
            return EERunActivation(!strcmp(argv[1], "--enable-input-source"));
        }
        if (!EELoadPinyin()) { fprintf(stderr, "Missing EEVEE dictionary\n"); return 1; }
        editingCommands();
        if (argc == 2 && !strcmp(argv[1], "--self-test")) return (int)EESelfTest();
        [NSNotificationCenter.defaultCenter addObserverForName:EEModelProfileChanged object:nil
            queue:NSOperationQueue.mainQueue usingBlock:^(NSNotification *change) {
                (void)change;
                [EEAnswerWindow closeAll];
                EEClearTemporaryHistory();
                EECancelAddress();
            }];
        EEPrepareCenter();
        NSBundle *bundle = NSBundle.mainBundle;
        NSString *name = [bundle objectForInfoDictionaryKey:@"InputMethodConnectionName"];
        IMKServer *server __attribute__((objc_precise_lifetime)) =
            [[IMKServer alloc] initWithName:name bundleIdentifier:bundle.bundleIdentifier];
        if (!server) return 1;
        EEWatchLogin();
        EEStartProjectWeb();
        [NSApp run];
    }
    return 0;
}
