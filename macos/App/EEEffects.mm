#import "EEEffects.h"
#import "EEEffectsCanvas.h"
#import "EEVault.h"
#import "EELogin.h"
#import "EEPixelFilter.h"
#import "EEAudio.h"
#include <cstdlib>

using namespace EEWeather;
namespace {
NSArray<NSString *> *names() { return @[@"飘雪",@"雨幕",@"星光",@"彩纸",@"樱花",@"流萤"]; }
NSArray<NSString *> *colors() { return @[@"自然配色",@"月白",@"冰蓝",@"松绿",@"金黄",@"樱粉",@"紫罗兰",@"珊瑚红",@"自定义…"]; }
constexpr int shades[] = {-1,0xffffff,0x85cfff,0x70edb4,0xffca56,0xffa9cb,0xbd95fb,0xff6565};
NSString *hex(int color) { return color < 0 ? @"" : [NSString stringWithFormat:@"#%06X",color]; }
int rgb(NSString *s) {
    if ([s rangeOfString:@"\\A#?[0-9a-fA-F]{6}\\z" options:NSRegularExpressionSearch].location == NSNotFound) return -1;
    return int(strtol([s hasPrefix:@"#"] ? s.UTF8String+1 : s.UTF8String,nullptr,16));
}
double parameter(NSString *request, NSString *keyword, double fallback, double a, double b) {
    NSString *pattern = [NSString stringWithFormat:@"(?:%@)\\s*[:：=]?\\s*([-+]?(?:[0-9]+\\.?[0-9]*|\\.[0-9]+))",keyword];
    NSRegularExpression *regex = [NSRegularExpression regularExpressionWithPattern:pattern options:0 error:nullptr];
    NSTextCheckingResult *match = [regex firstMatchInString:request options:0 range:NSMakeRange(0,request.length)];
    if (!match) return fallback;
    double n = [[request substringWithRange:[match rangeAtIndex:1]] doubleValue];
    return std::round(std::clamp(n,a,b)*10)/10;
}
Settings requestSettings(NSString *request) {
    Settings s;
    if (!request.length) return s;
    NSString *r = (request.length > 512 ? [request substringToIndex:512] : request).lowercaseString;
    auto has = [r](NSString *pattern) {
        return [r rangeOfString:pattern options:NSRegularExpressionSearch].location != NSNotFound;
    };
    if (has(@"萤火|流萤|firefl(?:y|ies)")) s.kind = Fireflies;
    else if (has(@"樱花|花瓣|落花|sakura|petals?|blossom")) s.kind = Sakura;
    else if (has(@"彩纸|彩虹粒子|纸屑|礼花|confetti")) s.kind = Confetti;
    else if (has(@"星光|星空|星星|繁星|stars?")) s.kind = Stars;
    else if (has(@"雨|rain")) s.kind = Rain;
    if (has(@"慢|缓缓|slow")) s.speed = .6;
    else if (has(@"快|加速|fast")) s.speed = 1.8;
    if (has(@"小雨|小雪|稀疏|少一点|毛毛雨")) s.density = .5;
    else if (has(@"大雨|大雪|密集|多一点|暴雪|暴雨|茂密")) s.density = 2;
    if (has(@"向左|往左|左飘|左吹|left")) s.wind = -1.5;
    else if (has(@"向右|往右|右飘|右吹|right")) s.wind = 1.5;
    s.speed = parameter(r,@"速度|speed",s.speed,.2,4);
    s.density = parameter(r,@"密度|density",s.density,.1,3);
    s.wind = parameter(r,@"风力|wind",s.wind,-3,3);
    s.pile = s.kind == Snow && has(@"堆积|积雪|堆雪|pile=on") && !has(@"(?:不要|不|关闭|取消)(?:底部)?(?:堆积|积雪)|pile=off");
    NSArray<NSString *> *tints = @[@"白色|white",@"蓝色|冰蓝|blue",@"绿色|绿光|green",@"金色|黄色|gold|yellow",
        @"粉色|粉红|pink",@"紫色|紫光|purple",@"红色|red"];
    for (NSUInteger i=0;i<tints.count;++i) if (has(tints[i])) { s.color = shades[i+1]; break; }
    NSRange code = [r rangeOfString:@"#[a-f0-9]{6}(?![a-f0-9])" options:NSRegularExpressionSearch];
    if (code.location != NSNotFound) s.color = rgb([r substringWithRange:code]);
    return s;
}

NSDictionary *encode(Settings s) {
    return @{@"kind":@(s.kind),@"speed":@(s.speed),@"density":@(s.density),@"wind":@(s.wind),
        @"color":@(s.color),@"pile":@(s.pile)};
}
bool decode(NSDictionary *item, Settings &s) {
    if (![item isKindOfClass:NSDictionary.class]) return false;
    for (NSString *key in @[@"kind",@"speed",@"density",@"wind",@"color",@"pile"])
        if (![item[key] isKindOfClass:NSNumber.class]) return false;
    Settings v;
    v.kind = [item[@"kind"] intValue];
    v.speed = [item[@"speed"] doubleValue];
    v.density = [item[@"density"] doubleValue];
    v.wind = [item[@"wind"] doubleValue];
    v.color = [item[@"color"] intValue];
    v.pile = [item[@"pile"] boolValue];
    if (!v.valid() || ![encode(v) isEqual:item]) return false;
    s = v;
    return true;
}
NSArray *stored() {
    NSDictionary *state = EEVaultRead(@"effects");
    if (!state) return nil;
    if (!state.count) return @[];
    NSArray *entries = state[@"presets"];
    if (![entries isKindOfClass:NSArray.class] || entries.count>24) return nil;
    Settings s;
    for (NSDictionary *item in entries) if (!decode(item,s)) return nil;
    return entries;
}
BOOL save(NSArray *presets) {
    return presets.count <= 24 && EEVaultWrite(@"effects",@{@"presets":presets});
}
}

// One non-activating, transparent panel per display, regardless of the
// number of effects. Never read screen pixels, window titles or pointer data.
@interface EEEffectsOverlay : NSPanel
- (instancetype)initOnScreen:(NSScreen *)screen;
- (void)showScenes:(const Scenes *)scenes screens:(int)screens elapsed:(double)dt;
@end

@implementation EEEffectsOverlay {
    NSMutableDictionary<NSNumber *,EEEffectsCanvas *> *_fields;
}
- (instancetype)initOnScreen:(NSScreen *)screen {
    if (!(self = [super initWithContentRect:screen.frame
        styleMask:NSWindowStyleMaskBorderless|NSWindowStyleMaskNonactivatingPanel
        backing:NSBackingStoreBuffered defer:NO])) return nil;
    self.opaque = NO;
    self.backgroundColor = NSColor.clearColor;
    self.hasShadow = NO;
    self.ignoresMouseEvents = YES;
    self.releasedWhenClosed = NO;
    self.hidesOnDeactivate = NO;
    self.restorable = NO;
    self.level = NSFloatingWindowLevel;
    self.animationBehavior = NSWindowAnimationBehaviorNone;
    self.sharingType = NSWindowSharingNone;
    self.collectionBehavior = NSWindowCollectionBehaviorCanJoinAllSpaces | NSWindowCollectionBehaviorStationary |
        NSWindowCollectionBehaviorFullScreenAuxiliary | NSWindowCollectionBehaviorIgnoresCycle;
    self.contentView.wantsLayer = YES;
    self.contentView.layer.backgroundColor = NSColor.clearColor.CGColor;
    [self setFrame:screen.frame display:NO];
    _fields = [NSMutableDictionary dictionary];
    return self;
}
- (BOOL)canBecomeKeyWindow { return NO; }
- (BOOL)canBecomeMainWindow { return NO; }
- (void)showScenes:(const Scenes *)scenes screens:(int)screens elapsed:(double)dt {
    if (dt == 0) {
        for (NSNumber *key in _fields.allKeys) {
            bool found = false;
            for (const Scene &v : scenes->list) if (v.id == key.intValue) found = true;
            if (found) continue;
            [_fields[key].layer removeFromSuperlayer];
            [_fields removeObjectForKey:key];
        }
    }
    CGSize size = self.contentView.bounds.size;
    for (const Scene &v : scenes->list) {
        EEEffectsCanvas *canvas = _fields[@(v.id)];
        if (!canvas) {
            canvas = [[EEEffectsCanvas alloc] initWithSeed:arc4random()];
            [self.contentView.layer addSublayer:canvas.layer];
            _fields[@(v.id)] = canvas;
        } else if (v.paused && dt > 0) continue;
        int count = Field::count(v.settings,size.width*size.height,screens,int(scenes->list.size()),false);
        canvas.intensity = v.intensity;
        [canvas advance:v.rendered() size:size count:count seconds:(v.paused ? 0 : dt)];
    }
}
@end

namespace {
NSTextField *text(NSView *base, NSRect frame, NSString *value, BOOL bold = NO) {
    NSTextField *label = [NSTextField labelWithString:value];
    label.frame = frame;
    label.font = [NSFont systemFontOfSize:bold ? 14 : 12 weight:bold ? NSFontWeightSemibold : NSFontWeightRegular];
    label.textColor = bold ? NSColor.labelColor : NSColor.secondaryLabelColor;
    label.lineBreakMode = NSLineBreakByTruncatingTail;
    [base addSubview:label];
    return label;
}
NSButton *button(NSView *base, NSString *title, id target, SEL action, NSRect frame) {
    NSButton *b = [NSButton buttonWithTitle:title target:target action:action];
    b.frame = frame;
    [base addSubview:b];
    return b;
}
NSPopUpButton *menu(NSView *base, NSArray<NSString *> *items, id target, SEL action, NSRect frame) {
    NSPopUpButton *b = [[NSPopUpButton alloc] initWithFrame:frame pullsDown:NO];
    [b addItemsWithTitles:items];
    b.target = target;
    b.action = action;
    [base addSubview:b];
    return b;
}
}

@interface EEEffectsManager : NSWindowController <NSWindowDelegate,NSTextFieldDelegate>
- (void)openRequest:(NSString *)request;
- (BOOL)startFavorite:(Settings)s;
- (NSUInteger)count;
- (void)shutdown;
@end

@implementation EEEffectsManager {
    Scenes _scenes;
    Settings _draft;
    int _selected;
    BOOL _open, _asleep, _locked;
    NSTimer *_clock;
    CFTimeInterval _last;
    NSMutableArray<EEEffectsOverlay *> *_displays;
    EEEffectsCanvas *_preview;
    NSPopUpButton *_kind, *_color, *_presets;
    NSTextField *_code, *_status, *_header, *_empty, *_description;
    NSSlider *_sliders[3];
    NSTextField *_values[3];
    NSButton *_pile, *_start, *_pause, *_stop, *_stopAll, *_save, *_delete, *_login;
    NSButton *_rows[maxScenes];
    NSButton *_pixel, *_audio;
    NSArray<NSDictionary *> *_saved;
}
- (instancetype)init {
    NSWindow *w = [[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,740,554)
        styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskMiniaturizable
        backing:NSBackingStoreBuffered defer:NO];
    if (!(self = [super initWithWindow:w])) return nil;
    w.title = @"EEVEE  ·  桌面特效";
    w.restorable = NO;
    w.releasedWhenClosed = NO;
    w.delegate = self;
    NSView *v = w.contentView;
    _displays = [NSMutableArray array];
    _preview = [[EEEffectsCanvas alloc] initWithSeed:42];
    NSView *box = [[NSView alloc] initWithFrame:NSMakeRect(18,289,440,245)];
    [v addSubview:box];
    box.wantsLayer = YES;
    CALayer *background = EEEffectsPreviewLayer();
    [box.layer addSublayer:background];
    [background addSublayer:_preview.layer];
    _header = text(v,NSMakeRect(482,508,128,24),@"桌面效果",YES);
    button(v,@"＋ 新建预览",self,@selector(newDraft:),NSMakeRect(612,505,114,33));
    _empty = text(v,NSMakeRect(483,408,238,42),@"暂无运行中的效果\n左侧预览只在此窗口中显示。");
    _empty.maximumNumberOfLines = 2;
    _empty.lineBreakMode = NSLineBreakByWordWrapping;
    for (int i=0;i<maxScenes;++i) {
        NSButton *row = button(v,@"",self,@selector(select:),NSMakeRect(478,471-31*i,248,30));
        row.bezelStyle = NSBezelStyleRecessed;
        [row setButtonType:NSButtonTypePushOnPushOff];
        row.alignment = NSTextAlignmentLeft;
        _rows[i] = row;
    }
    _pause = button(v,@"暂停",self,@selector(pause:),NSMakeRect(477,277,76,32));
    _stop = button(v,@"停止",self,@selector(stop:),NSMakeRect(554,277,72,32));
    _stopAll = button(v,@"全部停止",self,@selector(stopAll:),NSMakeRect(627,277,99,32));

    _kind = menu(v,names(),self,@selector(kind:),NSMakeRect(15,243,133,30));
    _color = menu(v,colors(),self,@selector(color:),NSMakeRect(152,243,145,30));
    _code = [NSTextField textFieldWithString:@""];
    _code.frame = NSMakeRect(307,246,151,24);
    _code.placeholderString = @"自定义 #RRGGBB";
    _code.target = self;
    _code.action = @selector(applyColor:);
    _code.delegate = self;
    [v addSubview:_code];
    for (int i=0;i<3;++i) {
        NSString *title = @[@"密度",@"速度",@"风力"][i];
        text(v,NSMakeRect(20,202-36*i,44,22),title);
        NSSlider *slider = [NSSlider sliderWithValue:i==2 ? 0 : 1 minValue:i==0 ? .1 : (i==1 ? .2 : -3)
            maxValue:i==1 ? 4 : 3 target:self action:@selector(adjust:)];
        slider.frame = NSMakeRect(68,201-36*i,307,25);
        slider.continuous = YES;
        [slider setAccessibilityLabel:title];
        [v addSubview:slider];
        _sliders[i] = slider;
        _values[i] = text(v,NSMakeRect(377,202-36*i,80,21),@"");
        _values[i].alignment = NSTextAlignmentRight;
        _values[i].font = [NSFont monospacedDigitSystemFontOfSize:12 weight:NSFontWeightMedium];
    }
    _pile = [NSButton checkboxWithTitle:@"在屏幕底部堆积雪花" target:self action:@selector(adjust:)];
    _pile.frame = NSMakeRect(19,86,165,26);
    [v addSubview:_pile];
    _audio = button(v,@"本地音乐…",self,@selector(audio:),NSMakeRect(180,82,100,32));
    _pixel = button(v,@"像素滤镜…",self,@selector(pixel:),NSMakeRect(280,82,100,32));
    button(v,@"重置",self,@selector(reset:),NSMakeRect(380,82,82,32));
    text(v,NSMakeRect(482,227,228,22),@"本机收藏",YES);
    _presets = menu(v,@[],self,@selector(load:),NSMakeRect(478,188,248,30));
    _save = button(v,@"收藏参数",self,@selector(save:),NSMakeRect(477,149,124,32));
    _delete = button(v,@"取消收藏",self,@selector(remove:),NSMakeRect(603,149,123,32));
    _login = [NSButton checkboxWithTitle:@"登录自启这组收藏" target:self action:@selector(login:)];
    _login.frame = NSMakeRect(483,113,237,26);
    [v addSubview:_login];
    _description = text(v,NSMakeRect(483,83,237,21),@"");
    NSBox *line = [[NSBox alloc] initWithFrame:NSMakeRect(18,64,704,1)];
    line.boxType = NSBoxSeparator;
    [v addSubview:line];
    button(v,@"如何使用",self,@selector(help:),NSMakeRect(12,16,103,33));
    _status = text(v,NSMakeRect(127,21,409,22),@"");
    _start = button(v,@"启动到桌面",self,@selector(start:),NSMakeRect(548,14,179,36));
    _start.bezelColor = NSColor.controlAccentColor;
    [w center];
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    [center addObserver:self selector:@selector(mediaChanged:) name:@"EEPixelStateChanged" object:nil];
    [center addObserver:self selector:@selector(mediaChanged:) name:@"EEAudioStateChanged" object:nil];
    [center addObserver:self selector:@selector(screens:) name:NSApplicationDidChangeScreenParametersNotification object:nil];
    NSNotificationCenter *workspace = NSWorkspace.sharedWorkspace.notificationCenter;
    for (NSNotificationName n in @[NSWorkspaceScreensDidSleepNotification,NSWorkspaceScreensDidWakeNotification,
                                  NSWorkspaceSessionDidResignActiveNotification,NSWorkspaceSessionDidBecomeActiveNotification])
        [workspace addObserver:self selector:@selector(power:) name:n object:nil];
    return self;
}
- (NSUInteger)count { return _scenes.list.size(); }
- (Settings)settings {
    Scene *scene = _scenes.find(_selected);
    return scene ? scene->settings : _draft;
}
- (void)change:(Settings)s {
    if (!s.valid()) return;
    Scene *scene = _scenes.find(_selected);
    if (scene) scene->settings = s; else _draft = s;
    [self refresh];
}
- (void)notice:(NSString *)message {
    _status.stringValue = message;
    _status.toolTip = message;
}
- (void)openRequest:(NSString *)request {
    BOOL filter = [request containsString:@"像素滤镜"];
    BOOL audio = [request isEqual:@"播放本地音乐"] || [request isEqual:@"音乐联动"];
    if (request.length && !filter && !audio) {
        _selected = 0;
        _draft = requestSettings(request);
    }
    _saved = stored();
    _open = YES;
    [NSApp activateIgnoringOtherApps:YES];
    [self showWindow:nil];
    [self.window makeKeyAndOrderFront:nil];
    [self refreshPresets];
    [self refresh];
    if (filter) [self notice:EEPixelActive() ? @"像素滤镜已开启，可在左侧关闭。" : @"请点「像素滤镜」查看权限说明并确认。"];
    else if (audio) [self audio:nil];
    else if (request.length) [self notice:@"仅预选了本地效果，请核对参数后点击「启动到桌面」。"];
}
- (void)audio:(id)sender {
    Scene *active = _scenes.find(_selected);
    NSString *name = active ? [NSString stringWithFormat:@"#%d %@",active->id,names()[active->settings.kind]] : @"";
    EEOpenAudio(active ? active->id : 0,name);
    if (active && active->paused) EEPauseAudio(active->id,YES);
}
- (void)pixel:(id)sender { EETogglePixelFilter(); }
- (void)mediaChanged:(NSNotification *)notification {
    if (_open) [self refresh];
    NSString *message = notification.userInfo[@"message"];
    if (message.length) [self notice:message];
}
- (BOOL)canPreview {
    return _open && (self.window.occlusionState & NSWindowOcclusionStateVisible);
}
- (void)windowWillClose:(NSNotification *)notification {
    _open = NO;
    [self updateClock];
}
- (void)windowDidChangeOcclusionState:(NSNotification *)notification { [self updateClock]; }
- (void)power:(NSNotification *)note {
    if ([note.name isEqual:NSWorkspaceScreensDidSleepNotification]) _asleep = YES;
    if ([note.name isEqual:NSWorkspaceScreensDidWakeNotification]) _asleep = NO;
    if ([note.name isEqual:NSWorkspaceSessionDidResignActiveNotification]) _locked = YES;
    if ([note.name isEqual:NSWorkspaceSessionDidBecomeActiveNotification]) _locked = NO;
    [self screens:nil];
}
- (void)removeDisplays {
    for (EEEffectsOverlay *window in _displays) [window close];
    [_displays removeAllObjects];
}
- (void)screens:(NSNotification *)note {
    [self removeDisplays];
    if (!_scenes.list.empty() && !_locked && !_asleep && !EEVaultOffline()) {
        for (NSScreen *screen in NSScreen.screens) {
            EEEffectsOverlay *display = [[EEEffectsOverlay alloc] initOnScreen:screen];
            [_displays addObject:display];
            [display orderFrontRegardless];
        }
        [self frame:0];
    }
    [self updateClock];
}
- (void)updateClock {
    Scene *scene = _scenes.find(_selected);
    BOOL playing = !_locked && !_asleep && ((_scenes.running() && _displays.count) ||
        ([self canPreview] && (!scene || !scene->paused)));
    if (!playing) {
        [_clock invalidate];
        _clock = nil;
    } else if (!_clock) {
        _last = CACurrentMediaTime();
        _clock = [NSTimer timerWithTimeInterval:1./24 target:self selector:@selector(tick:) userInfo:nil repeats:YES];
        _clock.tolerance = .004;
        [NSRunLoop.mainRunLoop addTimer:_clock forMode:NSRunLoopCommonModes];
    }
}
- (void)tick:(NSTimer *)sender {
    CFTimeInterval now = CACurrentMediaTime();
    [self frame:now-_last];
    _last = now;
}
- (void)frame:(double)dt {
    if (_locked || _asleep) return;
    for (Scene &v : _scenes.list)
        if (!v.paused) v.intensity = EEAudioIntensity(v.id);
    for (EEEffectsOverlay *display in _displays)
        [display showScenes:&_scenes screens:int(_displays.count) elapsed:dt];
    Scene *scene = _scenes.find(_selected);
    if (!dt || ([self canPreview] && (!scene || !scene->paused))) {
        Settings s = scene ? scene->rendered() : _draft;
        _preview.intensity = scene ? scene->intensity : 0;
        [_preview advance:s size:CGSizeMake(440,245) count:Field::count(s,0,1,1,true) seconds:dt];
    }
}
- (void)refreshPresets {
    [_presets removeAllItems];
    [_presets addItemWithTitle:_saved ? (_saved.count ? @"载入收藏到新预览…" : @"暂无收藏") : @"本机收藏读取失败"];
    _presets.enabled = _saved.count > 0;
    int index = 0;
    for (NSDictionary *item in _saved) {
        Settings s;
        if (!decode(item,s)) continue;
        NSString *title = [NSString stringWithFormat:@"%d   %@   %.1f / %.1f / %+.1f  %@",++index,names()[s.kind],
            s.density,s.speed,s.wind,s.color < 0 ? @"原色" : hex(s.color)];
        [_presets addItemWithTitle:title];
    }
}
- (void)refresh {
    Settings s = [self settings];
    Scene *selected = _scenes.find(_selected);
    _header.stringValue = [NSString stringWithFormat:@"桌面效果   %lu / 6",(unsigned long)self.count];
    _empty.hidden = self.count != 0;
    for (int i=0;i<maxScenes;++i) {
        NSButton *row = _rows[i];
        row.hidden = i >= int(self.count);
        if (row.hidden) continue;
        const Scene &active = _scenes.list[i];
        row.tag = active.id;
        row.title = [NSString stringWithFormat:@"  #%d     %@     ·     %@%@",active.id,names()[active.settings.kind],
            active.paused ? @"已暂停" : @"运行中", EEAudioLinked(active.id) ? @"  ♪" : @""];
        row.state = active.id == _selected ? NSControlStateValueOn : NSControlStateValueOff;
    }
    _start.enabled = self.count < maxScenes;
    _start.title = selected ? @"另启动一份" : @"启动到桌面";
    _pause.enabled = _stop.enabled = selected != nullptr;
    _pause.title = selected && selected->paused ? @"继续" : @"暂停";
    _pixel.title = EEPixelActive() ? @"关闭滤镜" : @"像素滤镜…";
    _pixel.toolTip = @"在内存中处理桌面画面。按 ⌃⌥Esc 关闭滤镜。";
    _audio.title = selected ? @"音乐联动…" : @"本地音乐…";
    _audio.toolTip = selected ? @"选择本地音乐或系统播放声音，按响度改变当前效果" : @"播放本地音乐。启动一项桌面效果后，可为它设置音乐联动。";
    _stopAll.enabled = self.count > 0 || EEPixelActive();
    [_kind selectItemAtIndex:s.kind];
    NSInteger shade = colors().count-1;
    for (int i=0; i<8; ++i) if (shades[i] == s.color) shade = i;
    [_color selectItemAtIndex:shade];
    _code.stringValue = hex(s.color);
    _sliders[0].doubleValue = s.density;
    _sliders[1].doubleValue = s.speed;
    _sliders[2].doubleValue = s.wind;
    _values[0].stringValue = [NSString stringWithFormat:@"%.1f ×",s.density];
    _values[1].stringValue = [NSString stringWithFormat:@"%.1f ×",s.speed];
    _values[2].stringValue = s.wind == 0 ? @"无风" :
        [NSString stringWithFormat:@"%@ %.1f",s.wind < 0 ? @"向左" : @"向右",std::abs(s.wind)];
    _pile.enabled = s.kind == Snow;
    _pile.state = s.pile ? NSControlStateValueOn : NSControlStateValueOff;
    BOOL exists = [_saved containsObject:encode(s)];
    _save.enabled = _saved && !exists && _saved.count < 24;
    _delete.enabled = exists;
    _login.enabled = exists;
    _login.state = exists && EEEffectLoginOn(encode(s)) ? NSControlStateValueOn : NSControlStateValueOff;
    _description.stringValue = exists ? @"改动参数后需另存并重新授权自启。" : @"收藏后可选登录自启，默认关闭。";
    if (!_start.enabled) [self notice:@"已有 6 个效果，停止其中一个即可继续添加。"];
    else if (selected) [self notice:[NSString stringWithFormat:@"正在调节 #%d。关闭窗口后，桌面效果会保留。",_selected]];
    else [self notice:@"左侧是预览。启动后显示在所有屏幕上，鼠标可以穿透。"];
    [self frame:0];
    [self updateClock];
}
- (void)kind:(id)sender {
    Settings s = [self settings];
    s.kind = int(_kind.indexOfSelectedItem);
    if (s.kind != Snow) s.pile = false;
    [self change:s];
}
- (void)color:(id)sender {
    NSInteger index = _color.indexOfSelectedItem;
    if (index < 0) return;
    if (index >= 8) {
        [self.window makeFirstResponder:_code];
        [_code selectText:nil];
        [self notice:@"请输入六位颜色值，例如 #FFB5D4，按回车应用。"];
        return;
    }
    Settings s = [self settings];
    s.color = shades[index];
    [self change:s];
}
- (void)controlTextDidEndEditing:(NSNotification *)note {
    if (note.object == _code) [self applyColor:nil];
}
- (void)applyColor:(id)sender {
    Settings s = [self settings];
    int value = rgb(_code.stringValue);
    if (_code.stringValue.length && value < 0) {
        [self refresh];
        [self notice:@"颜色格式无效，已保留原色。请使用 #RRGGBB 格式。"];
        return;
    }
    s.color = value;
    [self change:s];
}
- (void)adjust:(id)sender {
    Settings s = [self settings];
    s.density = std::round(_sliders[0].doubleValue*10)/10;
    s.speed = std::round(_sliders[1].doubleValue*10)/10;
    s.wind = std::round(_sliders[2].doubleValue*10)/10;
    s.pile = s.kind == Snow && _pile.state == NSControlStateValueOn;
    [self change:s];
}
- (void)reset:(id)sender {
    Settings s;
    s.kind = [self settings].kind;
    [self change:s];
}
- (void)select:(NSButton *)sender {
    _selected = int(sender.tag);
    [self refresh];
}
- (void)newDraft:(id)sender {
    _selected = 0;
    _draft = Settings();
    [self refresh];
}
- (void)start:(id)sender {
    int key = _scenes.start([self settings]);
    if (!key) return;
    _selected = key;
    if (!_displays.count) [self screens:nil];
    [self refresh];
}
- (BOOL)startFavorite:(Settings)s {
    if (!_scenes.start(s)) return NO;
    if (!_displays.count) [self screens:nil];
    [self refresh];
    return YES;
}
- (void)pause:(id)sender {
    Scene *active = _scenes.find(_selected);
    if (active) {
        active->paused = !active->paused;
        EEPauseAudio(active->id,active->paused);
    }
    [self refresh];
}
- (void)stop:(id)sender {
    _draft = [self settings];
    EEUnlinkAudio(_selected);
    _scenes.stop(_selected);
    _selected = 0;
    if (!self.count) [self removeDisplays];
    [self refresh];
}
- (void)stopAll:(id)sender {
    _draft = [self settings];
    EEStopPixelFilter();
    for (const Scene &v : _scenes.list) EEUnlinkAudio(v.id);
    _scenes.list.clear();
    _selected = 0;
    [self removeDisplays];
    [self refresh];
}
- (void)load:(id)sender {
    NSInteger row = _presets.indexOfSelectedItem-1;
    if (row < 0 || row >= (NSInteger)_saved.count || !decode(_saved[row],_draft)) return;
    _selected = 0;
    [_presets selectItemAtIndex:0];
    [self refresh];
}
- (void)store:(BOOL)adding {
    if (!_saved) return;
    NSMutableArray *items = [_saved mutableCopy];
    NSDictionary *current = encode([self settings]);
    if (!adding && EEEffectLoginOn(current)) {
        NSString *error = EESetEffectLogin(current,NO);
        if (error) { [self notice:error]; return; }
        [self refresh];
    }
    [items removeObject:current];
    if (adding) [items insertObject:current atIndex:0];
    if (!save(items)) { [self notice:@"无法保存收藏。请检查本机钥匙串或磁盘。"]; return; }
    _saved = items;
    [self refreshPresets];
    [self refresh];
    [self notice:adding ? @"参数已收藏到本机，重新登录时不会自动启动。" : @"已取消这一组参数的收藏。"];
}
- (void)login:(id)sender {
    NSDictionary *current = encode([self settings]);
    BOOL enable = _login.state == NSControlStateValueOn;
    [self refresh];
    if (![_saved containsObject:current] || enable == EEEffectLoginOn(current)) return;
    if (enable) {
        Settings s = [self settings];
        NSAlert *a = [NSAlert new];
        a.messageText = @"允许这组收藏在登录后自动启动？";
        a.informativeText = [NSString stringWithFormat:@"将 EEVEE 注册为当前用户的登录项。每次登录这台 Mac 后，"
            "以下效果会自动显示在所有屏幕上，无需再次确认。可随时在收藏中关闭。\n\n"
            "效果　%@\n密度　%.1f ×\n速度　%.1f ×\n风力　%+.1f（负数向左）\n颜色　%@\n底部堆积　%@",
            names()[s.kind],s.density,s.speed,s.wind,s.color < 0 ? @"自然配色" : hex(s.color),s.pile ? @"开启" : @"关闭"];
        [a addButtonWithTitle:@"取消"];
        [a addButtonWithTitle:@"确认开启"];
        if ([a runModal] != NSAlertSecondButtonReturn) return;
    }
    NSString *error = EESetEffectLogin(current,enable);
    [self refresh];
    if (error) { [self notice:error]; return; }
    if (enable && !EELoginEnabled()) {
        NSAlert *a = [NSAlert new];
        a.messageText = @"请在系统设置中允许 EEVEE 登录自启";
        a.informativeText = @"这组收藏已授权。系统允许 EEVEE 作为登录项后，才能在登录时自动启动。";
        [a addButtonWithTitle:@"稍后"];
        [a addButtonWithTitle:@"打开系统设置"];
        if ([a runModal] == NSAlertSecondButtonReturn) EELoginSettings();
    } else [self notice:enable ? @"已开启这组收藏的登录自启。" : @"已关闭这组收藏的登录自启。"];
}
- (void)save:(id)sender { [self store:YES]; }
- (void)remove:(id)sender { [self store:NO]; }
- (void)help:(id)sender {
    NSAlert *a = [NSAlert new];
    a.messageText = @"让桌面动起来";
    a.informativeText = @"选择左侧效果，调好密度、速度、风力和颜色，点击「启动到桌面」。预览中的山景只在此窗口显示。\n\n"
        "在右侧选择一项实时调节、暂停或停止。最多同时显示 6 项。选择「新建预览」可以先试其他效果。\n\n"
        "选中已启动的效果后点「音乐联动」，可按本地歌曲或系统播放声音的响度改变速度、亮度和大小。未选效果时可单独播放本地音乐。\n\n"
        "「像素滤镜」需要屏幕录制权限。按 ⌃⌥Esc 退出滤镜。录屏时可能显示原画面，不能用于遮挡隐私。\n\n"
        "试试「粉色樱花向左飘」「大雪慢一点，底部堆积」「蓝色星光 密度 1.5」。请求只预选参数，不会启动或修改当前效果。\n\n"
        "关闭此窗口后效果会继续。再次打开可点「全部停止」，退出输入法也会停止。收藏只保存本机参数，"
        "可单独授权最多 6 组收藏在登录时启动。载入原收藏并取消勾选即可撤销授权。";
    [a runModal];
}
- (void)shutdown {
    _open = NO;
    [_clock invalidate];
    _clock = nil;
    [NSNotificationCenter.defaultCenter removeObserver:self];
    [NSWorkspace.sharedWorkspace.notificationCenter removeObserver:self];
    _scenes.list.clear();
    [self removeDisplays];
    [self close];
}
@end

static EEEffectsManager *manager;
void EEOpenEffects(NSString *request) {
    if (!manager) manager = [EEEffectsManager new];
    [manager openRequest:request];
}
NSUInteger EEActiveEffects(void) { return manager.count + (EEPixelActive() ? 1u : 0u); }
void EEStopEffects(void) {
    [manager shutdown];
    manager = nil;
    EEStopPixelFilter();
    EEStopAudio();
}
BOOL EEStartFavoriteEffect(NSDictionary *preset) {
    if (!NSThread.isMainThread || EEVaultOffline() || !EELoginEnabled()) return NO;
    Settings s;
    if (!decode(preset,s) || ![stored() containsObject:encode(s)] || !EEEffectLoginOn(encode(s))) return NO;
    if (!manager) manager = [EEEffectsManager new];
    return [manager startFavorite:s];
}

static bool motionChecks() {
    Scene linked{1,Settings()};
    linked.intensity = 1;
    if (linked.rendered().speed <= linked.settings.speed || linked.settings.speed != 1.) return false;
    linked.settings.speed = 4;
    if (!linked.rendered().valid()) return false;
    Scenes scenes;
    for (int k=0; k<Kinds; ++k) {
        Settings s;
        s.kind = k;
        s.pile = k == Snow;
        s.density = 3;
        s.wind = k%2 ? 3 : -3;
        s.speed = 4;
        int key = scenes.start(s);
        if (!key || !scenes.find(key) || !scenes.running()) return false;
        scenes.find(key)->paused = true;
        if (scenes.running()) return false;
        Field f(42+k);
        int n = Field::count(s,8e6,2,6,false);
        if (n*2*6 > 960 || n <= 0) return false;
        for (int j=0;j<240;++j) {
            f.step(s,640,320,n,1./24);
            for (const Particle &p : f.particles) {
                if (!(p.x >= -16 && p.x <= 656 && p.y >= -80 && p.y <= 350 &&
                      p.width > 0 && p.height > 0 && p.alpha >= 0 && p.alpha <= 1 &&
                      p.tint < 8 && std::isfinite(p.angle))) return false;
            }
        }
        if (s.pile && (f.bank.empty() || *std::max_element(f.bank.begin(),f.bank.end()) <= 0)) return false;
        s.pile = false;
        f.step(s,640,320,2,0);
        if (!f.bank.empty() || f.particles.size() != 2) return false;
    }
    if (scenes.start(Settings()) || scenes.running()) return false;
    scenes.find(3)->paused = false;
    if (!scenes.running()) return false;
    scenes.stop(3);
    return !scenes.find(3) && !scenes.running() && scenes.start(Settings()) == 7;
}

BOOL EETestEffects(void) {
    if (!NSThread.isMainThread || !EEVaultOffline() || EEActiveEffects() || !motionChecks() ||
        !EETestEffectPixels()) return NO;
    NSArray<NSString *> *samples = @[@"大雪，底部堆积",@"雨幕向右",@"蓝色星光",@"彩纸",@"樱花雨",@"萤火虫"];
    for (int k=0; k<Kinds; ++k) if (requestSettings(samples[k]).kind != k) return NO;
    Settings s = requestSettings(@"飘雪 底部堆积 风力 -2.2 密度 1.7 速度 1.4 #32A4ED");
    if (!s.pile || s.wind != -2.2 || s.density != 1.7 || s.speed != 1.4 || s.color != 0x32a4ed) return NO;
    Settings capped = requestSettings(@"雨幕 speed=10 density=0 wind=-6");
    if (capped.speed != 4 || capped.density != .1 || capped.wind != -3) return NO;
    NSDictionary *item = encode(s);
    Settings test;
    NSMutableDictionary *bad = item.mutableCopy;
    bad[@"speed"] = @42;
    if (!decode(item,test) || decode(bad,test) || decode(@{},test)) return NO;
    NSDictionary *before = EEVaultRead(@"effects");
    if (!before || before.count) return NO;
    BOOL ok = save(@[item]) && [stored() isEqual:@[item]] && !EEStartFavoriteEffect(item) &&
        EEActiveEffects() == 0 && EEVaultWrite(@"effects",@{@"presets":@[bad]}) && !stored();
    return EEVaultWrite(@"effects",before) && ok;
}
