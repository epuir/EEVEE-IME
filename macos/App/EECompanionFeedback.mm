#import "EECompanionStore.h"
#import "EECompletion.h"
#import "EEVault.h"
#import <QuartzCore/QuartzCore.h>

// One short-lived value per panel. It knows only event kinds and monotonic
// timing, and never inspects the host's document, candidates or keyboard.
namespace {
struct Rhythm {
    EECompanionEvent state=EECompanionEventCount, visible=EECompanionEventCount;
    double lastKey=-1, nextKey=0, nextBrowse=0, hold=0;
    unsigned burst=0, letters=0, variations[EECompanionEventCount]={};

    bool receive(EECompanionEvent event,bool action,double now) {
        if (event<EECompanionTyping || event>=EECompanionEventCount) return false;
        if (!action) {
            bool changed=state!=event;
            state=event;
            if (!changed || event==visible) return false;
            if (now<hold && event!=EECompanionWaiting && event!=EECompanionAnsweredLine) return false;
        } else if (event==EECompanionTyping) {
            burst=now-lastKey<.245 ? burst+1 : 1;
            lastKey=now;
            ++letters;
            if (visible!=EECompanionEventCount) {
                if (now<nextKey || (burst<5 && letters<6)) return false;
                if (burst>=5) event=EECompanionSprint;
                nextKey=now+6.2;
                letters=0;
            }
        }
        if (event==EECompanionSelecting || event==EECompanionFlip) {
            if (now<nextBrowse) return false;
            nextBrowse=now+1.65;
        } else nextBrowse=0;
        if (event!=EECompanionTyping && event!=EECompanionSprint) {
            burst=letters=0;
            nextKey=now+(event==EECompanionAsking ? .55 : 3.2);
        }
        hold=action ? now+2.2 : 0;
        visible=event;
        return true;
    }
};

bool motionAllowed(bool reduced,bool saving,bool visible) {
    return !reduced && !saving && visible;
}
}

@interface EECompanionFeedback ()
- (BOOL)exercise:(BOOL)enabled;
@end

@implementation EECompanionFeedback {
    Rhythm _rhythm;
    NSUInteger _revision;
    NSTextField *_caption;
    NSView *_lights[3];
    BOOL _pending;
    double _lastPulse;
}
- (instancetype)initWithFrame:(NSRect)frame {
    if (!(self=[super initWithFrame:frame])) return nil;
    self.wantsLayer=YES;
    self.layer.cornerRadius=10;
    _caption=[NSTextField labelWithString:@""];
    _caption.font=[NSFont systemFontOfSize:11 weight:NSFontWeightMedium];
    _caption.lineBreakMode=NSLineBreakByTruncatingTail;
    _caption.selectable=NO;
    [self addSubview:_caption];
    for (NSInteger i=0;i<3;++i) {
        NSView *light=[[NSView alloc] initWithFrame:NSZeroRect];
        light.wantsLayer=YES;
        light.layer.cornerRadius=2;
        [light setAccessibilityElement:NO];
        [self addSubview:light];
        _lights[i]=light;
    }
    [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(preferences:)
        name:EECompletionChanged object:nil];
    if (!EEVaultOffline()) {
        [NSWorkspace.sharedWorkspace.notificationCenter addObserver:self selector:@selector(reduce:)
            name:NSWorkspaceAccessibilityDisplayOptionsDidChangeNotification object:nil];
        [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(reduce:)
            name:NSProcessInfoPowerStateDidChangeNotification object:nil];
    }
    return self;
}
- (BOOL)acceptsFirstResponder { return NO; }
- (NSView *)hitTest:(NSPoint)point { return nil; }
- (void)layout {
    [super layout];
    CGFloat center=NSMidY(self.bounds);
    _caption.frame=NSMakeRect(35,center-8,MAX(0,NSWidth(self.bounds)-41),16);
    for (int i=0;i<3;++i) _lights[i].frame=NSMakeRect(9+i*7,center-2,4,4);
}
- (void)reduce:(NSNotification *)note {
    _pending=NO;
    for (int i=0;i<3;++i) [_lights[i].layer removeAnimationForKey:@"pulse"];
}
- (void)preferences:(NSNotification *)note {
    if (!EECompanion::interactionsEnabled()) { [self reset]; return; }
    if (_rhythm.visible!=EECompanionEventCount) {
        _revision=EECompanionRevision();
        _caption.stringValue=EECompanionLine(_rhythm.visible);
    }
}
- (void)reset {
    [self reduce:nil];
    _rhythm=Rhythm();
    _revision=0;
    _lastPulse=0;
    _caption.stringValue=@"";
    [self removeFromSuperview];
}
- (CGFloat)preferredHeight {
    return _caption.stringValue.length && EECompanion::interactionsEnabled() ? 24 : 0;
}
- (void)animateLights {
    if (!_pending || !self.window || EEVaultOffline()) return;
    _pending=NO;
    if (!motionAllowed(NSWorkspace.sharedWorkspace.accessibilityDisplayShouldReduceMotion,
        NSProcessInfo.processInfo.lowPowerModeEnabled,
        (self.window.occlusionState & NSWindowOcclusionStateVisible)!=0)) return;
    double now=CACurrentMediaTime();
    if (now-_lastPulse<.52) return;
    _lastPulse=now;
    // Only the three small lights animate, once per cue. No repeating
    // animation, display link, polling or work while the panel is hidden.
    for (int i=0;i<3;++i) {
        CALayer *dot=_lights[i].layer;
        CABasicAnimation *pulse=[CABasicAnimation animationWithKeyPath:@"transform.scale"];
        pulse.fromValue=@1;
        pulse.toValue=@1.55;
        pulse.duration=.115;
        pulse.autoreverses=YES;
        pulse.beginTime=[dot convertTime:now fromLayer:nil]+i*.055;
        pulse.timingFunction=[CAMediaTimingFunction functionWithName:kCAMediaTimingFunctionEaseInEaseOut];
        [dot addAnimation:pulse forKey:@"pulse"];
    }
}
- (void)viewDidMoveToWindow {
    [super viewDidMoveToWindow];
    if (self.window) [self animateLights];
}
- (void)receive:(EECompanionEvent)event action:(BOOL)action time:(double)now {
    if (!EECompanion::interactionsEnabled()) { [self reset]; return; }
    if (_revision!=EECompanionRevision()) {
        _rhythm=Rhythm();
        _revision=EECompanionRevision();
    }
    if (!_rhythm.receive(event,action,now)) return;
    EECompanionEvent shown=_rhythm.visible;
    _caption.stringValue=EECompanion::feedbackLine(shown,_rhythm.variations[shown]++);
    _pending=YES;
    [self animateLights];
}
- (void)present:(EECompanionEvent)event {
    [self receive:event action:NO time:NSProcessInfo.processInfo.systemUptime];
}
- (void)note:(EECompanionEvent)event {
    [self receive:event action:YES time:NSProcessInfo.processInfo.systemUptime];
}
- (void)attachTo:(NSView *)parent frame:(NSRect)frame tint:(NSColor *)color {
    if (!self.preferredHeight || !parent || NSHeight(frame)<16 || NSWidth(frame)<60) {
        [self removeFromSuperview];
        return;
    }
    if (self.superview!=parent) [self removeFromSuperview];
    self.frame=NSInsetRect(frame,0,2);
    _caption.textColor=color;
    self.layer.backgroundColor=[color colorWithAlphaComponent:.095].CGColor;
    for (NSInteger i=0;i<3;++i)
        _lights[i].layer.backgroundColor=[color colorWithAlphaComponent:.45+i*.25].CGColor;
    if (!self.superview) [parent addSubview:self];
    [self animateLights];
}

- (BOOL)exercise:(BOOL)enabled {
    if (!EEVaultOffline()) return NO;
    [self receive:EECompanionTyping action:NO time:1];
    NSView *parent=[[NSView alloc] initWithFrame:NSMakeRect(0,0,330,40)];
    [self attachTo:parent frame:NSMakeRect(10,6,310,24) tint:NSColor.labelColor];
    if (!enabled) return !self.preferredHeight && !self.superview && !_caption.stringValue.length;
    if (self.superview!=parent || self.preferredHeight!=24 || [self hitTest:NSMakePoint(24,12)] ||
        [self acceptsFirstResponder] || !NSContainsRect(parent.bounds,self.frame)) return NO;
    NSString *first=_caption.stringValue.copy;
    for (int i=0;i<9;++i) [self receive:EECompanionTyping action:NO time:1.01+i*.01];
    if (![first isEqual:_caption.stringValue] || _rhythm.letters || _rhythm.variations[EECompanionTyping]!=1) return NO;
    for (int i=0;i<5;++i) [self receive:EECompanionTyping action:YES time:1.2+i*.10];
    if (_rhythm.visible!=EECompanionSprint || [first isEqual:_caption.stringValue]) return NO;
    [self receive:EECompanionFlip action:YES time:2];
    [self receive:EECompanionSelecting action:YES time:2.1];
    if (_rhythm.visible!=EECompanionFlip) return NO;
    [self receive:EECompanionSelecting action:YES time:3.7];
    if (_rhythm.visible!=EECompanionSelecting) return NO;
    [self receive:EECompanionFollow action:YES time:4];
    [self receive:EECompanionAsking action:NO time:4.2];
    if (_rhythm.visible!=EECompanionFollow) return NO;
    [self receive:EECompanionWaiting action:NO time:4.4];
    if (_rhythm.visible!=EECompanionWaiting) return NO;
    for (NSInteger i=0;i<EECompanionEventCount;++i) {
        if (!EECompanion::feedbackLine((EECompanionEvent)i,0).length ||
            !EECompanion::feedbackLine((EECompanionEvent)i,1).length) return NO;
    }
    [self reset];
    return !self.preferredHeight && !self.superview && !_rhythm.burst &&
        motionAllowed(false,false,true) && !motionAllowed(true,false,true) &&
        !motionAllowed(false,true,true) && !motionAllowed(false,false,false);
}
@end

BOOL EECompanion::testFeedback(BOOL enabled) {
    NSDictionary *before=EEVaultRead(@"companion"), *habits=EEVaultRead(@"companion-habits");
    EECompanionFeedback *view=[[EECompanionFeedback alloc] initWithFrame:NSZeroRect];
    return [view exercise:enabled] && [before isEqual:EEVaultRead(@"companion")] &&
        [habits isEqual:EEVaultRead(@"companion-habits")];
}
