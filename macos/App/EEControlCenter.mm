#import "EEControlCenter.h"
#import "EECandidates.h"
#import "EECompletion.h"
#import "EEChat.h"
#import "EESticker.h"
#import "EELexicon.h"
#import "EEModel.h"
#import "EEProfiles.h"
#import "EEPad.h"
#import "EEWork.h"
#import "EEWorkspace.h"
#import "EEProjects.h"
#import "EESites.h"
#import "EEShortcuts.h"
#import "EEDesktopShortcut.h"
#import "EECommandLimits.h"
#import "EEFieldHint.h"
#import "EECompanion.h"
#import "EEMemory.h"
#import "EETerminal.h"
#import "EEEffects.h"
#import "EEEffectsCanvas.h"
#import "EEVault.h"
#import "EESheets.h"
#import "EESharing.h"
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

namespace {
// Stored start-page indices must remain stable across upgrades.
enum Page : NSInteger { HomePage, PadPage, ChatsPage, WorkspacePage, LexiconPage, InputPage, AI, StylePage, GeneralPage,
                        ProjectsPage, MemoryPage, TerminalPage, SitesPage, LearningPage };
NSArray<NSString *> *titles() {
    return @[@"伊布小屋", @"输入面板", @"AI 对话", @"工作空间", @"伊布记忆",
             @"输入设置", @"AI 能力", @"外观", @"通用设置", @"项目资料库", @"跨应用记忆", @"指令中心", @"网站管理", @"学习中心"];
}
// Stable page identifiers are independent of where an entry is presented.
NSArray<NSNumber *> *primaryPages() {
    return @[@(HomePage),@(ChatsPage),@(TerminalPage),@(WorkspacePage),@(SitesPage)];
}
NSArray<NSNumber *> *workspacePages() {
    return @[@(ProjectsPage),@(MemoryPage),@(LexiconPage)];
}
NSArray<NSNumber *> *settingsPages() {
    return @[@(InputPage),@(AI),@(StylePage),@(GeneralPage)];
}
NSArray<NSString *> *symbols() {
    return @[@"house", @"keyboard", @"bubble.left.and.bubble.right", @"briefcase", @"books.vertical",
             @"character.cursor.ibeam", @"sparkles", @"paintpalette", @"gearshape", @"folder", @"rectangle.connected.to.line.below", @"terminal", @"globe", @"graduationcap"];
}
NSUserDefaults *prefs() { return NSUserDefaults.standardUserDefaults; }
NSString *version() { return [NSBundle.mainBundle objectForInfoDictionaryKey:@"CFBundleShortVersionString"]; }
NSImage *skin(NSInteger i) { return [NSImage imageNamed:[NSString stringWithFormat:@"Skin%ld",(long)i]]; }
void appearance() {
    NSInteger mode = [prefs() integerForKey:@"EEAppearance"];
    NSApp.appearance = mode == 1 ? [NSAppearance appearanceNamed:NSAppearanceNameAqua] :
                     mode == 2 ? [NSAppearance appearanceNamed:NSAppearanceNameDarkAqua] : nil;
}
NSRect rect(NSView *view, CGFloat x, CGFloat top, CGFloat width, CGFloat height) {
    return NSMakeRect(x,NSHeight(view.bounds)-top-height,width,height);
}
NSTextField *text(NSView *base, NSString *value, CGFloat x, CGFloat top, CGFloat width,
                  CGFloat size = 13, BOOL muted = NO) {
    NSTextField *s = [NSTextField labelWithString:value];
    s.frame = rect(base,x,top,width,size+8);
    s.autoresizingMask = NSViewMinYMargin | NSViewWidthSizable;
    s.font = [NSFont systemFontOfSize:size weight:muted ? NSFontWeightRegular : NSFontWeightSemibold];
    s.textColor = muted ? NSColor.secondaryLabelColor : NSColor.labelColor;
    s.lineBreakMode = NSLineBreakByTruncatingTail;
    s.toolTip = value;
    [base addSubview:s];
    return s;
}
void tile(NSView *base, CGFloat y, CGFloat height) {
    NSBox *box = [[NSBox alloc] initWithFrame:rect(base,0,y,NSWidth(base.bounds),height)];
    box.boxType = NSBoxCustom;
    box.titlePosition = NSNoTitle;
    box.cornerRadius = 11;
    box.borderWidth = 1;
    box.borderColor = NSColor.separatorColor;
    box.fillColor = NSColor.controlBackgroundColor;
    box.autoresizingMask = NSViewMinYMargin | NSViewWidthSizable;
    [base addSubview:box];
}
NSButton *button(NSView *base, id target, SEL action, NSString *title,
                 CGFloat x, CGFloat y, CGFloat width, NSInteger tag = 0) {
    NSButton *b = [NSButton buttonWithTitle:title target:target action:action];
    b.frame = rect(base,x,y,width,32);
    b.tag = tag;
    b.autoresizingMask = NSViewMinYMargin | NSViewMaxXMargin;
    [base addSubview:b];
    return b;
}
NSStatusItem *status;
}
#include "EELearning.inc"

@interface EEHub : NSWindowController <NSWindowDelegate>
- (void)show:(NSInteger)index;
- (BOOL)checkPages;
- (void)statusIcon;
@end

@implementation EEHub {
    NSView *_page, *_padPage;
    NSImageView *_portrait;
    NSTextField *_heading, *_subtitle;
    NSMutableArray<NSButton *> *_navigation;
    NSPopUpButton *_excluded;
    NSButton *_settings, *_stickers, *_newChat;
    BOOL _settingsExpanded;
    NSInteger _index;
}
- (instancetype)init {
    NSWindow *w = [[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,852,554)
        styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskMiniaturizable|NSWindowStyleMaskResizable
        backing:NSBackingStoreBuffered defer:NO];
    if (!(self = [super initWithWindow:w])) return nil;
    w.contentMinSize = NSMakeSize(812,529);
    w.title = @"EEVEE 控制中心";
    w.delegate = self;
    w.releasedWhenClosed = NO;
    w.restorable = NO;
    w.sharingType = NSWindowSharingNone;
    NSView *root = w.contentView;
    NSVisualEffectView *sidebar = [[NSVisualEffectView alloc] initWithFrame:NSMakeRect(0,0,184,554)];
    sidebar.material = NSVisualEffectMaterialSidebar;
    sidebar.blendingMode = NSVisualEffectBlendingModeBehindWindow;
    sidebar.autoresizingMask = NSViewHeightSizable | NSViewMaxXMargin;
    [root addSubview:sidebar];
    _portrait = [[NSImageView alloc] initWithFrame:rect(sidebar,13,14,50,50)];
    _portrait.autoresizingMask = NSViewMinYMargin;
    _portrait.imageScaling = NSImageScaleProportionallyUpOrDown;
    [sidebar addSubview:_portrait];
    text(sidebar,@"EEVEE",70,18,106,18);
    text(sidebar,[@"Mac · " stringByAppendingString:version()],70,41,108,11,YES);
    _navigation = [NSMutableArray array];
    NSArray<NSNumber *> *primaryEntries=primaryPages(), *workspaceEntries=workspacePages(), *settingEntries=settingsPages();
    for (NSInteger i=0; i<(NSInteger)titles().count; ++i) {
        NSButton *b=nil;
        if (i==PadPage || i==LearningPage) {
            BOOL help=i==LearningPage;
            b=button(root,self,help ? @selector(moreHelp:) : @selector(navigate:),
                     help ? @"帮助 ▾" : titles()[i],help ? 754 : 448,13,help ? 78 : 104,i);
            b.autoresizingMask=NSViewMinYMargin|NSViewMinXMargin;
            b.toolTip=help ? @"学习中心、任务示例、快捷键和使用帮助" : @"打开输入面板";
            b.accessibilityLabel=help ? @"帮助菜单" : titles()[i];
        } else {
            NSUInteger slot=[primaryEntries indexOfObject:@(i)];
            NSUInteger child=[workspaceEntries indexOfObject:@(i)];
            NSUInteger setting=[settingEntries indexOfObject:@(i)];
            BOOL primary=slot!=NSNotFound;
            CGFloat x=primary ? 10 : 23;
            b=button(sidebar,self,i==TerminalPage ? @selector(desktopCommand:) : @selector(navigate:),
                     titles()[i],x,0,174-x,i);
            if (primary) b.frame=rect(sidebar,x,77+34*slot,174-x,32);
            else if (child!=NSNotFound) b.frame=rect(sidebar,x,257+30*child,174-x,28);
            else if (setting!=NSNotFound) {
                b.frame=NSMakeRect(x,49+31*(settingEntries.count-1-setting),174-x,29);
                b.autoresizingMask=NSViewMaxYMargin|NSViewMaxXMargin;
            }
            b.hidden=!primary;
            b.bezelStyle=NSBezelStyleRecessed;
            b.alignment=NSTextAlignmentLeft;
            b.font=[NSFont systemFontOfSize:primary ? 14 : 13 weight:primary ? NSFontWeightSemibold : NSFontWeightRegular];
            if (i==TerminalPage) b.toolTip=@"打开 AI 指令、当前任务、最近记录和收藏";
            if (i==WorkspacePage) b.toolTip=@"任务查询、项目资料库、跨应用记忆和伊布记忆";
        }
        [b setButtonType:NSButtonTypePushOnPushOff];
        b.image=[NSImage imageWithSystemSymbolName:symbols()[i] accessibilityDescription:nil];
        b.imagePosition=NSImageLeading;
        b.imageScaling=NSImageScaleProportionallyDown;
        [_navigation addObject:b];
    }
    _settings=button(sidebar,self,@selector(toggleSettings:),@"设置",10,0,164);
    _settings.frame=NSMakeRect(10,11,164,32);
    _settings.autoresizingMask=NSViewMaxYMargin|NSViewMaxXMargin;
    _settings.alignment=NSTextAlignmentLeft;
    _settings.bezelStyle=NSBezelStyleRecessed;
    _settings.font=[NSFont systemFontOfSize:14 weight:NSFontWeightSemibold];
    _settings.image=[NSImage imageWithSystemSymbolName:@"gearshape" accessibilityDescription:nil];
    _settings.imagePosition=NSImageLeading;
    [self expandSettings:NO];
    _heading=text(root,@"",208,13,234,23);
    _subtitle=text(root,@"",209,48,617,12,YES);
    _stickers=button(root,self,@selector(stickers:),@"表情包",552,13,84);
    _newChat=button(root,self,@selector(newChat:),@"新建聊天",636,13,118);
    _stickers.autoresizingMask=_newChat.autoresizingMask=NSViewMinYMargin|NSViewMinXMargin;
    _stickers.toolTip=@"查看本机收藏，按主题搜索表情包";
    _newChat.toolTip=@"新建独立聊天";
    [w center];
    return self;
}
- (void)expandSettings:(BOOL)open {
    _settingsExpanded=open;
    _settings.title=open ? @"设置  ▾" : @"设置  ▸";
    _settings.toolTip=open ? @"收起设置" : @"展开输入设置、AI 能力、外观与通用设置";
    _settings.accessibilityLabel=open ? @"设置，已展开" : @"设置，已收起";
    for (NSNumber *p in settingsPages()) _navigation[p.integerValue].hidden=!open;
}
- (void)toggleSettings:(id)sender { [self expandSettings:!_settingsExpanded]; }
- (void)statusIcon {
    if ([prefs() boolForKey:@"EEHideMenuIcon"]) {
        if (status) [NSStatusBar.systemStatusBar removeStatusItem:status];
        status = nil;
        return;
    }
    if (!status) status = [NSStatusBar.systemStatusBar statusItemWithLength:NSSquareStatusItemLength];
    status.button.target = self;
    status.button.action = @selector(statusClick:);
    [status.button sendActionOn:NSEventMaskLeftMouseUp|NSEventMaskRightMouseUp];
    status.button.toolTip = @"单击打开 EEVEE 控制中心，右键查看常用工具";
    NSImage *icon = [skin(EESkinIndex()) copy];
    icon.size = NSMakeSize(20,20);
    status.button.image = icon;
}
- (void)openHome:(id)sender { EEOpenCenter(NO); }
- (void)desktopCommand:(id)sender {
    // The command hub keeps its active editor and generation queue. Switching
    // to it must not discard an in-progress workspace query or input draft.
    _navigation[TerminalPage].state=_page && _index==TerminalPage ? NSControlStateValueOn : NSControlStateValueOff;
    EEOpenDesktopCommand();
}
- (void)stickers:(id)sender { EEOpenStickers(@""); }
- (void)quickPanel:(id)sender { EEOpenCenter(YES); }
- (void)workspace:(id)sender { [self show:WorkspacePage]; [NSApp activateIgnoringOtherApps:YES]; [self.window makeKeyAndOrderFront:nil]; }
- (void)sample:(NSMenuItem *)sender {
    if (sender.tag==0) EEOpenEffects(@"飘雪");
    else if (sender.tag==1) EEOpenEffects(@"倒计时 10 秒");
    else if (sender.tag==2) EETerminalDraft(@"列出磁盘可用空间，不改动任何文件。");
    else if (sender.tag==3) EETerminalDraft(@"统计当前目录中文件的数量和总大小，只显示结果。");
}
- (NSMenu *)helpMenu {
    NSMenu *menu=[[NSMenu alloc] initWithTitle:@"帮助"];
    auto add=^(NSString *title,SEL action) {
        NSMenuItem *item=[menu addItemWithTitle:title action:action keyEquivalent:@""];
        item.target=self;
        return item;
    };
    add(@"学习中心",@selector(learn:));
    NSMenu *samples=[[NSMenu alloc] initWithTitle:@"任务示例"];
    NSArray *examples=@[@"预览桌面飘雪",@"预览倒计时",@"草稿 · 磁盘空间",@"草稿 · 文件统计"];
    for (NSInteger i=0;i<(NSInteger)examples.count;i++) {
        if (i==2) [samples addItem:NSMenuItem.separatorItem];
        NSMenuItem *sample=[samples addItemWithTitle:examples[i] action:@selector(sample:) keyEquivalent:@""];
        sample.target=self;
        sample.tag=i;
    }
    add(@"任务示例",nullptr).submenu=samples;
    add(@"快捷键…",@selector(shortcuts:));
    [menu addItem:NSMenuItem.separatorItem];
    add(@"使用帮助",@selector(help:));
    add(@"项目指南 ↗",@selector(guide:));
    return menu;
}
- (void)moreHelp:(NSButton *)sender {
    sender.state=_index==LearningPage ? NSControlStateValueOn : NSControlStateValueOff;
    [[self helpMenu] popUpMenuPositioningItem:nil atLocation:NSMakePoint(0,0) inView:sender];
}
- (void)terminalList:(id)sender { EEOpenTerminal(nil); }
- (void)recentAnswer:(id)sender {
    NSString *source=[sender isKindOfClass:NSMenuItem.class] ? [sender representedObject] : nil;
    [EEChat resumeLatestFrom:source ?: @"eevee.chat"];
}
- (void)quickProjects:(id)sender { EEOpenProjects(); }
- (void)quickSites:(id)sender { EEOpenSites(); }
- (void)quickMemory:(id)sender { EEOpenMemory(); }
- (void)statusClick:(NSStatusBarButton *)sender {
    NSEvent *event=NSApp.currentEvent;
    if (event.type!=NSEventTypeRightMouseUp && !(event.modifierFlags&NSEventModifierFlagControl)) {
        [self openHome:sender];
        return;
    }
    NSMenu *menu=[[NSMenu alloc] initWithTitle:@"EEVEE"];
    auto add=^(NSString *title,SEL action) {
        NSMenuItem *item=[menu addItemWithTitle:title action:action keyEquivalent:@""];
        item.target=self;
        return item;
    };
    add(@"打开控制中心",@selector(openHome:));
    add(@"输入面板",@selector(quickPanel:));
    add(@"表情包与收藏…",@selector(stickers:));
    [menu addItem:NSMenuItem.separatorItem];
    add(@"新建独立聊天…",@selector(newChat:));
    add(@"继续最近的任务问答",@selector(recentAnswer:)).representedObject=NSWorkspace.sharedWorkspace.frontmostApplication.bundleIdentifier;
    [menu addItem:NSMenuItem.separatorItem];
    add(EEDesktopMenuTitle(),@selector(desktopCommand:));
    add(EETerminalMenuTitle(),@selector(terminalList:));
    [menu addItem:NSMenuItem.separatorItem];
    add(@"工作空间",@selector(workspace:));
    add(@"项目资料库…",@selector(quickProjects:));
    add(@"网站管理器…",@selector(quickSites:));
    add(@"跨应用记忆…",@selector(quickMemory:));
    [menu addItem:NSMenuItem.separatorItem];
    add(@"帮助",nullptr).submenu=[self helpMenu];
    [menu popUpMenuPositioningItem:nil atLocation:NSMakePoint(0,NSHeight(sender.bounds)) inView:sender];
}
- (void)help:(id)sender { EEShowHelp(); }
- (void)learn:(id)sender { EEOpenLearning(); }
- (void)navigate:(NSButton *)sender { [self show:sender.tag]; }
- (void)newChat:(id)sender { [EEChat open]; }
- (void)windowWillClose:(NSNotification *)notification {
    [_page removeFromSuperview];
    _page = nil;
    _padPage = nil;
    _excluded = nil;
}
- (void)windowDidBecomeKey:(NSNotification *)notification {
    if (_page && (_index==ChatsPage || _index==HomePage || _index==InputPage || _index==GeneralPage || _index==AI)) [self show:_index];
}
- (void)show:(NSInteger)index {
    if (index < 0 || index >= (NSInteger)titles().count) index = HomePage;
    BOOL setting=[settingsPages() containsObject:@(index)];
    if (!_page || index!=_index) [self expandSettings:setting];
    _index = index;
    BOOL workspace=index==WorkspacePage || [workspacePages() containsObject:@(index)];
    for (NSNumber *p in workspacePages()) _navigation[p.integerValue].hidden=!workspace;
    for (NSButton *b in _navigation) {
        b.state=b.tag==index ? NSControlStateValueOn : NSControlStateValueOff;
        b.contentTintColor=b.tag==index || (workspace && b.tag==WorkspacePage) ? NSColor.controlAccentColor : nil;
    }
    _settings.contentTintColor=setting ? NSColor.controlAccentColor : nil;
    _heading.stringValue = titles()[index];
    _heading.toolTip=_heading.stringValue;
    _subtitle.stringValue = @[@"输入与服务概览", @"可复制输出，快捷键打开时可确认回填到原输入框",
        @"仅显示仍然打开的会话，关闭窗口后丢弃内容", @"只读查询 · 手动查询仅在本机显示",
        @"个人词库与选词记录保存在这台 Mac 上", @"键盘行为与补全例外", @"⌃G 文字补全 · ⌃⇧G 预览窗口，确认后再发送",
        @"选择候选窗主题和应用配色", @"启动、快捷键与应用信息",
        @"绑定资料后可本机检索，发送命中片段前会请你确认", @"只在授权的应用间使用同一任务的摘要和近期记录",
        @"点「AI 指令」创建绘图程序或 zsh 任务，运行前请核对脚本", @"收藏、拼接网页或生成文档，导出前请核对内容",
        @"从三步入门开始，也可以直接查教程或做练习"][index];
    NSString *firstTip=teach::hint(index);
    if (firstTip) _subtitle.stringValue=firstTip;
    _subtitle.toolTip=_subtitle.stringValue;
    _portrait.image = skin(EESkinIndex());
    [_page removeFromSuperview];
    _excluded = nil;
    NSView *base = self.window.contentView;
    NSRect frame = NSMakeRect(208,20,NSWidth(base.bounds)-232,NSHeight(base.bounds)-94);
    if (index==PadPage) {
        if (!_padPage) _padPage = EEPadPage(frame);
        _page = _padPage;
        _page.frame = frame;
    }
    else if (index==LexiconPage) _page = EELexiconPage(frame);
    else if (index==WorkspacePage) _page = EEWorkspacePage(frame);
    else if (index==ProjectsPage) _page = EEProjectsPage(frame);
    else if (index==SitesPage) _page = EESitesPage(frame);
    else if (index==MemoryPage) _page = EEMemoryPage(frame);
    else if (index==TerminalPage) _page = EETerminalPage(frame);
    else if (index==LearningPage) {
        EELearningView *learning=[[EELearningView alloc] initWithFrame:frame];
        __weak EEHub *weak=self;
        learning.openPage=^(NSInteger destination) { [weak show:destination]; };
        _page=learning;
    }
    else _page = [[NSView alloc] initWithFrame:frame];
    _page.autoresizingMask = NSViewWidthSizable|NSViewHeightSizable;
    [base addSubview:_page];
    switch (index) {
        case HomePage: [self home]; break;
        case InputPage: [self input]; break;
        case AI: [self ai]; break;
        case ChatsPage: [self chats]; break;
        case StylePage: [self style]; break;
        case GeneralPage: [self general]; break;
    }
}
- (void)row:(CGFloat)y title:(NSString *)name detail:(NSString *)detail {
    tile(_page,y,64);
    CGFloat width = NSWidth(_page.bounds)-188;
    text(_page,name,16,y+10,width,14);
    text(_page,detail,16,y+33,width,12,YES);
}
- (void)link:(CGFloat)y title:(NSString *)label to:(NSInteger)page {
    button(_page,self,@selector(navigate:),label,NSWidth(_page.bounds)-144,y+16,130,page)
        .autoresizingMask = NSViewMinYMargin | NSViewMinXMargin;
}
- (void)home {
    CGFloat w = NSWidth(_page.bounds);
    tile(_page,0,114);
    NSImageView *hero = [[NSImageView alloc] initWithFrame:rect(_page,15,11,90,90)];
    hero.image = skin(EESkinIndex());
    hero.imageScaling = NSImageScaleProportionallyUpOrDown;
    hero.autoresizingMask = NSViewMinYMargin;
    [_page addSubview:hero];
    text(_page,[NSString stringWithFormat:@"%@  ·  %@",EESkins()[EESkinIndex()],
        [prefs() boolForKey:@"Latin"] ? @"英文直通" : @"中文混拼"],122,17,w-142,19);
    text(_page,EEAutoEnabled(NO) ? @"本地快选和 AI 停顿补全已开启" : @"普通拼音在本机处理，按 ⌃G 手动请求补全",122,45,w-142,13,YES);
    button(_page,self,@selector(navigate:),@"打开输入面板",116,70,128,PadPage);
    button(_page,self,@selector(navigate:),@"更换外观",249,70,100,StylePage);
    button(_page,self,@selector(navigate:),[NSString stringWithFormat:@"终端 %lu 项 · 特效 %lu 项",
        (unsigned long)EETerminalRunning(),(unsigned long)EEActiveEffects()],358,70,194,TerminalPage);
    [self row:126 title:EEProviderLabel() detail:EEAttachWindow() ? @"AI 指令已开启窗口截图" : @"AI 指令不自动截图"];
    [self link:126 title:@"管理 AI 能力" to:AI];
    [self row:200 title:@"AI 对话" detail:[NSString stringWithFormat:@"当前有 %lu 个独立聊天窗口",(unsigned long)EEChat.activeRooms.count]];
    [self link:200 title:@"查看会话" to:ChatsPage];
    [self row:274 title:@"工作空间" detail:@"检索项目文件，或在本机查询需求和 Bug"];
    [self link:274 title:@"项目资料库" to:ProjectsPage];
    [self row:348 title:@"跨应用记忆" detail:@"固定任务，管理 AI 整理和选词的使用范围"];
    [self link:348 title:@"管理任务记忆" to:MemoryPage];
}
- (void)setting:(CGFloat)y title:(NSString *)title detail:(NSString *)hint key:(NSString *)key on:(BOOL)enabled {
    [self row:y title:title detail:hint];
    NSSwitch *s = [[NSSwitch alloc] initWithFrame:rect(_page,NSWidth(_page.bounds)-65,y+18,47,28)];
    s.identifier = key;
    s.accessibilityLabel = title;
    s.state = enabled ? NSControlStateValueOn : NSControlStateValueOff;
    s.target = self;
    s.action = @selector(toggle:);
    s.autoresizingMask = NSViewMinYMargin | NSViewMinXMargin;
    [_page addSubview:s];
}
- (void)toggle:(NSSwitch *)sender {
    NSString *key = sender.identifier;
    if ([key isEqual:@"system"]) EEToggleAuto(NO);
    else if ([key isEqual:@"pad"]) EEToggleAuto(YES);
    else if ([key isEqual:@"context"]) EEToggleContext();
    else if ([key isEqual:@"shot"]) EEToggleWindow();
    else if ([key isEqual:@"fieldHint"]) EEToggleFieldHint();
    else {
        BOOL on = sender.state == NSControlStateValueOn;
        if ([key isEqual:@"EEHideMenuIcon"] || [key isEqual:@"EEDisableCenterKeys"]) on = !on;
        [prefs() setBool:on forKey:key];
        [self statusIcon];
        EEPreferencesChanged();
    }
    [self show:_index];
}
- (NSPopUpButton *)popup:(CGFloat)y items:(NSArray<NSString *> *)items selected:(NSInteger)index tag:(NSInteger)tag {
    NSPopUpButton *p = [[NSPopUpButton alloc] initWithFrame:rect(_page,NSWidth(_page.bounds)-157,y+16,143,32) pullsDown:NO];
    [p addItemsWithTitles:items];
    [p selectItemAtIndex:index>=0 && index<(NSInteger)items.count ? index : 0];
    p.tag = tag;
    p.target = self;
    p.action = @selector(pick:);
    p.autoresizingMask = NSViewMinYMargin | NSViewMinXMargin;
    [_page addSubview:p];
    return p;
}
- (void)pick:(NSPopUpButton *)sender {
    NSInteger i = sender.indexOfSelectedItem;
    if (i<0) return;
    if (sender.tag == AI) [prefs() setInteger:[@[@300,@600,@900,@1200,@1500,@2000][i] integerValue] forKey:@"EEPauseMillis"];
    if (sender.tag == -1) [EEModel setManualThinking:i];
    if (sender.tag == GeneralPage) [prefs() setInteger:i forKey:@"EEStartPage"];
    if (sender.tag == StylePage) { [prefs() setInteger:i forKey:@"EEAppearance"]; appearance(); }
    EEPreferencesChanged();
}
- (void)ai {
    CGFloat w = NSWidth(_page.bounds);
    tile(_page,0,83);
    text(_page,[@"当前服务   " stringByAppendingString:EEProviderLabel()],16,10,w-28,14);
    // At minimum size the DeepSeek menu starts at x=423.
    button(_page,self,@selector(codex:),@"使用 Codex",10,40,102).enabled = EEModel.usesAPI;
    button(_page,self,@selector(profiles:),@"模型管理器…",113,40,110);
    button(_page,self,@selector(api:),@"新增连接…",224,40,98);
    button(_page,self,@selector(codexLinks:),@"联通对话…",323,40,98);
    if (EEModel.deepSeekWriting && [EEModel.apiModel isEqual:@"deepseek-v4-pro"]) {
        [self popup:24 items:@[@"⌃G 关闭思考",@"⌃G 轻量思考",@"⌃G 深度思考",@"⌃G 最高思考"]
            selected:[EEModel manualThinking] tag:-1];
    }
    [self setting:93 title:@"系统拼音自动补全" detail:@"停顿后发送拼音、标准候选和锁定字，时长与面板共用" key:@"system" on:EEAutoEnabled(NO)];
    [self setting:162 title:@"输入面板自动补全" detail:@"仅在控制中心的输入面板内生效" key:@"pad" on:EEAutoEnabled(YES)];
    [self setting:231 title:@"允许补全参考前文" detail:@"默认最多 512 字，手动长前文在输入法菜单另行开启" key:@"context" on:EEContextEnabled()];
    [self setting:300 title:@"指令附当前窗口" detail:@"仅主动提交指令时截图，查单按需识别单聊标题" key:@"shot" on:EEAttachWindow()];
    [self setting:369 title:@"复杂终端任务自动分工" detail:@"确认后由主模型判断是否分成 2–3 个模块协作"
        key:@"EEAutoTerminalTeam" on:[prefs() boolForKey:@"EEAutoTerminalTeam"]];
    button(_page,self,@selector(commandLimit:),@"命令长度上限…",w-214,385,136)
        .autoresizingMask=NSViewMinYMargin|NSViewMinXMargin;
    NSInteger delay = [@[@300,@600,@900,@1200,@1500,@2000] indexOfObject:@((NSInteger)(EEPauseSeconds()*1000+0.5))];
    NSPopUpButton *pause=[self popup:93 items:@[@"停顿 0.3 秒",@"停顿 0.6 秒",@"停顿 0.9 秒",@"停顿 1.2 秒",@"停顿 1.5 秒",@"停顿 2 秒"] selected:delay tag:AI];
    pause.frame=rect(_page,w-214,109,136,32);
    pause.accessibilityLabel=@"系统拼音和输入面板自动补全停顿时长";
    pause.toolTip=@"继续打字、翻页或选词时，取消正在等待的补全";
}
- (void)commandLimit:(id)sender {
    NSAlert *a=[NSAlert new];
    a.messageText=@"命令长度上限";
    a.informativeText=@"终端任务与 Cocos Console 共用。请输入 512 到 200000 的整数，按 UTF-16 单元计。zsh 另有 32 KiB 上限。超长命令会被拒绝，已保存的内容会保留。";
    NSTextField *field=[NSTextField textFieldWithString:[NSString stringWithFormat:@"%lu",(unsigned long)EECommandLimit()]];
    field.frame=NSMakeRect(0,0,230,24);
    a.accessoryView=field;
    [a addButtonWithTitle:@"保存"];
    [a addButtonWithTitle:@"取消"];
    a.window.initialFirstResponder=field;
    while ([a runModal]==NSAlertFirstButtonReturn) {
        NSInteger value=field.integerValue;
        if (value>0 && EECheckedLimit(value)==(NSUInteger)value &&
            [field.stringValue isEqual:[NSString stringWithFormat:@"%ld",(long)value]]) {
            [prefs() setInteger:value forKey:@"EECommandLimit"];
            return;
        }
        a.messageText=@"请填写 512 至 200000 之间的整数";
        NSBeep();
    }
}
- (void)api:(id)sender { EEConfigureAPI(); [self show:AI]; }
- (void)profiles:(id)sender { EEOpenProfiles(); [self show:AI]; }
- (void)codexLinks:(id)sender { EEOpenCodexLinks(); [self show:AI]; }
- (void)codex:(id)sender { [EEModel useCodex]; EEPreferencesChanged(); [self show:AI]; }
- (void)forget:(id)sender { EEForgetAPI(); [self show:AI]; }
- (void)shortcuts:(id)sender { EEOpenShortcuts(); }
- (void)companion:(id)sender { EEManageCompanion(); }
- (void)input {
    [self setting:0 title:@"英文直通" detail:@"英文模式仍可输入 < 发起 AI 指令" key:@"Latin" on:[prefs() boolForKey:@"Latin"]];
    [self setting:65 title:@"中文标点" detail:@"使用中文逗号、句号、括号和其他常用符号" key:@"ChinesePunctuation" on:[prefs() boolForKey:@"ChinesePunctuation"]];
    [self setting:130 title:@"记住本机选词" detail:@"在「伊布记忆」中管理选词、组词和连续联想" key:@"Learn" on:[prefs() boolForKey:@"Learn"]];
    [self setting:195 title:@"点击输入框时提示用途" detail:@"需辅助功能授权。仅本机识别控件，不读取输入内容" key:@"fieldHint" on:EEFieldHintEnabled()];
    button(_page,self,@selector(navigate:),@"管理词库",0,261,150,LexiconPage);
    button(_page,self,@selector(companion:),@"主人记忆与偏好…",153,261,198);
    button(_page,self,@selector(shortcuts:),@"快捷键…",354,261,150);
    tile(_page,300,122);
    text(_page,@"不使用 AI 拼音补全的应用",16,311,480,14);
    text(_page,@"常见终端和密码管理器默认禁用。下列应用禁用手动、截图及自动补全。",16,337,532,12,YES);
    NSArray *items = [prefs() stringArrayForKey:@"EEExcludedApps"];
    _excluded = [[NSPopUpButton alloc] initWithFrame:rect(_page,14,365,NSWidth(_page.bounds)-239,30) pullsDown:NO];
    [_excluded addItemsWithTitles:items.count ? items : @[@"未添加额外应用"]];
    _excluded.enabled = items.count>0;
    _excluded.autoresizingMask = NSViewMinYMargin|NSViewWidthSizable;
    [_page addSubview:_excluded];
    for (NSInteger i=0;i<2;++i) {
        NSButton *b = button(_page,self,@selector(editExclusions:),i ? @"移除" : @"添加应用…",NSWidth(_page.bounds)-218+108*i,362,100,i);
        b.autoresizingMask = NSViewMinYMargin|NSViewMinXMargin;
        b.enabled = !i || items.count;
    }
}
- (void)editExclusions:(NSButton *)sender {
    NSMutableArray *items = [[prefs() stringArrayForKey:@"EEExcludedApps"] mutableCopy] ?: [NSMutableArray array];
    if (sender.tag) [items removeObject:_excluded.titleOfSelectedItem];
    else {
        NSOpenPanel *p = [NSOpenPanel openPanel];
        p.allowedContentTypes = @[UTTypeApplicationBundle];
        p.directoryURL = [NSURL fileURLWithPath:@"/Applications" isDirectory:YES];
        p.allowsMultipleSelection = YES;
        p.prompt = @"排除补全";
        if ([p runModal] != NSModalResponseOK) return;
        for (NSURL *url in p.URLs) {
            NSString *identifier = [NSBundle bundleWithURL:url].bundleIdentifier;
            if (identifier.length && ![items containsObject:identifier]) [items addObject:identifier];
        }
    }
    [prefs() setObject:items forKey:@"EEExcludedApps"];
    EEPreferencesChanged();
    [self show:InputPage];
}
- (void)style {
    [self row:0 title:@"显示模式" detail:@"同时应用到控制中心、聊天窗口和候选窗"];
    [self popup:0 items:@[@"跟随系统",@"浅色",@"深色"] selected:[prefs() integerForKey:@"EEAppearance"] tag:StylePage];
    CGFloat w = NSWidth(_page.bounds);
    for (NSInteger i=0; i<(NSInteger)EESkins().count; i++) {
        CGFloat col = (w-24)/3;
        NSButton *b = button(_page,self,@selector(selectSkin:),EESkins()[i],0,0,col,i);
        b.frame = rect(_page,(col+12)*(i%3),82+116*(i/3),col,103);
        b.bezelStyle = NSBezelStyleRegularSquare;
        b.autoresizingMask = NSViewMinYMargin | NSViewWidthSizable | NSViewMinXMargin | NSViewMaxXMargin;
        b.image = skin(i);
        b.imagePosition = NSImageAbove;
        b.imageScaling = NSImageScaleProportionallyUpOrDown;
        if (i==EESkinIndex()) {
            b.title = [@"✓  " stringByAppendingString:b.title];
            b.contentTintColor = NSColor.controlAccentColor;
        }
    }
}
- (void)selectSkin:(NSButton *)sender {
    [prefs() setInteger:sender.tag forKey:@"Skin"];
    [self statusIcon];
    EEPreferencesChanged();
    [self show:StylePage];
}
- (void)chats {
    NSArray<EEChat *> *rooms = EEChat.activeRooms;
    [self row:0 title:@"独立聊天" detail:@"列表不展示消息正文。"];
    button(_page,self,@selector(recentAnswer:),@"继续最近的任务问答",NSWidth(_page.bounds)-328,16,178)
        .autoresizingMask = NSViewMinYMargin|NSViewMinXMargin;
    button(_page,self,@selector(newChat:),@"新建聊天",NSWidth(_page.bounds)-144,16,130)
        .autoresizingMask = NSViewMinYMargin|NSViewMinXMargin;
    if (!rooms.count) {
        text(_page,@"还没有打开的对话",8,116,540,18);
        text(_page,@"在指令草稿中按 ⌘↩，可以把问题带进新的聊天窗口。",8,153,540,13,YES);
        return;
    }
    NSScrollView *scroll = [[NSScrollView alloc] initWithFrame:NSMakeRect(0,0,NSWidth(_page.bounds),NSHeight(_page.bounds)-79)];
    scroll.hasVerticalScroller = YES;
    scroll.drawsBackground = NO;
    scroll.autoresizingMask = NSViewWidthSizable|NSViewHeightSizable;
    NSView *list = [[NSView alloc] initWithFrame:NSMakeRect(0,0,scroll.contentSize.width,MAX(rooms.count*71,scroll.contentSize.height))];
    list.autoresizingMask = NSViewWidthSizable;
    for (NSUInteger i=0; i<rooms.count; ++i) {
        NSWindow *win = rooms[i].window;
        NSInteger number = win.windowNumber;
        CGFloat y = i*71;
        tile(list,y,63);
        text(list,[NSString stringWithFormat:@"会话 %lu   ·   %@",(unsigned long)i+1,win.title],16,y+21,NSWidth(list.bounds)-160);
        button(list,self,@selector(frontChat:),@"继续对话",NSWidth(list.bounds)-123,y+16,110,number)
            .autoresizingMask = NSViewMinYMargin|NSViewMinXMargin;
    }
    scroll.documentView = list;
    [_page addSubview:scroll];
    [list scrollPoint:NSMakePoint(0,NSHeight(list.bounds))];
}
- (void)frontChat:(NSButton *)sender {
    for (EEChat *room in EEChat.activeRooms) if (room.window.windowNumber == sender.tag) {
        [room.window makeKeyAndOrderFront:nil];
        return;
    }
    [self show:ChatsPage];
}
- (void)general {
    [self row:0 title:@"打开控制中心时" detail:@"此设置不影响直接打开输入面板的快捷键"];
    [self popup:0 items:titles() selected:[prefs() integerForKey:@"EEStartPage"] tag:GeneralPage];
    [self setting:76 title:@"显示菜单栏图标" detail:@"点按伊布打开控制中心，也可使用系统输入法菜单"
        key:@"EEHideMenuIcon" on:![prefs() boolForKey:@"EEHideMenuIcon"]];
    [self setting:152 title:@"控制中心快捷键" detail:@"包含桌面 AI 指令全局快捷键，可在「输入设置」调整按键"
        key:@"EEDisableCenterKeys" on:![prefs() boolForKey:@"EEDisableCenterKeys"]];
    [self row:228 title:@"输入与选词帮助" detail:@"查看拼音、AI 指令、补全和只读查询的使用方法"];
    button(_page,self,@selector(help:),@"使用帮助",NSWidth(_page.bounds)-144,244,130)
        .autoresizingMask = NSViewMinYMargin|NSViewMinXMargin;
    [self row:304 title:[@"EEVEE macOS 预览版  " stringByAppendingString:version()] detail:@"打开 GitHub 查看当前分支、安装步骤与测试说明"];
    button(_page,self,@selector(guide:),@"项目指南 ↗",NSWidth(_page.bounds)-144,320,130)
        .autoresizingMask = NSViewMinYMargin|NSViewMinXMargin;
}
- (void)guide:(id)sender {
    [NSWorkspace.sharedWorkspace openURL:[NSURL URLWithString:@"https://github.com/epuir/EEVEE-IME/blob/macos/macos/README.md"]];
}
- (BOOL)checkNavigation {
    // Validate the default, workspace and expanded drawer together, including
    // the smallest supported window. Opening menus does not run their actions.
    if (_navigation.count!=14 || primaryPages().count!=5 || _stickers.action!=@selector(stickers:) ||
        _navigation[TerminalPage].action!=@selector(desktopCommand:)) return NO;
    NSMenu *menu=[self helpMenu];
    if (![menu itemWithTitle:@"学习中心"] || ![menu itemWithTitle:@"快捷键…"] ||
        [menu itemWithTitle:@"任务示例"].submenu.numberOfItems<4) return NO;
    [self show:HomePage];
    if (_settingsExpanded) return NO;
    for (NSNumber *p in primaryPages()) if (_navigation[p.integerValue].hidden) return NO;
    for (NSNumber *p in workspacePages()) if (!_navigation[p.integerValue].hidden) return NO;
    for (NSNumber *p in settingsPages()) if (!_navigation[p.integerValue].hidden) return NO;
    [self show:WorkspacePage];
    [self toggleSettings:nil];
    for (NSNumber *p in workspacePages()) if (_navigation[p.integerValue].hidden) return NO;
    for (NSNumber *p in settingsPages()) if (_navigation[p.integerValue].hidden) return NO;
    NSArray<NSButton *> *buttons=[_navigation arrayByAddingObjectsFromArray:@[_settings,_newChat,_stickers]];
    for (NSButton *b in buttons) {
        if (!NSContainsRect(NSInsetRect(b.superview.bounds,-1,-1),b.frame)) return NO;
        for (NSButton *other in buttons) {
            if (b!=other && b.superview==other.superview && NSIntersectsRect(b.frame,other.frame)) {
                NSLog(@"Overlapping control center entries %@ and %@",b.title,other.title);
                return NO;
            }
        }
    }
    [self toggleSettings:nil];
    return !_settingsExpanded && _index==WorkspacePage && _navigation[GeneralPage].hidden;
}
- (BOOL)checkPagesAtSize:(NSSize)size {
    [self.window setContentSize:size];
    if (![self checkNavigation]) return NO;
    for (NSInteger i=0;i<(NSInteger)titles().count;++i) {
        [self show:i];
        [_page setNeedsLayout:YES];
        [_page layoutSubtreeIfNeeded];
        if (!_page.subviews.count || !NSEqualRects(_page.frame,NSMakeRect(208,20,size.width-232,size.height-94)) ||
            _navigation[i].hidden || _navigation[i].state!=NSControlStateValueOn) return NO;
        if (i==LearningPage && ![(EELearningView *)_page checks]) return NO;
        for (NSView *v in _page.subviews) {
            if (!v.hidden && !NSContainsRect(NSInsetRect(_page.bounds,-2,-2),v.frame)) {
                NSLog(@"Control center page %ld contains an out-of-bounds %@ at %@",(long)i,v.class,NSStringFromRect(v.frame));
                return NO;
            }
        }
    }
    return YES;
}
- (BOOL)checkPages {
    if (![self checkPagesAtSize:NSMakeSize(852,554)] || ![self checkPagesAtSize:self.window.contentMinSize]) return NO;
    [self windowWillClose:[NSNotification notificationWithName:NSWindowWillCloseNotification object:self.window]];
    return !_page;
}
@end

namespace { EEHub *hub; }
void EEPrepareCenter(void) {
    appearance();
    EEStartFieldHint();
    hub = [EEHub new];
    [hub statusIcon];
    [NSNotificationCenter.defaultCenter addObserverForName:NSApplicationWillTerminateNotification
        object:NSApp queue:nil usingBlock:^(__unused NSNotification *note){
            EEStopProjectWeb();
            EEStopFieldHint();
            EEStopEffects();
            EETerminalShutdown();
        }];
}
static void showCenter(NSInteger page) {
    if (!hub) EEPrepareCenter();
    [hub show:page];
    [NSApp activateIgnoringOtherApps:YES];
    [hub.window makeKeyAndOrderFront:nil];
}
void EEOpenCenter(BOOL inputPad) {
    if (!inputPad && ![prefs() boolForKey:@"EEGuideWelcomed"] && !EEVaultOffline()) {
        [prefs() setBool:YES forKey:@"EEGuideWelcomed"];
        NSString *marker=[NSHomeDirectory() stringByAppendingPathComponent:@"Library/Application Support/EEVEE/Welcome"];
        if (![prefs() objectForKey:@"EEStartPage"] && [NSFileManager.defaultManager fileExistsAtPath:marker]) {
            showCenter(LearningPage); return;
        }
    }
    showCenter(inputPad ? (NSInteger)PadPage : [prefs() integerForKey:@"EEStartPage"]);
}
void EEOpenLearning(void) { showCenter(LearningPage); }
void EEOpenProjects(void) { showCenter(ProjectsPage); }
void EEOpenSites(void) { showCenter(SitesPage); }
void EEOpenMemory(void) { showCenter(MemoryPage); }
void EEOpenTerminal(NSString *request) {
    if (!request.length) { EEOpenTerminalList(); return; }
    showCenter(TerminalPage);
    EETerminalDraft(request);
}
BOOL EETestCenter(void) {
    EEHub *offline = [EEHub new];
    return [offline checkPages];
}
