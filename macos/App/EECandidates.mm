#import "EECandidates.h"
#import "EELexicon.h"
#import "EEDraftFrame.h"
#import "EECompanion.h"
#import <QuartzCore/QuartzCore.h>

namespace {
struct Palette { unsigned ink, accent, paper, wash, soft, border, selected, highlight; };
constexpr Palette palettes[] = {
#include "Skins.inc"
};

NSColor *color(unsigned v) {
    return [NSColor colorWithSRGBRed:((v >> 16) & 255) / 255.0 green:((v >> 8) & 255) / 255.0
                                blue:(v & 255) / 255.0 alpha:1];
}
NSRect panelFrame(NSRect cursor, NSSize size) {
    NSScreen *screen = nil;
    for (NSScreen *s in NSScreen.screens) {
        if (NSPointInRect(cursor.origin, s.frame)) { screen = s; break; }
    }
    NSRect frame = (screen ?: NSScreen.mainScreen).visibleFrame;
    NSRect available = NSInsetRect(frame, 6, 6);
    CGFloat x = NSMinX(cursor) - 10;
    CGFloat y = NSMinY(cursor) - size.height - 6;
    if (y < NSMinY(available)) y = NSMaxY(cursor) + 6;
    return NSMakeRect(MAX(NSMinX(available), MIN(x, NSMaxX(available) - size.width)),
                      MAX(NSMinY(available), MIN(y, NSMaxY(available) - size.height)),
                      size.width, size.height);
}
void tint(NSView *view, unsigned rgb, CGFloat radius) {
    view.wantsLayer = YES;
    view.layer.backgroundColor = color(rgb).CGColor;
    view.layer.cornerRadius = radius;
}
NSTextField *label(NSView *root, NSRect frame, NSString *text, unsigned rgb, CGFloat size,
                   NSFontWeight weight = NSFontWeightRegular) {
    NSTextField *field = [NSTextField labelWithString:text];
    field.frame = frame;
    field.font = [NSFont systemFontOfSize:size weight:weight];
    field.textColor = color(rgb);
    field.lineBreakMode = NSLineBreakByTruncatingTail;
    [root addSubview:field];
    return field;
}
}

NSArray<NSString *> *EESkins(void) {
    return @[@"伊布", @"水伊布", @"雷伊布", @"火伊布", @"太阳伊布", @"月亮伊布",
             @"叶伊布", @"冰伊布", @"仙子伊布"];
}
NSInteger EESkinIndex(void) {
    NSInteger value = [NSUserDefaults.standardUserDefaults integerForKey:@"Skin"];
    return value >= 0 && value < (NSInteger)EESkins().count ? value : 0;
}

@interface EECard : NSView <NSDraggingDestination>
@property (copy) BOOL (^drop)(NSPasteboard *);
@property (copy) void (^movePage)(NSInteger);
@end
@implementation EECard
- (BOOL)isFlipped { return YES; }
- (void)scrollWheel:(NSEvent *)event {
    if (!self.movePage) { [super scrollWheel:event]; return; }
    if (event.momentumPhase!=NSEventPhaseNone || event.scrollingDeltaY==0) return;
    self.movePage(event.scrollingDeltaY>0 ? -1 : 1);
}
- (NSDragOperation)draggingEntered:(id<NSDraggingInfo>)sender {
    return self.drop && (sender.draggingSourceOperationMask & NSDragOperationCopy) ? NSDragOperationCopy : NSDragOperationNone;
}
- (BOOL)performDragOperation:(id<NSDraggingInfo>)sender {
    return self.drop && self.drop(sender.draggingPasteboard);
}
@end

@interface EEQuietPanel : NSPanel
@end
@implementation EEQuietPanel
- (BOOL)canBecomeKeyWindow { return NO; }
- (BOOL)canBecomeMainWindow { return NO; }
@end

// A read-only TextKit view handles wrapping and hit testing. The host keeps
// keyboard focus; a drag updates the private draft, never the host selection.
@interface EEDraftPreview : NSTextView
@property NSUInteger anchor,caret;
@property(copy) void (^moved)(NSString *,NSUInteger,NSUInteger);
@end
@implementation EEDraftPreview
- (BOOL)acceptsFirstMouse:(NSEvent *)event { return YES; }
- (BOOL)acceptsFirstResponder { return NO; }
- (void)resetCursorRects { [self addCursorRect:self.visibleRect cursor:NSCursor.IBeamCursor]; }
- (NSUInteger)offset:(NSEvent *)event {
    NSPoint p=[self convertPoint:event.locationInWindow fromView:nil];
    return EEDraftBoundary(self.string,[self characterIndexForInsertionAtPoint:p]);
}
- (void)highlight {
    NSLayoutManager *layout=self.layoutManager;
    [layout removeTemporaryAttribute:NSBackgroundColorAttributeName forCharacterRange:NSMakeRange(0,self.string.length)];
    if (_anchor!=_caret) {
        NSRange range=NSMakeRange(MIN(_anchor,_caret),MAX(_anchor,_caret)-MIN(_anchor,_caret));
        [layout addTemporaryAttribute:NSBackgroundColorAttributeName
            value:[NSColor.controlAccentColor colorWithAlphaComponent:0.35] forCharacterRange:range];
    }
    [self scrollRangeToVisible:NSMakeRange(_caret,0)];
    self.needsDisplay=YES;
}
- (void)drawRect:(NSRect)dirty {
    [super drawRect:dirty];
    if (!self.window || _caret>self.string.length || _anchor!=_caret) return;
    NSRect screen=[self firstRectForCharacterRange:NSMakeRange(_caret,0) actualRange:nullptr];
    NSRect rect=[self convertRect:[self.window convertRectFromScreen:screen] fromView:nil];
    if (NSHeight(rect)>0) {
        [NSColor.controlAccentColor setFill];
        NSRectFill(NSMakeRect(NSMinX(rect),NSMinY(rect),2,NSHeight(rect)));
    }
}
- (void)mouseDown:(NSEvent *)event {
    if (!(event.modifierFlags & NSEventModifierFlagShift)) _anchor=[self offset:event];
    _caret=[self offset:event]; [self highlight];
}
- (void)mouseDragged:(NSEvent *)event {
    [self autoscroll:event]; _caret=[self offset:event]; [self highlight];
}
- (void)mouseUp:(NSEvent *)event {
    if (!self.window.visible || !self.moved) return;
    _caret=[self offset:event];
    self.moved(self.string,_anchor,_caret);
}
@end

@interface EEHitButton : NSButton
@property (copy) void (^forget)(void);
@property (copy) void (^selectRange)(NSRange);
@property NSUInteger letters;
@property CGFloat advance;
@end
@implementation EEHitButton
- (BOOL)acceptsFirstMouse:(NSEvent *)event { return YES; }
- (NSInteger)position:(NSEvent *)event {
    CGFloat x = [self convertPoint:event.locationInWindow fromView:nil].x - 32;
    if (x < 0 || x >= NSWidth(self.bounds)-30 || !self.advance) return -1;
    NSInteger i = (NSInteger)(x / self.advance);
    return i < (NSInteger)self.letters ? i : -1;
}
- (void)rightMouseDown:(NSEvent *)event {
    NSInteger i = [self position:event];
    if (self.selectRange && i >= 0) self.selectRange(NSMakeRange(i,1));
    else if (self.forget) {
        NSMenu *menu=[NSMenu new];
        NSMenuItem *item=[menu addItemWithTitle:@"忘记这条本机选词" action:@selector(forgetWord:) keyEquivalent:@""];
        item.target=self;
        [NSMenu popUpContextMenu:menu withEvent:event forView:self];
    }
}
- (void)forgetWord:(id)sender { if (self.forget) self.forget(); }
- (void)mouseDown:(NSEvent *)event {
    NSInteger start = [self position:event];
    if (!self.selectRange || start < 0) { [super mouseDown:event]; return; }
    NSWindow *window = self.window;
    while (window.visible) {
        NSEvent *e = [window nextEventMatchingMask:NSEventMaskLeftMouseDragged|NSEventMaskLeftMouseUp];
        if (!e || !self.window || !window.visible) return;
        if (e.type != NSEventTypeLeftMouseUp) continue;
        NSPoint p = [self convertPoint:e.locationInWindow fromView:nil];
        if (!NSPointInRect(p,self.bounds)) return;
        NSInteger end = [self position:e];
        if (end >= 0 && start != end) self.selectRange(NSMakeRange(MIN(start,end),labs(end-start)+1));
        else if (start == end) [self sendAction:self.action to:self.target];
        return;
    }
}
@end

@implementation EECandidates {
    NSPanel *_panel;
    NSTimeInterval _lastScroll;
    EECompanionFeedback *_feedback;
}
- (EECompanionFeedback *)feedback {
    if (!_feedback) _feedback=[[EECompanionFeedback alloc] initWithFrame:NSZeroRect];
    return _feedback;
}

- (void)hide {
    [_feedback reset];
    [_panel orderOut:nil];
    _panel.contentView = nil;
    self.learningSpelling=nil;
    self.continuation=NO;
    self.images = nil;
    self.documents = nil;
    self.canAttach = NO;
}
- (void)dealloc { [_panel orderOut:nil]; }
- (void)clicked:(NSButton *)sender {
    if (sender.window!=_panel || !_panel.visible) return;
    if (sender.tag == -5) {
        if (self.canAttach && self.attach) self.attach(NSPasteboard.generalPasteboard);
    }
    else if (sender.tag == -30) { if (self.canFollow && self.follow) self.follow(); }
    else if (sender.tag == -31) { if (self.copyResult) self.copyResult(); }
    else if (sender.tag == -32) { if (self.canContinue && self.continueChat) self.continueChat(); }
    else if (sender.tag == -33) { if (self.canDetach && self.detachResult) self.detachResult(); }
    else if (sender.tag == -34) { if (self.effortTitle.length && self.cycleEffort) self.cycleEffort(); }
    else if (sender.tag == -35) { if (self.canFollow && self.reject) self.reject(); }
    else if (sender.tag == -36) { if (self.canExplain && self.explain) self.explain(); }
    else if (sender.tag == -37) { if (self.canFillScript && self.fillScript) self.fillScript(); }
    else if (sender.tag <= -100) {
        if (self.canAttach && self.removeAttachment)
            self.removeAttachment(sender.tag > -200,(NSUInteger)((sender.tag > -200 ? -100 : -200)-sender.tag));
    }
    else if (sender.tag == -4) self.togglePin();
    else if (sender.tag <= -6) self.chooseSuggestion((NSUInteger)(-6-sender.tag));
    else if (sender.tag == -3) self.dismiss();
    else if (sender.tag < 0) self.page(sender.tag == -1 ? -1 : 1);
    else self.choose((NSUInteger)sender.tag);
}
- (EEHitButton *)addButton:(NSView *)root frame:(NSRect)frame tag:(NSInteger)tag label:(NSString *)name {
    EEHitButton *b = [[EEHitButton alloc] initWithFrame:frame];
    b.title = @"";
    b.bordered = NO;
    b.focusRingType = NSFocusRingTypeNone;
    b.target = self;
    b.action = @selector(clicked:);
    b.tag = tag;
    b.accessibilityLabel = name;
    if (tag <= -6) b.toolTip = name;
    [root addSubview:b];
    return b;
}
- (void)presentAt:(NSRect)cursor title:(NSString *)title draft:(NSString *)draft
           items:(NSArray<NSString *> *)items selected:(NSUInteger)selected
            hint:(NSString *)hint preview:(BOOL)preview {
    if (!_panel) {
        _panel = [[EEQuietPanel alloc] initWithContentRect:NSMakeRect(0,0,360,160)
            styleMask:NSWindowStyleMaskBorderless | NSWindowStyleMaskNonactivatingPanel
            backing:NSBackingStoreBuffered defer:NO];
        _panel.hidesOnDeactivate = NO;
        _panel.releasedWhenClosed = NO;
        _panel.opaque = NO;
        _panel.backgroundColor = NSColor.clearColor;
        _panel.hasShadow = YES;
        _panel.level = NSStatusWindowLevel;
        _panel.collectionBehavior = NSWindowCollectionBehaviorCanJoinAllSpaces |
            NSWindowCollectionBehaviorFullScreenAuxiliary | NSWindowCollectionBehaviorTransient;
    }
    NSInteger skin = EESkinIndex();
    NSString *appearance = [NSApp.effectiveAppearance bestMatchFromAppearancesWithNames:
        @[NSAppearanceNameAqua, NSAppearanceNameDarkAqua]];
    const Palette &p = palettes[skin + ([appearance isEqualToString:NSAppearanceNameDarkAqua] ? 9 : 0)];
    NSUInteger start = (selected / EEPageSize) * EEPageSize;
    NSUInteger count = MIN(EEPageSize, items.count - start);
    NSUInteger pages = (items.count + EEPageSize - 1) / EEPageSize;
    NSUInteger extra = self.suggestions.count;
    BOOL attachments = self.canAttach && (self.images.count || self.documents.count);
    CGFloat width = (self.canDetach || self.effortTitle.length) ? 486 : (preview || extra || self.canAttach) ? 424 : 356;
    BOOL expanded = preview && items.count && (self.canFillScript || items[selected].length > 22 ||
        [items[selected] rangeOfCharacterFromSet:NSCharacterSet.newlineCharacterSet].location != NSNotFound);
    BOOL tools = preview && items.count && self.copyResult;
    BOOL alternatives = tools && self.canFollow && self.reject && !self.copyOnly && items.count>1;
    BOOL detail = tools && self.canExplain && self.explain;
    CGFloat top = 50 + (attachments ? 51 : tools ? 28 : 0) + ((alternatives || detail) ? 26 : 0);
    BOOL editing=self.editText.length && self.selectDraft && !preview;
    if (editing) top+=76;
    CGFloat bodyHeight = top + (count + extra) * 32 + (expanded ? 92 : 0) + 32;
    CGFloat strip=self.feedback.preferredHeight, height=bodyHeight+strip;
    NSRect frame = panelFrame(cursor, NSMakeSize(width, height));
    EECard *root = [[EECard alloc] initWithFrame:NSMakeRect(0,0,width,height)];
    if (self.page && count) {
        __weak EECandidates *weak=self;
        root.movePage=^(NSInteger direction) {
            EECandidates *owner=weak;
            NSTimeInterval now=NSProcessInfo.processInfo.systemUptime;
            if (!owner || now-owner->_lastScroll<0.16) return;
            owner->_lastScroll=now;
            owner.page(direction);
        };
    }
    tint(root, p.paper, 13);
    root.layer.borderWidth = 1;
    root.layer.borderColor = color(p.border).CGColor;
    NSImageView *portrait = [[NSImageView alloc] initWithFrame:NSMakeRect(11,6,36,36)];
    portrait.image = [NSImage imageNamed:[NSString stringWithFormat:@"Skin%ld", (long)skin]];
    portrait.imageScaling = NSImageScaleProportionallyUpOrDown;
    [root addSubview:portrait];
    BOOL pin = preview && !self.child && !self.copyOnly && self.togglePin && items.count;
    CGFloat titleWidth = width - ((pin || self.canAttach) ? 151 : 90) - (self.canDetach || self.effortTitle.length ? 84 : 0);
    label(root, NSMakeRect(53,5,titleWidth,16), title, p.accent, 11, NSFontWeightSemibold);
    NSTextField *line = label(root, NSMakeRect(53,21,titleWidth,24), draft, p.ink, 15, NSFontWeightMedium);
    if (editing) {
        line.stringValue=@"点击定位    拖选文字    ⌘X 剪切";
        line.font=[NSFont systemFontOfSize:12];
        NSScrollView *scroll=[[NSScrollView alloc] initWithFrame:NSMakeRect(12,top-76,width-24,70)];
        scroll.hasVerticalScroller=YES;
        scroll.drawsBackground=NO;
        tint(scroll,p.wash,6);
        EEDraftPreview *view=[[EEDraftPreview alloc] initWithFrame:NSMakeRect(0,0,scroll.contentSize.width,70)];
        view.editable=NO; view.selectable=NO; view.drawsBackground=NO;
        view.verticallyResizable=YES;
        view.autoresizingMask=NSViewWidthSizable;
        view.textContainer.widthTracksTextView=YES;
        view.font=[NSFont systemFontOfSize:15]; view.textColor=color(p.ink);
        view.string=self.editText;
        view.caret=MIN(self.editCaret,view.string.length);
        view.anchor=self.editAnchor<=view.string.length ? self.editAnchor : view.caret;
        view.moved=self.selectDraft;
        scroll.documentView=view;
        [root addSubview:scroll];
        [view highlight];
    }
    if (self.canAttach) {
        root.drop = self.attach;
        [root registerForDraggedTypes:@[NSPasteboardTypeFileURL,NSPasteboardTypePNG,NSPasteboardTypeTIFF,@"public.jpeg"]];
        label(root,NSMakeRect(width-103,14,68,22),@"粘附件",p.accent,12,NSFontWeightSemibold).alignment = NSTextAlignmentCenter;
        [self addButton:root frame:NSMakeRect(width-103,6,68,34) tag:-5 label:@"将剪贴板图片、文件或文字用作附件"];
        CGFloat x=12;
        for (NSUInteger i=0;i<self.images.count;++i) {
            NSImageView *image=[[NSImageView alloc] initWithFrame:NSMakeRect(x,50,45,42)];
            image.image=[[NSImage alloc] initWithData:self.images[i]];
            image.imageScaling=NSImageScaleProportionallyUpOrDown;
            [root addSubview:image];
            label(root,NSMakeRect(x+46,59,16,20),@"×",p.accent,14);
            [self addButton:root frame:NSMakeRect(x+42,50,22,42) tag:-100-(NSInteger)i
                label:[NSString stringWithFormat:@"移除第 %lu 张图片",(unsigned long)i+1]];
            x+=65;
        }
        if (self.documents.count) {
            NSScrollView *scroll=[[NSScrollView alloc] initWithFrame:NSMakeRect(x,49,width-x-12,45)];
            scroll.hasVerticalScroller=YES;
            scroll.drawsBackground=NO;
            CGFloat w=NSWidth(scroll.bounds)-14;
            EECard *list=[[EECard alloc] initWithFrame:NSMakeRect(0,0,w,self.documents.count*23)];
            for (NSUInteger i=0;i<self.documents.count;++i) {
                NSString *name=self.documents[i];
                label(list,NSMakeRect(0,23*i+2,w-24,19),name,p.ink,11).toolTip=name;
                label(list,NSMakeRect(w-19,23*i,18,21),@"×",p.accent,14);
                [self addButton:list frame:NSMakeRect(w-24,23*i,23,23) tag:-200-(NSInteger)i
                    label:[@"移除 " stringByAppendingString:name]];
            }
            scroll.documentView=list;
            [root addSubview:scroll];
        }
    }
    if (pin) {
        NSString *name = self.pinned ? @"取消固定" : @"固定";
        label(root, NSMakeRect(width-98,14,62,22),name,p.accent,12,NSFontWeightSemibold).alignment = NSTextAlignmentCenter;
        [self addButton:root frame:NSMakeRect(width-98,6,62,34) tag:-4 label:name];
    }
    if (self.canDetach) {
        CGFloat x=width-(pin ? 179 : 117);
        label(root,NSMakeRect(x,14,82,22),@"独立预览",p.accent,12,NSFontWeightSemibold).alignment=NSTextAlignmentCenter;
        [self addButton:root frame:NSMakeRect(x,6,82,34) tag:-33 label:@"转到独立预览，切换应用后仍继续生成"];
    }
    if (self.effortTitle.length) {
        CGFloat x=width-(self.canAttach ? 182 : 117);
        label(root,NSMakeRect(x,14,78,22),self.effortTitle,p.accent,12,NSFontWeightSemibold).alignment=NSTextAlignmentCenter;
        [self addButton:root frame:NSMakeRect(x,6,78,34) tag:-34 label:@"切换本次指令的思考档位"];
    }
    if (tools) {
        label(root,NSMakeRect(14,51,100,20),@"复制结果",p.accent,12,NSFontWeightMedium);
        [self addButton:root frame:NSMakeRect(9,46,96,30) tag:-31 label:@"复制所选结果"];
        if (self.copyOnly && self.canFillScript) {
            // Shift confirmation away from the first click to prevent an
            // accidental double-click from writing to the original field.
            CGFloat x=self.confirmScript ? 245 : 109;
            NSString *caption=self.confirmScript ? @"确认填入" :
                self.cocosScript ? @"预览填入 Console…" : @"预览填入 Blender…";
            if (self.confirmScript) {
                NSString *action=self.scriptReplacement ?
                    [NSString stringWithFormat:@"替换选区 %lu 字",(unsigned long)self.scriptReplacement] : @"插入到原光标处";
                label(root,NSMakeRect(108,51,133,20),action,p.ink,11);
            }
            label(root,NSMakeRect(x,51,135,20),caption,p.accent,12,NSFontWeightMedium);
            [self addButton:root frame:NSMakeRect(x-4,46,self.confirmScript ? 64 : 125,30)
                tag:-37 label:caption];
        }
        if (self.canFollow) {
            label(root,NSMakeRect(116,51,123,20),@"＋ 追问    ⌃↩",p.accent,12,NSFontWeightMedium);
            [self addButton:root frame:NSMakeRect(110,46,120,30) tag:-30 label:@"针对当前候选追问"];
        }
        if (self.canContinue) {
            label(root,NSMakeRect(221,51,59,20),@"转聊天",p.accent,12,NSFontWeightMedium);
            [self addButton:root frame:NSMakeRect(218,46,60,30) tag:-32 label:@"转到独立聊天"];
        }
        if (alternatives) {
            label(root,NSMakeRect(14,78,184,20),@"都不是我想要的    0",p.accent,12,NSFontWeightMedium);
            [self addButton:root frame:NSMakeRect(9,75,176,26) tag:-35 label:@"都不是我想要的，补充要求后再提交"];
        }
        if (detail) {
            CGFloat x=alternatives ? 202 : 14;
            label(root,NSMakeRect(x,78,140,20),@"在聊天中看说明",p.accent,12,NSFontWeightMedium);
            [self addButton:root frame:NSMakeRect(x-5,75,136,26) tag:-36 label:@"在独立聊天中查看这次回答的原文"];
        }
        label(root,NSMakeRect(width-143,51,129,20),self.copyOnly ? @"回车仅复制" : self.child ? @"回车填回上层" : @"回车填入原输入框",
            p.accent,11).alignment=NSTextAlignmentRight;
    }
    line.lineBreakMode = NSLineBreakByTruncatingHead;
    label(root, NSMakeRect(width-28,12,22,24), @"×", p.accent, 18);
    [self addButton:root frame:NSMakeRect(width-36,6,30,34) tag:-3 label:@"取消"];
    for (NSUInteger i=0; i<count; i++) {
        CGFloat y = top + i * 32;
        BOOL current = start + i == selected;
        NSRect row = NSMakeRect(8,y,width-16,30);
        NSView *bg = [[NSView alloc] initWithFrame:row];
        tint(bg, current ? p.selected : p.wash, 7);
        [root addSubview:bg];
        NSString *number = self.continuation ? @"›" : [NSString stringWithFormat:@"%lu", (unsigned long)i+1];
        label(root, NSMakeRect(17,y+6,19,20), number, p.accent, 13, NSFontWeightSemibold);
        NSString *item = items[start+i];
        NSString *oneLine = [[item componentsSeparatedByCharactersInSet:NSCharacterSet.newlineCharacterSet]
                              componentsJoinedByString:@" "];
        NSString *info=preview ? self.captions[item] : nil;
        CGFloat split=MIN(width-60,MAX(124.0,[oneLine sizeWithAttributes:@{NSFontAttributeName:
            [NSFont systemFontOfSize:15 weight:NSFontWeightSemibold]}].width+14));
        if (!info.length) split=width-60;
        if (split<width-100) label(root,NSMakeRect(40+split,y+6,width-60-split,20),info,p.accent,12);
        NSTextField *word = label(root, NSMakeRect(40,y+4,split,22), oneLine, p.ink, 15,
              current ? NSFontWeightSemibold : NSFontWeightRegular);
        EEHitButton *hit = [self addButton:root frame:row tag:(NSInteger)(start+i)
                  label:[NSString stringWithFormat:@"%@　%@　%@", number, item, info ?: @""]];
        if (info.length) hit.toolTip=[NSString stringWithFormat:@"%@\n%@",item,info];
        else if (item.length>20 || ![oneLine isEqual:item]) {
            NSRange excerpt=[item rangeOfComposedCharacterSequencesForRange:NSMakeRange(0,MIN(item.length,500u))];
            hit.toolTip=[[item substringWithRange:excerpt] stringByAppendingString:item.length>500 ? @"…" : @""];
        }
        if (self.forget && self.learningSpelling.length && EELearnedWord(self.learningSpelling,item)) {
            NSString *spelling=self.learningSpelling;
            void (^forget)(NSString *,NSString *)=self.forget;
            hit.forget=^{ forget(spelling,item); };
            hit.toolTip=@"右键点候选序号，可忘记这条本机选词。";
        }
        if (self.initialCount && item.length == self.initialCount && self.lockRange &&
            [item rangeOfString:@"\\A[\\u3400-\\u9fff]+\\z" options:NSRegularExpressionSearch].location != NSNotFound) {
            NSMutableAttributedString *s = [[NSMutableAttributedString alloc] initWithString:item
                attributes:@{NSFontAttributeName:word.font, NSForegroundColorAttributeName:word.textColor}];
            for (NSUInteger j=0; j<MIN(self.locks.length,item.length); ++j) {
                if ([self.locks characterAtIndex:j] != '.') [s addAttributes:@{
                    NSUnderlineStyleAttributeName:@(NSUnderlineStyleThick),
                    NSUnderlineColorAttributeName:NSColor.systemGreenColor} range:NSMakeRange(j,1)];
            }
            if (current && self.focusRange.length && NSMaxRange(self.focusRange)<=item.length) {
                [s addAttribute:NSBackgroundColorAttributeName value:color(p.highlight) range:self.focusRange];
                [s addAttribute:NSForegroundColorAttributeName value:color(p.paper) range:self.focusRange];
            }
            word.attributedStringValue = s;
            hit.letters = item.length;
            hit.advance = [@"字" sizeWithAttributes:@{NSFontAttributeName:word.font}].width;
            void (^lock)(NSUInteger, NSRange) = self.lockRange;
            hit.selectRange = ^(NSRange selection){ lock(start+i,selection); };
        }
    }
    for (NSUInteger i=0; i<extra; ++i) {
        CGFloat y = top + (count+i) * 32;
        NSRect row = NSMakeRect(8,y,width-16,30);
        NSString *key = i ? @"7" : @"6";
        label(root, NSMakeRect(17,y+6,19,20), key, p.accent, 13, NSFontWeightSemibold);
        label(root, NSMakeRect(40,y+4,width-90,22), self.suggestions[i], p.ink, 15);
        label(root, NSMakeRect(width-38,y+6,22,20), @"AI", p.accent, 12, NSFontWeightBold);
        [self addButton:root frame:row tag:-6-(NSInteger)i
                  label:[NSString stringWithFormat:@"%@  AI 补全  %@",key,self.suggestions[i]]];
    }
    if (expanded) {
        NSScrollView *scroll = [[NSScrollView alloc] initWithFrame:NSMakeRect(11,bodyHeight-118,width-22,84)];
        scroll.hasVerticalScroller = YES;
        scroll.drawsBackground = NO;
        NSTextView *body = [[NSTextView alloc] initWithFrame:NSMakeRect(0,0,scroll.contentSize.width,84)];
        body.editable = NO;
        body.selectable = NO;
        body.drawsBackground = NO;
        body.verticallyResizable = YES;
        body.autoresizingMask = NSViewWidthSizable;
        body.textContainer.widthTracksTextView = YES;
        body.font = [NSFont systemFontOfSize:13];
        body.string = items[selected];
        body.textColor = color(p.ink);
        scroll.documentView = body;
        [root addSubview:scroll];
    }
    label(root, NSMakeRect(13,bodyHeight-23,width-(pages>1 ? 118 : 25),18), hint, p.accent, 11);
    if (pages > 1) {
        NSString *page = [NSString stringWithFormat:@"%lu / %lu",
            (unsigned long)(start/EEPageSize+1), (unsigned long)pages];
        label(root, NSMakeRect(width-84,bodyHeight-24,54,18), page, p.accent, 12).alignment = NSTextAlignmentCenter;
        for (NSInteger d = 0; d <= 1; d++) {
            CGFloat x = width-101+d*77;
            label(root, NSMakeRect(x,bodyHeight-28,17,23), d ? @"›" : @"‹", p.accent, 18);
            [self addButton:root frame:NSMakeRect(x-7,bodyHeight-31,24,29)
                        tag:-1-d label:d ? @"下一页" : @"上一页"];
        }
    }
    [_panel setFrame:frame display:NO];
    [self.feedback attachTo:root frame:NSMakeRect(12,bodyHeight,width-24,strip) tint:color(p.accent)];
    _panel.contentView = root;
    [_panel orderFrontRegardless];
    [_panel invalidateShadow];
}
@end
