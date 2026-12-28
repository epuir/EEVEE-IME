#import "EEComposer.h"
#import "EECandidates.h"
#import "EEModel.h"
#import "EEChat.h"
#import "EEWork.h"
#import "EECapture.h"
#import <Carbon/Carbon.h>
#include "Engine.hpp"
#include <cmath>

namespace {
eevee::Engine engine;
constexpr NSUInteger maxSpelling = 128;
constexpr NSUInteger maxPrompt = 8000;
enum class Mode { Typing, Draft, Waiting, Answer };
NSRange replacement() { return NSMakeRange(NSNotFound, 0); }
NSUserDefaults *prefs() { return NSUserDefaults.standardUserDefaults; }

NSArray<NSString *> *search(NSString *spelling) {
    if (!spelling.length) return @[];
    NSMutableArray *words = [NSMutableArray array];
    for (auto &hit : engine.lookup(spelling.UTF8String)) {
        NSString *word = [NSString stringWithUTF8String:hit.c_str()];
        if (word.length) [words addObject:word];
    }
    if ([prefs() boolForKey:@"Learn"]) {
        NSString *favorite = [prefs() dictionaryForKey:@"Picks"][spelling];
        if (favorite && [words containsObject:favorite]) {
            [words removeObject:favorite];
            [words insertObject:favorite atIndex:0];
        }
    }
    return words;
}
void remember(NSString *spelling, NSString *word) {
    if (![prefs() boolForKey:@"Learn"] || !spelling.length) return;
    NSMutableDictionary *picks = [[prefs() dictionaryForKey:@"Picks"] mutableCopy] ?: [NSMutableDictionary dictionary];
    if (picks.count >= 256 && !picks[spelling]) [picks removeObjectForKey:picks.allKeys.firstObject];
    picks[spelling] = word;
    [prefs() setObject:picks forKey:@"Picks"];
}
NSString *chinesePunctuation(NSString *value) {
    return @{@",":@"，", @".":@"。", @"?":@"？", @"!":@"！", @";":@"；", @":":@"：",
             @"(":@"（", @")":@"）", @"[":@"【", @"]":@"】", @"\\":@"、"}[value];
}
}

BOOL EELoadPinyin(void) {
    NSString *path = [NSBundle.mainBundle.resourcePath stringByAppendingPathComponent:@"pinyin"];
    return path.length && engine.load(path.fileSystemRepresentation);
}

@implementation EEComposer {
    id<IMKTextInput, NSObject> _client;
    EECandidates *_panel;
    EEModel *_model;
    Mode _mode;
    NSString *_spelling;
    NSMutableString *_draft;
    NSUInteger _caret;
    NSString *_status;
    NSArray<NSString *> *_choices;
    NSUInteger _index;
    NSUInteger _generation;
    BOOL _marked;
}
- (instancetype)initWithClient:(id)client model:(EEModel *)model panel:(EECandidates *)panel {
    if ((self = [super init])) {
        _client = client;
        _panel = panel;
        _model = model;
        _spelling = @"";
        _choices = @[];
        __weak EEComposer *weak = self;
        _panel.choose = ^(NSUInteger n){ [weak choose:n]; };
        _panel.page = ^(NSInteger d){ [weak page:d]; };
        _panel.dismiss = ^{ [weak finish:NO]; };
    }
    return self;
}
- (void)dealloc { [_model cancel]; }
- (NSRect)anchor {
    NSRect rect = NSZeroRect;
    @try {
        NSRange range = _client.selectedRange;
        [_client attributesForCharacterIndex:range.location == NSNotFound ? 0 : range.location
                        lineHeightRectangle:&rect];
    } @catch (NSException *exception) { rect = NSZeroRect; }
    if (rect.size.height <= 0 || !std::isfinite(rect.origin.x) || !std::isfinite(rect.origin.y)) {
        NSPoint mouse = NSEvent.mouseLocation;
        return NSMakeRect(mouse.x, mouse.y, 1, 16);
    }
    return rect;
}
- (NSString *)application {
    @try {
        NSString *bid = [_client bundleIdentifier];
        if (bid.length) {
            NSURL *url = [NSWorkspace.sharedWorkspace URLForApplicationWithBundleIdentifier:bid];
            return url ? url.lastPathComponent.stringByDeletingPathExtension : bid;
        }
    } @catch (NSException *exception) {}
    return @"macOS";
}
- (void)refresh {
    if (_mode == Mode::Typing && !_spelling.length) { [_panel hide]; return; }
    NSString *title = @"EEVEE   ·   本地拼音";
    NSString *line = _spelling;
    NSString *hint = _choices.count ? @"空格选字    ↑ ↓ 选择    − = 翻页" : @"回车输入原文    Esc 取消";
    if (_mode != Mode::Typing) {
        NSString *service = [EEModel usesAPI] ? @"API" : @"Codex";
        title = [NSString stringWithFormat:@"AI 指令   ·   %@", service];
        if (EEAttachWindow()) title = [title stringByAppendingString:@"   ·   已开启窗口截图"];
        line = _draft.length || _spelling.length ?
            [NSString stringWithFormat:@"%@%@│%@", [_draft substringToIndex:_caret],
             _spelling, [_draft substringFromIndex:_caret]] : @"输入要求，按 > 生成候选";
        if (_mode == Mode::Waiting) hint = @"正在生成…    Esc 停止并返回草稿";
        else if (_mode == Mode::Answer) hint = @"空格填入    ↑ ↓ 选择    Esc 修改";
        else if (_status.length) hint = _status;
        else if (_spelling.length) hint = @"空格选字    回车保留拼音    > 提交";
        else hint = @"> 生成候选    ⌘↩ 独立聊天    ⌘V 粘贴    Esc 取消";
    }
    [_panel presentAt:[self anchor] title:title draft:line items:_choices selected:_index
                 hint:hint preview:_mode == Mode::Answer];
}
- (void)finish:(BOOL)commitSpelling {
    _generation++;
    [_model cancel];
    BOOL marked = _marked;
    NSString *raw = _spelling;
    _marked = NO;
    _mode = Mode::Typing;
    _draft = nil;
    _caret = 0;
    _status = nil;
    _spelling = @"";
    _choices = @[];
    _index = 0;
    [_panel hide];
    if (marked) {
        if (commitSpelling) [_client insertText:raw replacementRange:replacement()];
        else [_client setMarkedText:@"" selectionRange:NSMakeRange(0,0) replacementRange:replacement()];
    }
}
- (void)commit:(NSString *)value {
    _marked = NO;
    [self finish:NO];
    [_client insertText:value replacementRange:replacement()];
}
- (void)spell:(NSString *)value {
    if (value.length > maxSpelling) { NSBeep(); return; }
    _status = nil;
    _spelling = value;
    _choices = search(value);
    _index = 0;
    if (_mode == Mode::Typing) {
        _marked = value.length > 0;
        [_client setMarkedText:value selectionRange:NSMakeRange(value.length,0) replacementRange:replacement()];
    }
    [self refresh];
}
- (BOOL)write:(NSString *)text {
    if (_draft.length + text.length > maxPrompt) {
        _status = @"指令最多 8,000 字，请缩短后再试";
        [self refresh];
        return NO;
    }
    _status = nil;
    [_draft insertString:text atIndex:_caret];
    _caret += text.length;
    return YES;
}
- (BOOL)resolveSpelling:(BOOL)raw {
    if (!_spelling.length) return YES;
    NSString *value = (!raw && _choices.count) ? _choices[_index] : _spelling;
    if (_mode == Mode::Draft) {
        if (![self write:value]) return NO;
        [self spell:@""];
    } else {
        if (!raw && _choices.count) remember(_spelling, value);
        [self commit:value];
    }
    return YES;
}
- (void)choose:(NSUInteger)index {
    if (index >= _choices.count) return;
    _index = index;
    if (_mode == Mode::Answer) [self commit:_choices[index]];
    else [self resolveSpelling:NO];
}
- (void)page:(NSInteger)delta {
    NSInteger page = (NSInteger)(_index / EEPageSize) + delta;
    if (page < 0 || (NSUInteger)page * EEPageSize >= _choices.count) return;
    _index = page * EEPageSize;
    [self refresh];
}
- (void)edit {
    _generation++;
    [_model cancel];
    _mode = Mode::Draft;
    _choices = @[];
    _status = nil;
    _index = 0;
    [self refresh];
}
- (void)submit:(BOOL)chat {
    if (![self resolveSpelling:NO]) return;
    NSString *request = [_draft stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (!request.length) { _status = @"先输入要求，再按 > 生成"; [self refresh]; return; }
    _mode = Mode::Waiting;
    [self refresh];
    NSUInteger token = ++_generation;
    __weak EEComposer *weak = self;
    NSString *recipient = EERecipient();
    EEInquiry *query = [EEInquiry parse:request];
    EEWork *work = query ? [EEWork loadConnection] : nil;
    NSString *identifier = nil;
    @try { identifier = [_client bundleIdentifier]; } @catch (NSException *exception) {}
    BOOL capture = EEAttachWindow() && (!query ||
        (work.allowed && query.contact && [EEInquiry isMessenger:identifier]));
    BOOL (^current)(void) = ^BOOL {
        EEComposer *owner = weak;
        return owner && owner->_generation == token && owner->_mode == Mode::Waiting;
    };
    BOOL (^valid)(void) = ^BOOL {
        return current() && [recipient isEqual:EERecipient()] &&
            (!capture || (EEAttachWindow() && (!query || work.allowed)));
    };
    void (^result)(NSArray *,NSString *) = ^(NSArray *choices, NSString *message) {
        EEComposer *owner = weak;
        if (!current()) return;
        owner->_choices = choices;
        owner->_mode = choices.count ? Mode::Answer : Mode::Draft;
        owner->_index = 0;
        owner->_status = message.length ? message : @"未得到候选，按 > 重试";
        [owner refresh];
    };
    void (^ready)(NSData *,NSString *) = ^(NSData *image, NSString *error) {
        if (!current()) return;
        if (!valid() || (capture && !image)) {
            result(@[],error.length ? error : @"截图或授权已变化，请重新提交");
            return;
        }
        if (chat || query) {
            // Finish composition before activating a new key window. If the
            // user cancels or moves to another client first, discard the job.
            dispatch_async(dispatch_get_main_queue(), ^{
                if (!valid()) { result(@[],@"授权已变化，请重新提交"); return; }
                [weak finish:NO];
                [EEChat start:request inquiry:query work:work image:image];
            });
        } else {
            EEComposer *owner = weak;
            NSString *app = [owner application];
            if (image) [owner->_model answer:request application:app jpeg:image valid:valid completion:result];
            else [owner->_model answer:request application:app completion:result];
        }
    };
    if (capture) [EECapture captureApplication:identifier headerOnly:query.contact valid:valid completion:ready];
    else ready(nil,nil);
}
- (BOOL)handle:(NSEvent *)event {
    if (event.type != NSEventTypeKeyDown) return NO;
    unsigned short key = event.keyCode;
    NSUInteger flags = event.modifierFlags & (NSEventModifierFlagCommand | NSEventModifierFlagOption |
        NSEventModifierFlagControl | NSEventModifierFlagShift | NSEventModifierFlagCapsLock);
    BOOL composing = _mode != Mode::Typing || _spelling.length;
    BOOL enter = key == kVK_Return || key == kVK_ANSI_KeypadEnter;
    if (_mode == Mode::Draft && enter && flags == NSEventModifierFlagCommand) {
        [self submit:YES];
        return YES;
    }
    if (_mode == Mode::Draft && key == kVK_ANSI_V && flags == NSEventModifierFlagCommand) {
        NSString *paste = [NSPasteboard.generalPasteboard stringForType:NSPasteboardTypeString];
        if (paste.length && [self resolveSpelling:NO]) [self write:paste];
        [self refresh];
        return YES;
    }
    if (flags & (NSEventModifierFlagCommand | NSEventModifierFlagOption | NSEventModifierFlagControl)) {
        if (composing) [self finish:YES];
        return NO;
    }
    NSString *text = event.characters ?: @"";
    if (key == kVK_Escape && composing) {
        if (_mode == Mode::Answer || _mode == Mode::Waiting) [self edit];
        else if (_mode == Mode::Draft && _spelling.length) [self spell:@""];
        else [self finish:NO];
        return YES;
    }
    if (_mode == Mode::Waiting) return YES;
    unichar ch = text.length == 1 ? [text characterAtIndex:0] : 0;
    if (_choices.count) {
        if (ch >= '1' && ch <= '5') {
            [self choose:(_index/EEPageSize)*EEPageSize + ch - '1'];
            return YES;
        }
        if (key == kVK_UpArrow || key == kVK_DownArrow) {
            _index = key == kVK_UpArrow ? (_index ? _index - 1 : _choices.count - 1)
                                        : (_index + 1) % _choices.count;
            [self refresh];
            return YES;
        }
        if (key == kVK_PageUp || ch == '-' || key == kVK_PageDown || ch == '=') {
            [self page:(key == kVK_PageUp || ch == '-') ? -1 : 1];
            return YES;
        }
        if (key == kVK_Space || (_mode == Mode::Answer && enter)) { [self choose:_index]; return YES; }
    }
    if (_mode == Mode::Answer) {
        if (key == kVK_Delete) [self edit];
        return YES;
    }
    if (_mode == Mode::Typing && !_spelling.length && ch == '<') {
        _draft = [NSMutableString string];
        _mode = Mode::Draft;
        [self refresh];
        return YES;
    }
    if (_mode == Mode::Draft && ch == '<' && !_draft.length && !_spelling.length) {
        [self commit:@"<"];
        return YES;
    }
    if (_mode == Mode::Draft && ch == '>') { [self submit:NO]; return YES; }
    if (!_spelling.length && _mode == Mode::Typing && [prefs() boolForKey:@"Latin"]) return NO;
    if ((ch >= 'a' && ch <= 'z' && !(flags & (NSEventModifierFlagShift | NSEventModifierFlagCapsLock))) ||
        (ch == '\'' && _spelling.length)) {
        [self spell:[_spelling stringByAppendingString:text]];
        return YES;
    }
    if (_spelling.length) {
        if (key == kVK_Delete) { [self spell:[_spelling substringToIndex:_spelling.length-1]]; return YES; }
        if (enter || key == kVK_Space) { [self resolveSpelling:YES]; return YES; }
        if (key == kVK_LeftArrow || key == kVK_RightArrow) {
            [self page:key == kVK_LeftArrow ? -1 : 1];
            return YES;
        }
        if (![self resolveSpelling:NO]) return YES;
    }
    if (_mode == Mode::Draft) {
        if (key == kVK_Delete || key == kVK_ForwardDelete) {
            if (!_draft.length && key == kVK_Delete) { [self finish:NO]; return YES; }
            BOOL back = key == kVK_Delete;
            if (back ? _caret > 0 : _caret < _draft.length) {
                NSRange r = [_draft rangeOfComposedCharacterSequenceAtIndex:back ? _caret-1 : _caret];
                [_draft deleteCharactersInRange:r];
                _caret = r.location;
            }
        } else if (key == kVK_LeftArrow && _caret) {
            _caret = [_draft rangeOfComposedCharacterSequenceAtIndex:_caret-1].location;
        } else if (key == kVK_RightArrow && _caret < _draft.length) {
            _caret = NSMaxRange([_draft rangeOfComposedCharacterSequenceAtIndex:_caret]);
        } else if (key == kVK_Home) _caret = 0;
        else if (key == kVK_End) _caret = _draft.length;
        else if (text.length && !enter && !(ch >= 0xf700 && ch <= 0xf8ff) &&
                 [text rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location == NSNotFound) {
            [self write:text];
        }
        [self refresh];
        return YES;
    }
    NSString *punctuation = chinesePunctuation(text);
    if (punctuation && [prefs() boolForKey:@"ChinesePunctuation"]) {
        [self commit:punctuation];
        return YES;
    }
    return NO;
}
@end
