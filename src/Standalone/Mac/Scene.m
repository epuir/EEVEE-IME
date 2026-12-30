// EEVEE native scene player. Version 1 renders declarative layers, version 2
// interprets JavaScript through the bundled drawing API. Both share the panel,
// timing, screen ownership and themes. No shell or network service is used.
#import "SceneSupport.h"
#import "SceneMath.h"

enum { SkinCount = 9, MaxLayers = 8, MaxControls = 16 };
enum Op { Tint, Snow, Rain, Stars, Bubbles, Text, Clock, Countdown, Buddy, Circle, Rect };
typedef struct {
    enum Op op;
    int count;
    double enabled, args[6], distance;
} Layer;

static NSString *const Project = @"https://github.com/epuir/EEVEE-IME";
static NSString *Resource(NSString *name, NSString *type) {
    return [[NSBundle mainBundle] pathForResource:name ofType:type];
}
static BOOL Number(id n) {
    return [n isKindOfClass:[NSNumber class]] && __builtin_isfinite([n doubleValue]);
}
static BOOL Reference(id n, NSUInteger count) {
    if (!Number(n)) return NO;
    double value = [n doubleValue];
    return value >= 0 ? value <= 0xffffff : (value >= -(double)count && value == (int)value);
}
static NSColor *Color(NSInteger rgb, double alpha) {
    return [NSColor colorWithSRGBRed:((rgb >> 16) & 255)/255.0 green:((rgb >> 8) & 255)/255.0
                               blue:(rgb & 255)/255.0 alpha:alpha];
}
static NSInteger RGB(NSColor *input) {
    NSColor *c = [input colorUsingColorSpace:[NSColorSpace sRGBColorSpace]];
    return ((int)(Clamp([c redComponent],0,1)*255+.5) << 16) |
           ((int)(Clamp([c greenComponent],0,1)*255+.5) << 8) |
            (int)(Clamp([c blueComponent],0,1)*255+.5);
}
static double Uptime(void) { return [[NSProcessInfo processInfo] systemUptime]; }
static NSRect Centered(double x, double y, double w, double h) {
    return NSMakeRect(x-w/2,y-h/2,w,h);
}

// Data is emitted by MacTaskPackage. Recheck lengths, references and control
// types before they can address a native array, even if the bundle was edited.
@interface SceneProgram : NSObject {
@public
    NSArray *controls;
    NSString *javascript;
    NSImage *skins[SkinCount];
    NSUInteger controlCount, layerCount;
    double values[MaxControls], elapsed, duration;
    BOOL animated, timedText;
@private
    Layer layers[MaxLayers];
    NSString *strings[MaxLayers];
    NSDateFormatter *clock;
    double durationArg;
}
- (BOOL)read:(NSDictionary *)task;
- (void)updateDuration;
- (void)rewind;
- (BOOL)advance:(double)seconds;
- (void)render:(NSRect)bounds;
@end

static BOOL ValidControl(NSDictionary *control, id initial, id original) {
    if (![control isKindOfClass:[NSDictionary class]] || !Number(initial) || !Number(original) ||
        ![control[@"Label"] isKindOfClass:[NSString class]] || ![control[@"Kind"] isKindOfClass:[NSString class]]) return NO;
    NSString *kind = control[@"Kind"];
    if ([kind isEqualToString:@"choice"]) {
        NSArray *options = control[@"Options"];
        if (![options isKindOfClass:[NSArray class]] || [options count]<2 || [options count]>12) return NO;
        for (NSUInteger i=0;i<[options count];++i) if (![options[i] isKindOfClass:[NSString class]]) return NO;
        return YES;
    }
    if ([kind isEqualToString:@"range"])
        return Number(control[@"Min"]) && Number(control[@"Max"]) && Number(control[@"Step"]) &&
               [control[@"Min"] doubleValue] < [control[@"Max"] doubleValue] && [control[@"Step"] doubleValue]>0;
    return [kind isEqualToString:@"toggle"] || [kind isEqualToString:@"color"];
}

static void Particles(enum Op op, unsigned index, NSSize bounds, double distance, const double *a) {
    int count=(int)Clamp(a[1],1,500);
    double size=Clamp(a[3],1,60), band=bounds.height+8*size;
    unsigned seed=1+3001*index;
    NSBezierPath *path=[NSBezierPath bezierPath], *mist=[NSBezierPath bezierPath];
    NSBezierPath *glint=[NSBezierPath bezierPath];
    for (int n=0;n<count;++n) {
        double depth=.42+.58*Sample(seed++), phase=Sample(seed++)*6.283185307179586;
        double x=Sample(seed++)*bounds.width, y=Sample(seed++), r=size*depth/2;
        if (op==Stars) {
            r*=.65+.35*__builtin_sin(distance*.04+phase);
            y*=bounds.height;
            [mist appendBezierPathWithOvalInRect:Centered(x,y,4*r,4*r)];
            [path appendBezierPathWithOvalInRect:Centered(x,y,2*r,.46*r)];
            [path appendBezierPathWithOvalInRect:Centered(x,y,.46*r,2*r)];
            continue;
        }
        y=Wrap(y*band+distance*depth,band)-4*size;
        if (op==Rain) {
            [path moveToPoint:(NSPoint){x+r,y}];
            [path lineToPoint:(NSPoint){x,y+8*r}];
            continue;
        }
        x+=__builtin_sin(phase+distance*.018)*Clamp(bounds.width*.03,0,24);
        if (op==Snow) {
            [mist appendBezierPathWithOvalInRect:Centered(x,y,3.4*r,3.4*r)];
        } else {
            y=bounds.height-y;
            [mist appendBezierPathWithOvalInRect:Centered(x,y,2*r,2*r)];
            [glint appendBezierPathWithOvalInRect:Centered(x-r*.34,y-r*.37,.38*r,.32*r)];
        }
        [path appendBezierPathWithOvalInRect:Centered(x,y,2*r,2*r)];
    }
    if (op!=Rain) {
        [Color((NSInteger)a[0],.18*a[4]/100) setFill];
        [mist fill];
        [Color((NSInteger)a[0],a[4]/100) setFill];
    }
    if (op==Rain || op==Bubbles) {
        [path setLineWidth:Clamp(size*(op==Rain?.18:.055),.8,11)];
        [path stroke];
        if (op==Bubbles) [glint fill];
    } else [path fill];
}

static void Caption(NSString *text, NSColor *color, double alpha, double size, double x, double y) {
    NSFont *font = [NSFont systemFontOfSize:Clamp(size,10,240) weight:.4];
    NSDictionary *ink = @{ NSFontAttributeName:font, NSForegroundColorAttributeName:color };
    NSSize box = [text sizeWithAttributes:ink];
    NSPoint p = { x-box.width/2,y-box.height/2 };
    NSDictionary *shade = @{ NSFontAttributeName:font, NSForegroundColorAttributeName:Color(0,alpha*.55) };
    [text drawAtPoint:(NSPoint){p.x+1,p.y+Clamp(size/32,1,8)} withAttributes:shade];
    [text drawAtPoint:p withAttributes:ink];
}

@implementation SceneProgram
- (BOOL)read:(NSDictionary *)task {
    if (![task isKindOfClass:[NSDictionary class]] || !Number(task[@"Version"]) ||
        ![task[@"Title"] isKindOfClass:[NSString class]] || !Number(task[@"Skin"]) || !Number(task[@"Dark"])) return NO;
    controls = task[@"Controls"];
    NSArray *initial=task[@"Values"], *defaults=task[@"Defaults"], *rows=task[@"Layers"], *themes=task[@"Themes"];
    if (![controls isKindOfClass:[NSArray class]] || ![rows isKindOfClass:[NSArray class]] ||
        ![initial isKindOfClass:[NSArray class]] || ![defaults isKindOfClass:[NSArray class]] ||
        ![themes isKindOfClass:[NSArray class]] || [themes count]!=2*SkinCount) return NO;
    for (NSUInteger i=0;i<[themes count];++i) {
        NSDictionary *t = themes[i];
        if (![t isKindOfClass:[NSDictionary class]] || ![t[@"Name"] isKindOfClass:[NSString class]] ||
            !Number(t[@"Paper"]) || !Number(t[@"Accent"]) || !Number(t[@"Ink"]) || !Number(t[@"Wash"]) || !Number(t[@"Border"])) return NO;
    }
    controlCount=[controls count];
    layerCount=[rows count];
    if (controlCount<1 || controlCount>MaxControls || layerCount>MaxLayers ||
        [initial count]!=controlCount || [defaults count]!=controlCount || !Reference(task[@"Duration"],controlCount)) return NO;
    double version=[task[@"Version"] doubleValue];
    if (version==2) {
        javascript=task[@"JavaScript"];
        if (layerCount || ![javascript isKindOfClass:[NSString class]] ||
            ![javascript length] || [javascript length]>24000) return NO;
        const char *source=[javascript UTF8String];
        if (!source || __builtin_strlen(source)!=[javascript lengthOfBytesUsingEncoding:NSUTF8StringEncoding]) return NO;
        animated=YES;
    } else if (version!=1 || !layerCount) return NO;
    durationArg=[task[@"Duration"] doubleValue];
    for (NSUInteger i=0;i<controlCount;++i) if (!ValidControl(controls[i],initial[i],defaults[i])) return NO;
    NSString *const ops[] = {@"tint",@"snow",@"rain",@"stars",@"bubbles",@"text",@"clock",@"countdown",@"buddy",@"circle",@"rect"};
    for (NSUInteger i=0;i<layerCount;++i) {
        NSDictionary *row=rows[i];
        if (![row isKindOfClass:[NSDictionary class]] || ![row[@"Op"] isKindOfClass:[NSString class]]) return NO;
        Layer *l=&layers[i];
        unsigned op = 0;
        while (op<=Rect && ![row[@"Op"] isEqualToString:ops[op]]) ++op;
        if (op>Rect) return NO;
        l->op=(enum Op)op;
        l->count=op==Tint?2:(op>=Buddy?6:5);
        if (row[@"Enabled"] && !Reference(row[@"Enabled"],controlCount)) return NO;
        l->enabled=row[@"Enabled"]?[row[@"Enabled"] doubleValue]:1;
        NSArray *args=row[@"Args"];
        if (![args isKindOfClass:[NSArray class]] || [args count]!=(NSUInteger)l->count) return NO;
        for (int j=0;j<l->count;++j) {
            if (!Reference(args[j],controlCount)) return NO;
            l->args[j]=[args[j] doubleValue];
        }
        if (op==Text) {
            strings[i]=row[@"Text"];
            if (![strings[i] isKindOfClass:[NSString class]] || [strings[i] length]>1024) return NO;
        }
        if (op==Clock && !clock) {
            clock=[NSDateFormatter new];
            [clock setLocale:[NSLocale localeWithLocaleIdentifier:@"en_US_POSIX"]];
            [clock setDateFormat:@"HH:mm:ss"];
        }
        animated |= (op>=Snow && op<=Bubbles) || op==Buddy;
        timedText |= op==Clock || op==Countdown;
    }
    for (int i=0;i<SkinCount;++i) {
        NSString *file=Resource([NSString stringWithFormat:@"Skin%d",i],@"png");
        if (!file || !(skins[i]=[[NSImage alloc] initWithContentsOfFile:file])) return NO;
    }
    return YES;
}
- (double)resolve:(double)n { return n<0?values[(int)-n-1]:n; }
- (void)updateDuration { duration=Clamp([self resolve:durationArg],0,86400); }
- (void)rewind {
    elapsed=0;
    for (NSUInteger i=0;i<layerCount;++i) layers[i].distance=0;
}
- (BOOL)advance:(double)seconds {
    // Integrate speed so that a slider adjustment never teleports a particle.
    BOOL dirty=timedText && (__builtin_ceil(duration-elapsed)!=__builtin_ceil(duration-seconds) ||
                           (clock && (NSInteger)elapsed!=(NSInteger)seconds));
    for (NSUInteger i=0;i<layerCount;++i) {
        Layer *l=&layers[i];
        if ([self resolve:l->enabled]<.5) continue;
        if (l->op!=Buddy && (l->op<Snow || l->op>Bubbles)) continue;
        double speed=Clamp([self resolve:l->args[l->op==Buddy?4:2]],0,300);
        l->distance+=speed*(seconds-elapsed);
        if (speed>0) dirty=YES;
    }
    elapsed=seconds;
    return javascript || dirty;
}
- (void)render:(NSRect)bounds {
    NSRectFillUsingOperation(bounds,NSCompositingOperationClear);
    double width=bounds.size.width,height=bounds.size.height;
    if (width<=0 || height<=0) return;
    for (NSUInteger i=0;i<layerCount;++i) {
        Layer *l=&layers[i];
        if ([self resolve:l->enabled]<.5) continue;
        double a[6]={0};
        for (int j=0;j<l->count;++j) a[j]=[self resolve:l->args[j]];
        double alpha=Clamp(a[l->count-1]/100,0,l->op==Tint?.9:1);
        if (alpha<=0) continue;
        NSColor *color=Color((NSInteger)Clamp(a[0],0,0xffffff),alpha);
        [color setFill];[color setStroke];
        switch(l->op) {
            case Tint: NSRectFillUsingOperation(bounds,NSCompositingOperationSourceOver); break;
            case Snow: case Rain: case Stars: case Bubbles:
                Particles(l->op,(unsigned)i,bounds.size,l->distance,a); break;
            case Text: case Clock: case Countdown: {
                NSString *text=strings[i];
                if (l->op==Clock) text=[clock stringFromDate:[NSDate date]];
                if (l->op==Countdown) text=[NSString stringWithFormat:@"%d",(int)__builtin_ceil(Clamp(duration-elapsed,0,86400))];
                Caption(text,color,alpha,a[1],width*a[2]/100,height*a[3]/100);break;
            }
            case Buddy: {
                NSImage *picture=skins[(int)Clamp(a[0],0,SkinCount-1)];
                double size=Clamp(a[1],0,width<height?width:height);
                double x=Bounce(width*a[2]/100,size,width,l->distance);
                double y=Clamp(height*a[3]/100,size/2,height-size/2);
                [picture drawInRect:Centered(x,y,size,size) fromRect:NSMakeRect(0,0,0,0)
                          operation:NSCompositingOperationSourceOver fraction:alpha respectFlipped:YES hints:nil];break;
            }
            case Circle: case Rect: {
                NSRect box=Centered(width*a[3]/100,height*a[4]/100,Clamp(a[1],1,1200),Clamp(a[2],1,1200));
                if (l->op==Rect) NSRectFillUsingOperation(box,NSCompositingOperationSourceOver);
                else {
                    NSBezierPath *path=[NSBezierPath bezierPath];
                    [path appendBezierPathWithOvalInRect:box];[path fill];
                }
                break;
            }
        }
    }
}
@end

#import "FreeDraw.h"

@interface SceneView : NSView {
    FreeDraw *script;
}
@property(nonatomic,strong) SceneProgram *program;
- (NSString *)advanceOnScreen:(NSRect)frame;
- (void)releaseScript;
@end

@implementation SceneView
- (BOOL)isFlipped { return YES; }
- (BOOL)isOpaque { return NO; }
- (NSString *)advanceOnScreen:(NSRect)frame {
    if (!_program->javascript) return nil;
    if (!script) script=[FreeDraw new];
    return [script advance:_program screen:frame];
}
- (void)releaseScript { script=nil; }
- (void)drawRect:(NSRect)dirty {
    [_program render:[self bounds]];
    [script draw:_program];
}
@end

@interface SceneOverlay : NSPanel
@end

@implementation SceneOverlay
- (BOOL)canBecomeKeyWindow { return NO; }
- (BOOL)canBecomeMainWindow { return NO; }
- (instancetype)initWithScreen:(NSScreen *)screen program:(SceneProgram *)program {
    NSRect frame=[screen frame];
    self=[super initWithContentRect:frame styleMask:NSWindowStyleMaskBorderless|NSWindowStyleMaskNonactivatingPanel
                            backing:NSBackingStoreBuffered defer:NO];
    if (self) {
        [self setReleasedWhenClosed:NO];
        [self setHidesOnDeactivate:NO];
        [self setCanHide:NO];
        [self setIgnoresMouseEvents:YES];
        [self setHasShadow:NO];
        [self setOpaque:NO];
        [self setBackgroundColor:[NSColor clearColor]];
        [self setLevel:25];
        [self setCollectionBehavior:NSWindowCollectionBehaviorCanJoinAllSpaces |
                                    NSWindowCollectionBehaviorStationary |
                                    NSWindowCollectionBehaviorIgnoresCycle |
                                    NSWindowCollectionBehaviorFullScreenAuxiliary];
        SceneView *view=[[SceneView alloc] initWithFrame:NSMakeRect(0,0,frame.size.width,frame.size.height)];
        view.program=program;
        [self setContentView:view];
        [self setFrame:frame display:YES];
    }
    return self;
}
@end

@interface ScenePane : NSView
@property(nonatomic,strong) NSColor *paper;
@property(nonatomic,strong) NSColor *rule;
@property(nonatomic) double cardHeight;
@end

@implementation ScenePane
- (BOOL)isFlipped { return YES; }
- (void)drawRect:(NSRect)dirty {
    if (_cardHeight<=0) return;
    NSBezierPath *card=[NSBezierPath bezierPathWithRoundedRect:NSMakeRect(18.5,78.5,603,_cardHeight)
                                                     xRadius:14 yRadius:14];
    [_paper setFill];[card fill];
    [_rule setStroke];[card stroke];
}
@end

@interface SceneController : NSObject <NSApplicationDelegate, NSWindowDelegate> {
    SceneProgram *program;
    NSDictionary *task;
    NSArray *themes;
    NSWindow *window;
    NSMutableArray *labels, *overlays;
    ScenePane *canvas;
    NSImageView *portrait;
    NSTextField *status, *reading[MaxControls];
    NSButton *night, *run;
    NSPopUpButton *skins;
    NSSlider *sliders[MaxControls];
    NSButton *toggles[MaxControls];
    NSColorWell *colors[MaxControls];
    NSPopUpButton *choices[MaxControls];
    BOOL dark, running;
    double started;
    NSTimer *timer;
}
@end

@implementation SceneController

- (NSTextField *)label:(NSString *)text in:(NSView *)parent rect:(NSRect)rect size:(double)size bold:(BOOL)bold {
    NSTextField *field=[NSTextField labelWithString:text];
    [field setFrame:rect];[field setToolTip:text];
    [field setLineBreakMode:NSLineBreakByTruncatingTail];
    [field setFont:[NSFont systemFontOfSize:size weight:bold?.3:0]];
    [parent addSubview:field];[labels addObject:field];
    return field;
}
- (NSButton *)button:(NSString *)text x:(double)x y:(double)y width:(double)w action:(SEL)action {
    NSButton *b=[NSButton buttonWithTitle:text target:self action:action];
    [b setFrame:NSMakeRect(x,y,w,34)];
    [canvas addSubview:b];
    return b;
}
- (void)applyTheme:(id)sender {
    NSInteger i=[skins indexOfSelectedItem];
    if (i<0 || i>=SkinCount) return;
    NSDictionary *theme=themes[i+(dark?SkinCount:0)];
    [window setAppearance:[NSAppearance appearanceNamed:dark?NSAppearanceNameDarkAqua:NSAppearanceNameAqua]];
    [window setBackgroundColor:Color([theme[@"Paper"] integerValue],1)];
    canvas.paper=Color(dark?[theme[@"Wash"] integerValue]:0xffffff,1);
    canvas.rule=Color([theme[@"Border"] integerValue],1);
    [canvas setNeedsDisplay:YES];
    NSColor *ink=Color([theme[@"Ink"] integerValue],1), *accent=Color([theme[@"Accent"] integerValue],1);
    for (NSUInteger j=0;j<[labels count];++j) [labels[j] setTextColor:ink];
    for (NSUInteger j=0;j<program->controlCount;++j) [sliders[j] setTrackFillColor:accent];
    [portrait setImage:program->skins[i]];
    [[NSApplication sharedApplication] setApplicationIconImage:program->skins[i]];
    [night setTitle:dark?@"切到日间":@"切到夜间"];
    [run setBezelColor:accent];
}
- (void)toggleNight:(id)sender { dark=!dark;[self applyTheme:nil]; }
- (void)openProject:(id)sender {
    if (![[NSWorkspace sharedWorkspace] openURL:[NSURL URLWithString:Project]]) [status setStringValue:Project];
}

- (void)buildPanel:(double)height {
    labels=[NSMutableArray new];
    canvas=[[ScenePane alloc] initWithFrame:NSMakeRect(0,0,640,height)];
    [window setContentView:canvas];canvas.cardHeight=height-143;
    portrait=[[NSImageView alloc] initWithFrame:NSMakeRect(19,10,56,56)];
    [canvas addSubview:portrait];
    [self label:task[@"Title"] in:canvas rect:NSMakeRect(88,13,278,27) size:20 bold:YES];
    status=[self label:@"点击运行，在桌面显示效果" in:canvas rect:NSMakeRect(89,43,280,22) size:13 bold:NO];
    skins=[[NSPopUpButton alloc] initWithFrame:NSMakeRect(375,24,152,30) pullsDown:NO];
    for (int i=0;i<SkinCount;++i) {
        NSDictionary *theme=themes[i];
        [skins addItemWithTitle:theme[@"Name"]];
    }
    [skins setTarget:self];[skins setAction:@selector(applyTheme:)];
    [skins setToolTip:@"选择伊布主题"];
    [canvas addSubview:skins];
    night=[self button:@"" x:528 y:22 width:95 action:@selector(toggleNight:)];
    [self label:@"实时调节" in:canvas rect:NSMakeRect(38,96,94,23) size:16 bold:YES];
    NSString *summary=program->javascript ?
        [NSString stringWithFormat:@"自由模式  ·  %lu 项参数",program->controlCount] :
        [NSString stringWithFormat:@"%lu 个图层  ·  %lu 项参数",program->layerCount,program->controlCount];
    [self label:summary in:canvas rect:NSMakeRect(132,99,300,22) size:12 bold:NO];
    [self button:@"恢复默认" x:496 y:90 width:111 action:@selector(reset:)];

    NSScrollView *scroll=[[NSScrollView alloc] initWithFrame:NSMakeRect(28,133,584,height-209)];
    [scroll setHasVerticalScroller:YES];[scroll setAutohidesScrollers:YES];[scroll setDrawsBackground:NO];
    ScenePane *list=[[ScenePane alloc] initWithFrame:NSMakeRect(0,0,560,48*program->controlCount)];
    [scroll setDocumentView:list];
    [canvas addSubview:scroll];
    for (NSUInteger i=0;i<program->controlCount;++i) {
        NSDictionary *control=program->controls[i];
        NSString *kind=control[@"Kind"], *label=control[@"Label"];
        double y=i*48;
        [self label:label in:list rect:NSMakeRect(10,y+13,161,23) size:14 bold:NO];
        NSControl *editor;
        if ([kind isEqualToString:@"range"]) {
            sliders[i]=[NSSlider sliderWithValue:[control[@"Min"] doubleValue] minValue:[control[@"Min"] doubleValue]
                                        maxValue:[control[@"Max"] doubleValue] target:self action:@selector(change:)];
            [sliders[i] setFrame:NSMakeRect(179,y+10,267,27)];
            [sliders[i] setContinuous:YES];
            editor=sliders[i];
        } else if ([kind isEqualToString:@"toggle"]) {
            toggles[i]=[NSButton checkboxWithTitle:@"启用" target:self action:@selector(change:)];
            [toggles[i] setFrame:NSMakeRect(181,y+10,170,27)];
            editor=toggles[i];
        } else if ([kind isEqualToString:@"choice"]) {
            choices[i]=[[NSPopUpButton alloc] initWithFrame:NSMakeRect(178,y+8,373,31) pullsDown:NO];
            NSArray *options=control[@"Options"];
            for (NSUInteger j=0;j<[options count];++j) [choices[i] addItemWithTitle:options[j]];
            editor=choices[i];
        } else {
            colors[i]=[[NSColorWell alloc] initWithFrame:NSMakeRect(180,y+8,88,31)];
            [colors[i] setContinuous:YES];
            editor=colors[i];
        }
        if (colors[i] || sliders[i]) {
            reading[i]=[self label:@"" in:list rect:NSMakeRect(450,y+14,102,22) size:13 bold:YES];
            [reading[i] setAlignment:NSTextAlignmentRight];
        }
        [editor setTarget:self];[editor setAction:@selector(change:)];[editor setToolTip:label];
        [list addSubview:editor];
    }
    [[self button:@"GitHub ↗" x:12 y:height-49 width:108 action:@selector(openProject:)] setToolTip:Project];
    [self label:@"关闭窗口即结束效果" in:canvas rect:NSMakeRect(129,height-41,180,20) size:12 bold:NO];
    [self button:@"退出" x:309 y:height-49 width:83 action:@selector(quit:)];
    [self button:@"重播" x:392 y:height-49 width:85 action:@selector(start:)];
    run=[self button:@"运行" x:478 y:height-49 width:151 action:@selector(toggle:)];
}

- (void)paint {
    for (NSUInteger i=0;i<[overlays count];++i) {
        SceneOverlay *item=overlays[i];
        SceneView *view=(SceneView *)[item contentView];
        NSString *error=[view advanceOnScreen:[item frame]];
        if (error) {
            [self stop:error];
            return;
        }
        [view setNeedsDisplay:YES];
    }
}
- (void)clearScreens {
    while ([overlays count]>0) {
        SceneOverlay *item=[overlays lastObject];
        [(SceneView *)[item contentView] releaseScript];
        [item orderOut:nil];[item close];
        [overlays removeLastObject];
    }
}
- (void)applicationDidChangeScreenParameters:(NSNotification *)notification {
    if (!running) return;
    [self clearScreens];
    NSArray *screens=[NSScreen screens];
    for (NSUInteger i=0;i<[screens count];++i) {
        SceneOverlay *item=[[SceneOverlay alloc] initWithScreen:screens[i] program:program];
        if (item) {
            [overlays addObject:item];
            [item orderFront:nil];
        }
    }
    // The initial tick is scheduled by start: after the clock is reset.
    if (notification) [self tick:nil];
}
- (void)stop:(NSString *)reason {
    running=NO;
    [timer invalidate];timer=nil;
    [self clearScreens];
    [window setLevel:0];
    [run setTitle:@"运行"];
    [status setStringValue:reason];
    [status setToolTip:reason];
}
- (void)tick:(NSTimer *)sender {
    if (!running) return;
    double elapsed=Uptime()-started;
    NSInteger previous=(NSInteger)program->elapsed;
    BOOL dirty=[program advance:elapsed];
    double duration=program->duration;
    if (duration>0 && elapsed>=duration) {
        [self stop:@"已完成，可以重播或调整参数"];
        return;
    }
    if (!sender || previous!=(NSInteger)elapsed) {
        NSString *remaining=duration>0?[NSString stringWithFormat:@"剩余 %.0f 秒",__builtin_ceil(duration-elapsed)]:@"持续显示";
        NSString *message=[NSString stringWithFormat:@"运行中  ·  %@  ·  %lu 个屏幕",remaining,[overlays count]];
        [status setStringValue:message];
        [status setToolTip:message];
    }
    if (!sender || dirty) [self paint];
}
- (void)start:(id)sender {
    if (running) [self stop:@""];
    running=YES;
    [program rewind];
    [run setTitle:@"停止"];
    // Keep the stop button above even a very dark tint. The overlay itself
    // never accepts clicks or keyboard focus.
    [window setLevel:26];
    [self applicationDidChangeScreenParameters:nil];
    started=Uptime();
    [self tick:nil];
    if (!running) return;
    timer=[NSTimer timerWithTimeInterval:program->animated?1.0/30:.1 target:self
                                selector:@selector(tick:) userInfo:nil repeats:YES];
    [[NSRunLoop mainRunLoop] addTimer:timer forMode:NSRunLoopCommonModes];
}
- (void)toggle:(id)sender {
    if (running) [self stop:@"已停止，可随时重新运行"];
    else [self start:sender];
}
- (void)change:(id)sender {
    for (NSUInteger i=0;i<program->controlCount;++i) {
        NSDictionary *control=program->controls[i];
        double n;
        if (sliders[i]) {
            n=TickValue([sliders[i] doubleValue],[control[@"Min"] doubleValue],
                        [control[@"Max"] doubleValue],[control[@"Step"] doubleValue]);
            [sliders[i] setDoubleValue:n];
            [reading[i] setStringValue:[NSString stringWithFormat:@"%.9g",n]];
        } else if (toggles[i]) n=([toggles[i] state]==1);
        else if (choices[i]) n=[choices[i] indexOfSelectedItem];
        else {
            NSInteger rgb=RGB([colors[i] color]);
            n=rgb;
            [reading[i] setStringValue:[NSString stringWithFormat:@"#%06lX",(unsigned long)rgb]];
        }
        program->values[i]=n;
    }
    [program updateDuration];
    if (running) [self tick:nil];
}
- (void)load:(NSArray *)values {
    for (NSUInteger i=0;i<program->controlCount;++i) {
        double n=[values[i] doubleValue];
        if (sliders[i]) [sliders[i] setDoubleValue:n];
        if (toggles[i]) [toggles[i] setState:n>.5?1:0];
        if (colors[i]) [colors[i] setColor:Color((NSInteger)Clamp(n,0,0xffffff),1)];
        if (choices[i]) {
            NSDictionary *control=program->controls[i];
            NSArray *options=control[@"Options"];
            [choices[i] selectItemAtIndex:(NSInteger)Clamp(n,0,[options count]-1)];
        }
    }
    [self change:nil];
}
- (void)reset:(id)sender { [self load:task[@"Defaults"]]; }
- (void)quit:(id)sender { [[NSApplication sharedApplication] terminate:sender]; }
- (void)windowWillClose:(NSNotification *)notification { [self quit:nil]; }
- (void)applicationWillTerminate:(NSNotification *)notification { [self stop:@"已退出"]; }

- (BOOL)read {
    NSString *file=Resource(@"Task",@"plist");
    if (!file) return NO;
    task=[NSDictionary dictionaryWithContentsOfFile:file];
    program=[SceneProgram new];
    if (![program read:task]) return NO;
    themes=task[@"Themes"];
    dark=[task[@"Dark"] boolValue];
    return YES;
}
- (void)applicationDidFinishLaunching:(NSNotification *)notification {
    NSApplication *app=[NSApplication sharedApplication];
    NSMenu *bar=[NSMenu new];
    NSMenu *menu=[[NSMenu alloc] initWithTitle:@"EEVEE"];
    [[bar addItemWithTitle:@"EEVEE" action:(SEL)0 keyEquivalent:@""] setSubmenu:menu];
    [[menu addItemWithTitle:@"退出" action:@selector(quit:) keyEquivalent:@"q"] setTarget:self];
    [app setMainMenu:bar];

    overlays=[NSMutableArray new];
    double visible=[[NSScreen mainScreen] visibleFrame].size.height;
    double height=Clamp(209+48*program->controlCount,257,Clamp(visible-58,257,594));
    window=[[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,640,height)
        styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskMiniaturizable
        backing:NSBackingStoreBuffered defer:NO];
    [window setReleasedWhenClosed:NO];
    [window setDelegate:self];
    [window setTitle:program->javascript?@"EEVEE · 跨平台自由模式":@"EEVEE · 跨平台场景"];
    [self buildPanel:height];
    [skins selectItemAtIndex:(NSInteger)Clamp([task[@"Skin"] integerValue],0,SkinCount-1)];
    [self applyTheme:nil];
    [self load:task[@"Values"]];
    [window center];[window makeKeyAndOrderFront:nil];
    [app activateIgnoringOtherApps:YES];
}
@end

int main(void) {
    @autoreleasepool {
        NSApplication *app=[NSApplication sharedApplication];
        __attribute__((objc_precise_lifetime)) SceneController *controller=[SceneController new];
        if (![controller read]) return 1;
        [app setActivationPolicy:NSApplicationActivationPolicyRegular];
        [app setDelegate:controller];[app run];
    }
    return 0;
}
