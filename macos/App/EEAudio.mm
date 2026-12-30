#import "EEAudio.h"
#import <AppKit/AppKit.h>
#import <AVFoundation/AVFoundation.h>
#import <CoreMedia/CoreMedia.h>
#import <ScreenCaptureKit/ScreenCaptureKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstring>
#include <map>

NSNotificationName const EEAudioStateChanged = @"EEAudioStateChanged";

namespace {
enum Source : NSInteger { Off, Local, System };
enum class Playback { Empty, Playing, Paused, Stopped, Finished, Failed };

double linearPower(double dB) {
    if (!std::isfinite(dB) || dB <= -160) return 0;
    return std::pow(10.0,std::min(dB,0.)/20.);
}

// Read the native-endian samples in place. Neither the buffers nor the stream
// metadata leave the callback. This also handles separate stereo channel planes.
template<typename T> float peak(const void *data, size_t bytes) {
    if (!data || bytes > 512*1024 || bytes % sizeof(T)) return 0;
    const auto *p=static_cast<const unsigned char *>(data);
    float high=0;
    for (size_t i=0;i<bytes;i+=sizeof(T)) {
        T raw;
        std::memcpy(&raw,p+i,sizeof(raw));
        float sample=static_cast<float>(raw);
        if (std::isfinite(sample)) high=std::max(high,std::abs(sample));
    }
    return high;
}

float audioPeak(const AudioStreamBasicDescription &format, const AudioBufferList &list) {
    if (format.mFormatID!=kAudioFormatLinearPCM || format.mChannelsPerFrame>2 ||
        (format.mFormatFlags & kAudioFormatFlagIsBigEndian) || list.mNumberBuffers>2) return 0;
    float high=0;
    for (UInt32 i=0;i<list.mNumberBuffers;i++) {
        const AudioBuffer &b=list.mBuffers[i];
        if (format.mBitsPerChannel==32 && (format.mFormatFlags & kAudioFormatFlagIsFloat))
            high=std::max(high,peak<float>(b.mData,b.mDataByteSize));
        else if (format.mBitsPerChannel==16 && (format.mFormatFlags & kAudioFormatFlagIsSignedInteger))
            high=std::max(high,peak<int16_t>(b.mData,b.mDataByteSize)/32768.f);
    }
    return std::min(1.f,high);
}

struct Binding {
    Source source=Off;
    bool paused=false;
    double gain=1;
    double intensity=0;

    void setSource(Source value) {
        source=value;
        intensity=0;
    }
    void adjust(double value) {
        gain=std::isfinite(value) ? std::clamp(value,.1,4.) : 1.;
    }
    void update(double local, double system, double dt) {
        if (paused || source==Off) { intensity=0; return; }
        double signal=source==System ? system : local;
        if (!std::isfinite(signal)) signal=0;
        const double target=std::min(1.,gain*std::sqrt(std::clamp(signal,0.,1.)));
        const double tau=target>intensity ? .018 : .22;
        intensity=target+(intensity-target)*std::exp(-std::max(0.,dt)/tau);
        if (intensity<.0001) intensity=0;
    }
};

struct Mixer {
    std::map<NSInteger,Binding> links;

    bool active(Source source) const {
        for (const auto &item : links)
            if (item.second.source==source && !item.second.paused) return true;
        return false;
    }
    bool fading() const {
        for (const auto &item : links) if (item.second.intensity>0) return true;
        return false;
    }
    bool clear(Source source) {
        bool changed=false;
        for (auto &item : links) if (item.second.source==source) {
            item.second.setSource(Off);
            changed=true;
        }
        return changed;
    }
    void tick(double local, double system, double elapsed) {
        for (auto &item : links) item.second.update(local,system,elapsed);
    }
};
Mixer mixer;

NSString *timeText(double t) {
    int seconds=std::isfinite(t) ? int(std::clamp(t,0.,1.e8)) : 0;
    return [NSString stringWithFormat:@"%d:%02d",seconds/60,seconds%60];
}
}

// A separate object per capture attempt prevents callbacks from an obsolete
// stream from influencing a newly authorized scene. Only the peak crosses queues.
@interface EEAudioMeter : NSObject <SCStreamDelegate, SCStreamOutput>
@property(copy) void (^failure)(void);
- (void)start;
- (void)stop;
- (float)takePeak;
@end

@implementation EEAudioMeter {
    SCStream *_stream;
    dispatch_queue_t _samples;
    std::atomic<float> _high;
    std::atomic<bool> _active;
}
- (instancetype)init {
    if ((self=[super init])) {
        _active=false;
        _high=0;
        _samples=dispatch_queue_create("eevee.audio.level",DISPATCH_QUEUE_SERIAL);
    }
    return self;
}
- (void)fail {
    if (_active && self.failure) self.failure();
}
- (void)start {
    _active=true;
    __weak EEAudioMeter *weak=self;
    [SCShareableContent getShareableContentExcludingDesktopWindows:YES onScreenWindowsOnly:YES
        completionHandler:^(SCShareableContent *content, NSError *error) {
        dispatch_async(dispatch_get_main_queue(),^{
            EEAudioMeter *meter=weak;
            if (!meter || !meter->_active) return;
            SCDisplay *display=content.displays.firstObject;
            if (error || !display) { [meter fail]; return; }
            SCContentFilter *filter=[[SCContentFilter alloc] initWithDisplay:display excludingWindows:@[]];
            SCStreamConfiguration *config=[SCStreamConfiguration new];
            config.capturesAudio=YES;
            config.excludesCurrentProcessAudio=NO;
            config.sampleRate=48000;
            config.channelCount=2;
            config.showsCursor=NO;
            config.width=2;
            config.height=2;
            config.minimumFrameInterval=CMTimeMake(1,1);
            SCStream *stream=[[SCStream alloc] initWithFilter:filter configuration:config delegate:meter];
            // Only subscribe to system audio. No screen or microphone output.
            if (![stream addStreamOutput:meter type:SCStreamOutputTypeAudio sampleHandlerQueue:meter->_samples error:nullptr]) {
                [meter fail];
                return;
            }
            meter->_stream=stream;
            [stream startCaptureWithCompletionHandler:^(NSError *issue) {
                dispatch_async(dispatch_get_main_queue(),^{
                    EEAudioMeter *current=weak;
                    if (!current || !current->_active) {
                        if (!issue) [stream stopCaptureWithCompletionHandler:nil];
                    } else if (issue) [current fail];
                });
            }];
        });
    }];
}
- (void)stream:(SCStream *)stream didStopWithError:(NSError *)error {
    dispatch_async(dispatch_get_main_queue(),^{ if (self->_stream==stream) [self fail]; });
}
- (void)stream:(SCStream *)stream didOutputSampleBuffer:(CMSampleBufferRef)sample ofType:(SCStreamOutputType)type {
    if (!_active || type!=SCStreamOutputTypeAudio || !sample || !CMSampleBufferDataIsReady(sample)) return;
    CMFormatDescriptionRef description=CMSampleBufferGetFormatDescription(sample);
    if (!description || CMFormatDescriptionGetMediaType(description)!=kCMMediaType_Audio) return;
    const auto *format=CMAudioFormatDescriptionGetStreamBasicDescription(description);
    if (!format) return;
    struct { AudioBufferList buffers; AudioBuffer second; } storage={};
    CMBlockBufferRef block=nullptr;
    OSStatus status=CMSampleBufferGetAudioBufferListWithRetainedBlockBuffer(sample,nullptr,&storage.buffers,
        sizeof(storage),nullptr,nullptr,0,&block);
    if (status==noErr) {
        float next=audioPeak(*format,storage.buffers);
        float old=_high.load();
        while (old<next && !_high.compare_exchange_weak(old,next)) {}
    }
    if (block) CFRelease(block);
}
- (float)takePeak { return _high.exchange(0); }
- (void)stop {
    _active=false;
    self.failure=nil;
    SCStream *old=_stream;
    _stream=nil;
    [old removeStreamOutput:self type:SCStreamOutputTypeAudio error:nullptr];
    [old stopCaptureWithCompletionHandler:nil];
    _high=0;
}
@end

namespace {
NSTextField *label(NSView *parent, NSRect rect, NSString *text, bool title=false) {
    NSTextField *view=[NSTextField labelWithString:text];
    view.font=[NSFont systemFontOfSize:title ? 15 : 12 weight:title ? NSFontWeightSemibold : NSFontWeightRegular];
    view.textColor=title ? NSColor.labelColor : NSColor.secondaryLabelColor;
    view.lineBreakMode=NSLineBreakByTruncatingTail;
    view.frame=rect;
    [parent addSubview:view];
    return view;
}
NSButton *button(NSView *parent, NSRect rect, NSString *title, id target, SEL action) {
    NSButton *control=[NSButton buttonWithTitle:title target:target action:action];
    control.frame=rect;
    [parent addSubview:control];
    return control;
}
void notify() {
    [NSNotificationCenter.defaultCenter postNotificationName:EEAudioStateChanged object:nil];
}
}

@interface EEAudioPanel : NSWindowController <NSWindowDelegate, AVAudioPlayerDelegate>
- (NSDictionary *)task;
- (void)toggle:(id)sender;
- (void)removePlayer:(id)sender;
- (void)open:(NSInteger)scene name:(NSString *)name;
- (void)refresh;
- (void)unlink:(NSInteger)scene;
- (void)shutdown;
@end

@implementation EEAudioPanel {
    NSInteger _scene;
    NSUInteger _epoch;
    BOOL _closed, _visible;
    NSString *_sceneName, *_notice;
    NSButton *_play, *_stop, *_again, *_remove, *_endCapture;
    NSTextField *_fileLabel, *_status, *_target, *_gainLabel, *_hint;
    NSSegmentedControl *_source;
    NSSlider *_gain;
    NSProgressIndicator *_level;
    NSURL *_file;
    NSString *_taskID;
    AVAudioPlayer *_player;
    Playback _state;
    EEAudioMeter *_meter;
    NSTimer *_timer;
    double _last;
}

- (instancetype)init {
    NSWindow *w=[[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,466,357)
        styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskMiniaturizable
        backing:NSBackingStoreBuffered defer:NO];
    if (!(self=[super initWithWindow:w])) return nil;
    w.title=@"EEVEE  ·  音乐与响度联动";
    w.restorable=NO;
    w.releasedWhenClosed=NO;
    w.sharingType=NSWindowSharingNone;
    w.delegate=self;
    NSView *base=w.contentView;
    label(base,NSMakeRect(20,315,210,24),@"本地播放器",true);
    button(base,NSMakeRect(318,312,132,31),@"选择并播放…",self,@selector(choose:));
    _fileLabel=label(base,NSMakeRect(20,283,270,20),@"");
    _fileLabel.lineBreakMode=NSLineBreakByTruncatingMiddle;
    _status=label(base,NSMakeRect(292,283,155,20),@"");
    _status.alignment=NSTextAlignmentRight;
    _play=button(base,NSMakeRect(15,239,99,32),@"播放",self,@selector(toggle:));
    _again=button(base,NSMakeRect(118,239,100,32),@"重播",self,@selector(replay:));
    _stop=button(base,NSMakeRect(222,239,100,32),@"停止",self,@selector(stopPlayer:));
    _remove=button(base,NSMakeRect(326,239,125,32),@"移除音乐",self,@selector(removePlayer:));
    NSBox *separator=[[NSBox alloc] initWithFrame:NSMakeRect(20,224,426,1)];
    separator.boxType=NSBoxSeparator;
    [base addSubview:separator];

    _target=label(base,NSMakeRect(20,187,300,24),@"",true);
    _endCapture=button(base,NSMakeRect(316,183,134,32),@"关闭系统联动",self,@selector(suspend:));
    _source=[NSSegmentedControl segmentedControlWithLabels:@[@"关闭",@"本地音乐",@"系统声音"]
        trackingMode:NSSegmentSwitchTrackingSelectOne target:self action:@selector(changeSource:)];
    _source.frame=NSMakeRect(16,151,434,30);
    [_source setAccessibilityLabel:@"场景联动音源"];
    [base addSubview:_source];
    label(base,NSMakeRect(20,117,58,21),@"灵敏度");
    _gain=[NSSlider sliderWithValue:1 minValue:.1 maxValue:4 target:self action:@selector(changeGain:)];
    _gain.frame=NSMakeRect(78,116,304,24);
    _gain.continuous=YES;
    [_gain setAccessibilityLabel:@"响度灵敏度"];
    [base addSubview:_gain];
    _gainLabel=label(base,NSMakeRect(386,117,60,21),@"");
    _gainLabel.alignment=NSTextAlignmentRight;
    _level=[[NSProgressIndicator alloc] initWithFrame:NSMakeRect(20,93,426,12)];
    _level.indeterminate=NO;
    _level.minValue=0;
    _level.maxValue=1;
    [_level setAccessibilityLabel:@"当前特效联动强度"];
    [base addSubview:_level];
    _hint=label(base,NSMakeRect(20,60,426,22),@"");
    label(base,NSMakeRect(20,35,426,20),@"只在本机测量响度，不使用麦克风，不上传音频或文件路径。");
    label(base,NSMakeRect(20,13,426,20),@"关闭此窗口后播放和联动继续。移除音乐会解除所有本地音乐联动。");
    [w center];
    NSNotificationCenter *workspace=NSWorkspace.sharedWorkspace.notificationCenter;
    for (NSString *event in @[NSWorkspaceScreensDidSleepNotification,NSWorkspaceWillSleepNotification,
                              NSWorkspaceSessionDidResignActiveNotification])
        [workspace addObserver:self selector:@selector(suspend:) name:event object:nil];
    [NSDistributedNotificationCenter.defaultCenter addObserver:self selector:@selector(suspend:)
        name:@"com.apple.screenIsLocked" object:nil suspensionBehavior:NSNotificationSuspensionBehaviorDeliverImmediately];
    return self;
}

- (void)open:(NSInteger)scene name:(NSString *)name {
    ++_epoch;
    _visible=YES;
    _scene=scene;
    _sceneName=[name copy];
    _notice=nil;
    if (scene>0) mixer.links.try_emplace(scene);
    [NSApp activateIgnoringOtherApps:YES];
    [self showWindow:nil];
    [self.window makeKeyAndOrderFront:nil];
    [self refresh];
}
- (void)unlink:(NSInteger)scene {
    if (_scene==scene) {
        ++_epoch;
        _scene=0;
        _sceneName=nil;
        _notice=nil;
    }
    [self refresh];
}
- (void)suspend:(id)note {
    if (!NSThread.isMainThread) {
        dispatch_async(dispatch_get_main_queue(),^{ [self suspend:note]; });
        return;
    }
    ++_epoch;
    if (mixer.clear(System)) {
        _notice=@"系统声音联动已停止。要再次使用，请重新选择系统声音。";
        [self refresh];
        notify();
    }
}
- (void)windowWillClose:(NSNotification *)note {
    ++_epoch;
    _visible=NO;
    _scene=0;
    _sceneName=nil;
    _notice=nil;
    [self refresh];
}
- (void)shutdown {
    ++_epoch;
    _closed=YES;
    [NSWorkspace.sharedWorkspace.notificationCenter removeObserver:self];
    [NSDistributedNotificationCenter.defaultCenter removeObserver:self];
    [_timer invalidate]; _timer=nil;
    [_meter stop]; _meter=nil;
    _player.delegate=nil;
    [_player stop]; _player=nil;
    _file=nil;
    self.window.delegate=nil;
    [self close];
}

- (void)changeSource:(NSSegmentedControl *)sender {
    if (!_scene) return;
    NSInteger scene=_scene;
    NSUInteger epoch=++_epoch;
    Source source=(Source)sender.selectedSegment;
    if (source!=Off && source!=Local && source!=System) return;
    if (mixer.links[scene].source==source) return;
    _notice=nil;
    if (source==System) {
        NSAlert *question=[NSAlert new];
        question.messageText=@"允许这个特效跟随系统播放的声音？";
        question.informativeText=@"系统声音可能包含通话和其他应用的音频。macOS 可能要求屏幕与系统音频录制权限。这里只接收系统音频并计算峰值，不读取画面或麦克风。最后一个联动特效暂停或关闭时停止采集。";
        [question addButtonWithTitle:@"取消"];
        [question addButtonWithTitle:@"允许此特效"];
        BOOL granted=[question runModal]==NSAlertSecondButtonReturn;
        if (_closed || epoch!=_epoch) return;
        if (granted && !CGPreflightScreenCaptureAccess()) {
            granted=CGRequestScreenCaptureAccess() && CGPreflightScreenCaptureAccess();
            if (!granted) _notice=@"请在系统设置允许屏幕与系统音频录制，重启后再试。";
        }
        if (_closed || epoch!=_epoch) return;
        if (!granted) { [self refresh]; return; }
    }
    mixer.links[scene].setSource(source);
    [self refresh];
    notify();
}
- (void)changeGain:(NSSlider *)sender {
    if (!_scene) return;
    Binding &link=mixer.links[_scene];
    link.adjust(std::round(sender.doubleValue*10)/10);
    _gainLabel.stringValue=[NSString stringWithFormat:@"%.1f ×",link.gain];
}
- (void)meterFailed {
    ++_epoch;
    mixer.clear(System);
    _notice=@"无法读取系统声音。请核对录制权限后重新选择音源。";
    [self refresh];
    notify();
}
- (void)refresh {
    if (_closed) return;
    const bool system=mixer.active(System), local=mixer.active(Local);
    if (!system) { [_meter stop]; _meter=nil; }
    else if (!_meter) {
        if (!CGPreflightScreenCaptureAccess()) { [self meterFailed]; return; }
        __weak EEAudioPanel *weak=self;
        _meter=[EEAudioMeter new];
        _meter.failure=^{ [weak meterFailed]; };
        [_meter start];
    }
    if (_player.meteringEnabled!=local) _player.meteringEnabled=local;
    Binding link=(_scene>0 ? mixer.links.at(_scene) : Binding{});
    _target.stringValue=_scene ? [NSString stringWithFormat:@"联动  ·  %@%@",_sceneName,
        link.paused ? @"（已暂停）" : @""] : @"联动  ·  从运行中的特效选择音源";
    _source.enabled=(_scene!=0);
    _source.selectedSegment=link.source;
    _endCapture.hidden=!system;
    _gain.enabled=link.source!=Off;
    _gain.doubleValue=link.gain;
    _gainLabel.stringValue=[NSString stringWithFormat:@"%.1f ×",link.gain];
    _hint.stringValue=_notice ?: (link.paused ? @"特效已暂停，恢复运行后继续联动。" :
        link.source==System ? @"正在使用系统声音。选择「关闭」可解除此特效的联动。" :
        link.source==Local ? (_state==Playback::Playing ? @"当前特效只跟随本地播放器。" : @"等待本地音乐播放。") :
        system ? @"其他特效正在使用系统声音。点击「关闭系统联动」可全部停止采集。" :
        @"未开启联动。音源和灵敏度只对当前运行的特效生效。");
    _fileLabel.stringValue=_file.lastPathComponent ?: @"尚未选择音频文件";
    _play.enabled=(_file!=nil);
    _play.title=_state==Playback::Playing ? @"暂停" : _state==Playback::Failed ? @"重试" :
                _state==Playback::Paused ? @"继续" : @"播放";
    _again.enabled=_remove.enabled=(_file!=nil);
    _stop.enabled=(_state==Playback::Playing || _state==Playback::Paused);
    [self updateLabels];
    BOOL needed=system || mixer.fading() || (_state==Playback::Playing && (local || _visible));
    if (!needed) {
        [_timer invalidate]; _timer=nil;
        _level.doubleValue=0;
    } else if (!_timer) {
        _last=NSProcessInfo.processInfo.systemUptime;
        _timer=[NSTimer timerWithTimeInterval:1./30 target:self selector:@selector(tick:) userInfo:nil repeats:YES];
        _timer.tolerance=.005;
        [NSRunLoop.mainRunLoop addTimer:_timer forMode:NSRunLoopCommonModes];
    }
}
- (void)updateLabels {
    if (!_visible) return;
    _level.doubleValue=EEAudioIntensity(_scene);
    NSString *status=@"";
    switch (_state) {
        case Playback::Empty: break;
        case Playback::Playing:
        case Playback::Paused:
            status=[NSString stringWithFormat:@"%@%@ / %@",_state==Playback::Paused ? @"暂停 " : @"",
                    timeText(_player.currentTime),timeText(_player.duration)];
            break;
        case Playback::Stopped: status=@"已停止"; break;
        case Playback::Finished: status=@"已播完"; break;
        case Playback::Failed: status=@"播放失败，请重试或换文件"; break;
    }
    if (![_status.stringValue isEqual:status]) _status.stringValue=status;
}
- (void)tick:(NSTimer *)timer {
    double now=NSProcessInfo.processInfo.systemUptime;
    double local=0;
    if (_player.playing && _player.meteringEnabled) {
        [_player updateMeters];
        for (NSUInteger i=0;i<_player.numberOfChannels;i++)
            local=std::max(local,linearPower([_player peakPowerForChannel:i]));
    }
    mixer.tick(local,[_meter takePeak],now-_last);
    _last=now;
    [self updateLabels];
    if (!_meter && !mixer.fading() && !(_state==Playback::Playing && (_visible || _player.meteringEnabled))) {
        [_timer invalidate]; _timer=nil;
    }
}

- (void)choose:(id)sender {
    NSOpenPanel *picker=[NSOpenPanel openPanel];
    picker.title=@"选择一首本地音乐";
    picker.prompt=@"播放";
    picker.allowsMultipleSelection=NO;
    picker.canChooseDirectories=NO;
    picker.canChooseFiles=YES;
    picker.allowedContentTypes=@[UTTypeAudio];
    picker.sharingType=NSWindowSharingNone;
    NSUInteger epoch=++_epoch;
    [picker beginSheetModalForWindow:self.window completionHandler:^(NSModalResponse response) {
        if (response!=NSModalResponseOK || self->_closed || epoch!=self->_epoch) return;
        NSURL *url=picker.URL.URLByResolvingSymlinksInPath;
        NSNumber *regular=nil, *local=nil;
        NSString *download=nil;
        [url getResourceValue:&regular forKey:NSURLIsRegularFileKey error:nullptr];
        [url getResourceValue:&local forKey:NSURLVolumeIsLocalKey error:nullptr];
        [url getResourceValue:&download forKey:NSURLUbiquitousItemDownloadingStatusKey error:nullptr];
        if (!url.isFileURL || !regular.boolValue || !local.boolValue ||
            [download isEqual:NSURLUbiquitousItemDownloadingStatusNotDownloaded]) {
            self->_notice=@"请选择已下载到本机的音频文件。";
            [self refresh];
            return;
        }
        self->_file=url;
        self->_taskID=NSUUID.UUID.UUIDString;
        [self replay:nil];
    }];
}
- (void)releasePlayer {
    _player.delegate=nil;
    [_player stop];
    _player=nil;
}
- (void)replay:(id)sender {
    if (!_file) return;
    _notice=nil;
    [self releasePlayer];
    _player=[[AVAudioPlayer alloc] initWithContentsOfURL:_file error:nullptr];
    _player.delegate=self;
    _player.meteringEnabled=mixer.active(Local);
    _state=[_player play] ? Playback::Playing : Playback::Failed;
    [self refresh];
    notify();
}
- (void)toggle:(id)sender {
    if (_state==Playback::Playing) {
        [_player pause];
        _state=Playback::Paused;
    } else if (_state==Playback::Paused) {
        _state=[_player play] ? Playback::Playing : Playback::Failed;
    } else {
        [self replay:nil];
        return;
    }
    [self refresh];
    notify();
}
- (void)stopPlayer:(id)sender {
    [self releasePlayer];
    _state=_file ? Playback::Stopped : Playback::Empty;
    [self refresh];
    notify();
}
- (void)removePlayer:(id)sender {
    _taskID=nil;
    _file=nil;
    mixer.clear(Local);
    [self stopPlayer:nil];
}
- (NSDictionary *)task {
    if (!_file || !_taskID) return nil;
    NSString *state=_state==Playback::Playing ? @"播放中" : _state==Playback::Paused ? @"已暂停" :
        _state==Playback::Failed ? @"播放失败" : _state==Playback::Finished ? @"已播完" : @"已停止";
    return @{@"id":[@"player-" stringByAppendingString:_taskID],@"name":@"本地音乐",@"effect":@"player",
        @"state":state,@"toggle":_state==Playback::Playing ? @"暂停" : _state==Playback::Paused ? @"继续" : @"重播",
        @"details":@"只在本机播放。关闭会移除文件、解除本地音乐联动，其他特效继续运行。"};
}
- (void)audioPlayerDidFinishPlaying:(AVAudioPlayer *)player successfully:(BOOL)success {
    dispatch_async(dispatch_get_main_queue(),^{
        if (self->_closed || player!=self->_player) return;
        self->_state=success ? Playback::Finished : Playback::Failed;
        [self refresh];
        notify();
    });
}
- (void)audioPlayerDecodeErrorDidOccur:(AVAudioPlayer *)player error:(NSError *)error {
    [self audioPlayerDidFinishPlaying:player successfully:NO];
}
@end

static EEAudioPanel *panel;
NSDictionary *EEAudioTask(void) { return [panel task]; }
BOOL EEChangeAudioTask(NSDictionary *snapshot, BOOL close) {
    if (![[panel task] isEqual:snapshot]) return NO;
    if (close) [panel removePlayer:nil]; else [panel toggle:nil];
    return YES;
}
void EEOpenAudio(NSInteger sceneID, NSString *name) {
    if (!panel) panel=[EEAudioPanel new];
    [panel open:std::max<NSInteger>(0,sceneID) name:name ?: @""];
}
double EEAudioIntensity(NSInteger sceneID) {
    const auto it=mixer.links.find(sceneID);
    return it==mixer.links.end() ? 0 : it->second.intensity;
}
BOOL EEAudioLinked(NSInteger sceneID) {
    const auto it=mixer.links.find(sceneID);
    return it!=mixer.links.end() && it->second.source!=Off;
}
void EEPauseAudio(NSInteger sceneID, BOOL paused) {
    if (sceneID<=0) return;
    Binding &link=mixer.links[sceneID];
    if (link.paused==bool(paused)) return;
    link.paused=paused;
    link.intensity=0;
    [panel refresh];
}
void EEUnlinkAudio(NSInteger sceneID) {
    if (sceneID<=0) return;
    BOOL linked=EEAudioLinked(sceneID);
    mixer.links.erase(sceneID);
    [panel unlink:sceneID];
    if (linked) notify();
}
void EEStopAudio(void) {
    [panel shutdown];
    panel=nil;
    mixer.links.clear();
    notify();
}

BOOL EETestAudio(void) {
    // No windows, player, file picker, permissions or output devices in tests.
    float pulse[]={0.f,-.25f,.1f,0.f};
    AudioStreamBasicDescription format={};
    format.mFormatID=kAudioFormatLinearPCM;
    format.mChannelsPerFrame=1;
    format.mFormatFlags=kAudioFormatFlagIsFloat;
    format.mBitsPerChannel=32;
    AudioBufferList list={};
    list.mNumberBuffers=1;
    list.mBuffers[0]={1,sizeof(pulse),pulse};
    if (audioPeak(format,list)!=.25f || peak<float>(pulse,3)!=0) return NO;
    int16_t pcm[]={0,-32768,32767};
    list.mBuffers[0]={1,sizeof(pcm),pcm};
    format.mFormatFlags=kAudioFormatFlagIsSignedInteger;
    format.mBitsPerChannel=16;
    if (audioPeak(format,list)!=1.f || linearPower(-160)!=0 || std::abs(linearPower(-20)-.1)>1e-6) return NO;
    Mixer test;
    Binding &first=test.links[1], &second=test.links[2];
    if (test.active(System) || test.active(Local) || first.intensity || second.intensity) return NO;
    first.setSource(Local);
    first.adjust(100);
    second.setSource(System);
    second.adjust(0);
    test.tick(.25,0,.05);
    double high=first.intensity;
    if (high<.9 || high>1 || second.intensity!=0 || first.gain!=4 || second.gain!=.1) return NO;
    test.tick(0,1,.05);
    if (!(first.intensity>0 && first.intensity<high && second.intensity>0 && second.intensity<=.1)) return NO;
    first.paused=true;
    test.tick(1,1,.05);
    if (test.active(Local) || !test.active(System) || first.intensity) return NO;
    if (!test.clear(System) || test.active(System) || second.intensity || first.source!=Local) return NO;
    first.paused=false;
    test.tick(1,1,.05);
    if (first.intensity<=0 || second.intensity!=0) return NO;
    test.tick(0,0,4);
    return first.intensity==0 && test.clear(Local) && !test.active(Local);
}
