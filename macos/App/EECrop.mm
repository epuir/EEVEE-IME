#import "EECrop.h"
#import <ImageIO/ImageIO.h>
#include <algorithm>
#include <cmath>

namespace {
constexpr NSUInteger maxCount=4, maxBytes=2000000, maxEdge=2560, maxHeaderRows=112*2;
constexpr NSTimeInterval timeout=30;
struct Raster {
    CGImageRef image=nullptr;
    Raster()=default;
    Raster(const Raster&)=delete;
    Raster& operator=(const Raster&)=delete;
    ~Raster() { if (image) CGImageRelease(image); }
    NSSize size() const { return image ? NSMakeSize(CGImageGetWidth(image),CGImageGetHeight(image)) : NSZeroSize; }
};
BOOL decode(NSData *data,BOOL header,Raster &out) {
    if (out.image || ![data isKindOfClass:NSData.class] || data.length<4 || data.length>maxBytes) return NO;
    const uint8_t *bytes=(const uint8_t *)data.bytes;
    if (bytes[0]!=255 || bytes[1]!=216 || bytes[data.length-2]!=255 || bytes[data.length-1]!=217) return NO;
    CGImageSourceRef src=CGImageSourceCreateWithData((__bridge CFDataRef)data,nullptr);
    if (!src) return NO;
    if (CGImageSourceGetCount(src)==1 && CGImageSourceGetType(src) &&
        CFEqual(CGImageSourceGetType(src),CFSTR("public.jpeg"))) {
        NSDictionary *meta=CFBridgingRelease(CGImageSourceCopyPropertiesAtIndex(src,0,nullptr));
        NSUInteger width=[meta[(__bridge NSString *)kCGImagePropertyPixelWidth] unsignedIntegerValue];
        NSUInteger height=[meta[(__bridge NSString *)kCGImagePropertyPixelHeight] unsignedIntegerValue];
        NSInteger orientation=[meta[(__bridge NSString *)kCGImagePropertyOrientation] integerValue];
        // EECapture already cut the title to at most 112 points. A 2x
        // Retina capture can therefore have 224 rows. Never recrop it here.
        if (width && height && width<=maxEdge && height<=(header ? maxHeaderRows : maxEdge) && (orientation==0 || orientation==1))
            out.image=CGImageSourceCreateImageAtIndex(src,0,nullptr);
    }
    CFRelease(src);
    return out.image!=nullptr;
}
NSImage *display(CGImageRef image) {
    return image ? [[NSImage alloc] initWithCGImage:image size:NSMakeSize(CGImageGetWidth(image),CGImageGetHeight(image))] : nil;
}
NSRect fit(NSSize size,NSRect bounds,CGFloat scaleLimit=100) {
    if (size.width<=0 || size.height<=0 || NSIsEmptyRect(bounds)) return NSZeroRect;
    CGFloat ratio=std::min({NSWidth(bounds)/size.width,NSHeight(bounds)/size.height,scaleLimit});
    CGFloat w=size.width*ratio,h=size.height*ratio;
    return NSMakeRect(NSMidX(bounds)-w/2,NSMidY(bounds)-h/2,w,h);
}
// AppKit drawing and the captured JPEG both have top-left origins here.
// Round inward. A drag never brings in a pixel beyond the visible handles.
NSRect pixels(NSPoint start,NSPoint end,NSRect area,NSSize size) {
    if (NSIsEmptyRect(area) || !NSPointInRect(start,area) || size.width<=0 || size.height<=0 ||
        !std::isfinite(end.x) || !std::isfinite(end.y)) return NSZeroRect;
    const CGFloat sx=size.width/area.size.width, sy=size.height/area.size.height;
    end.x=std::clamp(end.x,NSMinX(area),NSMaxX(area));
    end.y=std::clamp(end.y,NSMinY(area),NSMaxY(area));
    if (fabs(start.x-end.x)<4 || fabs(start.y-end.y)<4) return NSZeroRect;
    CGFloat x=ceil((MIN(start.x,end.x)-NSMinX(area))*sx), y=ceil((MIN(start.y,end.y)-NSMinY(area))*sy);
    CGFloat right=floor((MAX(start.x,end.x)-NSMinX(area))*sx), bottom=floor((MAX(start.y,end.y)-NSMinY(area))*sy);
    return right-x>=8 && bottom-y>=8 ? NSMakeRect(x,y,right-x,bottom-y) : NSZeroRect;
}
BOOL legal(NSRect area,NSSize size) {
    return NSWidth(area)>=8 && NSHeight(area)>=8 && NSEqualRects(area,NSIntegralRect(area)) &&
        NSContainsRect(NSMakeRect(0,0,size.width,size.height),area);
}
NSRect focusPixels(NSRect area,NSSize size,BOOL header) {
    if (header || NSIsEmptyRect(area) || !NSContainsRect(NSMakeRect(0,0,1,1),area)) return NSZeroRect;
    NSRect box=NSIntegralRect(NSMakeRect(NSMinX(area)*size.width,NSMinY(area)*size.height,
        NSWidth(area)*size.width,NSHeight(area)*size.height));
    return legal(box,size) ? box : NSZeroRect;
}
CGContextRef bitmap(NSUInteger w,NSUInteger h) {
    if (!w || !h || w>maxEdge || h>maxEdge) return nullptr;
    CGColorSpaceRef space=CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    if (!space) return nullptr;
    CGContextRef ctx=CGBitmapContextCreate(nullptr,w,h,8,0,space,kCGImageAlphaNoneSkipLast);
    CGColorSpaceRelease(space);
    if (ctx) CGContextSetInterpolationQuality(ctx,kCGInterpolationHigh);
    return ctx;
}
NSData *jpeg(CGImageRef image,double quality) {
    NSMutableData *data=[NSMutableData data];
    CGImageDestinationRef out=CGImageDestinationCreateWithData((__bridge CFMutableDataRef)data,CFSTR("public.jpeg"),1,nullptr);
    if (!out) return nil;
    NSDictionary *options=@{(__bridge NSString *)kCGImageDestinationLossyCompressionQuality:@(quality)};
    CGImageDestinationAddImage(out,image,(__bridge CFDictionaryRef)options);
    BOOL ok=CGImageDestinationFinalize(out);
    CFRelease(out);
    return ok && data.length ? data.copy : nil;
}
// Render only the requested subimages into a new sRGB bitmap. An overview
// is included solely when its separate checkbox was explicitly selected.
NSData *render(CGImageRef source,NSArray<NSValue *> *rects,NSUInteger budget) {
    if (!source || !rects.count || rects.count>maxCount || !budget) return nil;
    NSSize size=NSMakeSize(CGImageGetWidth(source),CGImageGetHeight(source));
    Raster pieces[maxCount];
    CGFloat maxW=0,maxH=0;
    for (NSUInteger i=0;i<rects.count;++i) {
        NSRect r=rects[i].rectValue;
        if (!legal(r,size)) return nil;
        pieces[i].image=CGImageCreateWithImageInRect(source,r);
        if (!pieces[i].image) return nil;
        maxW=MAX(maxW,NSWidth(r)); maxH=MAX(maxH,NSHeight(r));
    }
    const NSUInteger columns=rects.count>2 || (rects.count==2 && maxH>maxW) ? 2 : 1;
    const NSUInteger rows=(rects.count+columns-1)/columns;
    CGFloat w=columns*maxW,h=rows*maxH;
    CGFloat scale=MIN(2.0,maxEdge/MAX(w,h));
    for (NSUInteger attempt=0;attempt<5;++attempt,scale*=0.78) @autoreleasepool {
        NSUInteger width=MAX(1u,(NSUInteger)floor(scale*w)),height=MAX(1u,(NSUInteger)floor(scale*h));
        CGContextRef ctx=bitmap(width,height);
        if (!ctx) return nil;
        CGContextSetRGBFillColor(ctx,0.14,0.15,0.18,1);
        CGContextFillRect(ctx,CGRectMake(0,0,width,height));
        CGFloat cw=(CGFloat)width/columns,ch=(CGFloat)height/rows;
        for (NSUInteger i=0;i<rects.count;++i) {
            NSRect tile=NSMakeRect((i%columns)*cw,(rows-1-i/columns)*ch,cw,ch);
            if (rects.count>1 && MIN(cw,ch)>16) tile=NSInsetRect(tile,3,3);
            CGContextDrawImage(ctx,fit(pieces[i].size(),tile),pieces[i].image);
        }
        Raster result;
        result.image=CGBitmapContextCreateImage(ctx);
        CGContextRelease(ctx);
        if (!result.image) return nil;
        NSData *data=jpeg(result.image,attempt ? 0.80 : 0.92);
        if (data.length && data.length<=budget) return data;
    }
    return nil;
}
NSArray<NSData *> *prepare(NSData *source,NSArray<NSValue *> *areas,BOOL overview,BOOL single) {
    if (!areas.count || areas.count+(overview?1:0)>maxCount) return nil;
    Raster frame;
    if (!decode(source,NO,frame)) return nil;
    NSMutableArray<NSValue *> *parts=areas.mutableCopy;
    if (overview) [parts insertObject:[NSValue valueWithRect:NSMakeRect(0,0,frame.size().width,frame.size().height)] atIndex:0];
    NSMutableArray *data=[NSMutableArray array];
    NSUInteger left=maxBytes;
    for (NSUInteger i=0;i<parts.count;i++) {
        NSData *piece=render(frame.image,single ? parts : @[parts[i]],single ? left : left/(parts.count-i));
        if (!piece.length || piece.length>left) return nil;
        [data addObject:piece];
        left-=piece.length;
        if (single) break;
    }
    return data.copy;
}
}

@interface EECropCanvas : NSView
@property(strong) NSImage *image;
@property(copy) NSArray<NSValue *> *areas;
@property(copy) NSIndexSet *checked;
@property(copy) void (^selected)(NSRect);
@property BOOL allowsSelection;
@end
@implementation EECropCanvas {
    BOOL _dragging;
    NSPoint _start;
    NSRect _draft;
}
- (BOOL)isFlipped { return YES; }
- (BOOL)acceptsFirstMouse:(NSEvent *)event { return YES; }
- (BOOL)acceptsFirstResponder { return NO; }
- (BOOL)mouseDownCanMoveWindow { return NO; }
- (NSRect)imageFrame { return fit(_image.size,NSInsetRect(self.bounds,5,5),3); }
- (void)resetCursorRects {
    if (_allowsSelection) [self addCursorRect:self.imageFrame cursor:NSCursor.crosshairCursor];
}
- (void)mouseDown:(NSEvent *)event {
    _start=[self convertPoint:event.locationInWindow fromView:nil];
    _dragging=_allowsSelection && NSPointInRect(_start,self.imageFrame);
    _draft=NSZeroRect;
}
- (void)mouseDragged:(NSEvent *)event {
    if (!_dragging) return;
    _draft=pixels(_start,[self convertPoint:event.locationInWindow fromView:nil],self.imageFrame,_image.size);
    self.needsDisplay=YES;
}
- (void)mouseUp:(NSEvent *)event {
    if (!_dragging) return;
    [self mouseDragged:event];
    _dragging=NO;
    if (_allowsSelection && _selected) _selected(_draft);
    _draft=NSZeroRect;
    self.needsDisplay=YES;
}
- (void)drawArea:(NSRect)area index:(NSInteger)index enabled:(BOOL)enabled {
    if (NSIsEmptyRect(area)) return;
    NSRect frame=self.imageFrame;
    CGFloat ratio=NSWidth(frame)/_image.size.width;
    NSRect box=NSMakeRect(frame.origin.x+area.origin.x*ratio,frame.origin.y+area.origin.y*ratio,
                          area.size.width*ratio,area.size.height*ratio);
    NSColor *accent=enabled ? [NSColor colorWithSRGBRed:0.98 green:0.29 blue:0.53 alpha:1] : NSColor.systemGrayColor;
    NSBezierPath *line=[NSBezierPath bezierPathWithRect:box];
    [NSColor.whiteColor setStroke]; line.lineWidth=3.5; [line stroke];
    [accent setStroke]; line.lineWidth=2; [line stroke];
    if (index>=0) {
        NSString *text=[NSString stringWithFormat:@"%ld",(long)index+1];
        NSRect flag=NSMakeRect(NSMinX(box),NSMinY(box),20,20);
        [accent setFill];
        [[NSBezierPath bezierPathWithRoundedRect:flag xRadius:4 yRadius:4] fill];
        [text drawAtPoint:NSMakePoint(flag.origin.x+6,flag.origin.y+2)
            withAttributes:@{NSForegroundColorAttributeName:NSColor.whiteColor,NSFontAttributeName:[NSFont boldSystemFontOfSize:12]}];
    }
}
- (void)drawRect:(NSRect)dirty {
    [NSColor.underPageBackgroundColor setFill];
    NSRectFill(self.bounds);
    [_image drawInRect:self.imageFrame fromRect:NSZeroRect operation:NSCompositingOperationSourceOver fraction:1
        respectFlipped:YES hints:@{NSImageHintInterpolation:@(NSImageInterpolationHigh)}];
    for (NSUInteger i=0;i<_areas.count;++i)
        [self drawArea:_areas[i].rectValue index:i enabled:[_checked containsIndex:i]];
    if (_dragging) [self drawArea:_draft index:-1 enabled:YES];
}
@end

@interface EECropPanel : NSPanel
@end
@implementation EECropPanel
- (BOOL)canBecomeKeyWindow { return NO; }
- (BOOL)canBecomeMainWindow { return NO; }
@end
@interface EECropButton : NSButton
@end
@implementation EECropButton
- (BOOL)acceptsFirstMouse:(NSEvent *)event { return YES; }
- (BOOL)acceptsFirstResponder { return NO; }
@end
@implementation EECrop {
    EECropPanel *_panel;
    EECropCanvas *_canvas;
    NSView *_tools;
    NSData *_source;
    NSImage *_full;
    NSMutableArray<NSValue *> *_areas;
    NSMutableIndexSet *_checked;
    NSArray<NSData *> *_ready;
    NSButton *_send,*_text;
    NSTextField *_note,*_timerLabel;
    NSTimer *_timer;
    NSTimeInterval _deadline;
    BOOL _header,_single,_includeFull,_busy,_attempted,_focused;
    NSUInteger _selected,_revision;
    BOOL (^_valid)(void);
    void (^_reply)(NSArray<NSData *> *);
}
- (void)dealloc { [self close]; }
- (void)close {
    ++_revision;
    if (_panel) {
        [NSWorkspace.sharedWorkspace.notificationCenter removeObserver:self];
        [NSNotificationCenter.defaultCenter removeObserver:self];
    }
    [_timer invalidate];
    [_panel orderOut:nil];
    _timer=nil;
    _panel=nil;
    _canvas=nil;
    _tools=nil;
    _send=_text=nil;
    _note=_timerLabel=nil;
    _source=nil;
    _full=nil;
    _areas=nil;
    _checked=nil;
    _ready=nil;
    _includeFull=_busy=_attempted=_focused=NO;
    _selected=0;
    _reply=nil;
    _valid=nil;
}
- (BOOL)current {
    return _valid && _reply && NSProcessInfo.processInfo.systemUptime<_deadline && _valid();
}
- (void)finish:(NSArray<NSData *> *)images {
    if (images && ![self current]) images=nil;
    NSArray *result=images.copy;
    void (^reply)(NSArray *)=_reply;
    [self close];
    if (reply) reply(result);
}
- (void)cancel:(id)sender { [self finish:nil]; }
- (void)textOnly:(id)sender { if (!_header) [self finish:@[]]; }
- (NSButton *)button:(NSString *)title parent:(NSView *)view frame:(NSRect)rect action:(SEL)action {
    EECropButton *button=[[EECropButton alloc] initWithFrame:rect];
    button.title=title;
    button.bezelStyle=NSBezelStyleRounded;
    button.target=self;
    button.action=action;
    [view addSubview:button];
    return button;
}
- (NSTextField *)label:(NSString *)title parent:(NSView *)view frame:(NSRect)rect {
    NSTextField *field=[NSTextField labelWithString:title];
    field.frame=rect;
    field.lineBreakMode=NSLineBreakByTruncatingTail;
    field.font=[NSFont systemFontOfSize:12];
    [view addSubview:field];
    return field;
}
- (void)refresh {
    BOOL review=_ready.count>0;
    _canvas.allowsSelection=!_header && !_busy && !review;
    _canvas.areas=review ? @[] : _areas.copy;
    _canvas.checked=_checked.copy;
    _canvas.image=_full;
    if (review) {
        Raster image;
        if (_selected>=_ready.count || !decode(_ready[_selected],NO,image)) { [self finish:nil]; return; }
        _canvas.image=display(image.image);
    }
    [_panel invalidateCursorRectsForView:_canvas];
    _canvas.needsDisplay=YES;
    if (_header) {
        _send.title=@"确认发送标题区";
        _note.stringValue=@"只发送上方标题区域用于识别单聊对象。若姓名不清或包含无关信息，请取消。";
        return;
    }
    for (NSView *view in _tools.subviews.copy) [view removeFromSuperview];
    CGFloat top=NSHeight(_tools.bounds)-22;
    NSString *caption=review ? @"即将发送的图片" : @"拖动框选局部";
    [self label:caption parent:_tools frame:NSMakeRect(0,top,190,20)].font=[NSFont boldSystemFontOfSize:13];
    if (review) {
        NSUInteger bytes=0;
        for (NSUInteger i=0;i<_ready.count;++i) {
            bytes+=_ready[i].length;
            NSString *name=[NSString stringWithFormat:@"预览图 %lu  ·  %lu KB",(unsigned long)i+1,(unsigned long)(_ready[i].length+1023)/1024];
            NSButton *b=[self button:name parent:_tools frame:NSMakeRect(0,top-36*(i+1),180,30) action:@selector(showImage:)];
            b.tag=i; b.enabled=i!=_selected;
        }
        [self button:@"返回调整" parent:_tools frame:NSMakeRect(0,4,180,30) action:@selector(adjust:)];
        _send.title=@"确认发送所选图";
        _note.stringValue=[NSString stringWithFormat:@"正在预览处理后的第 %lu 张，共 %lu 张、%lu KB。按「返回调整」可以更改选择。",
            (unsigned long)_selected+1,(unsigned long)_ready.count,(unsigned long)(bytes+1023)/1024];
        _send.enabled=YES;
        return;
    }
    for (NSUInteger i=0;i<_areas.count;++i) {
        NSRect box=_areas[i].rectValue;
        NSString *name=_focused && !i ? @"光标或选区附近" :
            [NSString stringWithFormat:@"%lu   %.0f × %.0f",(unsigned long)i+1,NSWidth(box),NSHeight(box)];
        NSButton *check=[self button:name parent:_tools frame:NSMakeRect(1,top-31*(i+1),137,24) action:@selector(toggle:)];
        [check setButtonType:NSButtonTypeSwitch];
        check.tag=i;
        check.enabled=!_busy;
        check.state=[_checked containsIndex:i] ? NSControlStateValueOn : NSControlStateValueOff;
        NSButton *remove=[self button:@"×" parent:_tools frame:NSMakeRect(140,top-31*(i+1)-3,40,28) action:@selector(remove:)];
        remove.tag=i;
        remove.enabled=!_busy;
        remove.toolTip=@"删除此选区";
    }
    NSButton *overview=[self button:@"同时附上整窗" parent:_tools frame:NSMakeRect(1,45,180,25) action:@selector(overview:)];
    [overview setButtonType:NSButtonTypeSwitch];
    overview.enabled=!_busy && _checked.count>0 && _checked.count<maxCount;
    overview.state=_includeFull ? NSControlStateValueOn : NSControlStateValueOff;
    [self button:@"重置为整窗" parent:_tools frame:NSMakeRect(0,5,180,30) action:@selector(reset:)].enabled=_attempted && !_busy;
    _send.enabled=!_busy && (!_attempted || _checked.count>0);
    _send.title=_busy ? @"正在处理…" : _attempted ? @"预览所选局部" : @"确认发送整窗";
    _note.stringValue=_busy ? @"仅在内存中准备已勾选的画面。完成后请核对。" :
        !_attempted ? @"可以直接发送整窗，或在图上拖动框选 1 到 4 处。框选后默认仅发送局部。" :
        !_checked.count ? @"请框选或勾选一个区域。如需发送整窗，请明确点击「重置为整窗」。" :
        _includeFull && _focused && [_checked containsIndex:0] ? @"已定位输入位置。请核对整窗和同帧局部，也可取消勾选或移除局部。" :
        _includeFull ? @"整窗和局部都会发送。请核对标题、侧栏和未发送的草稿。" :
        _single ? @"只发送勾选区域。多个局部会组合为一张图片，请先预览。" :
        @"只发送勾选的局部。图上的粉色边框和序号不会发送。";
}
- (void)addArea:(NSRect)box {
    if (![self current]) { [self finish:nil]; return; }
    if (_header || _busy || _ready.count) return;
    _attempted=YES;
    if (!legal(box,_full.size)) { [self refresh]; _note.stringValue=@"区域过小，请重新拖动框选。"; return; }
    if (_areas.count>=maxCount) { _note.stringValue=@"最多框选 4 处。请先删除不需要的选区。"; return; }
    [_checked addIndex:_areas.count];
    [_areas addObject:[NSValue valueWithRect:box]];
    if (_checked.count>=maxCount) _includeFull=NO;
    [self refresh];
}
- (void)toggle:(NSButton *)sender {
    NSUInteger index=sender.tag;
    if (index>=_areas.count || _busy) return;
    if (sender.state==NSControlStateValueOn) [_checked addIndex:index];
    else [_checked removeIndex:index];
    if (!_checked.count || _checked.count>=maxCount) _includeFull=NO;
    [self refresh];
}
- (void)remove:(NSButton *)sender {
    NSUInteger index=sender.tag;
    if (index>=_areas.count || _busy) return;
    if (!index) _focused=NO;
    [_areas removeObjectAtIndex:index];
    [_checked removeIndex:index];
    [_checked shiftIndexesStartingAtIndex:index+1 by:-1];
    if (!_checked.count) _includeFull=NO;
    [self refresh];
}
- (void)overview:(NSButton *)sender {
    _includeFull=sender.state==NSControlStateValueOn && _checked.count && _checked.count<maxCount;
    [self refresh];
}
- (void)reset:(id)sender {
    if (_busy || _header) return;
    _attempted=_includeFull=_focused=NO;
    [_areas removeAllObjects];
    [_checked removeAllIndexes];
    [self refresh];
}
- (void)adjust:(id)sender {
    _ready=nil;
    _selected=0;
    [self refresh];
}
- (void)showImage:(NSButton *)sender {
    if ((NSUInteger)sender.tag>=_ready.count) return;
    _selected=sender.tag;
    [self refresh];
}
- (void)send:(id)sender {
    if (![self current]) { [self finish:nil]; return; }
    if (_busy || !_source) return;
    if (_header || !_attempted) { [self finish:@[_source]]; return; }
    if (_ready.count) { [self finish:_ready]; return; }
    if (!_checked.count) return;
    _busy=YES;
    [self refresh];
    NSArray *boxes=[_areas objectsAtIndexes:_checked];
    NSData *data=_source;
    BOOL whole=_includeFull,single=_single;
    NSUInteger ticket=_revision;
    __weak EECrop *weak=self;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED,0),^{
        @autoreleasepool {
            NSArray *images=prepare(data,boxes,whole,single);
            dispatch_async(dispatch_get_main_queue(),^{
                EECrop *owner=weak;
                if (!owner || owner->_revision!=ticket) return;
                if (![owner current]) { [owner finish:nil]; return; }
                owner->_busy=NO;
                owner->_ready=images;
                [owner refresh];
                if (!images.count) owner->_note.stringValue=@"未能生成局部图片，未发送。请缩小范围后再试。";
            });
        }
    });
}

- (void)tick {
    if (![self current]) { [self finish:nil]; return; }
    _timerLabel.stringValue=[NSString stringWithFormat:@"Esc 取消 · %.0f 秒",ceil(_deadline-NSProcessInfo.processInfo.systemUptime)];
}
- (void)preview:(NSData *)jpeg details:(NSString *)details recipient:(NSString *)recipient
     headerOnly:(BOOL)headerOnly singleImage:(BOOL)singleImage valid:(BOOL (^)(void))valid
          reply:(void (^)(NSArray<NSData *> *))reply {
    [self close];
    Raster input;
    if (!reply) return;
    if (!NSThread.isMainThread || !valid || !valid() || !decode(jpeg,headerOnly,input)) { reply(nil); return; }
    NSScreen *screen=NSScreen.mainScreen;
    NSRect frame=screen.visibleFrame;
    CGFloat width=MIN(940,NSWidth(frame)-24), height=MIN(headerOnly?356:700,NSHeight(frame)-24);
    if (!screen || width<640 || height<(headerOnly ? 318 : 485)) { reply(nil); return; }
    _header=headerOnly;
    _single=singleImage;
    _source=jpeg.copy;
    _full=display(input.image);
    _areas=[NSMutableArray array];
    _checked=[NSMutableIndexSet indexSet];
    NSRect focus=focusPixels(self.focusArea,_full.size,_header);
    self.focusArea=NSZeroRect;
    if (!NSIsEmptyRect(focus)) {
        _focused=_attempted=_includeFull=YES;
        [_areas addObject:[NSValue valueWithRect:focus]];
        [_checked addIndex:0];
    }
    _reply=[reply copy];
    _valid=[valid copy];
    _deadline=NSProcessInfo.processInfo.systemUptime+timeout;
    _panel=[[EECropPanel alloc] initWithContentRect:NSMakeRect(NSMidX(frame)-width/2,NSMidY(frame)-height/2,width,height)
        styleMask:NSWindowStyleMaskBorderless|NSWindowStyleMaskNonactivatingPanel backing:NSBackingStoreBuffered defer:NO];
    _panel.level=NSStatusWindowLevel+1;
    _panel.hidesOnDeactivate=NO;
    _panel.releasedWhenClosed=NO;
    _panel.sharingType=NSWindowSharingNone;
    _panel.restorable=NO;
    _panel.collectionBehavior=NSWindowCollectionBehaviorFullScreenAuxiliary|NSWindowCollectionBehaviorCanJoinAllSpaces;
    _panel.backgroundColor=NSColor.windowBackgroundColor;
    _panel.hasShadow=YES;
    NSView *root=_panel.contentView;
    NSString *caption=[NSString stringWithFormat:@"%@  ·  %@",headerOnly ? @"核对单聊标题" : @"核对指令截图",recipient];
    NSTextField *title=[self label:caption parent:root frame:NSMakeRect(18,height-36,width-185,22)];
    title.font=[NSFont systemFontOfSize:15 weight:NSFontWeightSemibold];
    title.toolTip=caption;
    _timerLabel=[self label:@"" parent:root frame:NSMakeRect(width-168,height-34,150,20)];
    _timerLabel.alignment=NSTextAlignmentRight;
    _timerLabel.textColor=NSColor.secondaryLabelColor;
    _canvas=[[EECropCanvas alloc] initWithFrame:NSMakeRect(16,157,width-(_header?32:236),height-206)];
    __weak EECrop *weak=self;
    _canvas.selected=^(NSRect r){ [weak addArea:r]; };
    [root addSubview:_canvas];
    if (!_header) {
        _tools=[[NSView alloc] initWithFrame:NSMakeRect(width-202,157,188,height-206)];
        [root addSubview:_tools];
    }
    NSScrollView *scroll=[[NSScrollView alloc] initWithFrame:NSMakeRect(16,83,width-32,65)];
    scroll.borderType=NSBezelBorder;
    scroll.hasVerticalScroller=YES;
    NSTextView *note=[[NSTextView alloc] initWithFrame:NSMakeRect(0,0,scroll.contentSize.width,65)];
    note.editable=NO;
    note.selectable=NO;
    note.richText=NO;
    note.verticallyResizable=YES;
    note.textContainerInset=NSMakeSize(6,5);
    note.textContainer.widthTracksTextView=YES;
    note.font=[NSFont systemFontOfSize:13];
    note.string=details ?: @"";
    scroll.documentView=note;
    [root addSubview:scroll];
    _note=[self label:@"" parent:root frame:NSMakeRect(18,54,width-36,22)];
    _note.textColor=NSColor.secondaryLabelColor;
    [self button:@"取消" parent:root frame:NSMakeRect(12,11,100,33) action:@selector(cancel:)];
    if (!_header) _text=[self button:@"仅发文字" parent:root frame:NSMakeRect(width-321,11,134,33) action:@selector(textOnly:)];
    _send=[self button:@"" parent:root frame:NSMakeRect(width-186,11,172,33) action:@selector(send:)];
    _send.bezelColor=NSColor.controlAccentColor;
    [self refresh];
    if (![self current]) { [self finish:nil]; return; }
    [_panel orderFrontRegardless];
    for (NSNotificationName name in @[NSWorkspaceDidActivateApplicationNotification,NSWorkspaceSessionDidResignActiveNotification,
             NSWorkspaceScreensDidSleepNotification,NSWorkspaceWillSleepNotification])
        [NSWorkspace.sharedWorkspace.notificationCenter addObserver:self selector:@selector(cancel:) name:name object:nil];
    [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(cancel:) name:NSApplicationDidChangeScreenParametersNotification object:nil];
    _timer=[NSTimer timerWithTimeInterval:0.2 repeats:YES block:^(NSTimer *timer){
        EECrop *owner=weak;
        if (!owner || timer!=owner->_timer) { [timer invalidate]; return; }
        [owner tick];
    }];
    [NSRunLoop.mainRunLoop addTimer:_timer forMode:NSRunLoopCommonModes];
    [self tick];
}
@end

// Synthetic quadrants validate flipped coordinates and isolation of the
// chosen region. The test never opens a panel or requests capture access.
BOOL EETestCrop(void) {
    NSRect focus=NSMakeRect(0.25,0.5,0.5,0.25);
    if (!NSEqualRects(focusPixels(focus,NSMakeSize(800,400),NO),NSMakeRect(200,200,400,100)) ||
        !NSIsEmptyRect(focusPixels(focus,NSMakeSize(800,400),YES)) ||
        !NSIsEmptyRect(focusPixels(NSZeroRect,NSMakeSize(800,400),NO))) return NO;
    NSRect viewport=fit(NSMakeSize(320,240),NSMakeRect(0,0,320,320));
    if (!NSEqualRects(viewport,NSMakeRect(0,40,320,240))) return NO;
    NSRect upper=pixels(NSMakePoint(134,140),NSMakePoint(10,50),viewport,NSMakeSize(320,240));
    NSRect lower=pixels(NSMakePoint(190,180),NSMakePoint(380,320),viewport,NSMakeSize(320,240));
    if (!NSEqualRects(upper,NSMakeRect(10,10,124,90)) || !NSEqualRects(lower,NSMakeRect(190,140,130,100)) ||
        !NSIsEmptyRect(pixels(NSMakePoint(100,30),NSMakePoint(125,100),viewport,NSMakeSize(320,240))) ||
        !NSIsEmptyRect(pixels(NSMakePoint(25,88),NSMakePoint(26,89),viewport,NSMakeSize(320,240)))) return NO;
    constexpr uint32_t format=kCGBitmapByteOrder32Big | (uint32_t)kCGImageAlphaNoneSkipLast;
    NSMutableData *raster=[NSMutableData dataWithLength:320*240*4];
    uint8_t *p=(uint8_t *)raster.mutableBytes;
    for (NSUInteger y=0;y<240;y++) for (NSUInteger x=0;x<320;x++)
        p[4*(320*y+x)+(y<120 && x<160 ? 0 : 2)]=255;
    CGColorSpaceRef color=CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    if (!color) return NO;
    CGContextRef ctx=CGBitmapContextCreate(p,320,240,8,320*4,color,format);
    CGColorSpaceRelease(color);
    if (!ctx) return NO;
    Raster raw;
    raw.image=CGBitmapContextCreateImage(ctx);
    CGContextRelease(ctx);
    if (!raw.image) return NO;
    NSData *source=jpeg(raw.image,0.95);
    Raster header;
    if (!source || decode(source,YES,header) || decode([NSData data],NO,header)) return NO;
    for (NSUInteger rows : {100u,112u,224u,225u}) {
        Raster cropped,decoded;
        cropped.image=CGImageCreateWithImageInRect(raw.image,CGRectMake(0,0,320,rows));
        if (!cropped.image) return NO;
        BOOL accepted=decode(jpeg(cropped.image,0.95),YES,decoded);
        if (accepted!=(rows<=224) || (accepted && CGImageGetHeight(decoded.image)!=rows)) return NO;
    }
    NSValue *a=[NSValue valueWithRect:upper], *b=[NSValue valueWithRect:lower];
    if (prepare(source,@[],YES,NO) || prepare(source,@[a,b,a,b],YES,NO) ||
        prepare(source,@[[NSValue valueWithRect:NSMakeRect(-1,0,64,64)]],NO,NO)) return NO;
    NSArray *parts=prepare(source,@[a,b],NO,NO), *combined=prepare(source,@[a,b],NO,YES);
    if (parts.count!=2 || combined.count!=1 || prepare(source,@[a,b],YES,NO).count!=3 ||
        [parts[0] length]+[parts[1] length]>maxBytes) return NO;
    for (NSUInteger i=0;i<parts.count;++i) {
        Raster piece;
        if (!decode(parts[i],NO,piece)) return NO;
        uint8_t sample[4]={};
        CGColorSpaceRef space=CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        if (!space) return NO;
        CGContextRef test=CGBitmapContextCreate(sample,1,1,8,4,space,format);
        CGColorSpaceRelease(space);
        if (!test) return NO;
        CGContextDrawImage(test,CGRectMake(0,0,1,1),piece.image);
        CGContextRelease(test);
        if (sample[i?2:0]<210 || sample[i?0:2]>45) return NO;
    }
    return YES;
}
