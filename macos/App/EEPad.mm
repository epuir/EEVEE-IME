#import "EEPad.h"
#import "EESticker.h"
#import "EEQuick.h"
#import "EEScript.h"
#import "EEPadCommand.h"
#import "EEComposerChoices.h"
#import "EEAttachments.h"
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#import "EEPadCapture.h"
#import "EECapture.h"
#import "EEPadTarget.h"
#import "EEPaging.h"
#import "EEVault.h"
#import "EECompletion.h"
#import "EECandidates.h"
#import "EELexicon.h"
#import "EEModel.h"
#import "EEModelRouting.h"
#import "EEWork.h"
#import "EEShortcuts.h"
#import "EECompanion.h"
#import <Carbon/Carbon.h>

@interface EEPad : NSView <NSTextViewDelegate>
- (void)useCompatibility:(EEPadTarget *)target;
- (instancetype)initWithFrame:(NSRect)frame model:(EEModel *)model;
- (BOOL)shortcut:(NSEvent *)event;
- (BOOL)commandKey:(NSEvent *)event;
- (BOOL)moveChoice:(NSInteger)step;
- (BOOL)ready;
- (BOOL)pasteImages:(NSPasteboard *)board;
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
@property(copy) NSString *purpose, *question;
@property(copy) NSNumber *usedEffort;
@property(copy) NSArray<NSString *> *words;
@property NSUInteger receivedImages;
@end

// Consume one explicit shortcut binding synchronously during showCenter.
// If the page fails to attach, the next turn cannot inherit the target.
static EEPadTarget *pendingTarget;
static NSMutableSet<NSPanel *> *compatibilityWindows;
void EEPadBindFocusedTarget(NSRunningApplication *origin) {
    if (!NSThread.isMainThread || EEVaultOffline()) return;
    EEPadTarget *target=[EEPadTarget fromShortcut:origin];
    [target prepareCapture];
    pendingTarget=target;
    dispatch_async(dispatch_get_main_queue(),^{ if (pendingTarget==target) pendingTarget=nil; });
}

@interface EEPadPrompt : NSTextView
@property(weak) EEPad *pad;
@end
static NSArray<NSPasteboardType> *EEPadImageTypes(void) {
    return @[NSPasteboardTypeFileURL,NSPasteboardTypePNG,NSPasteboardTypeTIFF,@"public.jpeg",@"public.heic",
        @"com.compuserve.gif",@"com.microsoft.bmp"];
}
@implementation EEPadPrompt
- (void)paste:(id)sender {
    if (![_pad pasteImages:NSPasteboard.generalPasteboard]) [super paste:sender];
}
- (NSDragOperation)draggingEntered:(id<NSDraggingInfo>)sender {
    if ([sender.draggingPasteboard availableTypeFromArray:EEPadImageTypes()]) return NSDragOperationCopy;
    return [super draggingEntered:sender];
}
- (NSDragOperation)draggingUpdated:(id<NSDraggingInfo>)sender {
    if ([sender.draggingPasteboard availableTypeFromArray:EEPadImageTypes()]) return NSDragOperationCopy;
    return [super draggingUpdated:sender];
}
- (BOOL)prepareForDragOperation:(id<NSDraggingInfo>)sender {
    return [sender.draggingPasteboard availableTypeFromArray:EEPadImageTypes()] || [super prepareForDragOperation:sender];
}
- (BOOL)performDragOperation:(id<NSDraggingInfo>)sender {
    return [_pad pasteImages:sender.draggingPasteboard] || [super performDragOperation:sender];
}
- (void)keyDown:(NSEvent *)event {
    if (!self.hasMarkedText && [_pad commandKey:event]) return;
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
        case kVK_UpArrow: if (extend || ![_pad moveChoice:-1]) [super keyDown:event]; return;
        case kVK_DownArrow: if (extend || ![_pad moveChoice:1]) [super keyDown:event]; return;
        case kVK_Delete: [self deleteBackward:nil]; return;
        case kVK_ForwardDelete: [self deleteForward:nil]; return;
        case kVK_LeftArrow: if (extend) [self moveLeftAndModifySelection:nil]; else [self moveLeft:nil]; return;
        case kVK_RightArrow: if (extend) [self moveRightAndModifySelection:nil]; else [self moveRight:nil]; return;
        case kVK_Home: [self moveToBeginningOfLine:nil]; return;
        case kVK_End: [self moveToEndOfLine:nil]; return;
        case kVK_Tab:
            if ([_pad moveChoice:extend ? -1 : 1]) return;
            if (extend) [self.window selectPreviousKeyView:self]; else [self.window selectNextKeyView:self];
            return;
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
    EEPaging *_paging;
    NSMutableDictionary<NSNumber *,NSArray<NSString *> *> *_visited;
    NSUInteger _offset, _generation, _choice;
    EEModel *_model;
    NSTimer *_timer;
    BOOL _busy, _strictInitials;
    BOOL _inserting;
    NSMutableArray<NSArray *> *_confirmed;
    NSUInteger _profile;
    EEPadTarget *_target;
    EEPadCapture *_shot;
    NSButton *_shotButton;
    NSButton *_addImage;
    NSView *_strip;
    EEAttachments *_manualImages;
    BOOL _returning, _command, _asking;
    BOOL _compatibility;
    NSButton *_fill, *_openCommand, *_back, *_submit, *_accept, *_stickers;
    NSButton *_follow, *_undoTurn, *_newCommand, *_roman;
    NSArray<NSView *> *_typingViews, *_commandViews;
    NSTextField *_commandLabel, *_commandStatus;
    NSScrollView *_promptBox, *_previewBox;
    EEPadPrompt *_prompt;
    NSTextView *_preview;
    NSPopUpButton *_picker, *_effort;
    NSString *_effortIdentity;
    NSArray<NSString *> *_answers;
    NSDictionary<NSString *,NSString *> *_captions;
    NSMutableArray<EEPadTurn *> *_history;
    NSString *_answerRecipient, *_reading;
    NSArray<NSString *> *_draftWords;
    BOOL _localInput, _detached, _suppressContext;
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
    _history=[NSMutableArray array];
    _back=button(@"返回拼音",@selector(leaveCommand:));
    _roman=button(@"本机拼音",@selector(changeInput:));
    [_roman setButtonType:NSButtonTypePushOnPushOff];
    _roman.toolTip=@"打开后在指令里直接输入小写拼音，按空格或 1–5 选词。关闭后使用系统输入法。";
    _follow=button(@"追问",@selector(follow:));
    _undoTurn=button(@"上一轮",@selector(undoTurn:));
    _newCommand=button(@"新指令",@selector(newCommand:));
    _submit=button(@"生成  >",@selector(ask:));
    _shotButton=button(@"原窗截图…",@selector(ask:));
    _addImage=button(@"加图…",@selector(pickImages:));
    _addImage.toolTip=@"可在指令框粘贴或拖入图片。最多四张，点缩略图移除。";
    _strip=[[NSView alloc] initWithFrame:NSZeroRect];
    [self addSubview:_strip];
    _accept=button(@"选用到输出",@selector(accept:));
    _promptBox=[[NSScrollView alloc] initWithFrame:NSMakeRect(0,33,frame.size.width,66)];
    _prompt=(EEPadPrompt *)editor(_promptBox,NO,YES);
    _prompt.pad=self;
    [_prompt registerForDraggedTypes:[(_prompt.registeredDraggedTypes ?: @[]) arrayByAddingObjectsFromArray:EEPadImageTypes()]];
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
    _effort=[[NSPopUpButton alloc] initWithFrame:NSZeroRect pullsDown:NO];
    [_effort setAccessibilityLabel:@"本次指令的推理档位"];
    _effort.toolTip=@"只用于下一次指令。高档位可能增加等待时间和费用，不影响拼音补全或全局设置。";
    [self addSubview:_effort];
    _commandViews=@[_commandLabel,_commandStatus,_back,_submit,_accept,_promptBox,_previewBox,_picker,
        _follow,_undoTurn,_newCommand,_roman,_effort,_shotButton,_addImage,_strip];
    for (NSView *view in _commandViews) view.hidden=YES;
    _outputLabel = label(@"输出    可在这里直接编辑", NO);
    _stickers = button(@"表情收藏", @selector(stickers:));
    _stickers.toolTip=@"选中输出框里的短词后搜索表情。没有选词时打开本机收藏。";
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
    [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(settings:) name:EEModelProfileChanged object:nil];
    [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(suspend:) name:NSApplicationDidResignActiveNotification object:NSApp];
    [self settings:nil];
    return self;
}
- (BOOL)isFlipped { return YES; }
- (void)useCompatibility:(EEPadTarget *)target {
    _compatibility=YES;
    _target=target;
    _suppressContext=YES;
    _localInput=YES;
    [self settings:nil];
}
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
    _commandLabel.frame = NSMakeRect(0,6,w-396,20);
    _effort.frame = NSMakeRect(w-395,0,130,29);
    _roman.frame = NSMakeRect(w-265,0,99,29);
    _newCommand.frame = NSMakeRect(w-166,0,74,29);
    _back.frame = NSMakeRect(w-92,0,92,29);
    _promptBox.frame = NSMakeRect(0,33,w,66);
    _prompt.minSize = _promptBox.contentSize;
    _picker.frame = NSMakeRect(0,103,w-337,29);
    _follow.frame = NSMakeRect(w-337,101,64,32);
    _undoTurn.frame = NSMakeRect(w-273,101,74,32);
    _submit.frame = NSMakeRect(w-199,101,91,32);
    _accept.frame = NSMakeRect(w-108,101,108,32);
    CGFloat band=_manualImages.images.count ? 44 : 0;
    _strip.frame=NSMakeRect(0,138,w,band);
    _previewBox.frame = NSMakeRect(0,138+band,w,97-band);
    _preview.minSize = _previewBox.contentSize;
    _commandStatus.frame = NSMakeRect(0,241,w-184,22);
    _addImage.frame = NSMakeRect(w-182,235,76,30);
    _shotButton.frame = NSMakeRect(w-106,235,106,30);
    _outputLabel.frame = NSMakeRect(0,279,w-395,20);
    _stickers.frame = NSMakeRect(w-389,272,94,32);
    _fill.frame = NSMakeRect(w-295,272,115,32);
    _copy.frame = NSMakeRect(w-178,272,102,32);
    _clear.frame = NSMakeRect(w-76,272,76,32);
    _outputBox.frame = NSMakeRect(0,311,w,MAX(60, NSHeight(self.bounds)-311));
    _output.minSize = _outputBox.contentSize;
}
- (void)render {
    _privacy.stringValue = [NSString stringWithFormat:@"补全发送拼音、标准词典候选%@至 %@",
        EEContextEnabled() && !_suppressContext ? @"和面板光标前最多 512 字" : @"", EEProviderLabel()];
    _privacy.toolTip = _suppressContext ? @"切换应用后不再附带旧输出。点「清空」后恢复原设置。" : _privacy.stringValue;
    _previous.enabled = _offset > 0;
    _next.enabled = _words.count && !_paging.busy && (_offset+EEPageSize < _words.count || !_paging.exhausted);
    _next.toolTip = _offset+EEPageSize < _words.count ? @"下一页" : @"在本机词典中查找更多不同的候选";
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
        b.bezelColor = i==_choice && word.length ? NSColor.controlAccentColor : nil;
        b.title = word.length ? [NSString stringWithFormat:@"%lu   %@",(unsigned long)i+1,word] : @"";
        b.toolTip = word;
    }
    _notice.hidden = _suggestions.count > 0;
    _notice.toolTip = _notice.stringValue;
    _request.enabled = !_busy && !_paging.busy && EECanPredict(_keys.string.lowercaseString, YES);
    _cancel.enabled = _busy || _timer || _suggestions.count || _paging.busy;
    _copy.enabled = !_returning && _output.string.length > 0;
    _stickers.hidden=_compatibility;
    _stickers.enabled=!_compatibility && !_returning && !_asking;
    _stickers.title=_output.selectedRange.length ? @"搜表情" : @"表情收藏";
    _clear.enabled = !_returning && (_copy.enabled || _keys.string.length || _prompt.string.length || _history.count || _reading.length);
    _fill.hidden = !_target;
    _fill.title = _target.needsPermission ? @"授权回填…" : @"回填原框…";
    _fill.enabled = !_returning && !_command && (_target.needsPermission ||
        (_target.bundle.length && _copy.enabled && _output.string.length<=200000));
    _outputLabel.stringValue = _target.reason ?: (_target.name ?
        [@"输出 → " stringByAppendingString:_target.name] : (_detached ?
        @"已解除回填，原稿可复制" : @"输出    可在这里直接编辑"));
    _outputLabel.toolTip = _fill.toolTip = _outputLabel.stringValue;
    _output.editable = !_returning;
    _commandLabel.stringValue = _history.count ?
        [NSString stringWithFormat:@"追问含 %lu 轮已选内容 → %@",(unsigned long)_history.count,EEProviderLabel()] :
        [NSString stringWithFormat:@"指令正文 → %@",EERouting::destination(NO,YES)];
    _commandLabel.toolTip = _commandLabel.stringValue;
    _effort.enabled = !_asking && _effort.numberOfItems>1;
    _commandStatus.toolTip = _commandStatus.stringValue;
    _submit.title = _asking ? @"取消生成" : _manualImages.images.count ? @"发图文  >" :
        [self previewOrigin] ? @"预览原窗…" : @"文字  >";
    _addImage.enabled=_command && !_asking && _manualImages.images.count<4;
    _strip.hidden=!_command || !_manualImages.images.count;
    for (NSButton *image in _strip.subviews) image.enabled=!_asking;
    if (_manualImages.images.count) _commandLabel.stringValue=_commandLabel.toolTip=[NSString stringWithFormat:
        @"%lu 图 → %@",(unsigned long)_manualImages.images.count,EERouting::destination(YES,!_history.count && EERouting::shareable(_prompt.string))];
    _shotButton.enabled = _command && !_asking && (_target.canCapture || _target.needsPermission);
    _shotButton.toolTip = _shotButton.enabled ? [NSString stringWithFormat:@"%@  仅这次截图，先核对原窗口和接收方，再裁剪确认。",EEShortcutLabel(EEShortcutVision)] :
        @"请从普通应用的可编辑文本框按面板快捷键。浏览器、终端、隐私窗口和无法复核的目标不截图。";
    _roman.state = _localInput ? NSControlStateValueOn : NSControlStateValueOff;
    _roman.enabled = !_asking;
    _undoTurn.enabled = _history.count && !_asking;
    _follow.enabled = _answers.count && !_asking && _history.count<8 && [_answerRecipient isEqual:EERecipient()];
    _picker.enabled = (_answers.count || _draftWords.count) && !_asking;
    _accept.enabled = _answers.count>0 && !_asking;
    if (_compatibility) {
        _automatic.enabled=_request.enabled=_follow.enabled=_undoTurn.enabled=_addImage.enabled=_shotButton.enabled=NO;
        _automatic.state=NSControlStateValueOff;
        _automatic.hidden=_request.hidden=_cancel.hidden=_addImage.hidden=_shotButton.hidden=YES;
        _follow.hidden=_undoTurn.hidden=YES;
        _privacy.stringValue=_privacy.toolTip=@"兼容输入使用本机拼音。AI 指令只发送本轮文字，不附截图、文件或历史。";
        _notice.stringValue=_target.bundle ? @"选词后请核对并确认回填。关闭窗口后保留原输入框内容。" : @"无法核对原输入框时，请复制输出。";
        _commandLabel.stringValue=_commandLabel.toolTip=[NSString stringWithFormat:@"仅本轮文字 → %@",EEProviderLabel()];
    }
    if (_command) for (NSView *view in _typingViews) view.hidden=YES;
}
- (void)setPictures:(EEAttachments *)images {
    _manualImages=images.images.count ? images : nil;
    for (NSView *view in _strip.subviews.copy) [view removeFromSuperview];
    NSInteger i=0;
    for (NSData *data in images.images) {
        NSImage *picture=[[NSImage alloc] initWithData:data];
        if (!picture) continue;
        NSButton *b=[NSButton buttonWithTitle:@"×" image:picture target:self action:@selector(removeImage:)];
        b.imagePosition=NSImageLeft;
        b.imageScaling=NSImageScaleProportionallyUpOrDown;
        b.bezelStyle=NSBezelStyleRegularSquare;
        b.frame=NSMakeRect(i*85,0,82,40);
        b.tag=i++;
        b.accessibilityLabel=b.toolTip=[NSString stringWithFormat:@"移除第 %ld 张图片",(long)i];
        [_strip addSubview:b];
    }
    [self setNeedsLayout:YES];
}
- (void)removeImage:(NSButton *)sender {
    if (!_command || _asking || sender.superview!=_strip || (NSUInteger)sender.tag>=_manualImages.images.count) return;
    EEAttachments *next=_manualImages.copy;
    [next removeImage:sender.tag];
    [self setPictures:next];
    [self stop:nil];
    [self.window makeFirstResponder:_prompt];
}
- (void)addImages:(NSArray<NSURL *> *)files board:(NSPasteboard *)board recipient:(NSString *)recipient {
    if (_compatibility) { _commandStatus.stringValue=@"兼容输入仅支持文字。"; return; }
    if (!_command || _asking || _returning || ![self ready]) return;
    NSString *error=[EEAttachments pictureErrorForRecipient:recipient] ?: _manualImages.pictureError;
    EEAttachments *next=_manualImages.copy ?: [EEAttachments new];
    if (!error) error=files.count ? [next addURLs:files] : [next addPasteboard:board];
    if (!error && (next.texts.count || next.images.count<=_manualImages.images.count))
        error=@"这里只接受图片。文本和代码文件可以放到独立聊天。";
    if (error.length) { _commandStatus.stringValue=error; [self render]; return; }
    if (_reading.length) [self commitReading:NO];
    [self setPictures:next];
    [self stop:nil];
    [self.window makeFirstResponder:_prompt];
}
- (BOOL)pasteImages:(NSPasteboard *)board {
    if (![board availableTypeFromArray:EEPadImageTypes()]) return NO;
    [self addImages:nil board:board recipient:EEModel.pictureRecipient];
    return YES;
}
- (void)pickImages:(id)sender {
    if (_compatibility) return;
    if (!_command || _asking || ![self ready] || EEVaultOffline()) return;
    NSString *recipient=EEModel.pictureRecipient;
    NSString *error=[EEAttachments pictureErrorForRecipient:recipient] ?: _manualImages.pictureError;
    if (error) { _commandStatus.stringValue=error; [self render]; return; }
    NSOpenPanel *picker=NSOpenPanel.openPanel;
    picker.allowedContentTypes=@[UTTypeImage];
    picker.allowsMultipleSelection=YES;
    picker.canChooseDirectories=NO;
    picker.message=@"添加到本轮指令，发送前可移除。最多四张图片。";
    if ([picker runModal]==NSModalResponseOK && picker.URLs.count)
        [self addImages:picker.URLs board:nil recipient:recipient];
}
- (void)resetCommand {
    _asking=NO;
    _answers=nil;
    _captions=nil;
    _answerRecipient=nil;
    _reading=nil;
    _draftWords=nil;
    _preview.string=@"";
    [_picker removeAllItems];
    [_picker addItemWithTitle:@"候选预览"];
    _commandStatus.stringValue=_compatibility ? @"按 > 仅发送本轮指令，选用候选后确认回填。" :
        _manualImages.images.count ? @"按 > 预览本轮图文。点缩略图移除，原窗截图需另行确认。" :
        @"按 > 发送文字。可以粘贴图片，或点「原窗截图」。";
}
- (void)cancelRequests {
    ++_generation;
    [_shot close];
    _shot=nil;
    [_paging cancel];
    [_timer invalidate];
    _timer = nil;
    [_model cancel];
    _busy = NO;
    _asking = NO;
}
- (void)suspend:(NSNotification *)note {
    if (_compatibility && [note.name isEqual:NSWindowWillCloseNotification]) {
        _target=nil;
        [compatibilityWindows removeObject:note.object];
    }
    // The reviewed capture intentionally foregrounds the original window.
    // Its session independently rejects every unrelated activation.
    if (_shot.active && ([note.name isEqual:NSWindowDidResignKeyNotification] ||
        [note.name isEqual:NSApplicationDidResignActiveNotification])) return;
    BOOL pending=_asking;
    if (!note || [note.name isEqual:NSWindowWillCloseNotification]) [self setPictures:nil];
    [self cancelRequests];
    [_visited removeAllObjects];
    _suggestions=@[];
    _choice=0;
    if (!_returning && (!note || [note.name isEqual:NSApplicationDidResignActiveNotification])) {
        if (_target) _detached=YES;
        if (_output.string.length) _suppressContext=YES;
        _target=nil;
        _confirmed=nil;
    }
    if (pending) _commandStatus.stringValue=@"已取消未完成的生成。草稿仍在，返回后可手动提交。";
    if (!_returning) _notice.stringValue=@"已保留输入和输出。回填需从原输入框重新按面板快捷键。";
    [self render];
}
- (void)stop:(id)sender {
    [self cancelRequests];
    if (sender) [_visited removeAllObjects];
    _suggestions = @[];
    _choice = 0;
    [self resetCommand];
    _notice.stringValue = sender == _cancel || sender == self ? @"已取消补全，仍可使用本地候选" :
        @"AI 建议会出现在这里，点选或按 6、7 后才写入输出";
    [self render];
}
- (void)settings:(NSNotification *)note {
    NSString *recipient=EERecipient();
    if (![_effortIdentity isEqual:recipient] || [note.name isEqual:EEModelProfileChanged]) {
        NSString *previous=[_effortIdentity isEqual:recipient] && _effort.indexOfSelectedItem>0 ?
            _effort.titleOfSelectedItem : nil;
        _effortIdentity=recipient.copy;
        [_effort removeAllItems];
        [_effort addItemWithTitle:@"推理随设置"];
        for (NSString *level in EERouting::levels()) [_effort addItemWithTitle:[@"本次 " stringByAppendingString:level]];
        NSInteger index=previous ? [_effort indexOfItemWithTitle:previous] : 0;
        [_effort selectItemAtIndex:MAX(index,0)];
    }
    if (_confirmed.count && _profile!=EECompanionRevision()) _confirmed = nil;
    _automatic.state = EEAutoEnabled(YES) ? NSControlStateValueOn : NSControlStateValueOff;
    if (_keys.string.length>64 || [_keys.string containsString:@"'"]) _strictInitials = NO;
    _spellingLabel.stringValue = [NSString stringWithFormat:_strictInitials ?
        @"简拼    一个字母对应一个汉字    %@ 切回混拼" : @"混拼    全拼和简拼可混用，试试 nihaosj    %@ 切换简拼",
        EEShortcutLabel(EEShortcutPadMode)];
    _request.title = [@"智能补全  " stringByAppendingString:EEShortcutLabel(EEShortcutComplete)];
    _request.toolTip = _request.title;
    NSString *spelling = _keys.string.lowercaseString;
    [_paging cancel];
    _paging = [[EEPaging alloc] initWithSpelling:spelling initials:_strictInitials locks:nil];
    _visited = [NSMutableDictionary dictionary];
    NSArray *first = spelling.length ? EEReadingWords(spelling,_strictInitials,YES) : @[];
    if (!_suppressContext && !_compatibility && EEUsesLocalPrefix(spelling) && !_output.hasMarkedText && !_output.selectedRange.length &&
        _output.selectedRange.location<=_output.string.length) {
        first=EEContextWords(spelling,prefix(_output.string,_output.selectedRange.location),first,_strictInitials);
    }
    if (spelling.length && !_compatibility) first=EECompanionWords(_target.bundle ?: EECompanionPad,spelling,_strictInitials,first);
    _words = EEPagingUnique(first,nil,spelling,_strictInitials,nil);
    _offset = 0;
    if (_command && (_answers.count || _reading.length)) {
        [self cancelRequests];
        [self render];
    } else [self stop:nil];
}
- (void)toggle:(id)sender {
    [self stop:nil];
    EEToggleAuto(YES);
    [self settings:nil];
}
- (BOOL)ready { return self.window.isKeyWindow && self.window.isVisible && !self.isHiddenOrHasHiddenAncestor; }
- (void)predict:(BOOL)manual {
    if (_compatibility) return;
    NSString *spelling = _keys.string.lowercaseString;
    if (_command || _returning || ![self ready] || !EECanPredict(spelling, manual) || (!manual && !EEAutoEnabled(YES))) return;
    [self stop:nil];
    NSString *recipient = EERecipient();
    BOOL contextEnabled = EEContextEnabled();
    NSString *context = contextEnabled && !_suppressContext ? prefix(_output.string, _output.selectedRange.location) : @"";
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
    void (^update)(NSArray *,NSString *,BOOL)=^(NSArray<NSString *> *choices, NSString *message,BOOL partial) {
            EEPad *pad = weak;
            if (!pad || pad->_generation != ticket || !pad->_busy) return;
            if (!valid()) { [pad stop:nil]; return; }
            if (!partial) pad->_busy = NO;
            NSMutableArray *skip = [pad->_words mutableCopy];
            for (NSNumber *offset in pad->_visited)
                if (offset.unsignedIntegerValue!=pad->_offset) [skip addObjectsFromArray:pad->_visited[offset]];
            NSArray *extra = EEPagingUnique(choices,skip,spelling,pad->_strictInitials,nil);
            if (partial && !extra.count) return;
            pad->_suggestions = extra.count>2 ? [extra subarrayWithRange:NSMakeRange(0,2)] : extra;
            if (!partial) pad->_visited[@(pad->_offset)] = pad->_suggestions;
            pad->_notice.stringValue = message.length ? message : @"AI 没有补充其他候选";
            [pad render];
    };
    _model.spellingPreview=^(NSString *word){ if (word.length) update(@[word],nil,YES); };
    [_model completeSpelling:EEReadingKeys(spelling,_strictInitials) context:context
        candidates:EEReadingWords(spelling,_strictInitials,NO) valid:valid
        completion:^(NSArray *results, NSString *message){ update(results,message,NO); }];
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
- (void)newCommand:(id)sender {
    [self setPictures:nil];
    [_history removeAllObjects];
    [_effort selectItemAtIndex:0];
    _prompt.string=@"";
    [self stop:nil];
    [self.window makeFirstResponder:_prompt];
}
- (void)listAnswers:(NSUInteger)selected {
    [_picker removeAllItems];
    NSUInteger n=0;
    for (NSString *s in _answers) {
        NSString *line=[s substringToIndex:[s lineRangeForRange:NSMakeRange(0,0)].length];
        if (line.length>48) line=[line substringToIndex:NSMaxRange([line rangeOfComposedCharacterSequenceAtIndex:47])];
        NSString *caption=_captions[s];
        [_picker addItemWithTitle:[NSString stringWithFormat:@"%lu　%@%@",(unsigned long)++n,
            [line stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet],
            caption.length ? [@"  ·  " stringByAppendingString:caption] : @""]];
    }
    if (!_compatibility && _answers.count>1 && _history.count<8 && [_answerRecipient isEqual:EERecipient()])
        [_picker addItemWithTitle:@"0　都不是我想要的…"];
    if (selected>=_answers.count) return;
    [_picker selectItemAtIndex:selected];
    [self selectAnswer:nil];
}
- (void)follow:(id)sender {
    if (_compatibility) return;
    NSUInteger index=_picker.indexOfSelectedItem;
    if (!_command || !_follow.enabled || index>=_answers.count || ![_answerRecipient isEqual:EERecipient()]) return;
    EEPadTurn *turn=[EEPadTurn new];
    turn.prompt=_prompt.string;
    turn.recipient=_answerRecipient;
    turn.answers=_answers;
    turn.captions=_captions;
    turn.rejected=sender==_picker;
    turn.index=index;
    NSArray *plan=[_history arrayByAddingObject:turn];
    if (!EEPadFollowPrompt(plan,@"问",EERecipient())) {
        _commandStatus.stringValue=@"已选内容太长，请另开新指令并粘贴需要的片段。";
        return;
    }
    [_history addObject:turn];
    [self setPictures:nil];
    [self stop:nil];
    _prompt.string=@"";
    _preview.string=turn.rejected ? @"此前候选均不合适。补充要求后再提交，不会附上本轮候选。" :
        [NSString stringWithFormat:@"承接第 %lu 项\n%@",(unsigned long)index+1,turn.answers[index]];
    _commandStatus.stringValue=@"输入追问，提交前可核对所有将发送的内容。点「上一轮」可返回。";
    [self render];
    [self.window makeFirstResponder:_prompt];
}
- (void)undoTurn:(id)sender {
    EEPadTurn *turn=_history.lastObject;
    if (!_command || !turn || _asking) return;
    [self setPictures:nil];
    [self stop:nil];
    [_history removeLastObject];
    _prompt.string=turn.prompt;
    _answerRecipient=turn.recipient;
    _answers=turn.answers;
    _captions=turn.captions;
    [self listAnswers:turn.index];
    [self.window makeFirstResponder:_prompt];
}
- (void)changeInput:(id)sender {
    if (!_command || _asking || _prompt.hasMarkedText) return;
    if (_reading.length) [self resetCommand];
    _localInput=!_localInput;
    _commandStatus.stringValue = _localInput ? @"本机拼音已开启。输入小写字母，空格选中，回车保留拼写，Esc 取消拼音。" :
        @"已切回系统输入法。按 > 或 Control + 回车提交。";
    [self render];
    [self.window makeFirstResponder:_prompt];
}
- (void)showReading {
    [_picker removeAllItems];
    NSUInteger n=0;
    for (NSString *word in _draftWords)
        [_picker addItemWithTitle:[NSString stringWithFormat:@"%lu　%@",(unsigned long)++n,word]];
    if (!_draftWords.count) [_picker addItemWithTitle:@"暂无候选"];
    [_picker selectItemAtIndex:0];
    [self selectAnswer:nil];
}
- (void)commitReading:(BOOL)literal {
    if (!_reading.length) return;
    NSUInteger index=_picker.indexOfSelectedItem;
    NSString *word=!literal && index<_draftWords.count ? _draftWords[index] : _reading;
    [self resetCommand];
    [_prompt insertText:word replacementRange:_prompt.selectedRange];
    [self render];
}
- (BOOL)commandKey:(NSEvent *)event {
    if (!_command || _returning || _prompt.hasMarkedText) return NO;
    unsigned short code=event.keyCode;
    NSString *key=event.characters;
    BOOL enter=code==kVK_Return || code==kVK_ANSI_KeypadEnter;
    NSUInteger flags=event.modifierFlags & (NSEventModifierFlagCommand | NSEventModifierFlagControl |
        NSEventModifierFlagOption | NSEventModifierFlagShift);
    if (EEShortcutMatches(EEShortcutVision,event)) {
        if (!event.isARepeat && !_asking) [self ask:_shotButton];
        return YES;
    }
    if (code==kVK_Escape) {
        if (_reading.length || _asking) [self stop:nil];
        else if (_history.count) [self undoTurn:nil];
        else [self leaveCommand:nil];
        return YES;
    }
    if (EEShortcutMatches(EEShortcutPadMode,event)) {
        if (!event.isARepeat) [self changeInput:nil];
        return YES;
    }
    if (([key isEqual:@">"] && !(flags&~NSEventModifierFlagShift)) ||
        (enter && flags==NSEventModifierFlagControl)) {
        if (!event.isARepeat) [self ask:nil];
        return YES;
    }
    if (enter && flags==NSEventModifierFlagCommand && _answers.count) {
        if (!event.isARepeat) [self follow:nil];
        return YES;
    }
    if (flags && !(flags==NSEventModifierFlagShift && code==kVK_Tab)) return NO;
    if ([key isEqual:@"0"] && _answers.count>1 && _follow.enabled) {
        if (!event.isARepeat) [self follow:_picker];
        return YES;
    }
    NSUInteger count=_reading.length ? _draftWords.count : _answers.count;
    if (count) {
        NSInteger index=_picker.indexOfSelectedItem, to=index;
        if (code==kVK_DownArrow || (code==kVK_Tab && !flags)) ++to;
        else if (code==kVK_UpArrow || code==kVK_Tab) --to;
        else if (code==kVK_PageDown) to+=EEPageSize;
        else if (code==kVK_PageUp) to-=EEPageSize;
        else if (key.length==1 && [key characterAtIndex:0]>='1' && [key characterAtIndex:0]<='5') {
            to=(index/(NSInteger)EEPageSize)*EEPageSize+[key characterAtIndex:0]-'1';
            if (to>=(NSInteger)count) return YES;
            [_picker selectItemAtIndex:to];
            if (_reading.length) [self commitReading:NO];
            else [self selectAnswer:nil];
            return YES;
        } else if (enter || code==kVK_Space) {
            if (_reading.length) [self commitReading:enter];
            else if (!event.isARepeat) [self accept:nil];
            return YES;
        } else to=NSNotFound;
        if (to!=NSNotFound) {
            [_picker selectItemAtIndex:MAX(0,MIN(to,(NSInteger)count-1))];
            [self selectAnswer:nil];
            return YES;
        }
    }
    if (_localInput && !_asking) {
        BOOL letter=key.length==1 && [key characterAtIndex:0]>='a' && [key characterAtIndex:0]<='z';
        if (letter || (_reading.length && ([key isEqual:@"'"] || code==kVK_Delete))) {
            NSString *next=code==kVK_Delete ? [_reading substringToIndex:_reading.length-1] :
                [(_reading ?: @"") stringByAppendingString:key];
            if (next.length>128) { NSBeep(); return YES; }
            [self stop:nil];
            if (next.length) {
                _reading=next;
                _draftWords=EEPagingUnique(EEReadingWords(next,NO,NO),nil,next,NO,nil);
                [self showReading];
            }
            return YES;
        }
        if (_reading.length) {
            [self commitReading:NO];
            if (enter || code==kVK_Space) return YES;
        }
    }
    return NO;
}
- (void)leaveCommand:(id)sender {
    [self setPictures:nil];
    _command=NO;
    [_effort selectItemAtIndex:0];
    for (NSView *v in _typingViews) v.hidden=NO;
    for (NSView *v in _commandViews) v.hidden=YES;
    [self stop:nil];
    [self.window makeFirstResponder:_keys];
}
- (void)selectAnswer:(id)sender {
    NSUInteger index=_picker.indexOfSelectedItem;
    if (sender==_picker) [self.window makeFirstResponder:_prompt];
    if (_reading.length) {
        NSMutableArray *lines=[NSMutableArray arrayWithObject:_reading];
        NSUInteger start=index/EEPageSize*EEPageSize;
        for (NSUInteger i=start;i<MIN(start+EEPageSize,_draftWords.count);++i)
            [lines addObject:[NSString stringWithFormat:@"%@%lu %@",i==index ? @"› " : @"",
                (unsigned long)(i-start+1),_draftWords[i]]];
        _preview.string=[lines componentsJoinedByString:@"    "];
        _commandStatus.stringValue=@"空格选中　1–5 选词　↑↓ 浏览　PgUp/PgDn 翻页　回车保留字母";
        [self render];
        return;
    }
    if (index==_answers.count && _answers.count>1) {
        [_picker selectItemAtIndex:0];
        [self follow:_picker];
        return;
    }
    if (index>=_answers.count) return;
    _preview.string=_answers[index];
    [_preview scrollRangeToVisible:NSMakeRange(0,0)];
    _commandStatus.stringValue=_captions[_answers[index]] ?: [NSString stringWithFormat:@"第 %lu / %lu 项　↑↓ 浏览　1–5 选中本页　回车选用　⌘↩ 追问",
        (unsigned long)index+1,(unsigned long)_answers.count];
    [self render];
}
- (void)accept:(id)sender {
    NSUInteger index=_picker.indexOfSelectedItem;
    if (!_command || index>=_answers.count || _asking) return;
    NSString *word=_answers[index];
    [_history removeAllObjects];
    _prompt.string=@"";
    [self leaveCommand:nil];
    [self insertWord:word];
    if (_compatibility && _target.bundle) [self fill:nil];
}
- (BOOL)confirmFollow:(NSString *)prompt {
    if (EEVaultOffline()) return [_model isKindOfClass:EEPadProbe.class];
    NSAlert *review=[NSAlert new];
    review.window.sharingType=NSWindowSharingNone;
    NSUInteger count=_manualImages.images.count;
    review.messageText=[NSString stringWithFormat:@"将本轮内容发送至 %@？",
        count ? EERouting::destination(YES,!_history.count && EERouting::shareable(prompt)) : EEProviderLabel()];
    review.informativeText=count ? [NSString stringWithFormat:@"附加下方 %lu 张图片，不会截取原窗口。请核对问题、选项和图片中的信息。",(unsigned long)count] :
        @"请核对下面的本次追问、历次问题和已选项。不会附加输出框、原窗口或其他候选。";
    NSScrollView *box=[[NSScrollView alloc] initWithFrame:NSMakeRect(0,0,456,185)];
    NSTextView *content=editor(box,NO);
    content.editable=NO;
    content.string=prompt;
    if (count) {
        NSView *body=[[NSView alloc] initWithFrame:NSMakeRect(0,0,456,275)];
        [body addSubview:box];
        NSInteger i=0;
        for (NSData *data in _manualImages.images) {
            NSImageView *thumb=[[NSImageView alloc] initWithFrame:NSMakeRect(114*i++,190,108,82)];
            thumb.imageScaling=NSImageScaleProportionallyUpOrDown;
            thumb.image=[[NSImage alloc] initWithData:data];
            [body addSubview:thumb];
        }
        review.accessoryView=body;
    } else review.accessoryView=box;
    [review addButtonWithTitle:@"取消"];
    [review addButtonWithTitle:count ? @"发送图文" : @"发送追问"];
    return [review runModal]==NSAlertSecondButtonReturn;
}
- (BOOL)confirmShot:(NSString *)request target:(EEPadTarget *)target {
    if (EEVaultOffline()) return NO;
    if (!target.canCapture && !target.needsPermission) return NO;
    NSAlert *alert=[NSAlert new];
    alert.window.sharingType=NSWindowSharingNone;
    if (target.needsPermission || ![EECapture authorized]) {
        alert.messageText=target.needsPermission ? @"需要辅助功能权限核对原输入框" : @"需要录屏权限截取指定窗口";
        alert.informativeText=@"这一步只请求权限，不会截图或发送。授权后，请在原输入框重新按面板快捷键。";
        [alert addButtonWithTitle:@"取消"];
        [alert addButtonWithTitle:@"请求权限"];
        if ([alert runModal]==NSAlertSecondButtonReturn) {
            if (target.needsPermission) [EEPadTarget requestPermission];
            else [EECapture requestAccess];
        }
        return NO;
    }
    alert.messageText=[NSString stringWithFormat:@"切回「%@」并截取原窗口一次？",target.name];
    BOOL mayReview=!_history.count && EERouting::shareable(request);
    NSString *service=[NSString stringWithFormat:@"%@。若选「仅发文字」，接收方为 %@",
        EERouting::destination(YES,mayReview),EERouting::destination(NO,mayReview)];
    alert.informativeText=[NSString stringWithFormat:@"仅截唤起面板的一个窗口，可能含标题、侧栏和对话等敏感信息。"
        @"先在本机预览，可裁剪或取消。再次确认才会发送下方文字与选中的图片。\n\n"
        @"接收方为 %@。生成期间请保持原窗口和输入位置不变。",service];
    NSScrollView *box=[[NSScrollView alloc] initWithFrame:NSMakeRect(0,0,456,140)];
    NSTextView *view=editor(box,NO);
    view.editable=NO;
    view.string=request;
    alert.accessoryView=box;
    [alert addButtonWithTitle:@"取消"];
    [alert addButtonWithTitle:@"切回并预览"];
    return [alert runModal]==NSAlertSecondButtonReturn;
}
- (BOOL)previewOrigin {
    return !_compatibility && !_history.count && !_manualImages.images.count && _target.canCapture &&
        [NSUserDefaults.standardUserDefaults boolForKey:@"EEPadAutoOrigin"];
}
- (void)ask:(id)sender {
    if (!_command || ![self ready] || _returning || _prompt.hasMarkedText) return;
    if (_asking) {
        if (sender==_submit) [self stop:nil];
        return;
    }
    BOOL picture=sender==_shotButton || [self previewOrigin];
    if (_compatibility && (picture || _history.count || _manualImages.images.count)) {
        _commandStatus.stringValue=@"兼容输入只发送本轮文字。"; return;
    }
    EEPadTarget *target=picture ? _target : nil;
    if (picture && !target.canCapture && !target.needsPermission) {
        _commandStatus.stringValue=@"无法核对安全的原输入框，请从普通文本框用面板快捷键打开。";
        [self render];
        return;
    }
    if (_reading.length) [self commitReading:NO];
    NSString *raw=_prompt.string.copy;
    NSString *text=EEPadQuestion(raw);
    if (!_compatibility && !_history.count && !_manualImages.images.count && EEStickerRequest(text)) {
        // A plain topic never goes through the automatic screenshot path.
        [self stop:nil];
        _commandStatus.stringValue=@"在表情窗口选择图片。原指令草稿会保留。";
        EEOpenPadStickers(text,_target);
        return;
    }
    if (EEScriptCommand(text)) {
        _commandStatus.stringValue=@"脚本指令请在普通编辑器中用 <…> 提交，面板未发送。";
        [self render];
        return;
    }
    if (!text.length || text.length>8000) {
        _commandStatus.stringValue=@"请输入 1 至 8,000 字指令。";
        [self render];
        return;
    }
    NSString *recipient=EERecipient();
    NSString *routing=EEModel.collaborationIdentity;
    EEAttachments *manual=_manualImages;
    NSArray<NSData *> *photos=manual.images ?: @[];
    if (manual.pictureError) {
        _commandStatus.stringValue=manual.pictureError;
        [self render]; return;
    }
    if (_history.count && ![_history.lastObject.recipient isEqual:recipient]) {
        _commandStatus.stringValue=@"模型已切换，旧内容不会转发。请切回原模型或点「新指令」。";
        [self render];
        return;
    }
    NSString *request=EEPadFollowPrompt(_history,text,recipient);
    if (!request.length) {
        _commandStatus.stringValue=@"含追问的内容不能超过 8,000 字，请缩短或另开新指令。";
        [self render];
        return;
    }
    if (picture && photos.count>=4) {
        _commandStatus.stringValue=@"手动附图和截图总计最多四张。先移除一张再截图。";
        [self render]; return;
    }
    NSString *disclosure=photos.count ? [NSString stringWithFormat:
        @"本轮还包含已选的 %lu 张手动附图。选择「仅发文字」将排除所有图片。\n\n%@",
        (unsigned long)photos.count,request] : request;
    if (picture) {
        if (![self confirmShot:disclosure target:target] || _target!=target || !target.canCapture) return;
    } else if ((_history.count || photos.count) && ![self confirmFollow:request]) return;
    if (![self ready] || !_command || ![_prompt.string isEqual:raw] || ![recipient isEqual:EERecipient()] ||
        manual!=_manualImages || manual.pictureError || ![request isEqual:EEPadFollowPrompt(_history,text,recipient)] ||
        ![routing isEqual:EEModel.collaborationIdentity]) return;
    if (picture) {
        [self cancelRequests];
        _shot=[EEPadCapture new];
    } else [self stop:nil];
    NSUInteger ticket=_generation;
    _asking=YES;
    _commandStatus.stringValue=picture ? @"正在切回原窗口，仅确认后才发送。" : @"正在生成候选，按 Esc 取消并保留草稿。";
    [self render];
    __weak EEPad *weak=self;
    __weak EEPadCapture *session=_shot;
    BOOL (^attached)(void)=^BOOL{
        EEPad *pad=weak;
        return pad && pad->_command && pad->_asking && pad->_generation==ticket &&
            pad->_manualImages==manual && !manual.pictureError &&
            (!picture || (session && pad->_shot==session && pad->_target==target && pad.window.isVisible &&
                !pad.isHiddenOrHasHiddenAncestor && !pad.window.isMiniaturized)) &&
            [pad->_prompt.string isEqual:raw] && [recipient isEqual:EERecipient()] &&
            [routing isEqual:EEModel.collaborationIdentity];
    };
    BOOL (^valid)(void)=^BOOL{ return attached() && (picture ? [session current] : [weak ready]); };
    NSInteger level=_effort.indexOfSelectedItem;
    void (^result)(NSArray<NSString *> *,NSString *)=^(NSArray<NSString *> *choices, NSString *message) {
        EEPad *pad=weak;
        if (!pad || pad->_generation!=ticket) return;
        if (!valid()) {
            if (picture) [pad suspend:nil];
            else [pad stop:nil];
            return;
        }
        if (picture) {
            [session returnToPanel];
            pad->_shot=nil;
            [pad resetCommand];
        }
        pad->_asking=NO;
        NSMutableOrderedSet *items=[NSMutableOrderedSet orderedSet];
        for (NSString *s in choices)
            if (s.length && s.length<=200000) [items addObject:s];
        NSMutableDictionary *info=[NSMutableDictionary dictionary];
        pad->_answers=EEComposerValues(items.array,text,pad->_target.bundle,info);
        pad->_captions=info.copy;
        if (!items.count) {
            pad->_commandStatus.stringValue=message.length ? message : @"没有可用的候选，请修改要求。";
            [pad render];
            return;
        }
        [pad setPictures:nil];
        pad->_answerRecipient=recipient;
        [pad listAnswers:0];
    };
    void (^submit)(NSArray<NSData *> *)=^(NSArray<NSData *> *images) {
        EEPad *pad=weak;
        if (!pad || !valid()) return;
        if (!picture) images=photos;
        else if (images.count && photos.count) {
            if (images.count+photos.count>4) {
                result(@[],@"手动图和截图总计超过四张，请减少选区后重试。");
                return;
            }
            images=[photos arrayByAddingObjectsFromArray:images];
        }
        [pad->_effort selectItemAtIndex:0];
        pad->_model.instructionThinkingOverride = level>0 && [pad->_effortIdentity isEqual:recipient] ? @(level-1) : nil;
        // Explicitly reviewed images must never silently turn into text.
        EERouting::prepare(pad->_model,text,pad->_compatibility || pad->_history.count>0,images.count>0,NO);
        if (images.count) pad->_model.visionQuestion=text;
        if (images.count) [pad->_model answer:request application:@"" images:images valid:valid completion:result];
        else [pad->_model answer:request application:@"" jpeg:nil valid:valid completion:result];
    };
    if (!picture) { submit(@[]); return; }
    [_shot begin:target prompt:disclosure mayReview:(!_history.count && EERouting::shareable(request))
        valid:attached ready:submit failed:^(NSString *message) {
        EEPad *pad=weak;
        if (!pad || pad->_generation!=ticket || pad->_shot!=session) return;
        [pad cancelRequests];
        pad->_target=nil;
        pad->_confirmed=nil;
        pad->_detached=YES;
        if (pad->_output.string.length) pad->_suppressContext=YES;
        pad->_commandStatus.stringValue=message;
        [pad render];
    }];
}
- (BOOL)textView:(NSTextView *)text shouldChangeTextInRange:(NSRange)range replacementString:(NSString *)s {
    if (text==_keys && [s hasPrefix:@"<"] && [s hasSuffix:@">"]) {
        [self openCommand:nil];
        [_history removeAllObjects];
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
        [_visited removeAllObjects];
        [self stop:nil]; return;
    }
    [self settings:nil];
    if (_compatibility || _command || _returning || ![self ready] || !EEAutoEnabled(YES) || !EECanPredict(_keys.string.lowercaseString, NO)) return;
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
    if (note.object == _output) {
        _stickers.title=_output.selectedRange.length ? @"搜表情" : @"表情收藏";
        [_visited removeAllObjects];
        if (_cancel.enabled) [self stop:nil];
    }
}
- (void)stickers:(id)sender {
    if (![self ready] || !_stickers.enabled || _compatibility || _output.hasMarkedText) return;
    NSRange range=_output.selectedRange;
    NSString *value=_output.string;
    if (range.location>value.length || range.length>value.length-range.location) return;
    if (range.length>32) {
        NSAlert *info=[NSAlert new];
        info.messageText=@"请选中不超过 32 字的表情主题";
        info.informativeText=@"只选中一个简短的公开关键词。未发起搜索。";
        [info runModal]; return;
    }
    [self stop:nil];
    EEOpenStickers([[value substringWithRange:range] stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet]);
}
- (void)turn:(NSInteger)direction {
    if (_returning || _command || !direction || !_words.count ||
        (direction>0 && !_next.enabled) || (direction<0 && !_previous.enabled)) return;
    [self stop:nil];
    if (direction>0 && _offset+EEPageSize>=_words.count) {
        // Only the local dictionary is searched. Previous model suggestions
        // are exclusion keys in memory, never a prompt or a learned choice.
        NSMutableArray *excluded = [NSMutableArray array];
        for (NSArray *page in _visited.allValues) [excluded addObjectsFromArray:page];
        NSUInteger ticket = _generation, previous = _words.count;
        _notice.stringValue = @"正在本机词典中查找更多候选…";
        __weak EEPad *weak = self;
        [_paging expand:_words excluding:excluded completion:^(NSArray<NSString *> *all) {
            EEPad *pad = weak;
            if (!pad || pad->_generation!=ticket || pad->_command || pad->_returning || ![pad ready]) return;
            if (all.count>previous) {
                pad->_words = all;
                pad->_offset = (previous/EEPageSize)*EEPageSize;
                pad->_notice.stringValue = @"已在本机找到更多不同的候选";
            } else pad->_notice.stringValue = @"没有更多不同的候选，已保留当前页";
            pad->_suggestions = pad->_visited[@(pad->_offset)] ?: @[];
            [pad render];
        }];
    } else {
        if (direction<0) _offset-=EEPageSize;
        else _offset+=EEPageSize;
        _suggestions = _visited[@(_offset)] ?: @[];
    }
    [self render];
    [self.window makeFirstResponder:_keys];
}
- (void)page:(NSButton *)sender { [self turn:sender == _previous ? -1 : 1]; }
- (BOOL)moveChoice:(NSInteger)step {
    if (_returning || _command || (!_words.count && !_suggestions.count)) return NO;
    for (NSUInteger count=0;count<_buttons.count;++count) {
        _choice=(_choice+_buttons.count+step)%_buttons.count;
        if (!_buttons[_choice].hidden) { [self render]; return YES; }
    }
    return NO;
}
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
    NSUInteger n = sender ? sender.tag : _choice;
    if (n < EEPageSize && _offset+n < _words.count) {
        NSString *word = _words[_offset+n];
        NSString *spelling = _keys.string.lowercaseString;
        [self insertWord:word];
        if (_compatibility) {
            if (_target.bundle) [self fill:nil];
            return;
        }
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
    if (_command && [self ready] && self.window.firstResponder==_prompt &&
        (EEShortcutMatches(EEShortcutPadMode,event) || EEShortcutMatches(EEShortcutVision,event) || (event.keyCode==kVK_Return &&
        (event.modifierFlags&(NSEventModifierFlagCommand|NSEventModifierFlagControl)))))
        return [self commandKey:event];
    if ([self ready] && (EEShortcutMatches(EEShortcutComplete,event) || EEShortcutMatches(EEShortcutPadMode,event))
        && [self shortcut:event]) return YES;
    return [super performKeyEquivalent:event];
}
- (void)escape {
    if (_cancel.enabled) [self stop:self];
    else { _keys.string = @""; [self settings:nil]; }
}
- (void)clear:(id)sender {
    [self setPictures:nil];
    _confirmed = nil;
    _suppressContext=_compatibility;
    [_history removeAllObjects];
    [_effort selectItemAtIndex:0];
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
        if (pad->_compatibility) {
            if (success) [pad.window close];
            else pad->_notice.stringValue=message;
        }
    }];
}
- (void)dealloc {
    [_shot close];
    [_timer invalidate];
    [_paging cancel];
    [_model cancel];
}
- (void)viewWillMoveToWindow:(NSWindow *)window {
    [super viewWillMoveToWindow:window];
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    if (self.window) {
        _confirmed = nil;
        [_visited removeAllObjects];
        _returning = NO;
        [center removeObserver:self name:nil object:self.window];
        [self suspend:nil];
    }
    if (window) {
        for (NSNotificationName event in @[NSWindowWillCloseNotification, NSWindowDidResignKeyNotification]) {
            [center addObserver:self selector:@selector(suspend:) name:event object:window];
        }
    }
}
- (void)viewDidMoveToWindow {
    [super viewDidMoveToWindow];
    if (self.window && !self.isHiddenOrHasHiddenAncestor) {
        if (!_compatibility) {
            _target=pendingTarget;
            pendingTarget=nil;
        }
        if (_target) {
            _detached=NO;
            if (_output.string.length) _suppressContext=YES;
        }
        [self settings:nil];
        [self.window makeFirstResponder:_command ? (NSTextView *)_prompt : _keys];
    }
}
- (void)viewDidHide {
    [super viewDidHide];
    [_visited removeAllObjects];
    _returning=NO;
    [self suspend:nil];
}
- (void)viewDidUnhide {
    [super viewDidUnhide];
    [self settings:nil];
    [self.window makeFirstResponder:_command ? (NSTextView *)_prompt : _keys];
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
    auto commandKey = ^(NSString *s,unsigned short code,NSEventModifierFlags flags) {
        [self->_prompt keyDown:[NSEvent keyEventWithType:NSEventTypeKeyDown location:NSZeroPoint
            modifierFlags:flags timestamp:0 windowNumber:0 context:nil characters:s
            charactersIgnoringModifiers:s isARepeat:NO keyCode:code]];
    };
    key(@"n", kVK_ANSI_N, 0); key(@"h", kVK_ANSI_H, 0);
    key(@"",kVK_DownArrow,0);
    PAD_CHECK(_choice==1);
    key(@"",kVK_UpArrow,0);
    PAD_CHECK(_choice==0);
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
    NSArray *firstWords = _words.copy;
    for (NSUInteger i=0; i<firstWords.count && _offset+EEPageSize<_words.count; ++i) [self turn:1];
    NSUInteger lastOffset = _offset;
    key(@"",kVK_PageDown,0);
    PAD_CHECK(_paging.busy && !_next.enabled && !probe.reply);
    NSDate *until = [NSDate dateWithTimeIntervalSinceNow:3];
    while (_paging.busy && until.timeIntervalSinceNow>0)
        [NSRunLoop.mainRunLoop runMode:NSDefaultRunLoopMode beforeDate:[NSDate dateWithTimeIntervalSinceNow:.01]];
    PAD_CHECK(!_paging.busy && _words.count>firstWords.count && !probe.reply && !_confirmed.count);
    PAD_CHECK([[_words subarrayWithRange:NSMakeRange(0,firstWords.count)] isEqual:firstWords]);
    PAD_CHECK(_offset>=lastOffset && _offset/EEPageSize==firstWords.count/EEPageSize);
    PAD_CHECK(EEPagingUnique(_words,nil,@"shi",NO,nil).count==_words.count);
    NSArray *expanded = _words;
    [self turn:-1];
    [self turn:1];
    PAD_CHECK(_words==expanded && !_paging.busy && !_busy && !probe.reply);
    for (NSUInteger i=0; i<expanded.count && _offset>EEPageSize; ++i) [self turn:-1];
    key(@"1", kVK_ANSI_1, 0);
    PAD_CHECK([_output.string isEqual:sixth] && !_keys.string.length);
    PAD_CHECK(_offset==0 && !_words.count && !_paging.busy);
    NSArray *duplicates = @[@"A 你好！",@"a，你好。",@"B你好",@"b 你好"];
    NSArray *unique = EEPagingUnique(duplicates,@[@"a 你 好"],@"ab",NO,nil);
    PAD_CHECK(unique.count==1 && [unique.firstObject isEqual:@"B你好"]);
    NSArray *locked = EEPagingUnique(@[@"你好",@"您好",@"你号",@"你a",@"你 好"],nil,@"nh",YES,@"你.");
    PAD_CHECK(([locked isEqual:@[@"你好",@"你号"]]));
    PAD_CHECK(!EEPagingUnique(locked,nil,@"nh",NO,@"你").count);
    _keys.string = @"shi";
    [self settings:nil];
    for (NSUInteger i=0; i<firstWords.count && _offset+EEPageSize<_words.count; ++i) [self turn:1];
    [self turn:1];
    EEPaging *stale = _paging;
    PAD_CHECK(stale.busy);
    [self clear:nil];
    PAD_CHECK(!stale.busy && _paging!=stale && !_offset && !_words.count);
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
    auto preview=probe.spellingPreview;
    PAD_CHECK(preview);
    preview(@"面板候选甲");
    PAD_CHECK(_busy && _suggestions.count==1 && !_output.string.length);
    probe.reply(@[@"面板候选甲", @"面板 候选甲！", @"面板候选乙"], @"");
    preview(@"过期首项");
    PAD_CHECK(_suggestions.count == 2 && !_output.string.length);
    [self turn:1];
    PAD_CHECK(_offset==EEPageSize && !_suggestions.count && !_busy);
    [self turn:-1];
    PAD_CHECK(!_offset && _suggestions.count==2 && !_busy);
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
    [self render];
    PAD_CHECK(_stickers.enabled && [_stickers.title isEqual:@"搜表情"]);
    key(@"g", kVK_ANSI_G, NSEventModifierFlagControl);
    PAD_CHECK(probe.valid() && [probe.context isEqual:[longText substringFromIndex:8]]);
    [self clear:nil];
    PAD_CHECK(!probe.valid() && !prefix(@"验证码",3).length);
    // Prompt and response live separately from the ordinary output. Only
    // explicit acceptance inserts the selected answer, never a late reply.
    key(@"<",kVK_ANSI_Comma,NSEventModifierFlagShift);
    PAD_CHECK(_command && !_promptBox.hidden && _inputBox.hidden && !_timer);
    PAD_CHECK(!_shotButton.enabled && !_shot);
    NSString *beforeShot=probe.prompt.copy;
    _prompt.string=@"<表情 鼓掌>";
    [self ask:nil];
    PAD_CHECK(!_asking && !_shot && ((!beforeShot && !probe.prompt) || [beforeShot isEqual:probe.prompt]));
    PAD_CHECK([_prompt.string isEqual:@"<表情 鼓掌>"] && [_stickers.title isEqual:@"表情收藏"]);
    _prompt.string=@"截图前必须确认";
    [self ask:_shotButton];
    PAD_CHECK(!_asking && !_shot && ((!beforeShot && !probe.prompt) || [beforeShot isEqual:probe.prompt]));
    _target=[EEPadTarget fromShortcut:nil];
    [self render];
    [self ask:_shotButton];
    PAD_CHECK(!_shotButton.enabled && !_shot && !_asking && [_prompt.string isEqual:@"截图前必须确认"]);
    _target=nil;
    [self newCommand:nil];
    commandKey(@"m",kVK_ANSI_M,NSEventModifierFlagControl);
    commandKey(@"n",kVK_ANSI_N,0);
    commandKey(@"h",kVK_ANSI_H,0);
    PAD_CHECK(_localInput && [_reading isEqual:@"nh"] && [_draftWords containsObject:@"你好"] && !_asking);
    [_picker selectItemAtIndex:[_draftWords indexOfObject:@"你好"]];
    commandKey(@" ",kVK_Space,0);
    PAD_CHECK(!_reading.length && [_prompt.string isEqual:@"你好"] && !_output.string.length);
    commandKey(@"m",kVK_ANSI_M,NSEventModifierFlagControl);
    PAD_CHECK(!_localInput && _effort.numberOfItems==6);
    _prompt.string=@"<列出两个名称>";
    [_effort selectItemAtIndex:3];
    [self ask:nil];
    PAD_CHECK(_asking && probe.valid() && [probe.prompt isEqual:@"列出两个名称"]);
    PAD_CHECK([probe.usedEffort isEqual:@2] && !_effort.indexOfSelectedItem);
    PAD_CHECK([probe.purpose isEqual:@"ordinary"] && [probe.question isEqual:@"列出两个名称"]);
    PAD_CHECK(!EERouting::purpose(@"我的验证码",NO,NO,NO));
    PAD_CHECK([EERouting::purpose(@"查看附图",NO,YES,NO) isEqual:@"attachment"]);
    PAD_CHECK([EERouting::purpose(@"查看窗口",NO,YES,YES) isEqual:@"screenshot"]);
    PAD_CHECK([EERouting::purpose(@"查看附图",YES,YES,NO) isEqual:@"attachmentOnly"]);
    PAD_CHECK([EERouting::purpose(@"查看窗口",YES,YES,YES) isEqual:@"screenshotOnly"]);
    [self leaveCommand:nil];
    PAD_CHECK(!probe.valid());
    probe.reply(@[@"已取消"],@"");
    PAD_CHECK(!_command && !_answers.count && !_output.string.length);
    [self openCommand:nil];
    [self ask:nil];
    PAD_CHECK(probe.valid() && !probe.usedEffort);
    probe.reply(@[@"候选甲",@"候选乙\n第二行",@"候选甲"],@"");
    PAD_CHECK(_answers.count==2 && !_asking && !_output.string.length && [_preview.string isEqual:@"候选甲"]);
    commandKey(@"",kVK_DownArrow,0);
    PAD_CHECK([_preview.string isEqual:@"候选乙\n第二行"] && !_output.string.length);
    _target=[EEPadTarget fromShortcut:nil];
    [self suspend:[NSNotification notificationWithName:NSApplicationDidResignActiveNotification object:NSApp]];
    PAD_CHECK(!_target && _detached && _answers.count==2 && [_preview.string isEqual:@"候选乙\n第二行"]);
    commandKey(@"\r",kVK_Return,NSEventModifierFlagCommand);
    PAD_CHECK(_history.count==1 && !_answers.count && !_prompt.string.length && !_asking);
    _prompt.string=@"改得更短";
    PAD_CHECK(!EEPadFollowPrompt(_history,_prompt.string,@"other-profile"));
    [self ask:nil];
    PAD_CHECK(!probe.purpose && !probe.question);
    PAD_CHECK(probe.valid() && [probe.prompt containsString:@"候选乙"] && ![probe.prompt containsString:@"候选甲"] &&
        [probe.prompt containsString:@"改得更短"] && [probe.prompt containsString:@"列出两个名称"]);
    probe.reply(@[@"一",@"二",@"三",@"四",@"五",@"六",@"七"],@"");
    commandKey(@"",kVK_PageDown,0);
    commandKey(@"2",kVK_ANSI_2,0);
    PAD_CHECK([_preview.string isEqual:@"七"] && !_output.string.length);
    [self follow:nil];
    _prompt.string=@"改为英文";
    [self ask:nil];
    PAD_CHECK(probe.valid() && [probe.prompt containsString:@"七"] && [probe.prompt containsString:@"候选乙"]);
    [self suspend:nil];
    PAD_CHECK(!probe.valid() && !_asking && [_prompt.string isEqual:@"改为英文"]);
    probe.reply(@[@"迟到的指令"],@"");
    PAD_CHECK(!_answers.count && !_output.string.length);
    [self undoTurn:nil];
    PAD_CHECK(_history.count==1 && [_preview.string isEqual:@"七"]);
    commandKey(@"",kVK_Escape,0);
    PAD_CHECK(!_history.count && [_preview.string isEqual:@"候选乙\n第二行"]);
    commandKey(@"\r",kVK_Return,0);
    PAD_CHECK(!_command && !_confirmed.count && [_output.string isEqual:@"候选乙\n第二行"]);
    [self clear:nil];
    [self openCommand:nil];
    _prompt.string=@"给两个名字";
    [self ask:nil];
    PAD_CHECK(probe.valid());
    probe.reply(@[@"风格 | 候选值 | 简介\n---|---|---\n简洁 | Snow | 雪\n古典 | Plum | 梅"],@"");
    PAD_CHECK(_answers.count==2 && [_preview.string isEqual:@"Snow"] && [_commandStatus.stringValue containsString:@"简洁"]);
    commandKey(@"0",kVK_ANSI_0,0);
    PAD_CHECK(_history.lastObject.rejected && !_asking && !_answers.count && !_prompt.string.length);
    NSString *retry=EEPadFollowPrompt(_history,@"要中文",EERecipient());
    PAD_CHECK([retry containsString:@"均不合适"] && ![retry containsString:@"Plum"] && ![retry containsString:@"Snow"]);
    [self undoTurn:nil];
    commandKey(@"2",kVK_ANSI_2,0);
    commandKey(@"\r",kVK_Return,0);
    PAD_CHECK(!_command && [_output.string isEqual:@"Plum"]);
    [self clear:nil];
    [self openCommand:nil];
    NSBitmapImageRep *pixel=[[NSBitmapImageRep alloc] initWithBitmapDataPlanes:nullptr pixelsWide:8 pixelsHigh:8
        bitsPerSample:8 samplesPerPixel:4 hasAlpha:YES isPlanar:NO colorSpaceName:NSDeviceRGBColorSpace bytesPerRow:32 bitsPerPixel:32];
    PAD_CHECK(pixel && pixel.bitmapData);
    memset(pixel.bitmapData,0xFF,256);
    NSData *png=[pixel representationUsingType:NSBitmapImageFileTypePNG properties:@{}];
    NSPasteboard *board=[NSPasteboard pasteboardWithUniqueName];
    [board clearContents];
    BOOL pasted=png && [board setData:png forType:NSPasteboardTypePNG] && [self pasteImages:board];
    [board releaseGlobally];
    PAD_CHECK(pasted && _manualImages.images.count==1 && _strip.subviews.count==1);
    [self removeImage:(NSButton *)_strip.subviews.firstObject];
    PAD_CHECK(!_manualImages && !_strip.subviews.count);
    EEAttachments *testImages=[EEAttachments new];
    PAD_CHECK(![testImages addJPEG:png]);
    [self setPictures:testImages];
    _prompt.string=@"描述颜色";
    [self ask:nil];
    PAD_CHECK(probe.valid() && probe.receivedImages==1 && [probe.purpose isEqual:@"attachment"]);
    probe.reply(@[@"白色"],@"");
    PAD_CHECK(!_manualImages && !_strip.subviews.count && [_preview.string isEqual:@"白色"]);
    [self newCommand:nil];
    [self leaveCommand:nil];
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
    [self useCompatibility:[EEPadTarget fromCompatibility:nil]];
    PAD_CHECK(!_request.enabled && !_automatic.enabled && !_follow.enabled && !_shotButton.enabled && !_addImage.enabled);
    [self openCommand:nil];
    _prompt.string=@"只传这一问";
    [self ask:_shotButton];
    PAD_CHECK(!_asking && !_shot && !_history.count);
    [self ask:nil];
    PAD_CHECK(_asking && [probe.prompt isEqual:@"只传这一问"] && !probe.question.length);
    probe.reply(@[@"第一条",@"第二条"],@"");
    PAD_CHECK(!_follow.enabled && _picker.numberOfItems==2);
    [self accept:nil];
    PAD_CHECK([_output.string isEqual:@"第一条"] && !_returning);
#undef PAD_CHECK
    return YES;
}
@end

NSView *EEPadPage(NSRect frame) { return [[EEPad alloc] initWithFrame:frame model:[EEModel new]]; }

void EEOpenCompatibility(NSRunningApplication *origin) {
    if (EEVaultOffline() || !NSThread.isMainThread || IsSecureEventInputEnabled()) return;
    EEPadTarget *target=[EEPadTarget fromCompatibility:origin];
    if (!compatibilityWindows) compatibilityWindows=[NSMutableSet set];
    if (compatibilityWindows.count>=4) {
        [NSApp activateIgnoringOtherApps:YES];
        [compatibilityWindows.anyObject makeKeyAndOrderFront:nil];
        NSBeep(); return;
    }
    NSRect size=NSMakeRect(0,0,694,468);
    NSPanel *window=[[NSPanel alloc] initWithContentRect:size
        styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskResizable
        backing:NSBackingStoreBuffered defer:NO];
    window.title=@"EEVEE · 兼容输入";
    window.contentMinSize=NSMakeSize(632,405);
    window.sharingType=NSWindowSharingNone;
    window.releasedWhenClosed=NO; window.hidesOnDeactivate=NO; window.restorable=NO;
    EEPad *pad=[[EEPad alloc] initWithFrame:NSInsetRect(size,14,14) model:[EEModel new]];
    [pad useCompatibility:target];
    [window.contentView addSubview:pad];
    [compatibilityWindows addObject:window];
    [window center];
    [NSApp activateIgnoringOtherApps:YES];
    [window makeKeyAndOrderFront:nil];
}

@implementation EEPadProbe
- (void)answer:(NSString *)prompt application:(NSString *)application images:(NSArray<NSData *> *)images
         valid:(BOOL (^)(void))valid completion:(void (^)(NSArray<NSString *> *,NSString *))completion {
    self.receivedImages=images.count;
    [self answer:prompt application:application jpeg:nil valid:valid completion:completion];
}
- (void)answer:(NSString *)prompt application:(NSString *)application jpeg:(NSData *)jpeg
         valid:(BOOL (^)(void))valid completion:(void (^)(NSArray<NSString *> *,NSString *))completion {
    self.usedEffort=self.instructionThinkingOverride;
    self.instructionThinkingOverride=nil;
    self.purpose=self.requestPurpose;
    self.requestPurpose=nil;
    self.question=self.reviewQuestion;
    self.reviewQuestion=nil;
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
    if (!EETestPadTarget() || !EETestPadCapture()) return NO;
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
