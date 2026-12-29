#import "EECompanionStore.h"
#import "EEVault.h"

using namespace EECompanion;

namespace {
NSWindow *panel;
constexpr CGFloat width = 710, height = 516;

NSTextField *label(NSView *parent, NSString *text, NSRect frame, BOOL secondary = NO) {
    NSTextField *v = [NSTextField wrappingLabelWithString:text];
    v.frame = frame;
    if (secondary) {
        v.font = [NSFont systemFontOfSize:12];
        v.textColor = NSColor.secondaryLabelColor;
    }
    [parent addSubview:v];
    return v;
}
NSPopUpButton *picker(NSView *parent, NSArray *options, NSRect frame) {
    NSPopUpButton *p = [[NSPopUpButton alloc] initWithFrame:frame pullsDown:NO];
    [p addItemsWithTitles:options];
    [parent addSubview:p];
    return p;
}
BOOL confirm(NSString *action, NSString *detail) {
    NSAlert *alert = [NSAlert new];
    alert.messageText = action;
    alert.informativeText = detail;
    [alert addButtonWithTitle:@"取消"];
    [alert addButtonWithTitle:@"确认"];
    return [alert runModal]==NSAlertSecondButtonReturn;
}
}

@interface EECompanionView : NSView <NSTableViewDelegate,NSTableViewDataSource,NSSearchFieldDelegate,NSWindowDelegate>
- (BOOL)check;
@end

@implementation EECompanionView {
    NSSegmentedControl *_tabs;
    NSView *_profile, *_history;
    NSTextField *_name, *_summary, *_status, *_count;
    NSPopUpButton *_tone, *_length;
    NSButton *_owner, *_learning, *_interactive, *_habits, *_delete, *_clear, *_save, *_forget, *_erase;
    NSSearchField *_query;
    NSTableView *_table;
    NSArray *_entries;
    NSDateFormatter *_date;
}
- (NSButton *)button:(NSView *)parent text:(NSString *)title box:(NSRect)frame action:(SEL)action check:(BOOL)check {
    NSButton *b = check ? [NSButton checkboxWithTitle:title target:self action:action] :
        [NSButton buttonWithTitle:title target:self action:action];
    b.frame = frame;
    [parent addSubview:b];
    return b;
}
- (instancetype)init {
    if (!(self=[super initWithFrame:NSMakeRect(0,0,width,height)])) return nil;
    NSInteger skin = EEVaultOffline() ? 0 : [NSUserDefaults.standardUserDefaults integerForKey:@"Skin"];
    NSImageView *portrait = [[NSImageView alloc] initWithFrame:NSMakeRect(22,443,54,54)];
    portrait.image = [NSImage imageNamed:[NSString stringWithFormat:@"Skin%ld",(long)skin]] ?: [NSImage imageNamed:@"Skin0"];
    portrait.imageScaling = NSImageScaleProportionallyUpOrDown;
    [self addSubview:portrait];
    label(self,@"伊布陪伴与记忆",NSMakeRect(86,469,285,25)).font = [NSFont boldSystemFontOfSize:18];
    label(self,@"在这台 Mac 上加密保存，两个学习开关独立生效。",NSMakeRect(86,442,353,22),YES);
    _tabs = [NSSegmentedControl segmentedControlWithLabels:@[@"主人偏好",@"长期选词"]
        trackingMode:NSSegmentSwitchTrackingSelectOne target:self action:@selector(changeTab:)];
    _tabs.frame = NSMakeRect(444,454,244,32);
    _tabs.selectedSegment = 0;
    [self addSubview:_tabs];
    _profile = [[NSView alloc] initWithFrame:NSMakeRect(23,65,664,365)];
    _history = [[NSView alloc] initWithFrame:_profile.frame];
    [self addSubview:_profile];
    [self addSubview:_history];
    [self buildProfile];
    [self buildHistory];
    _status = label(self,@"",NSMakeRect(25,13,510,39),YES);
    _save = [self button:self text:@"保存偏好" box:NSMakeRect(550,16,138,33) action:@selector(saveSettings:) check:NO];
    [self load];
    [self changeTab:nil];
    return self;
}
- (void)buildProfile {
    _interactive = [self button:_profile text:@"伊布互动" box:NSMakeRect(2,333,140,24) action:@selector(edited:) check:YES];
    label(_profile,@"打字、翻页和追问时显示本机短句。减少动态效果时只显示静态提示。",NSMakeRect(139,333,524,21),YES);
    _owner = [self button:_profile text:@"启用主人记忆" box:NSMakeRect(2,290,145,25) action:@selector(edited:) check:YES];
    label(_profile,@"普通 AI 指令可附加语气与篇幅偏好。称呼和统计不会发给模型。",NSMakeRect(139,290,524,22),YES);
    label(_profile,@"称呼",NSMakeRect(5,240,44,21));
    _name = [[NSTextField alloc] initWithFrame:NSMakeRect(49,239,143,25)];
    _name.placeholderString = @"主人";
    _name.delegate = self;
    [_profile addSubview:_name];
    label(_profile,@"语气",NSMakeRect(231,240,44,21));
    _tone = picker(_profile,tones(),NSMakeRect(270,235,124,31));
    label(_profile,@"篇幅",NSMakeRect(438,240,44,21));
    _length = picker(_profile,lengths(),NSMakeRect(481,235,181,31));
    for (NSPopUpButton *p in @[_tone,_length]) { p.target = self; p.action = @selector(edited:); }
    label(_profile,@"称呼可填 1–6 个汉字、字母或数字。留空时称你为「主人」。自动语气从温柔开始。",NSMakeRect(5,202,657,23),YES);
    _learning = [self button:_profile text:@"从收到回复的普通 AI 指令中学习" box:NSMakeRect(2,161,480,26) action:@selector(edited:) check:YES];
    label(_profile,@"只统计任务类别及明确表达的语气、篇幅要求。不会保存问题原文和回复。暂停后保留已学偏好。",NSMakeRect(5,119,654,39),YES);
    _summary = label(_profile,@"",NSMakeRect(5,49,653,63));
    _forget = [self button:_profile text:@"忘记学习记录…" box:NSMakeRect(0,2,148,32) action:@selector(forget:) check:NO];
    _erase = [self button:_profile text:@"清空并关闭…" box:NSMakeRect(153,2,138,32) action:@selector(erase:) check:NO];
}
- (void)buildHistory {
    _habits = [self button:_history text:@"按应用学习并排序本地选词" box:NSMakeRect(2,331,338,25) action:@selector(edited:) check:YES];
    _query = [[NSSearchField alloc] initWithFrame:NSMakeRect(338,330,322,27)];
    _query.placeholderString = @"查找应用标识、拼音或候选";
    _query.delegate = self;
    [_history addSubview:_query];
    label(_history,@"只记录确认的短词、应用标识、拼音、模式、次数、分数和时间。暂停后停止学习和排序，已有记录保留。\n每组最多 6 个候选，保留最近使用的 5000 组。敏感词会被过滤，处理私密内容前仍请暂停。",NSMakeRect(5,270,655,50),YES);
    NSScrollView *scroll = [[NSScrollView alloc] initWithFrame:NSMakeRect(3,76,658,190)];
    scroll.borderType = NSBezelBorder;
    scroll.hasVerticalScroller = YES;
    scroll.hasHorizontalScroller = YES;
    _table = [[NSTableView alloc] initWithFrame:scroll.contentView.bounds];
    _table.rowHeight = 24;
    _table.usesAlternatingRowBackgroundColors = YES;
    _table.allowsMultipleSelection = YES;
    _table.columnAutoresizingStyle = NSTableViewLastColumnOnlyAutoresizingStyle;
    for (NSArray *spec in @[@[@"app",@"应用",@153],@[@"keys",@"拼音",@89],@[@"mode",@"模式",@49],
                            @[@"text",@"候选",@145],@[@"count",@"次数",@45],@[@"time",@"最近使用",@122]]) {
        NSTableColumn *column = [[NSTableColumn alloc] initWithIdentifier:spec[0]];
        column.title = spec[1];
        column.minWidth = 40;
        column.width = [spec[2] doubleValue];
        [_table addTableColumn:column];
    }
    _table.delegate = self;
    _table.dataSource = self;
    scroll.documentView = _table;
    [_history addSubview:scroll];
    _date = [NSDateFormatter new];
    _date.dateStyle = NSDateFormatterShortStyle;
    _date.timeStyle = NSDateFormatterShortStyle;
    _count = label(_history,@"",NSMakeRect(5,43,654,22),YES);
    _delete = [self button:_history text:@"忘记选中…" box:NSMakeRect(0,2,120,32) action:@selector(removeRows:) check:NO];
    _clear = [self button:_history text:@"清空全部…" box:NSMakeRect(123,2,120,32) action:@selector(removeAll:) check:NO];
}
- (void)load {
    NSDictionary *s = settings();
    _name.stringValue = s[@"name"] ?: @"";
    [_tone selectItemAtIndex:[s[@"tone"] integerValue]];
    [_length selectItemAtIndex:[s[@"length"] integerValue]];
    _owner.state = [s[@"enabled"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
    _learning.state = [s[@"learning"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
    _interactive.state = [s[@"interactive"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
    _habits.state = [s[@"habits"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
    _interactive.enabled = _owner.enabled = _habits.enabled = _save.enabled = _forget.enabled = _erase.enabled = s!=nil;
    _summary.stringValue = describe();
    [self edited:nil];
    _status.stringValue = s ? @"两个页面的设置会一起保存。删除记录立即生效，个人词库不受影响。" : @"无法读取加密偏好。请检查钥匙串。";
}
- (void)edited:(id)sender {
    _learning.enabled = _tone.enabled = _length.enabled = _name.enabled =
        _owner.enabled && _owner.state==NSControlStateValueOn;
    if (sender) _status.stringValue = @"设置尚未保存。点「保存偏好」后生效。";
}
- (void)changeTab:(id)sender {
    _history.hidden = _tabs.selectedSegment==0;
    _profile.hidden = !_history.hidden;
    if (!_history.hidden) [self refreshRows];
}
- (void)saveSettings:(id)sender {
    NSString *name = [_name.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet];
    if (!save(name,_tone.indexOfSelectedItem,_length.indexOfSelectedItem,_owner.state==NSControlStateValueOn,
              _learning.state==NSControlStateValueOn,_interactive.state==NSControlStateValueOn,_habits.state==NSControlStateValueOn)) {
        _status.stringValue = @"保存失败。请检查称呼长度、字符和钥匙串。不会保存疑似敏感的称呼。";
        return;
    }
    [self load];
    _status.stringValue = @"已保存。新的偏好将用于接下来的输入。";
}
- (void)forget:(id)sender {
    if (!confirm(@"忘记偏好学习记录？",@"会重置任务、语气和篇幅计数，保留手动设置。")) return;
    if (forgetOwner(NO)) { _summary.stringValue = describe(); _status.stringValue = @"已清除偏好学习记录。"; }
    else _status.stringValue = @"无法更新偏好。请检查钥匙串。";
}
- (void)erase:(id)sender {
    if (!confirm(@"清空并关闭主人记忆？",@"将移除称呼、语气、篇幅、学习记录和未保存的偏好改动。保留已保存的互动设置及长期选词。")) return;
    if (forgetOwner(YES)) { [self load]; _status.stringValue = @"主人记忆已清空并关闭。"; }
    else _status.stringValue = @"无法更新偏好。请检查钥匙串。";
}
- (void)refreshRows {
    _entries = records(_query.stringValue);
    [_table deselectAll:nil];
    [_table reloadData];
    _delete.enabled = NO;
    _clear.enabled = _entries && (_entries.count || _query.stringValue.length);
    _count.stringValue = _entries ? [NSString stringWithFormat:@"显示 %lu 条记录 · 按住 ⌘ 可多选",(unsigned long)_entries.count] :
        @"无法读取长期选词，原文件已保留。请检查钥匙串。";
}
- (void)controlTextDidChange:(NSNotification *)note {
    if (note.object==_query) [self refreshRows]; else [self edited:_name];
}
- (NSInteger)numberOfRowsInTableView:(NSTableView *)table { return _entries.count; }
- (NSView *)tableView:(NSTableView *)table viewForTableColumn:(NSTableColumn *)column row:(NSInteger)row {
    id value = _entries[row][column.identifier];
    NSString *text = [column.identifier isEqual:@"time"] ?
        [_date stringFromDate:[NSDate dateWithTimeIntervalSince1970:[value doubleValue]]] : [value description];
    NSTextField *view = [table makeViewWithIdentifier:column.identifier owner:self];
    if (!view) {
        view = [NSTextField labelWithString:@""];
        view.identifier = column.identifier;
        view.lineBreakMode = NSLineBreakByTruncatingTail;
        view.font = [NSFont systemFontOfSize:12];
    }
    view.stringValue = text;
    view.toolTip = text;
    return view;
}
- (void)tableViewSelectionDidChange:(NSNotification *)note { _delete.enabled = _table.numberOfSelectedRows>0; }
- (void)removeRows:(id)sender {
    if (!_table.numberOfSelectedRows || !confirm(@"忘记选中的长期选词？",@"同一候选在其他软件或拼音下的记录会保留。")) return;
    BOOL ok = forgetRows([_entries objectsAtIndexes:_table.selectedRowIndexes]);
    [self refreshRows];
    _status.stringValue = ok ? @"已忘记选中记录。" : @"无法删除。请检查钥匙串。";
}
- (void)removeAll:(id)sender {
    if (!confirm(@"清空全部长期选词？",@"包含搜索未显示的记录。手动词条、原有选词偏好和主人记忆会保留。")) return;
    BOOL ok = clearRows();
    [self refreshRows];
    _status.stringValue = ok ? @"长期选词已清空。" : @"无法清空。请检查钥匙串。";
}
- (void)windowWillClose:(NSNotification *)note { if (note.object==panel) panel = nil; }
- (BOOL)check {
    _tabs.selectedSegment = 1;
    [self changeTab:nil];
    if (!_profile.hidden || _history.hidden || !_entries) return NO;
    for (NSView *box in @[self,_profile,_history])
        for (NSView *v in box.subviews) if (!NSContainsRect(NSInsetRect(box.bounds,-2,-2),v.frame)) return NO;
    return YES;
}
@end

BOOL EECompanion::testPanel() {
    return EEVaultOffline() && [[EECompanionView new] check];
}

void EEManageCompanion(void) {
    if (EEVaultOffline()) return;
    if (!panel) {
        panel = [[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,width,height)
            styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskMiniaturizable
            backing:NSBackingStoreBuffered defer:NO];
        panel.title = @"伊布陪伴与记忆";
        panel.releasedWhenClosed = NO;
        panel.restorable = NO;
        panel.sharingType = NSWindowSharingNone;
        EECompanionView *content = [EECompanionView new];
        panel.contentView = content;
        panel.delegate = content;
        [panel center];
    }
    [NSApp activateIgnoringOtherApps:YES];
    [panel makeKeyAndOrderFront:nil];
}
