#import "EEShortcuts.h"
#import "EEVault.h"
#import <Carbon/Carbon.h>
#include <array>
#include <algorithm>

namespace {
using Key = NSUInteger;
constexpr Key ctrl=NSEventModifierFlagControl, opt=NSEventModifierFlagOption;
constexpr Key shift=NSEventModifierFlagShift, cmd=NSEventModifierFlagCommand;
constexpr Key mask=ctrl|opt|shift|cmd;
enum Scope { Typing=1, Draft=2, Pad=4, IME=Typing|Draft };
struct Command {
    NSString *name;
    NSString *title;
    int scope;
    Key initial;
};
const Command commands[]={
    {@"center",@"打开控制中心",IME,ctrl|kVK_ANSI_Comma},
    {@"pad",@"打开输入面板",IME,ctrl|opt|kVK_ANSI_J},
    {@"projects",@"打开项目资料库",IME,ctrl|opt|kVK_ANSI_M},
    {@"terminal",@"打开终端任务中心",IME|Pad,ctrl|opt|kVK_ANSI_T},
    {@"sites",@"打开网站管理器",IME,ctrl|opt|kVK_ANSI_W},
    {@"memory",@"打开跨应用记忆",IME,ctrl|opt|kVK_ANSI_R},
    {@"desktop",@"桌面 AI 指令",IME|Pad,ctrl|opt|kVK_ANSI_K},
    {@"latin",@"切换中英文",IME,ctrl|kVK_ANSI_Semicolon},
    {@"complete",@"智能补全",IME|Pad,ctrl|kVK_ANSI_G},
    {@"vision",@"截图辅助补全",IME,ctrl|shift|kVK_ANSI_G},
    {@"typingMode",@"切换混拼和简拼",IME,kVK_Tab},
    {@"lock",@"锁定选字",Typing,kVK_F2},
    {@"unlock",@"解除全部锁定",Typing,kVK_F3},
    {@"chat",@"进入独立聊天",Draft,cmd|kVK_Return},
    {@"padMode",@"面板切换混拼和简拼",Pad,ctrl|kVK_ANSI_M}
};
static_assert(sizeof(commands)/sizeof(commands[0])==EEShortcutCount);
using Keys=std::array<Key,EEShortcutCount>;
NSString *const preference=@"EEShortcutsV1";

Keys defaults() {
    Keys result{};
    for (int i=0;i<EEShortcutCount;++i) result[i]=commands[i].initial;
    return result;
}
Key eventKey(NSEvent *event) {
    unsigned short code=event.keyCode;
    if (code==kVK_ANSI_KeypadEnter) code=kVK_Return;
    return (event.modifierFlags&mask)|code;
}
NSString *keyName(Key code) {
    // Physical ANSI positions are independent of the currently active IME.
    static NSDictionary<NSNumber *,NSString *> *names=@{
        @(kVK_Return):@"↩",@(kVK_Escape):@"Esc",@(kVK_Tab):@"Tab",@(kVK_Space):@"空格",
        @(kVK_LeftArrow):@"←",@(kVK_RightArrow):@"→",@(kVK_DownArrow):@"↓",@(kVK_UpArrow):@"↑",
        @(kVK_Home):@"Home",@(kVK_End):@"End",@(kVK_PageUp):@"PgUp",@(kVK_PageDown):@"PgDn",
        @(kVK_Delete):@"退格",@(kVK_ForwardDelete):@"Del",
        @(kVK_ANSI_A):@"A",@(kVK_ANSI_B):@"B",@(kVK_ANSI_C):@"C",@(kVK_ANSI_D):@"D",
        @(kVK_ANSI_E):@"E",@(kVK_ANSI_F):@"F",@(kVK_ANSI_G):@"G",@(kVK_ANSI_H):@"H",
        @(kVK_ANSI_I):@"I",@(kVK_ANSI_J):@"J",@(kVK_ANSI_K):@"K",@(kVK_ANSI_L):@"L",
        @(kVK_ANSI_M):@"M",@(kVK_ANSI_N):@"N",@(kVK_ANSI_O):@"O",@(kVK_ANSI_P):@"P",
        @(kVK_ANSI_Q):@"Q",@(kVK_ANSI_R):@"R",@(kVK_ANSI_S):@"S",@(kVK_ANSI_T):@"T",
        @(kVK_ANSI_U):@"U",@(kVK_ANSI_V):@"V",@(kVK_ANSI_W):@"W",@(kVK_ANSI_X):@"X",
        @(kVK_ANSI_Y):@"Y",@(kVK_ANSI_Z):@"Z",@(kVK_ANSI_0):@"0",@(kVK_ANSI_1):@"1",
        @(kVK_ANSI_2):@"2",@(kVK_ANSI_3):@"3",@(kVK_ANSI_4):@"4",@(kVK_ANSI_5):@"5",
        @(kVK_ANSI_6):@"6",@(kVK_ANSI_7):@"7",@(kVK_ANSI_8):@"8",@(kVK_ANSI_9):@"9",
        @(kVK_ANSI_Comma):@",",@(kVK_ANSI_Period):@".",@(kVK_ANSI_Slash):@"/",
        @(kVK_ANSI_Minus):@"-",@(kVK_ANSI_Equal):@"=",@(kVK_ANSI_Semicolon):@";",
        @(kVK_ANSI_Quote):@"'",@(kVK_ANSI_Grave):@"`",@(kVK_ANSI_Backslash):@"\\",
        @(kVK_ANSI_LeftBracket):@"[",@(kVK_ANSI_RightBracket):@"]",
        @(kVK_F1):@"F1",@(kVK_F2):@"F2",@(kVK_F3):@"F3",@(kVK_F4):@"F4",
        @(kVK_F5):@"F5",@(kVK_F6):@"F6",@(kVK_F7):@"F7",@(kVK_F8):@"F8",
        @(kVK_F9):@"F9",@(kVK_F10):@"F10",@(kVK_F11):@"F11",@(kVK_F12):@"F12"
    };
    return names[@(code)] ?: @"";
}
NSString *label(Key key) {
    return [NSString stringWithFormat:@"%@%@%@%@%@",key&ctrl ? @"⌃" : @"",key&opt ? @"⌥" : @"",
        key&shift ? @"⇧" : @"",key&cmd ? @"⌘" : @"",keyName(key&0xff)];
}
NSString *scene(int i) {
    if (i==EEShortcutDesktop || i==EEShortcutTerminal) return @"全局";
    if (i<EEShortcutLatin) return @"输入法入口";
    switch (commands[i].scope) {
        case Pad: return @"输入面板";
        case Draft: return @"AI 指令";
        case Typing: return @"系统拼音";
        case IME: return @"拼音、指令";
        default: return @"拼音、指令、面板";
    }
}
NSString *invalid(int i, Key key) {
    Key mods=key&mask, code=key&0xff;
    NSString *s=keyName(code);
    if ((key&~(mask|0xff)) || !s.length) return @"暂不支持该按键，请换一个。";
    if (key==(ctrl|opt|kVK_Escape)) return @"⌃⌥Esc 已保留给像素滤镜紧急关闭。";
    if (key==(ctrl|kVK_Return)) return @"⌃↩ 用于追问和填回上层指令。";
    if (code==kVK_Escape || ((mods&cmd) && (code==kVK_Tab || code==kVK_Space || code==kVK_ANSI_Grave)) ||
        ((mods&ctrl) && code==kVK_Space) || key==(cmd|ctrl|kVK_ANSI_Q) ||
        ((mods&(cmd|shift))==(cmd|shift) && [@[@"3",@"4",@"5",@"6"] containsObject:s]) ||
        (mods==cmd && [@[@"Q",@"W",@"A",@"X",@"C",@"V",@"Z",@"S",@"H",@"M",@"N",@"O",@"P",@","] containsObject:s]))
        return @"这个组合与系统或常用编辑操作冲突，请换一个。";
    if (!(mods&(ctrl|opt|cmd))) {
        bool function=s.length>1 && [s hasPrefix:@"F"];
        if (i<=EEShortcutLatin || (!function && !(i==EEShortcutTypingMode && key==kVK_Tab)))
            return @"请搭配 Control、Option 或 Command，避免影响正常输入。";
    }
    return nil;
}
NSString *validate(const Keys &keys) {
    for (int i=0;i<EEShortcutCount;++i) {
        NSString *reason=invalid(i,keys[i]);
        if (reason) return reason;
        for (int j=0;j<i;++j)
            if (keys[i]==keys[j] && (commands[i].scope&commands[j].scope))
                return [NSString stringWithFormat:@"%@ 冲突 · %@ / %@",label(keys[i]),commands[j].title,commands[i].title];
    }
    return nil;
}
NSDictionary *encode(const Keys &keys) {
    NSMutableDictionary *result=[NSMutableDictionary dictionary];
    for (int i=0;i<EEShortcutCount;++i) if (keys[i]!=commands[i].initial) result[commands[i].name]=@(keys[i]);
    return result;
}
Keys decode(id saved) {
    Keys keys=defaults();
    if (![saved isKindOfClass:NSDictionary.class]) return keys;
    for (int i=0;i<EEShortcutCount;++i) {
        id raw=saved[commands[i].name];
        if (!raw) continue;
        if (![raw isKindOfClass:NSNumber.class] || ![raw isEqual:@([raw unsignedIntegerValue])]) return defaults();
        keys[i]=[raw unsignedIntegerValue];
    }
    // Previously the terminal and pad could share a key. Resolve only that collision.
    for (int i=0;i<EEShortcutCount;++i) {
        if (commands[i].scope!=Pad || keys[i]!=keys[EEShortcutTerminal]) continue;
        for (Key k=0;k<128;++k) {
            Key alternative=ctrl|opt|shift|k;
            if (invalid(EEShortcutTerminal,alternative) ||
                std::find(keys.begin(),keys.end(),alternative)!=keys.end()) continue;
            keys[EEShortcutTerminal]=alternative;
            break;
        }
    }
    // Preserve existing shortcuts on upgrade if another action already uses ⌃⌥K.
    if (!saved[@"desktop"] && validate(keys)) {
        for (Key k=0;k<128;++k) {
            keys[EEShortcutDesktop]=ctrl|opt|shift|k;
            if (!validate(keys)) return keys;
        }
    }
    return validate(keys) ? defaults() : keys;
}
Keys &current() {
    static Keys keys=EEVaultOffline() ? defaults() : decode([NSUserDefaults.standardUserDefaults dictionaryForKey:preference]);
    return keys;
}
NSString *searchText(NSString *s) {
    s=s.lowercaseString;
    NSDictionary *words=@{@"control":@"⌃",@"ctrl":@"⌃",@"option":@"⌥",@"alt":@"⌥",@"shift":@"⇧",
                          @"command":@"⌘",@"cmd":@"⌘",@"return":@"↩",@"enter":@"↩",@"回车":@"↩",@"space":@"空格"};
    for (NSString *word in words) s=[s stringByReplacingOccurrencesOfString:word withString:words[word]];
    return [s stringByReplacingOccurrencesOfString:@"[+\\s]" withString:@""
        options:NSRegularExpressionSearch range:NSMakeRange(0,s.length)];
}
bool matches(int i, Key key, NSInteger group, NSString *term) {
    if (group==1 && i>=EEShortcutLatin) return false;
    if (group>=2 && !(commands[i].scope&(1<<(group-2)))) return false;
    if (!term.length) return true;
    NSString *content=[NSString stringWithFormat:@"%@ %@ %@",commands[i].title,scene(i),label(key)];
    return [searchText(content) containsString:term];
}
}

BOOL EEShortcutMatches(EEShortcut action, NSEvent *event) {
    return action>=0 && action<EEShortcutCount && event.type==NSEventTypeKeyDown && current()[action]==eventKey(event);
}
void EEGlobalKey(EEShortcut action,UInt32 *code,UInt32 *modifiers) {
    Key value=current()[action==EEShortcutTerminal ? EEShortcutTerminal : EEShortcutDesktop];
    *code=UInt32(value&0xff);
    *modifiers=(value&ctrl ? controlKey : 0) | (value&opt ? optionKey : 0) |
               (value&cmd ? cmdKey : 0) | (value&shift ? shiftKey : 0);
}
NSString *EEShortcutLabel(EEShortcut action) {
    return action>=0 && action<EEShortcutCount ? label(current()[action]) : @"";
}

@interface EEShortcutList : NSView
@end
@implementation EEShortcutList
- (BOOL)isFlipped { return YES; }
@end

@interface EEShortcutWindow : NSWindowController <NSWindowDelegate, NSSearchFieldDelegate>
- (void)open;
@end
@implementation EEShortcutWindow {
    Keys _draft;
    NSSearchField *_search;
    NSPopUpButton *_groups;
    NSScrollView *_scroll;
    EEShortcutList *_list;
    NSView *_rows[EEShortcutCount];
    NSButton *_keys[EEShortcutCount], *_save;
    NSTextField *_hint, *_empty;
    NSInteger _recording;
    id _monitor;
}

- (NSButton *)button:(NSString *)title frame:(NSRect)frame parent:(NSView *)parent action:(SEL)action {
    NSButton *b=[NSButton buttonWithTitle:title target:self action:action];
    b.frame=frame;
    [parent addSubview:b];
    return b;
}
- (instancetype)init {
    NSWindow *w=[[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,590,522)
        styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskMiniaturizable
        backing:NSBackingStoreBuffered defer:NO];
    if (!(self=[super initWithWindow:w])) return nil;
    w.title=@"EEVEE  ·  快捷键";
    w.restorable=NO;
    w.releasedWhenClosed=NO;
    w.delegate=self;
    NSView *base=w.contentView;
    _recording=-1;
    _search=[[NSSearchField alloc] initWithFrame:NSMakeRect(18,476,333,27)];
    _search.placeholderString=@"搜索功能或按键，如 Ctrl+G";
    _search.delegate=self;
    [base addSubview:_search];
    _groups=[[NSPopUpButton alloc] initWithFrame:NSMakeRect(360,474,211,30) pullsDown:NO];
    [_groups addItemsWithTitles:@[@"全部场景",@"输入法入口",@"系统拼音",@"AI 指令",@"输入面板"]];
    _groups.target=self;
    _groups.action=@selector(filter:);
    [_groups setAccessibilityLabel:@"按场景筛选"];
    [base addSubview:_groups];
    NSTextField *intro=[NSTextField labelWithString:@"点击后按下新组合，Esc 取消。AI 指令和终端任务中心支持全局快捷键。"];
    intro.font=[NSFont systemFontOfSize:12];
    intro.textColor=NSColor.secondaryLabelColor;
    intro.frame=NSMakeRect(19,446,552,21);
    [base addSubview:intro];

    _scroll=[[NSScrollView alloc] initWithFrame:NSMakeRect(18,92,554,346)];
    _scroll.hasVerticalScroller=YES;
    _scroll.autohidesScrollers=YES;
    _scroll.borderType=NSBezelBorder;
    _list=[[EEShortcutList alloc] initWithFrame:NSMakeRect(0,0,530,42*EEShortcutCount)];
    _scroll.documentView=_list;
    [base addSubview:_scroll];
    for (NSInteger i=0;i<EEShortcutCount;++i) {
        NSView *row=[[NSView alloc] initWithFrame:NSMakeRect(0,0,530,42)];
        _rows[i]=row;
        [_list addSubview:row];
        NSTextField *title=[NSTextField labelWithString:commands[i].title];
        title.frame=NSMakeRect(12,10,155,21);
        [row addSubview:title];
        NSTextField *scope=[NSTextField labelWithString:scene(int(i))];
        scope.frame=NSMakeRect(169,10,123,21);
        scope.textColor=NSColor.secondaryLabelColor;
        scope.font=[NSFont systemFontOfSize:12];
        [row addSubview:scope];
        _keys[i]=[self button:@"" frame:NSMakeRect(289,6,155,30) parent:row action:@selector(record:)];
        _keys[i].tag=i;
        [_keys[i] setAccessibilityLabel:commands[i].title];
        NSButton *reset=[self button:@"重置" frame:NSMakeRect(450,6,78,30) parent:row action:@selector(reset:)];
        reset.tag=i;
        reset.toolTip=[@"默认按键 " stringByAppendingString:label(commands[i].initial)];
    }
    _empty=[NSTextField labelWithString:@"没有匹配的快捷键"];
    _empty.frame=NSMakeRect(15,20,500,22);
    _empty.alignment=NSTextAlignmentCenter;
    [_list addSubview:_empty];
    _hint=[NSTextField labelWithString:@""];
    _hint.frame=NSMakeRect(20,60,550,22);
    [base addSubview:_hint];
    [self button:@"全部恢复默认" frame:NSMakeRect(13,16,145,32) parent:base action:@selector(resetAll:)];
    [self button:@"取消" frame:NSMakeRect(342,16,84,32) parent:base action:@selector(cancel:)];
    _save=[self button:@"保存快捷键" frame:NSMakeRect(429,16,146,32) parent:base action:@selector(save:)];
    _save.bezelColor=NSColor.controlAccentColor;
    [w center];
    return self;
}
- (void)open {
    if (!self.window.isVisible) {
        _draft=current();
        _search.stringValue=@"";
        [_groups selectItemAtIndex:0];
        [self filter:nil];
    }
    [NSApp activateIgnoringOtherApps:YES];
    [self showWindow:nil];
    [self.window makeKeyAndOrderFront:nil];
}
- (void)refresh {
    NSString *problem=validate(_draft);
    NSString *term=searchText(_search.stringValue);
    int visible=0;
    for (int i=0;i<EEShortcutCount;++i) {
        _rows[i].hidden=!matches(i,_draft[i],_groups.indexOfSelectedItem,term);
        if (!_rows[i].hidden) [_rows[i] setFrameOrigin:NSMakePoint(0,42*visible++)];
        _keys[i].title=(_recording==i ? @"请按组合键…" : label(_draft[i]));
        _keys[i].bezelColor=_recording==i ? NSColor.controlAccentColor : nil;
    }
    _empty.hidden=visible>0;
    [_list setFrameSize:NSMakeSize(530,MAX(_scroll.contentSize.height,visible*42))];
    _hint.stringValue=_recording>=0 ? [@"正在录制 · " stringByAppendingString:commands[_recording].title] :
        problem ?: (_draft==current() ? @"部分按键可能由 macOS 或当前应用优先处理。" : @"修改尚未保存。保存后立即生效。");
    _hint.textColor=problem && _recording<0 ? NSColor.systemRedColor : NSColor.secondaryLabelColor;
    _save.enabled=!problem && _recording<0;
}
- (void)endRecording {
    BOOL recording=_recording>=0;
    if (_monitor) [NSEvent removeMonitor:_monitor];
    _monitor=nil;
    _recording=-1;
    if (recording) [NSNotificationCenter.defaultCenter postNotificationName:@"EEShortcutRecording" object:@NO];
}
- (void)filter:(id)sender {
    [self endRecording];
    [self refresh];
    [_list scrollPoint:NSZeroPoint];
}
- (void)controlTextDidChange:(NSNotification *)note { [self filter:nil]; }
- (void)record:(NSButton *)sender {
    [self endRecording];
    [self.window makeFirstResponder:nil];
    _recording=sender.tag;
    [NSNotificationCenter.defaultCenter postNotificationName:@"EEShortcutRecording" object:@YES];
    [self refresh];
    __weak EEShortcutWindow *weak=self;
    _monitor=[NSEvent addLocalMonitorForEventsMatchingMask:NSEventMaskKeyDown|NSEventMaskLeftMouseDown|
        NSEventMaskRightMouseDown|NSEventMaskOtherMouseDown handler:^NSEvent *(NSEvent *event) {
        EEShortcutWindow *owner=weak;
        if (!owner || owner->_recording<0) return event;
        if (event.type!=NSEventTypeKeyDown || event.window!=owner.window || !owner.window.isKeyWindow) {
            [owner endRecording]; [owner refresh];
            return event;
        }
        if (event.isARepeat) return nil;
        int row=int(owner->_recording);
        Key key=eventKey(event);
        [owner endRecording];
        NSString *problem=nil;
        if (key!=kVK_Escape) {
            problem=invalid(row,key);
            if (!problem) owner->_draft[row]=key;
        }
        [owner refresh];
        if (problem) {
            owner->_hint.stringValue=problem;
            owner->_hint.textColor=NSColor.systemRedColor;
        }
        return nil;
    }];
}
- (void)reset:(NSButton *)sender {
    [self endRecording];
    _draft[sender.tag]=commands[sender.tag].initial;
    [self refresh];
}
- (void)resetAll:(id)sender { [self endRecording]; _draft=defaults(); [self refresh]; }
- (void)cancel:(id)sender { [self close]; }
- (void)save:(id)sender {
    if (_recording>=0 || validate(_draft)) return;
    if (!EEVaultOffline()) [NSUserDefaults.standardUserDefaults setObject:encode(_draft) forKey:preference];
    current()=_draft;
    [NSNotificationCenter.defaultCenter postNotificationName:@"EEShortcutsChanged" object:nil];
    [self close];
}
- (void)windowDidResignKey:(NSNotification *)note {
    if (_monitor) { [self endRecording]; [self refresh]; }
}
- (void)windowWillClose:(NSNotification *)note { [self endRecording]; }
@end

void EEOpenShortcuts(void) {
    static EEShortcutWindow *editor;
    if (!editor) editor=[EEShortcutWindow new];
    [editor open];
}

BOOL EETestShortcuts(void) {
    Keys copy=defaults();
    if (![label(copy[EEShortcutDesktop]) isEqual:@"⌃⌥K"]) return NO;
    Keys upgraded=decode(@{@"pad":@(copy[EEShortcutDesktop])});
    if (validate(upgraded) || upgraded[EEShortcutPad]!=copy[EEShortcutDesktop] ||
        upgraded[EEShortcutDesktop]==copy[EEShortcutDesktop] || decode(encode(upgraded))!=upgraded) return NO;
    if (validate(copy) || ![label(copy[EEShortcutVision]) isEqual:@"⌃⇧G"]) return NO;
    if (!matches(EEShortcutComplete,copy[EEShortcutComplete],4,searchText(@"Ctrl + G")) ||
        matches(EEShortcutPadMode,copy[EEShortcutPadMode],2,@"")) return NO;
    if (!invalid(EEShortcutCenter,kVK_ANSI_A) || !invalid(EEShortcutLatin,ctrl|kVK_Space) ||
        !invalid(EEShortcutPad,ctrl|opt|kVK_Escape) || !invalid(EEShortcutChat,cmd|kVK_ANSI_V)) return NO;
    copy[EEShortcutProjects]=copy[EEShortcutTerminal];
    if (!validate(copy)) return NO;
    copy[EEShortcutTerminal]=commands[EEShortcutProjects].initial;
    if (validate(copy) || decode(encode(copy))!=copy || decode(@{@"center":@(-1)})!=defaults()) return NO;
    copy[EEShortcutChat]=copy[EEShortcutLock];
    if (validate(copy)) return NO; // Different scopes can share a key.
    copy[EEShortcutPadMode]=copy[EEShortcutComplete];
    if (!validate(copy)) return NO;
    NSEvent *enter=[NSEvent keyEventWithType:NSEventTypeKeyDown location:NSZeroPoint
        modifierFlags:NSEventModifierFlagCommand|NSEventModifierFlagNumericPad timestamp:0 windowNumber:0
        context:nil characters:@"\r" charactersIgnoringModifiers:@"\r" isARepeat:NO keyCode:kVK_ANSI_KeypadEnter];
    return eventKey(enter)==commands[EEShortcutChat].initial;
}
