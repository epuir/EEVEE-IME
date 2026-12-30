#import "EEFieldHint.h"
#import "EEPad.h"
#import "EEAddressTarget.h"
#import "EECompletion.h"
#import "EEVault.h"
#import <ApplicationServices/ApplicationServices.h>
#import <Carbon/Carbon.h>
#import <QuartzCore/QuartzCore.h>
#include <algorithm>
#include <cmath>

namespace {
NSString *const preference=@"EEFieldHintsEnabled";
constexpr double lifetime=3.0;

bool matches(NSString *s, NSString *pattern) {
    return s.length && [s rangeOfString:pattern options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound;
}

// All output is static copy. Never echo an accessibility label or identifier,
// even when the role is recognized.
NSArray *describe(NSString *bundle, NSString *role, NSString *subrole, NSString *identifier,
                  NSString *placeholder, bool editable, bool toolbar) {
    if (!editable || ![@[@"AXTextField",@"AXTextArea",@"AXSearchField",@"AXComboBox"] containsObject:role] ||
        subrole.length>80 || identifier.length>128 || placeholder.length>96) return nil;
    NSString *metadata=[NSString stringWithFormat:@"%@ %@ %@",subrole,identifier,placeholder];
    if (matches(metadata,@"secure|password|passcode|passwd|protected|secret|captcha|credential|token|api[ _-]?key|credit[ _-]?card|"
        "card[ _-]?number|one[ _-]?time|verification|pin|otp|cvv|cvc|2fa|mfa|socialsecurity|securitycode|"
        "密码|密碼|密钥|密鑰|口令|令牌|验证码|驗證碼|动态码|安全码|银行卡|信用卡|身份证|身分證|私钥|支付码|授权码")) return nil;
    if (![EEAddressTarget browser:bundle] &&
        matches(metadata,@"(?:^|\\s)(?:game-text-input|webview-input|AXContentEditable|contenteditable)(?:$|\\s)"))
        return @[@"内嵌输入框",@"若直接显示拼音，可使用兼容输入。"];
    if (toolbar && [EEAddressTarget browser:bundle] && matches(identifier,
        @"^(webBrowserAddressAndSearchField|addressAndSearchBar|urlbar-input|omnibox(view)?|locationBar(TextField)?|kOmniboxElementId|addressBar)$"))
        return @[@"地址栏",@"输入网址或搜索关键词。"];
    for (NSString *source in @[identifier,placeholder,subrole,role]) {
        NSString *s=[source stringByReplacingOccurrencesOfString:@"[\\s_:.：…-]+" withString:@""
                              options:NSRegularExpressionSearch range:NSMakeRange(0,source.length)];
        if (matches(s,@"^(AX)?(search|find|query)(bar|field|box|input|text)?$|^(输入|请输入)?(搜索|查找|搜尋)(内容|框|关键词|关键字)?$"))
            return @[@"搜索框",@"输入名称或关键词，查找当前范围内的内容。"];
        if (matches(s,@"^(message(input|field|box|editor)|composemessage|typeamessage|输入消息|请输入消息|发送消息|消息框)$"))
            return @[@"消息框",@"在这里撰写要发给当前对话的消息。"];
        if (matches(s,@"^(mailsubject|subject(field)?|邮件主题|郵件主旨)$"))
            return @[@"邮件主题",@"用一句话概括邮件的内容。"];
        if (matches(s,@"^(recipient(s|field)?|tofield|收件人)$")) return @[@"收件人",@"输入收件人的姓名或邮箱地址。"];
        if (matches(s,@"^(ccfield|抄送)$")) return @[@"抄送",@"填写也需要收到邮件副本的人。"];
        if (matches(s,@"^(email(address|field)?|电子邮箱|电子邮件地址|邮箱(地址)?)$"))
            return @[@"邮箱地址",@"填写完整的电子邮件地址。"];
        if (matches(s,@"^(filename(textbox|field)?|文件名|文件名称|檔案名稱)$"))
            return @[@"文件名",@"输入文件的名称，留意扩展名。"];
        if (matches(s,@"^(replacewith|替换为|替換為)$")) return @[@"替换内容",@"填写替换匹配项的新文字。"];
        if ([bundle.lowercaseString isEqual:@"com.microsoft.excel"]) {
            if (matches(s,@"^(formulabar|formulaedit|公式栏|编辑栏|公式编辑栏)$"))
                return @[@"公式栏",@"编辑当前单元格的内容或输入公式。"];
            if (matches(s,@"^(namebox|名称框)$")) return @[@"名称框",@"输入单元格地址或已定义的名称以跳转。"];
        }
        if (matches(s,@"^(width|宽度)$")) return @[@"宽度",@"设置对象水平方向的尺寸。"];
        if (matches(s,@"^(height|高度)$")) return @[@"高度",@"设置对象垂直方向的尺寸。"];
    }
    return nil;
}

AXUIElementRef element(id object) {
    if (!object || CFGetTypeID((__bridge CFTypeRef)object)!=AXUIElementGetTypeID()) return nullptr;
    return (__bridge AXUIElementRef)object;
}
id attr(id object, NSString *name) {
    if (!element(object)) return nil;
    CFTypeRef result=nullptr;
    if (AXUIElementCopyAttributeValue(element(object),(__bridge CFStringRef)name,&result)!=kAXErrorSuccess) return nil;
    return CFBridgingRelease(result);
}
NSString *metadata(id object, NSString *name) {
    id raw=attr(object,name);
    return [raw isKindOfClass:NSString.class] ? raw : @"";
}
bool sameFocus(id app, id field) {
    id current=attr(app,@"AXFocusedUIElement");
    return element(current) && element(field) && CFEqual(element(current),element(field));
}
bool insideToolbar(id field) {
    for (int depth=0;depth<6;++depth) {
        field=attr(field,@"AXParent");
        NSString *role=metadata(field,@"AXRole");
        if ([role isEqual:@"AXToolbar"]) return true;
        if (!role.length || [role isEqual:@"AXWebArea"] || [role isEqual:@"AXWindow"]) break;
    }
    return false;
}
bool geometry(id object, AXValueType type, void *out) {
    return object && CFGetTypeID((__bridge CFTypeRef)object)==AXValueGetTypeID() &&
        AXValueGetValue((__bridge AXValueRef)object,type,out);
}
NSRect placement(NSRect field, NSPoint click, NSRect visible) {
    const CGFloat width=314, height=61, gap=6;
    if (!std::isfinite(field.origin.x) || !std::isfinite(field.origin.y) ||
        !(field.size.width>=8 && field.size.height>=8 && field.size.width<=8192 && field.size.height<=4096) ||
        !NSPointInRect(click,NSInsetRect(field,-2,-2)) ||
        visible.size.width<width || visible.size.height<height) return NSZeroRect;
    CGFloat x=std::clamp(NSMinX(field),NSMinX(visible),NSMaxX(visible)-width);
    CGFloat y=NSMinY(field)-height-gap;
    if (y<NSMinY(visible)) y=NSMaxY(field)+gap;
    if (y+height>NSMaxY(visible)) return NSZeroRect;
    return NSMakeRect(x,y,width,height);
}
}

@interface EEFieldSnapshot : NSObject
@property(strong) id app, field;
@property(copy) NSArray<NSString *> *message;
@property NSRect frame;
@end
@implementation EEFieldSnapshot
@end

namespace {
EEFieldSnapshot *inspect(pid_t pid, NSString *bundle, NSPoint click, CGFloat screenTop, NSRect visible) {
    if (!AXIsProcessTrusted() || IsSecureEventInputEnabled()) return nil;
    id app=CFBridgingRelease(AXUIElementCreateApplication(pid));
    if (!element(app)) return nil;
    AXUIElementSetMessagingTimeout(element(app),.08f);
    id field=attr(app,@"AXFocusedUIElement");
    pid_t owner=0;
    if (!element(field) || AXUIElementGetPid(element(field),&owner)!=kAXErrorSuccess || owner!=pid) return nil;
    AXUIElementSetMessagingTimeout(element(field),.08f);
    NSString *role=metadata(field,@"AXRole"), *sub=metadata(field,@"AXSubrole");
    if (matches(sub,@"secure|password|protected") || ![attr(field,@"AXEnabled") isEqual:@YES]) return nil;
    // Ask whether the attribute is writable, never for its value.
    Boolean writable=false;
    if (AXUIElementIsAttributeSettable(element(field),kAXValueAttribute,&writable)!=kAXErrorSuccess || !writable) return nil;
    CGPoint origin={};
    CGSize size={};
    if (!geometry(attr(field,@"AXPosition"),kAXValueTypeCGPoint,&origin) ||
        !geometry(attr(field,@"AXSize"),kAXValueTypeCGSize,&size)) return nil;
    NSRect frame=placement(NSMakeRect(origin.x,screenTop-origin.y-size.height,size.width,size.height),click,visible);
    if (NSIsEmptyRect(frame)) return nil;
    NSArray *message=describe(bundle,role,sub,metadata(field,@"AXIdentifier"),metadata(field,@"AXPlaceholderValue"),
                              writable,[EEAddressTarget browser:bundle] && insideToolbar(field));
    if (!message || !sameFocus(app,field)) return nil;
    EEFieldSnapshot *result=[EEFieldSnapshot new];
    result.app=app;
    result.field=field;
    result.message=message;
    result.frame=frame;
    return result;
}
}

@interface EEFieldHintBubble : NSPanel
@end
@implementation EEFieldHintBubble
- (BOOL)canBecomeKeyWindow { return NO; }
- (BOOL)canBecomeMainWindow { return NO; }
@end

@interface EEFieldHintWatcher : NSObject
- (void)cancel;
- (void)stop;
@end
@implementation EEFieldHintWatcher {
    id _clicks;
    dispatch_queue_t _queue;
    EEFieldHintBubble *_bubble;
    EEFieldSnapshot *_compatible;
    NSUInteger _generation;
}
- (instancetype)init {
    if (!(self=[super init])) return nil;
    _queue=dispatch_queue_create("eevee.field-hint",DISPATCH_QUEUE_SERIAL);
    __weak EEFieldHintWatcher *weak=self;
    // Mouse clicks only. The input controller dismisses a hint on typing.
    _clicks=[NSEvent addGlobalMonitorForEventsMatchingMask:NSEventMaskLeftMouseDown|NSEventMaskRightMouseDown|
        NSEventMaskOtherMouseDown handler:^(NSEvent *event) {
        [weak cancel];
        if (event.type==NSEventTypeLeftMouseDown && event.clickCount==1) [weak clicked:NSEvent.mouseLocation];
    }];
    if (!_clicks) return nil;
    NSNotificationCenter *workspace=NSWorkspace.sharedWorkspace.notificationCenter;
    for (NSNotificationName event in @[NSWorkspaceDidActivateApplicationNotification,NSWorkspaceActiveSpaceDidChangeNotification,
                                       NSWorkspaceScreensDidSleepNotification,NSWorkspaceSessionDidResignActiveNotification])
        [workspace addObserver:self selector:@selector(changed:) name:event object:nil];
    [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(changed:) name:NSWindowDidBecomeKeyNotification object:nil];
    return self;
}
- (void)cancel {
    ++_generation;
    _compatible=nil;
    [_bubble orderOut:nil];
    _bubble=nil;
}
- (void)changed:(NSNotification *)note {
    if (NSThread.isMainThread) [self cancel];
    else dispatch_async(dispatch_get_main_queue(),^{ [self cancel]; });
}
- (void)stop {
    [self cancel];
    if (_clicks) [NSEvent removeMonitor:_clicks];
    _clicks=nil;
    [NSWorkspace.sharedWorkspace.notificationCenter removeObserver:self];
    [NSNotificationCenter.defaultCenter removeObserver:self];
}
- (BOOL)valid:(NSUInteger)generation pid:(pid_t)pid {
    if (generation!=_generation || !_clicks || !EEFieldHintEnabled() ||
        IsSecureEventInputEnabled() || !AXIsProcessTrusted()) return NO;
    NSRunningApplication *app=NSWorkspace.sharedWorkspace.frontmostApplication;
    return pid>0 && pid==app.processIdentifier && EEAllowedApp(app.bundleIdentifier);
}
- (void)clicked:(NSPoint)point {
    NSUInteger ticket=_generation;
    NSRunningApplication *front=NSWorkspace.sharedWorkspace.frontmostApplication;
    pid_t pid=front.processIdentifier;
    NSString *bundle=front.bundleIdentifier;
    if (![self valid:ticket pid:pid]) return;
    NSRect visible=NSZeroRect;
    for (NSScreen *screen in NSScreen.screens) if (NSPointInRect(point,screen.frame)) { visible=screen.visibleFrame; break; }
    if (NSIsEmptyRect(visible)) return;
    CGFloat top=NSMaxY(NSScreen.screens.firstObject.frame);
    double began=NSProcessInfo.processInfo.systemUptime;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW,220*NSEC_PER_MSEC),dispatch_get_main_queue(),^{
        if (![self valid:ticket pid:pid]) return;
        dispatch_async(self->_queue,^{
            @autoreleasepool {
                EEFieldSnapshot *hit=inspect(pid,bundle,point,top,visible);
                if (!hit) return;
                dispatch_async(dispatch_get_main_queue(),^{
                    if (![self valid:ticket pid:pid] || NSProcessInfo.processInfo.systemUptime-began>1.) return;
                    [self show:hit];
                    [self checkFocus:hit ticket:ticket pid:pid];
                    dispatch_after(dispatch_time(DISPATCH_TIME_NOW,int64_t(lifetime*NSEC_PER_SEC)),dispatch_get_main_queue(),^{
                        if (ticket==self->_generation) [self cancel];
                    });
                });
            }
        });
    });
}
- (void)checkFocus:(EEFieldSnapshot *)hit ticket:(NSUInteger)ticket pid:(pid_t)pid {
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW,250*NSEC_PER_MSEC),dispatch_get_main_queue(),^{
        if (ticket!=self->_generation) return;
        if (![self valid:ticket pid:pid]) { [self cancel]; return; }
        dispatch_async(self->_queue,^{
            bool same=sameFocus(hit.app,hit.field);
            dispatch_async(dispatch_get_main_queue(),^{
                if (ticket!=self->_generation) return;
                if (!same) [self cancel];
                else [self checkFocus:hit ticket:ticket pid:pid];
            });
        });
    });
}
- (void)compatibility:(NSButton *)sender {
    if (!_compatible || sender.window!=_bubble || !_bubble.visible || IsSecureEventInputEnabled() ||
        !sameFocus(_compatible.app,_compatible.field)) { [self cancel]; return; }
    NSRunningApplication *origin=NSWorkspace.sharedWorkspace.frontmostApplication;
    pid_t pid=0;
    BOOL valid=AXUIElementGetPid(element(_compatible.app),&pid)==kAXErrorSuccess &&
        [self valid:_generation pid:pid] && origin.processIdentifier==pid;
    [self cancel];
    if (valid) EEOpenCompatibility(origin);
}
- (void)show:(EEFieldSnapshot *)hit {
    _bubble=[[EEFieldHintBubble alloc] initWithContentRect:hit.frame
        styleMask:NSWindowStyleMaskBorderless|NSWindowStyleMaskNonactivatingPanel backing:NSBackingStoreBuffered defer:NO];
    _bubble.restorable=NO;
    _bubble.releasedWhenClosed=NO;
    _bubble.ignoresMouseEvents=YES;
    _bubble.hidesOnDeactivate=NO;
    _bubble.level=NSFloatingWindowLevel;
    _bubble.sharingType=NSWindowSharingNone;
    _bubble.collectionBehavior=NSWindowCollectionBehaviorMoveToActiveSpace|NSWindowCollectionBehaviorFullScreenAuxiliary|
        NSWindowCollectionBehaviorIgnoresCycle;
    _bubble.opaque=NO;
    _bubble.backgroundColor=NSColor.clearColor;
    _bubble.hasShadow=YES;
    NSVisualEffectView *surface=[[NSVisualEffectView alloc] initWithFrame:_bubble.contentView.bounds];
    surface.material=NSVisualEffectMaterialPopover;
    surface.state=NSVisualEffectStateActive;
    surface.wantsLayer=YES;
    surface.layer.cornerRadius=12;
    surface.layer.masksToBounds=YES;
    _bubble.contentView=surface;
    NSTextField *title=[NSTextField labelWithString:hit.message[0]];
    title.frame=NSMakeRect(14,31,286,20);
    title.font=[NSFont systemFontOfSize:13 weight:NSFontWeightSemibold];
    title.textColor=NSColor.controlAccentColor;
    NSTextField *detail=[NSTextField labelWithString:hit.message[1]];
    detail.frame=NSMakeRect(14,9,286,19);
    detail.font=[NSFont systemFontOfSize:12];
    [surface addSubview:title];
    [surface addSubview:detail];
    if ([hit.message[0] isEqual:@"内嵌输入框"] || [hit.message[0] isEqual:@"消息框"]) {
        _compatible=hit;
        _bubble.ignoresMouseEvents=NO;
        NSButton *button=[NSButton buttonWithTitle:@"兼容输入" target:self action:@selector(compatibility:)];
        button.frame=NSMakeRect(208,29,99,28);
        [surface addSubview:button];
    }
    [_bubble orderFrontRegardless];
}
@end

static EEFieldHintWatcher *watcher;
BOOL EEFieldHintEnabled(void) {
    return !EEVaultOffline() && [NSUserDefaults.standardUserDefaults boolForKey:preference];
}
void EEHideFieldHint(void) { [watcher cancel]; }
void EEStopFieldHint(void) { [watcher stop]; watcher=nil; }
void EEStartFieldHint(void) {
    EEStopFieldHint();
    if (EEFieldHintEnabled() && AXIsProcessTrusted()) watcher=[EEFieldHintWatcher new];
}
void EEToggleFieldHint(void) {
    if (EEVaultOffline()) return;
    if (EEFieldHintEnabled()) {
        [NSUserDefaults.standardUserDefaults removeObjectForKey:preference];
        EEStopFieldHint();
        return;
    }
    NSAlert *alert=[NSAlert new];
    alert.messageText=@"点击输入框时提示用途？";
    alert.informativeText=@"使用辅助功能检查点击位置、控件类型和标识等元信息。提示在本机显示约 3 秒，不读取输入内容、不截图，也不向模型发送信息。敏感或无法识别的控件会跳过。";
    [alert addButtonWithTitle:@"取消"];
    [alert addButtonWithTitle:@"开启并检查权限"];
    if ([alert runModal]!=NSAlertSecondButtonReturn) return;
    NSDictionary *options=@{(__bridge NSString *)kAXTrustedCheckOptionPrompt:@YES};
    if (!AXIsProcessTrustedWithOptions((__bridge CFDictionaryRef)options)) {
        NSAlert *notice=[NSAlert new];
        notice.messageText=@"用途提示尚未开启";
        notice.informativeText=@"请在「系统设置 → 隐私与安全性 → 辅助功能」允许 EEVEE，然后再开启用途提示。";
        [notice runModal];
        return;
    }
    [NSUserDefaults.standardUserDefaults setBool:YES forKey:preference];
    EEStartFieldHint();
}

BOOL EETestFieldHint(void) {
    // Synthetic metadata and geometry only. Never install a monitor in tests.
    auto purpose=[](NSString *role,NSString *sub,NSString *key,NSString *placeholder,BOOL editable=YES) {
        return describe(@"com.example.Editor",role,sub,key,placeholder,editable,false);
    };
    if (![purpose(@"AXTextField",@"AXSearchField",@"",@"").firstObject isEqual:@"搜索框"] ||
        ![purpose(@"AXTextArea",@"",@"game-text-input",@"").firstObject isEqual:@"内嵌输入框"] ||
        purpose(@"AXTextArea",@"",@"game-text-input",@"验证码") ||
        ![purpose(@"AXTextArea",@"",@"messageInput",@"").firstObject isEqual:@"消息框"] ||
        ![purpose(@"AXTextField",@"",@"",@"邮件主题").firstObject isEqual:@"邮件主题"]) return NO;
    if (purpose(@"AXTextField",@"AXSecureTextField",@"search",@"") ||
        purpose(@"AXTextField",@"AXSearchField",@"authToken",@"") ||
        purpose(@"AXTextField",@"",@"search",@"验证码") ||
        purpose(@"AXTextField",@"",@"search",@"",NO) ||
        purpose(@"AXButton",@"",@"subject",@"") ||
        purpose(@"AXTextField",@"",@"custom",@"示例文本")) return NO;
    if (describe(@"com.apple.Safari",@"AXTextField",@"",@"urlbar-input",@"",true,false) ||
        !describe(@"com.apple.Safari",@"AXTextField",@"",@"urlbar-input",@"",true,true)) return NO;
    NSRect visible=NSMakeRect(-1440,20,1440,880), field=NSMakeRect(-92,30,76,25);
    NSRect popup=placement(field,NSMakePoint(-40,44),visible);
    return !NSIsEmptyRect(popup) && NSContainsRect(visible,popup) && !NSIntersectsRect(field,popup) &&
        NSIsEmptyRect(placement(field,NSMakePoint(-400,60),visible));
}
