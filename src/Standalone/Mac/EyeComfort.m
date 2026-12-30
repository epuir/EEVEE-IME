// Fixed standalone AppKit player. Build with ARC for macOS 13+, arm64 / x86_64
// only (see MacKit.h for SDK-less ABI declarations). Reads data, never script text.
#import "MacKit.h"

enum { ScreenSlots = 6, SliderCount = 2 + ScreenSlots, SkinCount = 9 };
static NSString *const Project = @"https://github.com/epuir/EEVEE-IME";

static NSColor *RGB(NSInteger value) {
    return [NSColor colorWithSRGBRed:((value >> 16) & 255)/255.0
                               green:((value >> 8) & 255)/255.0
                                blue:(value & 255)/255.0 alpha:1];
}

static double Limit(double value, double maximum) {
    if (!(value > 0)) return 0;
    return value < maximum ? value : maximum;
}

static NSString *Resource(NSString *name, NSString *type) {
    return [[NSBundle mainBundle] pathForResource:name ofType:type];
}

// A nonactivating, click-through window per display. No input monitoring,
// screen capture, injection or modification of the display's hardware settings.
@interface EyeShade : NSPanel
@end

@implementation EyeShade
- (BOOL)canBecomeKeyWindow { return NO; }
- (BOOL)canBecomeMainWindow { return NO; }

- (instancetype)init {
    self = [super initWithContentRect:NSMakeRect(0,0,1,1)
                           styleMask:NSWindowStyleMaskBorderless | NSWindowStyleMaskNonactivatingPanel
                             backing:NSBackingStoreBuffered defer:YES];
    if (self) {
        [self setReleasedWhenClosed:NO];
        [self setHidesOnDeactivate:NO];
        [self setCanHide:NO];
        [self setIgnoresMouseEvents:YES];
        [self setHasShadow:NO];
        [self setOpaque:NO];
        [self setLevel:25]; // status-window level, below system alerts
        [self setCollectionBehavior:NSWindowCollectionBehaviorCanJoinAllSpaces |
                                    NSWindowCollectionBehaviorStationary |
                                    NSWindowCollectionBehaviorIgnoresCycle |
                                    NSWindowCollectionBehaviorFullScreenAuxiliary];
    }
    return self;
}

- (BOOL)displayOn:(NSScreen *)screen dim:(double)dim warmth:(double)warmth
           factor:(double)factor tint:(NSColor *)tint {
    // Match the Windows panel's two layers: tint first, then dim the composite.
    double d = Limit(dim * factor, 0.75);
    double w = Limit(warmth * factor, 0.75);
    double alpha = 1 - (1 - d) * (1 - w);
    if (alpha < 0.002) {
        [self orderOut:nil];
        return NO;
    }
    double mix = w * (1 - d) / alpha;
    [self setBackgroundColor:[NSColor colorWithSRGBRed:[tint redComponent] * mix
                                                green:[tint greenComponent] * mix
                                                 blue:[tint blueComponent] * mix alpha:1]];
    [self setAlphaValue:Limit(alpha, 0.82)];
    [self setFrame:[screen frame] display:YES];
    [self orderFront:nil];
    return YES;
}
@end

@interface EyeCanvas : NSView
@property(nonatomic,strong) NSColor *card;
@property(nonatomic,strong) NSColor *border;
@end

@implementation EyeCanvas
- (BOOL)isFlipped { return YES; }
- (void)drawRect:(NSRect)dirty {
    (void)dirty;
    for (int i = 0; i < 2; ++i) {
        NSRect bounds = i == 0 ? NSMakeRect(18.5,80.5,603,154) : NSMakeRect(18.5,248.5,603,254);
        NSBezierPath *path = [NSBezierPath bezierPathWithRoundedRect:bounds xRadius:14 yRadius:14];
        [_card setFill];
        [path fill];
        [_border setStroke];
        [path stroke];
    }
}
@end

@interface EyeController : NSObject <NSApplicationDelegate, NSWindowDelegate> {
    NSWindow *window;
    EyeCanvas *canvas;
    NSDictionary *task;
    NSArray *themes;
    NSMutableArray *labels, *shades;
    NSImageView *portrait;
    NSPopUpButton *skins;
    NSButton *night, *master, *screenSwitch[ScreenSlots];
    NSColorWell *tint;
    NSSlider *levels[SliderCount];
    NSTextField *amount[SliderCount], *screenName[ScreenSlots], *status, *count, *hex;
    BOOL dark, enabled;
}
@end

@implementation EyeController
- (NSTextField *)label:(NSString *)text frame:(NSRect)frame size:(CGFloat)size bold:(BOOL)bold {
    NSTextField *field = [NSTextField labelWithString:text];
    [field setFrame:frame];
    [field setFont:[NSFont systemFontOfSize:size weight:bold ? 0.3 : 0]];
    [field setLineBreakMode:NSLineBreakByTruncatingTail];
    [labels addObject:field];
    [canvas addSubview:field];
    return field;
}

- (NSButton *)button:(NSString *)title frame:(NSRect)frame action:(SEL)action {
    NSButton *button = [NSButton buttonWithTitle:title target:self action:action];
    [button setFrame:frame];
    [canvas addSubview:button];
    return button;
}

- (void)slider:(int)i x:(CGFloat)x y:(CGFloat)y max:(double)maximum tip:(NSString *)tip {
    levels[i] = [NSSlider sliderWithValue:0 minValue:0 maxValue:maximum target:self action:@selector(refresh:)];
    [levels[i] setFrame:NSMakeRect(x,y,539-x,24)];
    [levels[i] setContinuous:YES];
    [levels[i] setToolTip:tip];
    [canvas addSubview:levels[i]];
    amount[i] = [self label:@"" frame:NSMakeRect(542,y+3,56,19) size:13 bold:YES];
    [amount[i] setAlignment:NSTextAlignmentRight];
}

- (void)buildControls {
    labels = [NSMutableArray new];
    canvas = [[EyeCanvas alloc] initWithFrame:NSMakeRect(0,0,640,562)];
    [window setContentView:canvas];
    portrait = [[NSImageView alloc] initWithFrame:NSMakeRect(20,10,56,56)];
    [canvas addSubview:portrait];
    NSString *title = task[@"Title"] ?: @"护眼模式";
    [[self label:title frame:NSMakeRect(89,13,274,28) size:21 bold:YES] setToolTip:title];
    status = [self label:@"" frame:NSMakeRect(90,44,290,21) size:12 bold:NO];
    skins = [[NSPopUpButton alloc] initWithFrame:NSMakeRect(380,24,150,30) pullsDown:NO];
    for (int i = 0; i < SkinCount; ++i) {
        NSDictionary *theme = themes[i];
        [skins addItemWithTitle:theme[@"Name"]];
    }
    [skins setToolTip:@"选择伊布主题"];
    [skins setTarget:self];
    [skins setAction:@selector(applyTheme:)];
    [canvas addSubview:skins];
    night = [self button:@"" frame:NSMakeRect(531,22,94,34) action:@selector(toggleNight:)];

    [self label:@"护眼色" frame:NSMakeRect(40,101,74,22) size:15 bold:YES];
    tint = [[NSColorWell alloc] initWithFrame:NSMakeRect(138,96,60,30)];
    [tint setTarget:self];
    [tint setAction:@selector(refresh:)];
    [tint setContinuous:YES];
    [tint setToolTip:@"选择护眼色"];
    [canvas addSubview:tint];
    hex = [self label:@"" frame:NSMakeRect(212,102,110,21) size:13 bold:NO];
    [self button:@"恢复默认" frame:NSMakeRect(500,94,106,34) action:@selector(reset:)];
    [self label:@"降低亮度" frame:NSMakeRect(40,148,92,21) size:14 bold:NO];
    [self slider:0 x:136 y:145 max:65 tip:@"降低亮度"];
    [self label:@"暖色强度" frame:NSMakeRect(40,190,92,21) size:14 bold:NO];
    [self slider:1 x:136 y:187 max:60 tip:@"暖色强度"];

    [self label:@"分屏调节" frame:NSMakeRect(40,266,100,22) size:15 bold:YES];
    count = [self label:@"" frame:NSMakeRect(153,267,445,21) size:12 bold:NO];
    [count setAlignment:NSTextAlignmentRight];
    for (int i = 0; i < ScreenSlots; ++i) {
        CGFloat y = 294 + i * 33;
        NSString *name = [NSString stringWithFormat:@"屏幕 %d",i+1];
        screenSwitch[i] = [NSButton checkboxWithTitle:name target:self action:@selector(refresh:)];
        [screenSwitch[i] setFrame:NSMakeRect(38,y,88,24)];
        [canvas addSubview:screenSwitch[i]];
        screenName[i] = [self label:@"" frame:NSMakeRect(131,y+4,144,20) size:12 bold:NO];
        [self slider:i+2 x:282 y:y max:150 tip:[NSString stringWithFormat:@"%@ 强度",name]];
    }
    [[self button:@"GitHub ↗" frame:NSMakeRect(12,516,112,35) action:@selector(openProject:)] setToolTip:Project];
    [self label:@"关闭窗口即退出并移除遮罩" frame:NSMakeRect(134,525,220,20) size:12 bold:NO];
    [self button:@"退出" frame:NSMakeRect(388,516,92,35) action:@selector(quit:)];
    master = [self button:@"" frame:NSMakeRect(478,516,149,35) action:@selector(toggleMaster:)];
    [master setToolTip:@"所有屏幕的护眼总开关"];
}

- (void)applyTheme:(id)sender {
    NSInteger skin = [skins indexOfSelectedItem];
    if (skin < 0 || skin >= SkinCount) return;
    NSDictionary *theme = themes[skin + (dark ? SkinCount : 0)];
    [window setAppearance:[NSAppearance appearanceNamed:dark ? NSAppearanceNameDarkAqua : NSAppearanceNameAqua]];
    [window setBackgroundColor:RGB([theme[@"Paper"] integerValue])];
    canvas.card = dark ? RGB([theme[@"Wash"] integerValue]) : RGB(0xffffff);
    canvas.border = RGB([theme[@"Border"] integerValue]);
    [canvas setNeedsDisplay:YES];
    NSColor *ink = RGB([theme[@"Ink"] integerValue]);
    NSColor *accent = RGB([theme[@"Accent"] integerValue]);
    for (NSUInteger i = 0; i < [labels count]; ++i) [labels[i] setTextColor:ink];
    for (int i = 0; i < SliderCount; ++i) [levels[i] setTrackFillColor:accent];
    [master setBezelColor:accent];
    [night setTitle:dark ? @"切到日间" : @"切到夜间"];
    NSString *path = Resource([NSString stringWithFormat:@"Skin%ld",skin],@"png");
    NSImage *image = path ? [[NSImage alloc] initWithContentsOfFile:path] : nil;
    [portrait setImage:image];
    if (image) [[NSApplication sharedApplication] setApplicationIconImage:image];
}

- (void)toggleNight:(id)sender {
    dark = !dark;
    [self applyTheme:sender];
}

- (void)loadValues:(NSArray *)values {
    enabled = [values[0] doubleValue] > 0.5;
    [levels[0] setDoubleValue:[values[1] doubleValue]];
    [levels[1] setDoubleValue:[values[2] doubleValue]];
    [tint setColor:RGB([values[3] integerValue])];
    for (int i = 0; i < ScreenSlots; ++i) {
        [screenSwitch[i] setState:[values[i+4] doubleValue] > 0.5 ? 1 : 0];
        [levels[i+2] setDoubleValue:[values[i+10] doubleValue]];
    }
    [self refresh:nil];
}

- (void)reset:(id)sender { [self loadValues:task[@"Defaults"]]; }

- (void)toggleMaster:(id)sender {
    enabled = !enabled;
    [self refresh:sender];
}

- (void)resizeShades:(NSUInteger)wanted {
    while ([shades count] > wanted) {
        EyeShade *old = [shades lastObject];
        [old orderOut:nil];
        [old close];
        [shades removeLastObject];
    }
    while ([shades count] < wanted) [shades addObject:[EyeShade new]];
}

- (void)refresh:(id)sender {
    NSArray *screens = [NSScreen screens];
    NSUInteger n = [screens count], active = 0;
    [self resizeShades:enabled ? n : 0];
    [master setTitle:enabled ? @"停止护眼" : @"开启护眼"];
    [count setStringValue:[NSString stringWithFormat:@"已连接 %lu 台显示器   ·   %@",
        n, n > ScreenSlots ? @"第 7 台起使用全局强度" : @"100% 为全局强度"]];
    double ratios[SliderCount];
    for (int i = 0; i < SliderCount; ++i) {
        int value = (int)([levels[i] doubleValue] + 0.5);
        ratios[i] = value / 100.0;
        [amount[i] setStringValue:[NSString stringWithFormat:@"%d%%",value]];
    }
    for (NSUInteger i = 0; i < ScreenSlots; ++i) {
        NSString *name = i < n ? [screens[i] localizedName] : @"未连接";
        [screenName[i] setStringValue:name];
        [screenName[i] setToolTip:name];
        [screenSwitch[i] setEnabled:i < n];
        [levels[i+2] setEnabled:i < n && [screenSwitch[i] state] == 1];
    }
    NSColor *color = [[tint color] colorUsingColorSpace:[NSColorSpace sRGBColorSpace]] ?: RGB(0xffb568);
    [hex setStringValue:[NSString stringWithFormat:@"#%02X%02X%02X",
        (unsigned)(Limit([color redComponent],1)*255+0.5),
        (unsigned)(Limit([color greenComponent],1)*255+0.5),
        (unsigned)(Limit([color blueComponent],1)*255+0.5)]];
    for (NSUInteger i = 0; i < [shades count]; ++i) {
        double factor = i >= ScreenSlots ? 1 : ([screenSwitch[i] state] == 1 ? ratios[i+2] : 0);
        EyeShade *shade = shades[i];
        if ([shade displayOn:screens[i] dim:ratios[0] warmth:ratios[1] factor:factor tint:color]) ++active;
    }
    [status setStringValue:!enabled ? @"已停止   ·   所有屏幕已恢复" :
        active ? [NSString stringWithFormat:@"护眼中   ·   %lu 台显示器正在调节",active] :
                 @"已开启   ·   请勾选屏幕并调整强度"];
}

- (void)applicationDidChangeScreenParameters:(NSNotification *)notification {
    if (master) [self refresh:nil];
}

- (void)openProject:(id)sender {
    if (![[NSWorkspace sharedWorkspace] openURL:[NSURL URLWithString:Project]])
        [status setStringValue:Project];
}

- (void)quit:(id)sender { [[NSApplication sharedApplication] terminate:sender]; }
- (void)windowWillClose:(NSNotification *)notification { [self quit:nil]; }
- (void)applicationWillTerminate:(NSNotification *)notification { [self resizeShades:0]; }

- (void)applicationDidFinishLaunching:(NSNotification *)notification {
    NSApplication *app = [NSApplication sharedApplication];
    NSMenu *bar = [NSMenu new];
    NSMenu *menu = [[NSMenu alloc] initWithTitle:@"EEVEE"];
    [[bar addItemWithTitle:@"EEVEE" action:(SEL)0 keyEquivalent:@""] setSubmenu:menu];
    [[menu addItemWithTitle:@"退出护眼模式" action:@selector(quit:) keyEquivalent:@"q"] setTarget:self];
    [app setMainMenu:bar];
    shades = [NSMutableArray new];
    window = [[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,640,562)
        styleMask:NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskMiniaturizable
        backing:NSBackingStoreBuffered defer:NO];
    [window setReleasedWhenClosed:NO];
    [window setDelegate:self];
    [window setTitle:@"EEVEE · 护眼模式"];
    [self buildControls];
    dark = [task[@"Dark"] boolValue];
    [skins selectItemAtIndex:(NSInteger)Limit([task[@"Skin"] integerValue],SkinCount-1)];
    [self applyTheme:nil];
    [window center];
    [window makeKeyAndOrderFront:nil];
    [app activateIgnoringOtherApps:YES];
    [self loadValues:task[@"Values"]];
}

- (BOOL)loadTask {
    NSString *path = Resource(@"Task",@"plist");
    if (!path) return NO;
    task = [NSDictionary dictionaryWithContentsOfFile:path];
    themes = task[@"Themes"];
    return [themes count] == SkinCount*2 && [task[@"Values"] count] == 16 && [task[@"Defaults"] count] == 16;
}
@end

int main(void) {
    @autoreleasepool {
        NSApplication *app = [NSApplication sharedApplication];
        __attribute__((objc_precise_lifetime)) EyeController *controller = [EyeController new];
        if (![controller loadTask]) return 1;
        [app setActivationPolicy:NSApplicationActivationPolicyRegular];
        [app setDelegate:controller];
        [app run];
    }
    return 0;
}
