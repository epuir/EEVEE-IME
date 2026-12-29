#import "EEPad.h"
#import "EEPadTarget.h"
#import "EEVault.h"
#import "EECompletion.h"
#import "EECandidates.h"
#import "EELexicon.h"
#import "EEModel.h"
#import "EEWork.h"
#import "EEShortcuts.h"
#import "EECompanion.h"
#import <Carbon/Carbon.h>

@interface EEPad : NSView <NSTextViewDelegate>
- (instancetype)initWithFrame:(NSRect)frame model:(EEModel *)model;
- (BOOL)shortcut:(NSEvent *)event;
- (BOOL)ready;
- (void)choose:(NSButton *)sender;
- (void)turn:(NSInteger)direction;
- (void)insertWord:(NSString *)text;
- (void)escape;
- (void)openCommand:(id)sender;
- (void)ask:(id)sender;
- (void)leaveCommand:(id)sender;
- (BOOL)exerciseOffline:(NSMutableDictionary *)test;
@end

@interface EEPadProbe : EEModel
@property(copy) BOOL (^valid)(void);
@property(copy) void (^reply)(NSArray<NSString *> *, NSString *);
@property(copy) NSString *spelling, *context;
@property(copy) NSString *prompt;
@property(copy) NSArray<NSString *> *words;
@end

// Consume one explicit shortcut binding synchronously during showCenter.
// If the page fails to attach, the next turn cannot inherit the target.
static EEPadTarget *pendingTarget;
void EEPadBindFocusedTarget(NSRunningApplication *origin) {
    if (!NSThread.isMainThread || EEVaultOffline()) return;
    EEPadTarget *target=[EEPadTarget fromShortcut:origin];
    pendingTarget=target;
    dispatch_async(dispatch_get_main_queue(),^{ if (pendingTarget==target) pendingTarget=nil; });
}

@interface EEPadPrompt : NSTextView
@property(weak) EEPad *pad;
@end
@implementation EEPadPrompt
- (void)keyDown:(NSEvent *)event {
    if (!self.hasMarkedText) {
        if (event.keyCode==kVK_Escape) { [_pad leaveCommand:nil]; return; }
        if ([event.characters isEqual:@">"] || (event.keyCode==kVK_Return && (event.modifierFlags&NSEventModifierFlagControl))) {
            if (!event.isARepeat) [_pad ask:nil];
            return;
        }
    }
    [super keyDown:event];
}
@end

// The spelling lane consumes key events directly. In particular it must not
// send the same keystrokes back through the system's active input method.
@interface EEPadKeys : NSTextView
@property(weak) EEPad *pad;
@end

@implementation EEPadKeys
- (void)keyDown:(NSEvent *)event {
    if ([_pad shortcut:event]) return;
    NSUInteger flags = event.modifierFlags;
    if (flags & (NSEventModifierFlagCommand | NSEventModifierFlagControl | NSEventModifierFlagOption)) return;
    BOOL extend = (flags & NSEventModifierFlagShift) != 0;
    switch (event.keyCode) {
        case kVK_Escape: [_pad escape]; return;
        case kVK_Space: [_pad choose:nil]; return;
        case kVK_Return: case kVK_ANSI_KeypadEnter: [_pad insertWord:self.string]; return;
        case kVK_PageUp: [_pad turn:-1]; return;
        case kVK_PageDown: [_pad turn:1]; return;
        case kVK_Delete: [self deleteBackward:nil]; return;
        case kVK_ForwardDelete: [self deleteForward:nil]; return;
        case kVK_LeftArrow: if (extend) [self moveLeftAndModifySelection:nil]; else [self moveLeft:nil]; return;
        case kVK_RightArrow: if (extend) [self moveRightAndModifySelection:nil]; else [self moveRight:nil]; return;
        case kVK_Home: [self moveToBeginningOfLine:nil]; return;
        case kVK_End: [self moveToEndOfLine:nil]; return;
        case kVK_Tab: if (extend) [self.window selectPreviousKeyView:self]; else [self.window selectNextKeyView:self]; return;
    }
    NSString *key = event.characters.lowercaseString;
    if ([key isEqual:@"-"] || [key isEqual:@"="]) { [_pad turn:[key isEqual:@"-"] ? -1 : 1]; return; }
    if (key.length) [self insertText:key replacementRange:self.selectedRange];
}
@end

namespace {
NSString *prefix(NSString *text, NSUInteger end) {
    if (!end || end > text.length) return @"";
    // Keep the suffix within the cap without splitting an emoji or accent.
    NSUInteger start = end <= 512 ? 0 : NSMaxRange([text rangeOfComposedCharacterSequenceAtIndex:end-513]);
    return start < end ? EETrimContext([text substringWithRange:NSMakeRange(start, end-start)]) : @"";
}

NSTextView *editor(NSScrollView *scroll, BOOL raw, BOOL command=NO) {
    scroll.borderType = NSBezelBorder;
    scroll.hasVerticalScroller = !raw;
    NSSize size = scroll.contentSize;
    Class cls=raw ? EEPadKeys.class : command ? EEPadPrompt.class : NSTextView.class;
    NSTextView *text = [[cls alloc] initWithFrame:NSMakeRect(0,0,size.width,size.height)];
    text.richText = NO;
    text.allowsUndo = NO;
    text.automaticQuoteSubstitutionEnabled = NO;
    text.automaticDashSubstitutionEnabled = NO;
    text.automaticTextReplacementEnabled = NO;
    text.automaticSpellingCorrectionEnabled = NO;
    text.continuousSpellCheckingEnabled = NO;
    text.automaticTextCompletionEnabled = NO;
    text.font = [NSFont systemFontOfSize:raw ? 17 : 15];
    text.textContainerInset = NSMakeSize(6,6);
    text.autoresizingMask = raw ? NSViewHeightSizable : NSViewWidthSizable;
    text.maxSize = NSMakeSize(CGFLOAT_MAX, CGFLOAT_MAX);
    text.minSize = NSMakeSize(0,0);
    text.verticallyResizable = !raw;
    text.horizontallyResizable = raw;
    text.textContainer.widthTracksTextView = !raw;
    if (raw) text.textContainer.containerSize = NSMakeSize(CGFLOAT_MAX, size.height);
    scroll.documentView = text;
    [text setAccessibilityLabel:raw ? @"原始拼音" : command ? @"独立面板指令" : @"面板输出"];
    return text;
}
}

@implementation EEPad {
    EEPadKeys *_keys;
    NSTextView *_output;
    NSScrollView *_inputBox, *_outputBox;
    NSTextField *_spellingLabel, *_localLabel, *_page, *_notice, *_privacy, *_outputLabel;
    NSButton *_previous, *_next, *_automatic, *_request, *_cancel, *_copy, *_clear;
    NSArray<NSButton *> *_buttons;
    NSArray<NSString *> *_words, *_suggestions;
    NSUInteger _offset, _generation;
    EEModel *_model;
    NSTimer *_timer;
    BOOL _busy, _strictInitials;
    BOOL _inserting;
    NSMutableArray<NSArray *> *_confirmed;
    NSUInteger _profile;
    EEPadTarget *_target;
    BOOL _returning, _command, _asking;
    NSButton *_fill, *_openCommand, *_back, *_submit, *_accept;
    NSArray<NSView *> *_typingViews, *_commandViews;
    NSTextField *_commandLabel, *_commandStatus;
    NSScrollView *_promptBox, *_previewBox;
    EEPadPrompt *_prompt;
    NSTextView *_preview;
    NSPopUpButton *_picker;
    NSArray<NSString *> *_answers;
}
- (instancetype)initWithFrame:(NSRect)frame model:(EEModel *)model {
    if (!(self = [super initWithFrame:frame])) return nil;
    self.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable;
    _model = model;
    auto label = ^NSTextField *(NSString *title, BOOL secondary) {
        NSTextField *field = [NSTextField labelWithString:title];
        field.font = [NSFont systemFontOfSize:secondary ? 12 : 13 weight:secondary ? NSFontWeightRegular : NSFontWeightMedium];
        field.textColor = secondary ? NSColor.secondaryLabelColor : NSColor.labelColor;
        field.lineBreakMode = NSLineBreakByTruncatingTail;
        [self addSubview:field];
        return field;
    };
    auto button = ^NSButton *(NSString *title, SEL action) {
        NSButton *b = [NSButton buttonWithTitle:title target:self action:action];
        b.lineBreakMode = NSLineBreakByTruncatingTail;
        [self addSubview:b];
        return b;
    };
    _spellingLabel = label(@"拼音    全拼和简拼可以混用，试试 nihaosj", NO);
    _inputBox = [[NSScrollView alloc] initWithFrame:NSMakeRect(0,25,frame.size.width,37)];
    _keys = (EEPadKeys *)editor(_inputBox, YES);
    _keys.identifier = @"PadSpelling";
    _keys.pad = self;
    [self addSubview:_inputBox];
    _localLabel = label(@"", YES);
    _previous = button(@"‹", @selector(page:));
    _previous.toolTip = @"上一页  −";
    _next = button(@"›", @selector(page:));
    _next.toolTip = @"下一页  =";
    _page = label(@"", YES);
    _page.alignment = NSTextAlignmentCenter;
    _automatic = [NSButton checkboxWithTitle:@"本面板停顿后自动补全" target:self action:@selector(toggle:)];
    [self addSubview:_automatic];
    _request = button(@"智能补全  ⌃G", @selector(request:));
    _request.toolTip = @"Control + G 手动请求 AI 补全";
    _cancel = button(@"取消", @selector(stop:));
    _privacy = label(@"", YES);
    _notice = label(@"", YES);
    _notice.alignment = NSTextAlignmentCenter;
    NSMutableArray *buttons = [NSMutableArray array];
    for (NSUInteger i=0; i<EEPageSize+2; ++i) {
        NSButton *b = button(@"", @selector(choose:));
        b.tag = i;
        if (i >= EEPageSize) {
            b.alignment = NSTextAlignmentLeft;
            b.contentTintColor = NSColor.controlAccentColor;
        }
        [buttons addObject:b];
    }
    _buttons = buttons;
    _openCommand = button(@"AI 指令  <",@selector(openCommand:));
    _typingViews=self.subviews.copy;
    _commandLabel=label(@"",YES);
    _commandStatus=label(@"",YES);
    _back=button(@"返回拼音",@selector(leaveCommand:));
    _submit=button(@"生成  >",@selector(ask:));
    _accept=button(@"选用到输出",@selector(accept:));
    _promptBox=[[NSScrollView alloc] initWithFrame:NSMakeRect(0,33,frame.size.width,66)];
    _prompt=(EEPadPrompt *)editor(_promptBox,NO,YES);
    _prompt.pad=self;
    _prompt.delegate=self;
    [self addSubview:_promptBox];
    _previewBox=[[NSScrollView alloc] initWithFrame:NSMakeRect(0,138,frame.size.width,97)];
    _preview=editor(_previewBox,NO);
    _preview.editable=NO;
    [_preview setAccessibilityLabel:@"指令候选预览"];
    [self addSubview:_previewBox];
    _picker=[[NSPopUpButton alloc] initWithFrame:NSZeroRect pullsDown:NO];
    _picker.target=self;
    _picker.action=@selector(selectAnswer:);
    [self addSubview:_picker];
    _commandViews=@[_commandLabel,_commandStatus,_back,_submit,_accept,_promptBox,_previewBox,_picker];
    for (NSView *view in _commandViews) view.hidden=YES;
    _outputLabel = label(@"输出    可在这里直接编辑", NO);
    _copy = button(@"复制全文", @selector(copyOutput:));
    _fill = button(@"回填原框…", @selector(fill:));
    _clear = button(@"清空", @selector(clear:));
    _outputBox = [[NSScrollView alloc] initWithFrame:NSMakeRect(0,311,frame.size.width,MAX(60,frame.size.height-311))];
    _output = editor(_outputBox, NO);
    _output.identifier = @"PadOutput";
    [self addSubview:_outputBox];
    _output.delegate = _keys.delegate = self;
    [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(settings:) name:EECompletionChanged object:nil];
    [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(settings:) name:@"EEShortcutsChanged" object:nil];
    [self settings:nil];
    return self;
}
- (BOOL)isFlipped { return YES; }
- (void)layout {
    [super layout];
    CGFloat w = NSWidth(self.bounds);
    _spellingLabel.frame = NSMakeRect(0,1,w-108,20);
    _openCommand.frame = NSMakeRect(w-106,0,106,25);
    _inputBox.frame = NSMakeRect(0,25,w,37);
    _keys.minSize = _inputBox.contentSize;
    _localLabel.frame = NSMakeRect(0,73,w-145,20);
    _previous.frame = NSMakeRect(w-139,65,40,31);
    _page.frame = NSMakeRect(w-98,73,56,20);
    _next.frame = NSMakeRect(w-41,65,40,31);
    CGFloat step = (w+4)/EEPageSize;
    for (NSUInteger i=0; i<EEPageSize; ++i) _buttons[i].frame = NSMakeRect(i*step,96,step-4,33);
    _automatic.frame = NSMakeRect(0,140,w-218,25);
    _request.frame = NSMakeRect(w-210,137,132,32);
    _cancel.frame = NSMakeRect(w-76,137,76,32);
    _privacy.frame = NSMakeRect(0,174,w,20);
    _notice.frame = NSMakeRect(0,219,w,20);
    for (NSUInteger i=0; i<2; ++i) _buttons[EEPageSize+i].frame = NSMakeRect(0,196+32*i,w,32);
    _commandLabel.frame = NSMakeRect(0,6,w-112,20);
    _back.frame = NSMakeRect(w-108,0,108,29);
    _promptBox.frame = NSMakeRect(0,33,w,66);
    _prompt.minSize = _promptBox.contentSize;
    _picker.frame = NSMakeRect(0,103,w-232,29);
    _submit.frame = NSMakeRect(w-229,101,108,32);
    _accept.frame = NSMakeRect(w-119,101,119,32);
    _previewBox.frame = NSMakeRect(0,138,w,97);
    _preview.minSize = _previewBox.contentSize;
    _commandStatus.frame = NSMakeRect(0,241,w,22);
    _outputLabel.frame = NSMakeRect(0,279,w-303,20);
    _fill.frame = NSMakeRect(w-295,272,115,32);
    _copy.frame = NSMakeRect(w-178,272,102,32);
    _clear.frame = NSMakeRect(w-76,272,76,32);
    _outputBox.frame = NSMakeRect(0,311,w,MAX(60, NSHeight(self.bounds)-311));
    _output.minSize = _outputBox.contentSize;
}
- (void)render {
    _previous.enabled = _offset > 0;
    _next.enabled = _offset+EEPageSize < _words.count;
    _page.stringValue = _words.count ? [NSString stringWithFormat:@"%lu / %lu",
        (unsigned long)(_offset/EEPageSize+1),(unsigned long)((_words.count-1)/EEPageSize+1)] : @"—";
    _localLabel.stringValue = _keys.string.length && !_words.count ? @"暂无本地候选，按回车保留拼音" :
        @"本地候选    1–5 选字    空格选首项    − / = 翻页    回车保留拼音";
    for (NSUInteger i=0; i<_buttons.count; ++i) {
        BOOL local = i < EEPageSize;
        NSArray *items = local ? _words : _suggestions;
        NSUInteger index = local ? _offset+i : i-EEPageSize;
        NSString *word = index < items.count ? items[index] : nil;
        NSButton *b = _buttons[i];
        b.hidden = !word.length;
        b.title = word.length ? [NSString stringWithFormat:@"%lu   %@",(unsigned long)i+1,word] : @"";
        b.toolTip = word;
    }
    _notice.hidden = _suggestions.count > 0;
    _notice.toolTip = _notice.stringValue;
    _request.enabled = !_busy && EECanPredict(_keys.string.lowercaseString, YES);
    _cancel.enabled = _busy || _timer || _suggestions.count;
    _copy.enabled = !_returning && _output.string.length > 0;
    _clear.enabled = !_returning && (_copy.enabled || _keys.string.length || _prompt.string.length);
    _fill.hidden = !_target;
    _fill.title = _target.needsPermission ? @"授权回填…" : @"回填原框…";
    _fill.enabled = !_returning && !_command && (_target.needsPermission ||
        (_target.bundle.length && _copy.enabled && _output.string.length<=200000));
    _outputLabel.stringValue = _target.reason ?: (_target.name ?
        [@"输出 → " stringByAppendingString:_target.name] : @"输出    可在这里直接编辑");
    _outputLabel.toolTip = _fill.toolTip = _outputLabel.stringValue;
    _output.editable = !_returning;
    _commandLabel.stringValue = [NSString stringWithFormat:@"仅发送指令正文至 %@ · 不附截图或原框内容",EEProviderLabel()];
    _commandLabel.toolTip = _commandLabel.stringValue;
    _commandStatus.toolTip = _commandStatus.stringValue;
    _submit.title = _asking ? @"取消生成" : @"生成  >";
    _picker.enabled = _accept.enabled = _answers.count>0 && !_asking;
    if (_command) for (NSView *view in _typingViews) view.hidden=YES;
}
- (void)resetCommand {
    _asking=NO;
    _answers=nil;
    _preview.string=@"";
    [_picker removeAllItems];
    [_picker addItemWithTitle:@"候选预览"];
    _commandStatus.stringValue=@"输入要求或粘贴 <指令>，按 > 或 Control + 回车发送。";
}
- (void)stop:(id)sender {
    ++_generation;
    [_timer invalidate];
    _timer = nil;
    [_model cancel];
    _busy = NO;
    _suggestions = @[];
    [self resetCommand];
    _notice.stringValue = sender == _cancel || sender == self ? @"已取消补全，仍可使用本地候选" :
        @"AI 建议会出现在这里，点选或按 6、7 后才写入输出";
    [self render];
}
- (void)settings:(NSNotification *)note {
    if (_confirmed.count && _profile!=EECompanionRevision()) _confirmed = nil;
    _automatic.state = EEAutoEnabled(YES) ? NSControlStateValueOn : NSControlStateValueOff;
    _privacy.stringValue = [NSString stringWithFormat:@"补全发送拼音、标准词典候选%@至 %@",
        EEContextEnabled() ? @"和面板光标前最多 512 字" : @"", EEProviderLabel()];
    _privacy.toolTip = _privacy.stringValue;
    if (_keys.string.length>64 || [_keys.string containsString:@"'"]) _strictInitials = NO;
    _spellingLabel.stringValue = [NSString stringWithFormat:_strictInitials ?
        @"简拼    一个字母对应一个汉字    %@ 切回混拼" : @"混拼    全拼和简拼可混用，试试 nihaosj    %@ 切换简拼",
        EEShortcutLabel(EEShortcutPadMode)];
    _request.title = [@"智能补全  " stringByAppendingString:EEShortcutLabel(EEShortcutComplete)];
    _request.toolTip = _request.title;
    NSString *spelling = _keys.string.lowercaseString;
    _words = spelling.length ? EECompanionWords(_target.bundle ?: EECompanionPad,spelling,_strictInitials,
        EEReadingWords(spelling,_strictInitials,YES)) : @[];
    _offset = 0;
    [self stop:nil];
}
- (void)toggle:(id)sender {
    [self stop:nil];
    EEToggleAuto(YES);
    [self settings:nil];
}
- (BOOL)ready { return self.window.isKeyWindow && self.window.isVisible && !self.isHiddenOrHasHiddenAncestor; }
- (void)predict:(BOOL)manual {
    NSString *spelling = _keys.string.lowercaseString;
    if (_command || _returning || ![self ready] || !EECanPredict(spelling, manual) || (!manual && !EEAutoEnabled(YES))) return;
    [self stop:nil];
    NSString *recipient = EERecipient();
    BOOL contextEnabled = EEContextEnabled();
    NSString *context = contextEnabled ? prefix(_output.string, _output.selectedRange.location) : @"";
    _busy = YES;
    _notice.stringValue = @"正在补全…    Esc 取消";
    [self render];
    NSUInteger ticket = _generation;
    __weak EEPad *weak = self;
    BOOL (^valid)(void) = ^BOOL {
        EEPad *pad = weak;
        return [pad ready] && pad->_generation == ticket && pad->_busy && [pad->_keys.string.lowercaseString isEqual:spelling] &&
            [recipient isEqual:EERecipient()] && contextEnabled == EEContextEnabled() &&
            (manual || EEAutoEnabled(YES));
    };
    [_model completeSpelling:EEReadingKeys(spelling,_strictInitials) context:context
        candidates:EEReadingWords(spelling,_strictInitials,NO) valid:valid
        completion:^(NSArray<NSString *> *choices, NSString *message) {
            EEPad *pad = weak;
            if (!pad || pad->_generation != ticket) return;
            if (!valid()) { [pad stop:nil]; return; }
            pad->_busy = NO;
            NSMutableArray *extra = [NSMutableArray array];
            NSUInteger count = MIN(EEPageSize, pad->_words.count-pad->_offset);
            NSArray *local = [pad->_words subarrayWithRange:NSMakeRange(pad->_offset,count)];
            for (NSString *word in choices)
                if (word.length && (!pad->_strictInitials || word.length==spelling.length) &&
                    ![local containsObject:word] && ![extra containsObject:word]) [extra addObject:word];
            pad->_suggestions = extra;
            pad->_notice.stringValue = message.length ? message : @"AI 没有补充其他候选";
            [pad render];
        }];
}
- (void)request:(id)sender {
    [self.window makeFirstResponder:_keys];
    [self predict:YES];
}
- (void)openCommand:(id)sender {
    if (_returning || _command) return;
    _command=YES;
    for (NSView *v in _commandViews) v.hidden=NO;
    [self stop:nil];
    [self.window makeFirstResponder:_prompt];
}
- (void)leaveCommand:(id)sender {
    _command=NO;
    for (NSView *v in _typingViews) v.hidden=NO;
    for (NSView *v in _commandViews) v.hidden=YES;
    [self stop:nil];
    [self.window makeFirstResponder:_keys];
}
- (void)selectAnswer:(id)sender {
    NSUInteger index=_picker.indexOfSelectedItem;
    if (index>=_answers.count) return;
    _preview.string=_answers[index];
    [_preview scrollRangeToVisible:NSMakeRange(0,0)];
    _commandStatus.stringValue=@"核对预览后点「选用到输出」。复制和回填需单独确认。";
    [self render];
}
- (void)accept:(id)sender {
    NSUInteger index=_picker.indexOfSelectedItem;
    if (!_command || index>=_answers.count || _asking) return;
    NSString *word=_answers[index];
    [self leaveCommand:nil];
    [self insertWord:word];
}
- (void)ask:(id)sender {
    if (!_command || ![self ready] || _returning || _prompt.hasMarkedText) return;
    if (_asking) {
        if (sender==_submit) [self stop:nil];
        return;
    }
    [self stop:nil];
    NSString *raw=_prompt.string.copy;
    NSCharacterSet *space=NSCharacterSet.whitespaceAndNewlineCharacterSet;
    NSString *text=[raw stringByTrimmingCharactersInSet:space];
    if ([text hasPrefix:@"<"] && [text hasSuffix:@">"] && text.length>=2)
        text=[[text substringWithRange:NSMakeRange(1,text.length-2)] stringByTrimmingCharactersInSet:space];
    if (!text.length || text.length>8000) {
        _commandStatus.stringValue=@"请输入 1 至 8,000 字指令。";
        [self render];
        return;
    }
    NSUInteger ticket=_generation;
    NSString *recipient=EERecipient();
    _asking=YES;
    _commandStatus.stringValue=@"正在生成候选，按 Esc 返回拼音并取消。";
    [self render];
    __weak EEPad *weak=self;
    BOOL (^valid)(void)=^BOOL{
        EEPad *pad=weak;
        return pad && [pad ready] && pad->_command && pad->_asking && pad->_generation==ticket &&
            [pad->_prompt.string isEqual:raw] && [recipient isEqual:EERecipient()];
    };
    [_model answer:text application:@"" jpeg:nil valid:valid completion:^(NSArray<NSString *> *choices, NSString *message) {
        EEPad *pad=weak;
        if (!pad || pad->_generation!=ticket) return;
        if (!valid()) { [pad stop:nil]; return; }
        pad->_asking=NO;
        NSMutableOrderedSet *items=[NSMutableOrderedSet orderedSet];
        for (NSString *s in choices)
            if (s.length && s.length<=200000) [items addObject:s];
        pad->_answers=items.array;
        if (!items.count) {
            pad->_commandStatus.stringValue=message.length ? message : @"没有可用的候选，请修改要求。";
            [pad render];
            return;
        }
        [pad->_picker removeAllItems];
        for (NSString *s in items) {
            NSString *line=[s substringToIndex:[s lineRangeForRange:NSMakeRange(0,0)].length];
            if (line.length>48) line=[line substringToIndex:NSMaxRange([line rangeOfComposedCharacterSequenceAtIndex:47])];
            [pad->_picker addItemWithTitle:[NSString stringWithFormat:@"%ld　%@",
                (long)pad->_picker.numberOfItems+1,[line stringByTrimmingCharactersInSet:space]]];
        }
        [pad->_picker selectItemAtIndex:0];
        [pad selectAnswer:nil];
    }];
}
- (BOOL)textView:(NSTextView *)text shouldChangeTextInRange:(NSRange)range replacementString:(NSString *)s {
    if (text==_keys && [s hasPrefix:@"<"] && [s hasSuffix:@">"]) {
        [self openCommand:nil];
        _prompt.string=s;
        [self render];
        return NO;
    }
    if (text != _keys || !s.length) return YES;
    NSCharacterSet *letters = [NSCharacterSet characterSetWithCharactersInString:@"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ'"];
    return s.length <= 128 && text.string.length-range.length+s.length <= 128 &&
        [s rangeOfCharacterFromSet:letters.invertedSet].location == NSNotFound;
}
- (void)textDidChange:(NSNotification *)note {
    if (note.object != _keys) {
        if (note.object==_output && !_inserting) _confirmed = nil;
        [self stop:nil]; return;
    }
    [self settings:nil];
    if (_command || _returning || ![self ready] || !EEAutoEnabled(YES) || !EECanPredict(_keys.string.lowercaseString, NO)) return;
    __weak EEPad *weak = self;
    NSUInteger ticket = _generation;
    NSString *recipient = EERecipient();
    _timer = [NSTimer scheduledTimerWithTimeInterval:EEPauseSeconds() repeats:NO block:^(NSTimer * __unused timer) {
        EEPad *pad = weak;
        if (!pad || ticket != pad->_generation) return;
        pad->_timer = nil;
        if ([recipient isEqual:EERecipient()] && [pad ready] && EEAutoEnabled(YES)) [pad predict:NO];
        else [pad stop:nil];
    }];
    _notice.stringValue = @"停顿后补全，按 Esc 可以取消";
    [self render];
}
- (void)textViewDidChangeSelection:(NSNotification *)note {
    if (note.object == _output && _cancel.enabled) [self stop:nil];
}
- (void)turn:(NSInteger)direction {
    [self stop:nil];
    if (direction < 0 && _previous.enabled) _offset -= EEPageSize;
    if (direction > 0 && _next.enabled) _offset += EEPageSize;
    [self render];
    [self.window makeFirstResponder:_keys];
}
- (void)page:(NSButton *)sender { [self turn:sender == _previous ? -1 : 1]; }
- (void)insertWord:(NSString *)text {
    if (!text.length) return;
    [self stop:nil];
    if (_output.selectedRange.length) _confirmed = nil;
    _inserting = YES;
    @try { [_output insertText:text replacementRange:_output.selectedRange]; }
    @finally { _inserting = NO; }
    [_output scrollRangeToVisible:_output.selectedRange];
    _keys.string = @"";
    [self settings:nil];
    [self.window makeFirstResponder:_keys];
}
- (void)choose:(NSButton *)sender {
    if (_returning || _command) return;
    NSUInteger n = sender.tag;
    if (n < EEPageSize && _offset+n < _words.count) {
        NSString *word = _words[_offset+n];
        NSString *spelling = _keys.string.lowercaseString;
        [self insertWord:word];
        BOOL learn=[NSUserDefaults.standardUserDefaults boolForKey:@"Learn"], companion=EECompanionHabitsEnabled();
        if (learn || companion) {
            if (!_confirmed) _confirmed = [NSMutableArray array];
            _profile = EECompanionRevision();
            if (_confirmed.count>=32) [_confirmed removeObjectAtIndex:0];
            [_confirmed addObject:@[spelling,@(_strictInitials),word,@(learn),@(companion)]];
        }
    }
    else if (n >= EEPageSize && n-EEPageSize < _suggestions.count) [self insertWord:_suggestions[n-EEPageSize]];
}
- (BOOL)shortcut:(NSEvent *)event {
    if (_returning) return YES;
    if (_command) return NO;
    NSUInteger flags = event.modifierFlags & (NSEventModifierFlagCommand | NSEventModifierFlagOption |
        NSEventModifierFlagShift | NSEventModifierFlagControl);
    if ([event.characters isEqual:@"<"] && !(flags & ~NSEventModifierFlagShift)) {
        if (!event.isARepeat) [self openCommand:nil];
        return YES;
    }
    if (EEShortcutMatches(EEShortcutPadMode,event)) {
        if (!event.isARepeat) {
            _strictInitials = !_strictInitials;
            [self settings:nil];
        }
        return YES;
    }
    if (EEShortcutMatches(EEShortcutComplete,event)) {
        if (_request.enabled && !event.isARepeat) [self request:nil];
        return YES;
    }
    if (!flags && event.characters.length == 1) {
        unichar c = [event.characters characterAtIndex:0];
        if (c >= '1' && c <= '7') { [self choose:_buttons[c-'1']]; return YES; }
    }
    return NO;
}
- (BOOL)performKeyEquivalent:(NSEvent *)event {
    if ([self ready] && (EEShortcutMatches(EEShortcutComplete,event) || EEShortcutMatches(EEShortcutPadMode,event))
        && [self shortcut:event]) return YES;
    return [super performKeyEquivalent:event];
}
- (void)escape {
    if (_cancel.enabled) [self stop:self];
    else { _keys.string = @""; [self settings:nil]; }
}
- (void)clear:(id)sender {
    _confirmed = nil;
    _keys.string = _output.string = _prompt.string = @"";
    [self settings:nil];
    [self.window makeFirstResponder:_command ? (NSTextView *)_prompt : _keys];
}
- (void)copyOutput:(id)sender {
    if (EEVaultOffline() || !_output.string.length || _returning) return;
    NSPasteboard *board = NSPasteboard.generalPasteboard;
    [board clearContents];
    if (![board setString:_output.string forType:NSPasteboardTypeString]) { NSBeep(); return; }
    [self confirmPicksFor:EECompanionPad];
    if (!_command) {
        [self stop:nil];
        _notice.stringValue=@"已复制全文。";
        [self render];
    }
}
- (void)confirmPicksFor:(NSString *)bundle {
    NSArray *entries = _confirmed;
    _confirmed = nil;
    if (_profile!=EECompanionRevision()) return;
    for (NSArray *entry in entries) {
        BOOL initials=[entry[1] boolValue];
        if ([entry[3] boolValue] && [NSUserDefaults.standardUserDefaults boolForKey:@"Learn"]) {
            // Refresh the non-personal eligibility list before committing a
            // deferred selection. Custom phrases and AI output stay excluded.
            EEReadingWords(entry[0],initials,YES);
            EERememberWord(entry[0],entry[2]);
        }
        if ([entry[4] boolValue]) EECompanionPicked(bundle,entry[0],initials,entry[2]);
    }
}
- (void)fill:(id)sender {
    if (EEVaultOffline() || !_target || _returning || _command || ![self ready]) return;
    if (_target.needsPermission) { [EEPadTarget requestPermission]; return; }
    EEPadTarget *target=_target;
    NSString *text=_output.string.copy;
    if (!target.bundle || !text.length || text.length>200000) return;
    NSAlert *alert=[NSAlert new];
    alert.window.sharingType=NSWindowSharingNone;
    alert.messageText=[NSString stringWithFormat:@"回填到「%@」的原输入框？",target.name];
    alert.informativeText=[NSString stringWithFormat:@"将切回原窗口，写入下方 %lu 字，替换选中的 %lu 字。不会按发送键。"
        @"如果应用不支持，面板会保留输出供复制。",(unsigned long)text.length,(unsigned long)target.replaced];
    NSScrollView *pane=[[NSScrollView alloc] initWithFrame:NSMakeRect(0,0,420,170)];
    NSTextView *view=editor(pane,NO);
    view.editable=NO;
    view.string=text;
    alert.accessoryView=pane;
    [alert addButtonWithTitle:@"取消"];
    [alert addButtonWithTitle:@"切回并写入"];
    if ([alert runModal]!=NSAlertSecondButtonReturn || _target!=target || ![_output.string isEqual:text]) return;
    [self stop:nil];
    _returning=YES;
    [self render];
    __weak EEPad *weak=self;
    [target write:text valid:^BOOL{
        EEPad *pad=weak;
        return pad && pad->_target==target && pad->_returning && pad.window.isVisible && !pad.isHiddenOrHasHiddenAncestor &&
            [pad->_output.string isEqual:text];
    } completion:^(BOOL success,NSString *message) {
        EEPad *pad=weak;
        if (!pad || pad->_target!=target || !pad->_returning) return;
        pad->_target=nil;
        pad->_returning=NO;
        if (success) [pad confirmPicksFor:target.bundle];
        pad->_notice.stringValue=message;
        [pad render];
    }];
}
- (void)dealloc {
    [_timer invalidate];
    [_model cancel];
}
- (void)viewWillMoveToWindow:(NSWindow *)window {
    [super viewWillMoveToWindow:window];
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    if (self.window) {
        _confirmed = nil;
        _target = nil;
        _returning = NO;
        [center removeObserver:self name:nil object:self.window];
        [self stop:nil];
    }
    if (window) {
        for (NSNotificationName event in @[NSWindowWillCloseNotification, NSWindowDidResignKeyNotification]) {
            [center addObserver:self selector:@selector(stop:) name:event object:window];
        }
    }
}
- (void)viewDidMoveToWindow {
    [super viewDidMoveToWindow];
    if (self.window && !self.isHiddenOrHasHiddenAncestor) {
        _target=pendingTarget;
        pendingTarget=nil;
        [self settings:nil];
        [self.window makeFirstResponder:_keys];
    }
}
- (void)viewDidHide {
    [super viewDidHide];
    _target=nil;
    _returning=NO;
    [self stop:nil];
}
- (void)viewDidUnhide {
    [super viewDidUnhide];
    [self settings:nil];
    [self.window makeFirstResponder:_keys];
}

// Exercise the actual text views, candidate controls and stale replies without
// showing a window or using the clipboard, keyboard services or a real model.
- (BOOL)exerciseOffline:(NSMutableDictionary *)test {
#define PAD_CHECK(condition) do { if (!(condition)) { NSLog(@"EEPad offline check failed at line %d",__LINE__); return NO; } } while (0)
    EEPadProbe *probe = (EEPadProbe *)_model;
    auto key = ^(NSString *s, unsigned short code, NSEventModifierFlags flags) {
        [self->_keys keyDown:[NSEvent keyEventWithType:NSEventTypeKeyDown location:NSZeroPoint
            modifierFlags:flags timestamp:0 windowNumber:0 context:nil characters:s
            charactersIgnoringModifiers:s isARepeat:NO keyCode:code]];
    };
    key(@"n", kVK_ANSI_N, 0); key(@"h", kVK_ANSI_H, 0);
    key(@"m", kVK_ANSI_M, NSEventModifierFlagControl);
    PAD_CHECK(_strictInitials && [_words containsObject:@"你好"] && !probe.reply);
    key(@"m", kVK_ANSI_M, NSEventModifierFlagControl);
    PAD_CHECK(!_strictInitials);
    [self clear:nil];
    key(@"s", kVK_ANSI_S, 0); key(@"h", kVK_ANSI_H, 0); key(@"i", kVK_ANSI_I, 0);
    PAD_CHECK([_keys.string isEqual:@"shi"] && _words.count > EEPageSize && _next.enabled && !probe.reply);
    NSString *sixth = _words[EEPageSize];
    key(@"=", kVK_ANSI_Equal, 0);
    PAD_CHECK(!_timer && !_busy && !_suggestions.count);
    key(@"1", kVK_ANSI_1, 0);
    PAD_CHECK([_output.string isEqual:sixth] && !_keys.string.length);
    [self clear:nil];
    key(@"n", kVK_ANSI_N, 0); key(@"i", kVK_ANSI_I, 0);
    PAD_CHECK([_words.firstObject isEqual:@"本地专用词"] && _timer);
    [_timer fire];
    PAD_CHECK(probe.valid && probe.valid() && [probe.spelling isEqual:@"ni"] && !probe.context.length);
    PAD_CHECK([probe.words isEqual:EEStandardWords(@"ni")] && ![probe.words containsObject:@"本地专用词"]);
    key(@"", kVK_Escape, 0);
    PAD_CHECK(!probe.valid());
    probe.reply(@[@"迟到的结果"], @"");
    PAD_CHECK(!_suggestions.count && !_output.string.length);
    key(@"g", kVK_ANSI_G, NSEventModifierFlagControl);
    PAD_CHECK(probe.valid());
    probe.reply(@[@"面板候选甲", @"面板候选乙"], @"");
    PAD_CHECK(_suggestions.count == 2 && !_output.string.length);
    key(@"7", kVK_ANSI_7, 0);
    PAD_CHECK([_output.string isEqual:@"面板候选乙"] && !_keys.string.length);
    key(@"n", kVK_ANSI_N, 0); key(@"g", kVK_ANSI_G, NSEventModifierFlagControl);
    PAD_CHECK(probe.valid() && !probe.context.length);
    test[@"EEAutoPad"] = @"";
    test[@"EEContextPermission"] = @"codex";
    [NSUserDefaults.standardUserDefaults removeVolatileDomainForName:NSArgumentDomain];
    [NSUserDefaults.standardUserDefaults setVolatileDomain:test forName:NSArgumentDomain];
    [self settings:nil];
    PAD_CHECK(!probe.valid());
    key(@"i", kVK_ANSI_I, 0);
    PAD_CHECK(!_timer);
    NSString *longText = [@"前" stringByPaddingToLength:520 withString:@"文" startingAtIndex:0];
    _output.string = [longText stringByAppendingString:@"选区之后"];
    _output.selectedRange = NSMakeRange(520,2);
    key(@"g", kVK_ANSI_G, NSEventModifierFlagControl);
    PAD_CHECK(probe.valid() && [probe.context isEqual:[longText substringFromIndex:8]]);
    [self clear:nil];
    PAD_CHECK(!probe.valid() && !prefix(@"验证码",3).length);
    // Prompt and response live separately from the ordinary output. Only
    // explicit acceptance inserts the selected answer, never a late reply.
    key(@"<",kVK_ANSI_Comma,NSEventModifierFlagShift);
    PAD_CHECK(_command && !_promptBox.hidden && _inputBox.hidden && !_timer);
    _prompt.string=@"<列出两个名称>";
    [self ask:nil];
    PAD_CHECK(_asking && probe.valid() && [probe.prompt isEqual:@"列出两个名称"]);
    [self leaveCommand:nil];
    PAD_CHECK(!probe.valid());
    probe.reply(@[@"已取消"],@"");
    PAD_CHECK(!_command && !_answers.count && !_output.string.length);
    [self openCommand:nil];
    [self ask:nil];
    PAD_CHECK(probe.valid());
    probe.reply(@[@"候选甲",@"候选乙\n第二行",@"候选甲"],@"");
    PAD_CHECK(_answers.count==2 && !_asking && !_output.string.length && [_preview.string isEqual:@"候选甲"]);
    [_picker selectItemAtIndex:1];
    [self selectAnswer:nil];
    PAD_CHECK([_preview.string isEqual:@"候选乙\n第二行"] && !_output.string.length);
    [self accept:nil];
    PAD_CHECK(!_command && !_confirmed.count && [_output.string isEqual:@"候选乙\n第二行"]);
    [self clear:nil];
    test[@"Learn"]=@YES;
    test[@"Picks"]=@{};
    [NSUserDefaults.standardUserDefaults removeVolatileDomainForName:NSArgumentDomain];
    [NSUserDefaults.standardUserDefaults setVolatileDomain:test forName:NSArgumentDomain];
    key(@"n",kVK_ANSI_N,0); key(@"h",kVK_ANSI_H,0); key(@"1",kVK_ANSI_1,0);
    PAD_CHECK(_confirmed.count==1 && [_output.string isEqual:@"你好"]);
    [self clear:nil];
    PAD_CHECK(!_confirmed.count);
    _target=[EEPadTarget fromShortcut:nil];
    [self render];
    PAD_CHECK(!_fill.enabled && _target.reason.length);
    [self viewDidHide];
    PAD_CHECK(!_target && !_returning);
#undef PAD_CHECK
    return YES;
}
@end

NSView *EEPadPage(NSRect frame) { return [[EEPad alloc] initWithFrame:frame model:[EEModel new]]; }

@implementation EEPadProbe
- (void)answer:(NSString *)prompt application:(NSString *)application jpeg:(NSData *)jpeg
         valid:(BOOL (^)(void))valid completion:(void (^)(NSArray<NSString *> *,NSString *))completion {
    self.prompt=application.length || jpeg ? nil : prompt;
    self.valid=valid;
    self.reply=completion;
}
- (void)completeSpelling:(NSString *)spelling context:(NSString *)context candidates:(NSArray<NSString *> *)candidates
                   valid:(BOOL (^)(void))valid completion:(void (^)(NSArray<NSString *> *,NSString *))completion {
    self.spelling = spelling;
    self.context = context;
    self.words = candidates;
    self.valid = valid;
    self.reply = completion;
}
@end

@interface EEOfflinePad : EEPad
@end
@implementation EEOfflinePad
- (BOOL)ready { return YES; }
@end

BOOL EETestPad(void) {
    if (!EETestPadTarget()) return NO;
    NSUserDefaults *prefs = NSUserDefaults.standardUserDefaults;
    NSDictionary *original = [prefs volatileDomainForName:NSArgumentDomain];
    NSMutableDictionary *test = [original mutableCopy] ?: [NSMutableDictionary dictionary];
    [test addEntriesFromDictionary:@{@"Learn":@NO, @"EEModel.UseAPI":@NO, @"EEContextPermission":@"",
        @"EEAutoPad":@"codex", @"EEAutoTyping":@"", @"CustomWords":@{@"ni":@"本地专用词"}}];
    @try {
        [prefs removeVolatileDomainForName:NSArgumentDomain];
        [prefs setVolatileDomain:test forName:NSArgumentDomain];
        EEPad *pad = [[EEOfflinePad alloc] initWithFrame:NSMakeRect(0,0,580,435) model:[EEPadProbe new]];
        [pad layoutSubtreeIfNeeded];
        return [pad exerciseOffline:test];
    } @finally {
        [prefs removeVolatileDomainForName:NSArgumentDomain];
        if (original) [prefs setVolatileDomain:original forName:NSArgumentDomain];
    }
}
