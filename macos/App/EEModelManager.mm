#import "EEModelManager.h"
#import "EEModel.h"
#import "EEProvider.h"
#import "EEVault.h"
#import <AppKit/AppKit.h>

@interface EEManagerPage : NSView
@end
@implementation EEManagerPage
- (BOOL)isFlipped { return YES; }
@end

namespace {
constexpr CGFloat pageWidth=672;
NSTextField *label(NSView *v,NSString *text,CGFloat x,CGFloat y,CGFloat w,BOOL hint=NO) {
    NSTextField *l=[NSTextField labelWithString:text];
    l.frame=NSMakeRect(x,y,w,20);
    l.font=[NSFont systemFontOfSize:hint ? 12 : 13];
    l.textColor=hint ? NSColor.secondaryLabelColor : NSColor.labelColor;
    l.lineBreakMode=NSLineBreakByTruncatingTail;
    [v addSubview:l];
    return l;
}
void group(NSView *v,NSString *title,CGFloat y,CGFloat height) {
    NSBox *card=[[NSBox alloc] initWithFrame:NSMakeRect(12,y,pageWidth-24,height)];
    card.boxType=NSBoxCustom;
    card.titlePosition=NSNoTitle;
    card.borderColor=NSColor.separatorColor;
    card.fillColor=NSColor.controlBackgroundColor;
    card.cornerRadius=10;
    card.borderWidth=1;
    [v addSubview:card];
    label(v,title,28,y+12,170).font=[NSFont systemFontOfSize:14 weight:NSFontWeightSemibold];
}
NSButton *button(NSView *v,NSString *title,id target,SEL action,CGFloat x,CGFloat y,CGFloat w,BOOL check=NO) {
    NSButton *b=check ? [NSButton checkboxWithTitle:title target:target action:action] :
                         [NSButton buttonWithTitle:title target:target action:action];
    b.frame=NSMakeRect(x,y,w,check ? 23 : 32);
    [v addSubview:b];
    return b;
}
NSTextField *edit(NSView *v,NSString *title,id<NSTextFieldDelegate> target,CGFloat x,CGFloat y,CGFloat w,BOOL secret=NO) {
    NSTextField *f=secret ? [NSSecureTextField new] : [NSTextField new];
    f.frame=NSMakeRect(x,y,w,24);
    f.accessibilityLabel=title;
    f.usesSingleLineMode=YES;
    [(NSTextFieldCell *)f.cell setScrollable:YES];
    f.delegate=target;
    [v addSubview:f];
    return f;
}
NSPopUpButton *popup(NSView *v,NSString *title,id target,SEL action,CGFloat x,CGFloat y,CGFloat w) {
    NSPopUpButton *p=[[NSPopUpButton alloc] initWithFrame:NSMakeRect(x,y,w,26) pullsDown:NO];
    p.autoenablesItems=NO;
    p.accessibilityLabel=title;
    p.target=target;
    p.action=action;
    [v addSubview:p];
    return p;
}
void option(NSPopUpButton *p,NSString *title,id value) {
    NSMenuItem *item=[[NSMenuItem alloc] initWithTitle:title action:nullptr keyEquivalent:@""];
    item.representedObject=value;
    item.toolTip=title;
    [p.menu addItem:item];
    if (p.numberOfItems==1) [p selectItemAtIndex:0];
}
BOOL selectValue(NSPopUpButton *p,NSString *value) {
    for (NSInteger i=0; i<p.numberOfItems; ++i) {
        if (![[p itemAtIndex:i].representedObject isEqual:value]) continue;
        [p selectItemAtIndex:i];
        return YES;
    }
    return NO;
}
NSString *selected(NSPopUpButton *p) {
    id value=p.selectedItem.representedObject;
    return [value isKindOfClass:NSString.class] ? value : @"";
}
BOOL checked(NSButton *b) { return b.state==NSControlStateValueOn; }
NSString *clean(NSString *s) { return [s stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet] ?: @""; }
NSDictionary *lookup(NSArray<NSDictionary *> *rows,NSString *uid) {
    for (NSDictionary *r in rows) if ([r[@"id"] isEqual:uid]) return r;
    return nil;
}
NSString *normalizedModel(NSString *provider,NSString *uid) {
    return [provider isEqual:@"aioa"] && [uid isEqual:@"AIOA"] ? @"" : uid ?: @"";
}
NSString *modelID(NSDictionary *row) { return normalizedModel(row[@"provider"],row[@"model"]); }
NSString *destination(NSDictionary *row) {
    if (!row) return @"原连接不可用";
    if ([row[@"invalid"] boolValue]) return @"Codex · 配置不可用，请重新保存";
    NSString *host=[NSURL URLWithString:row[@"endpoint"] ?: @""].host;
    return [NSString stringWithFormat:@"%@ · %@ · %@",row[@"name"],host ?: @"本机登录",modelID(row).length ? modelID(row) : @"默认模型"];
}
NSString *connectionTitle(NSDictionary *row,NSArray *rows) {
    // Distinguish connections with identical names, services and models in both tabs.
    if (!row) return destination(nil);
    return [NSString stringWithFormat:@"%lu. %@",(unsigned long)[rows indexOfObject:row]+1,destination(row)];
}
NSString *entryTitle(NSDictionary *entry) {
    NSString *name=entry[@"name"], *uid=entry[@"id"];
    return !name.length || [name isEqual:uid] ? uid : [NSString stringWithFormat:@"%@ · %@",name,uid];
}
// Defaults are a separate primary-connection choice. Only real model IDs
// (including previously saved manual IDs) can appear in the role picker.
void addModels(NSPopUpButton *menu,NSDictionary *connection,NSArray *entries,NSString *provider) {
    NSMutableSet *known=[NSMutableSet set];
    for (NSDictionary *entry in entries) {
        NSString *uid=normalizedModel(provider,entry[@"id"]);
        if (!uid.length || [known containsObject:uid]) continue;
        [known addObject:uid];
        option(menu,entryTitle(entry),uid);
    }
    NSString *current=modelID(connection);
    if (current.length && ![known containsObject:current])
        option(menu,[@"已保存 · " stringByAppendingString:current],current);
    for (NSDictionary *settings in connection[@"modelOptions"]) {
        NSString *uid=normalizedModel(provider,settings[@"model"]);
        if (!uid.length || [uid isEqual:current] || [known containsObject:uid]) continue;
        [known addObject:uid];
        option(menu,[@"已保存 · " stringByAppendingString:uid],uid);
    }
}
NSArray *legacyLevels(NSString *provider,NSString *model) {
    if ([provider isEqual:@"codex"]) return @[@"low",@"medium",@"high",@"ultra"];
    if ([provider isEqual:@"deepseek"] && [model isEqual:@"deepseek-v4-pro"]) return @[@"low",@"high",@"max"];
    return @[];
}
BOOL needsCodexLogin(NSString *primary,NSDictionary *roles) {
    if (!roles.count || (roles.count==1 && roles[@"primaryVisionOnly"])) return NO;
    if ([primary isEqual:@"codex"]) return YES;
    for (NSString *role in @[@"vision",@"team",@"review"]) if ([roles[role][@"id"] isEqual:@"codex"]) return YES;
    return NO;
}
NSNumber *imageInput(NSDictionary *connection,NSString *uid,NSDictionary *settings) {
    if ([settings[@"images"] isEqual:@"yes"]) return @YES;
    if ([settings[@"images"] isEqual:@"no"]) return @NO;
    NSNumber *value=lookup(connection[@"catalog"],uid)[@"images"];
    if (!value && [uid isEqual:@"deepseek-v4-pro"] && [connection[@"provider"] isEqual:@"deepseek"]) return @NO;
    return value;
}
NSArray<NSString *> *parseLevels(NSString *s) {
    if (!clean(s).length) return @[];
    NSMutableArray *values=[NSMutableArray array];
    for (NSString *part in [s componentsSeparatedByCharactersInSet:[NSCharacterSet characterSetWithCharactersInString:@",，"]]) {
        NSString *v=clean(part);
        [values addObject:v];
    }
    return [EEProvider validatedEfforts:values];
}
void effortOptions(NSPopUpButton *p,NSArray *values,NSString *value,NSString *fallback) {
    [p removeAllItems];
    option(p,fallback,@"");
    for (NSString *v in values) option(p,v,v);
    selectValue(p,value ?: @"");
    p.enabled=values.count>0;
}
}

// The role editor holds only public connection descriptors. A changed target or
// information scope always requires a fresh confirmation before it can be saved.
@interface EEManagerRole : NSObject <NSTextFieldDelegate>
@property(nonatomic,copy) void (^onChange)(void);
- (instancetype)initWithPage:(NSView *)page role:(NSString *)role title:(NSString *)title
                      detail:(NSString *)detail fallback:(NSString *)fallback top:(CGFloat)y;
- (void)load:(NSDictionary *)choice connections:(NSArray *)rows;
- (BOOL)collect:(NSMutableDictionary *)settings problem:(NSString **)problem;
- (BOOL)checkTargets:(NSArray *)rows;
- (BOOL)check;
@end

@implementation EEManagerRole {
    NSString *_role, *_title, *_fallback;
    NSArray *_connections;
    NSPopUpButton *_connection, *_models, *_effort;
    NSTextField *_model;
    NSButton *_consent, *_includeImages;
}
- (instancetype)initWithPage:(NSView *)page role:(NSString *)role title:(NSString *)title
                      detail:(NSString *)detail fallback:(NSString *)fallback top:(CGFloat)y {
    if (!(self=[super init])) return nil;
    _role=role; _title=title; _fallback=fallback;
    BOOL review=[role isEqual:@"review"];
    BOOL vision=[role isEqual:@"vision"];
    group(page,title,y,review || vision ? 186 : 156);
    label(page,detail,163,y+14,481,YES);
    label(page,@"连接",28,y+48,52);
    _connection=popup(page,[title stringByAppendingString:@"连接"],self,@selector(pickConnection:),82,y+43,306);
    _models=popup(page,[title stringByAppendingString:@"子模型"],self,@selector(pickModel:),398,y+43,248);
    label(page,@"模型 ID",28,y+82,54);
    _model=edit(page,[title stringByAppendingString:@"模型 ID"],self,86,y+79,302);
    _model.placeholderString=@"请选择或输入具体模型 ID";
    label(page,@"思考",404,y+82,46);
    _effort=popup(page,[title stringByAppendingString:@"思考强度"],self,@selector(requireConsent:),448,y+78,198);
    if (review || vision) {
        _includeImages=button(page,vision ?
            @"允许助手同时接收本轮独立问题，聚焦相关画面。不附历史、文字附件或任务资料。" :
            @"允许复核带图指令的文字草稿，草稿可能包含图中信息。原图不会转发。",self,
                              @selector(requireConsent:),28,y+112,612,YES);
    }
    _consent=button(page,@"",self,@selector(didChange:),28,y+(review || vision ? 145 : 115),612,YES);
    return self;
}
- (NSDictionary *)connection {
    NSDictionary *row=lookup(_connections,selected(_connection));
    return [row[@"invalid"] boolValue] ? nil : row;
}
- (void)didChange:(id)sender { if (_onChange) _onChange(); }
- (void)requireConsent:(id)sender {
    _consent.state=NSControlStateValueOff;
    [self didChange:sender];
}
- (void)updateEffort:(NSString *)value {
    NSDictionary *row=self.connection;
    NSString *uid=normalizedModel(row[@"provider"],clean(_model.stringValue));
    BOOL concrete=row && uid.length;
    NSDictionary *settings=concrete ? [EEModel optionsForConnection:row model:uid] : nil;
    NSArray *levels=settings[@"efforts"] ?: lookup(row[@"catalog"],uid)[@"efforts"] ?: legacyLevels(row[@"provider"],uid);
    effortOptions(_effort,concrete ? levels : @[],value,@"跟随服务默认");
    BOOL blocked=[_role isEqual:@"vision"] && [imageInput(row,uid,settings) isEqual:@NO];
    _consent.enabled=concrete && !blocked;
    _consent.title=[selected(_connection) isEqual:@"eevee:primary"] ? @"只由当前主模型处理图片。若仅支持文字，手动图片将被拒绝。" :
        !row ? @"未启用独立协作连接" : !concrete ? @"协作需要指定具体模型，请从目录选择或输入 ID。" :
        blocked ? @"所选模型仅支持文字，请改选支持图片的模型。" :
        [NSString stringWithFormat:@"允许「%@」将上述资料发送给所选模型，可能产生额外费用。",_title];
    _consent.toolTip=row ? connectionTitle(row,_connections) : nil;
    [_consent setAccessibilityLabel:_consent.title];
    _includeImages.enabled=concrete && !blocked;
    _includeImages.state=NSControlStateValueOff;
    [self requireConsent:nil];
}
- (void)controlTextDidChange:(NSNotification *)notification {
    [self updateEffort:@""];
}
- (void)pickModel:(id)sender {
    BOOL manual=_models.selectedItem.representedObject==NSNull.null;
    _model.enabled=manual;
    _model.stringValue=manual ? @"" : selected(_models);
    [self updateEffort:@""];
    if (manual && sender) [_model.window makeFirstResponder:_model];
}
- (void)pickConnection:(id)sender {
    NSDictionary *row=self.connection;
    [_models removeAllItems];
    if (row) {
        addModels(_models,row,row[@"catalog"],row[@"provider"]);
        option(_models,@"手动填写 ID",NSNull.null);
        if (!selectValue(_models,modelID(row))) [_models selectItemAtIndex:_models.numberOfItems-1];
    } else option(_models,@"请先选择连接",@"");
    _models.enabled=row!=nil;
    [self pickModel:nil];
}
- (void)load:(NSDictionary *)choice connections:(NSArray *)rows {
    _connections=rows;
    [_connection removeAllItems];
    option(_connection,_fallback,@"");
    if ([_role isEqual:@"vision"]) option(_connection,@"仅当前模型",@"eevee:primary");
    for (NSDictionary *row in rows)
        if (![row[@"invalid"] boolValue]) option(_connection,connectionTitle(row,rows),row[@"id"]);
    NSString *identifier=choice[@"id"];
    if (identifier.length && !selectValue(_connection,identifier)) {
        option(_connection,@"原连接不可用，请重新选择",identifier);
        selectValue(_connection,identifier);
    }
    [self pickConnection:nil];
    if (!self.connection) return;
    NSString *uid=normalizedModel(self.connection[@"provider"],choice[@"model"]);
    if (!selectValue(_models,uid)) [_models selectItemAtIndex:_models.numberOfItems-1];
    _model.enabled=_models.selectedItem.representedObject==NSNull.null;
    _model.stringValue=uid;
    [self updateEffort:choice[@"effort"]];
    BOOL valid=_consent.enabled && [choice[@"consent"] boolValue] && [selected(_effort) isEqual:choice[@"effort"] ?: @""];
    NSString *optionKey=[_role isEqual:@"vision"] ? @"includeQuestion" : @"includeImageDraft";
    if (valid && [choice[optionKey] isEqual:@YES])
        _includeImages.state=NSControlStateValueOn;
    if (valid) _consent.state=NSControlStateValueOn;
}
- (BOOL)collect:(NSMutableDictionary *)settings problem:(NSString **)problem {
    if ([_role isEqual:@"vision"] && [selected(_connection) isEqual:@"eevee:primary"]) {
        settings[@"primaryVisionOnly"]=@YES;
        return YES;
    }
    if (!selected(_connection).length) return YES;
    NSString *uid=normalizedModel(self.connection[@"provider"],clean(_model.stringValue));
    if (!self.connection || !uid.length || !_consent.enabled || !checked(_consent)) {
        *problem=[NSString stringWithFormat:@"请核对「%@」的接收方并勾选授权，或选择首项取消分工。",_title];
        return NO;
    }
    NSMutableDictionary *choice=[@{@"id":selected(_connection),@"model":uid,
        @"effort":selected(_effort),@"consent":@YES} mutableCopy];
    NSString *optionKey=[_role isEqual:@"vision"] ? @"includeQuestion" : @"includeImageDraft";
    if (_includeImages) choice[optionKey]=@(checked(_includeImages));
    choice[@"identity"]=self.connection[@"identity"];
    settings[_role]=choice.copy;
    return YES;
}
- (BOOL)checkTargets:(NSArray *)rows {
    if ([_role isEqual:@"vision"]) {
        [self load:@{@"id":@"eevee:primary"} connections:rows];
        NSMutableDictionary *mode=[NSMutableDictionary dictionary];
        NSString *issue=nil;
        if (_consent.enabled || _model.enabled || ![self collect:mode problem:&issue] ||
            ![mode[@"primaryVisionOnly"] isEqual:@YES] || mode[@"vision"]) return NO;
    }
    [self load:@{@"id":@"business",@"model":@"",@"consent":@YES} connections:rows];
    if (_consent.enabled || checked(_consent) || !_model.enabled || _model.stringValue.length ||
        selectValue(_connection,@"codex") || selectValue(_models,@"") || selectValue(_models,@"AIOA")) return NO;
    if (!selectValue(_models,@"specific")) return NO;
    [self pickModel:nil];
    if (!selectValue(_effort,@"careful") || !_consent.enabled || checked(_consent)) return NO;
    if (!selectValue(_models,@"text")) return NO;
    [self pickModel:nil];
    return !_effort.enabled && _consent.enabled==![_role isEqual:@"vision"];
}
- (BOOL)check {
    NSString *problem=nil;
    NSMutableDictionary *out=[NSMutableDictionary dictionary];
    if (![self collect:out problem:&problem] || ![out[_role][@"model"] isEqual:@"visible"]) return NO;
    if ([_role isEqual:@"vision"] && (![out[_role][@"includeQuestion"] isEqual:@YES] || out[_role][@"includeImageDraft"])) return NO;
    selectValue(_models,@"text");
    [self pickModel:nil];
    if (checked(_consent) || [self collect:out problem:&problem] || checked(_includeImages)) return NO;
    if ([_role isEqual:@"vision"] && _consent.enabled) return NO;
    selectValue(_connection,@"");
    [self pickConnection:nil];
    return !_consent.enabled && !_model.enabled && !_effort.enabled;
}
@end

@interface EEManagerWindow : NSWindowController <NSWindowDelegate,NSTextFieldDelegate>
- (void)open:(BOOL)newConnection;
- (BOOL)check;
@end

namespace {
EEManagerWindow *manager;
NSArray *providers() { return @[@"codex",@"openai",@"deepseek",@"compatible",@"aioa"]; }
NSArray *services() { return @[@"Codex",@"OpenAI",@"DeepSeek",@"兼容 API",@"AIOA"]; }
NSString *service(NSString *provider) {
    NSUInteger i=[providers() indexOfObject:provider];
    return i<services().count ? services()[i] : @"兼容 API";
}
NSString *preset(NSString *provider) {
    if ([provider isEqual:@"openai"]) return @"https://api.openai.com/v1/chat/completions";
    if ([provider isEqual:@"deepseek"]) return @"https://api.deepseek.com/chat/completions";
    return @"";
}
NSArray<NSString *> *directoryKinds(NSString *kind) {
    return [kind isEqual:@"aioa"] ? @[@"models",@"connectors",@"experts"] : @[@"models"];
}
BOOL canReadDirectory(NSDictionary *source,NSString *secret,BOOL saved) {
    NSString *provider=source[@"provider"];
    if ([provider isEqual:@"codex"]) return saved && !secret.length;
    NSString *key=clean(secret);
    if (!key.length && !saved) return NO;
    if (key.length>4096 || [key rangeOfString:@"[^!-~]" options:NSRegularExpressionSearch].location!=NSNotFound) return NO;
    if ([provider isEqual:@"aioa"] && ![source[@"endpoint"] hasSuffix:@"/v1/responses"]) return NO;
    return [EEProvider catalogURL:source]!=nil;
}
BOOL toolUnavailable(NSArray *directory,NSString *uid) {
    if (!directory || !uid.length) return NO;
    NSDictionary *entry=lookup(directory,uid);
    return !entry || [entry[@"enabled"] isEqual:@NO];
}
}

@implementation EEManagerWindow {
    NSSegmentedControl *_tabs;
    NSScrollView *_scroll;
    EEManagerPage *_main, *_roles;
    NSTextField *_active, *_status, *_name, *_endpoint, *_key, *_model, *_levels, *_features, *_hint;
    NSPopUpButton *_connections, *_provider, *_catalog, *_images, *_instruction, *_chat, *_manual;
    NSButton *_save, *_test, *_cancel, *_revoke, *_enable, *_remove, *_refresh, *_manualModel, *_manualLevels;
    NSButton *_business, *_stream, *_summary;
    NSButton *_accountChanged;
    NSTextField *_keyHint;
    NSPopUpButton *_experts, *_connectors;
    NSArray<EEManagerRole *> *_editors;
    NSArray<NSView *> *_businessControls;
    NSArray<NSDictionary *> *_rows, *_entries;
    NSArray<NSDictionary *> *_connectorRows, *_expertRows;
    NSMutableSet *_connected;
    NSDictionary *_editing;
    NSString *_activeID;
    id _operation;
    NSMutableArray *_catalogOperations;
    NSMutableSet<NSString *> *_pendingKinds;
    NSMutableArray<NSString *> *_reports;
    BOOL _catalogIssue;
    NSUInteger _generation;
    BOOL _updating;
}
- (instancetype)init {
    NSWindowStyleMask style=NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskResizable|NSWindowStyleMaskMiniaturizable;
    NSRect screen=NSScreen.mainScreen.visibleFrame;
    NSSize available=[NSWindow contentRectForFrameRect:screen styleMask:style].size;
    NSSize size=NSMakeSize(MIN(700,available.width),MIN(734,available.height));
    NSWindow *w=[[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,size.width,size.height) styleMask:style
        backing:NSBackingStoreBuffered defer:NO];
    if (!(self=[super initWithWindow:w])) return nil;
    w.title=@"EEVEE · 模型管理器";
    w.contentMinSize=NSMakeSize(size.width,MIN(396,size.height));
    w.contentMaxSize=NSMakeSize(size.width,MAX(size.height,884));
    w.sharingType=NSWindowSharingNone;
    w.restorable=NO;
    w.releasedWhenClosed=NO;
    NSView *base=w.contentView;
    _tabs=[NSSegmentedControl segmentedControlWithLabels:@[@"模型连接",@"多模型协作"]
        trackingMode:NSSegmentSwitchTrackingSelectOne target:self action:@selector(changePage:)];
    _tabs.selectedSegment=0;
    [base addSubview:_tabs];
    _active=label(base,@"",0,0,400);
    _scroll=[[NSScrollView alloc] initWithFrame:NSZeroRect];
    _scroll.hasVerticalScroller=YES;
    _scroll.hasHorizontalScroller=YES;
    _scroll.autohidesScrollers=YES;
    _scroll.drawsBackground=NO;
    _scroll.borderType=NSNoBorder;
    [base addSubview:_scroll];
    _main=[[EEManagerPage alloc] initWithFrame:NSMakeRect(0,0,pageWidth,890)];
    _roles=[[EEManagerPage alloc] initWithFrame:NSMakeRect(0,0,pageWidth,626)];
    [self buildConnections];
    [self buildRoles];
    _status=[NSTextField wrappingLabelWithString:@""];
    _status.font=[NSFont systemFontOfSize:12];
    [base addSubview:_status];
    _save=button(base,@"保存并启用",self,@selector(save:),0,0,126);
    _save.keyEquivalent=@"s";
    _save.keyEquivalentModifierMask=NSEventModifierFlagCommand;
    _save.bezelColor=NSColor.controlAccentColor;
    _cancel=button(base,@"停止",self,@selector(cancel:),0,0,84);
    _test=button(base,@"测试连接",self,@selector(probe:),0,0,100);
    _test.toolTip=@"发送一条不含个人资料的测试短句，可能产生费用。";
    _revoke=button(base,@"撤销协作授权",self,@selector(revoke:),0,0,128);
    w.delegate=self;
    [self layoutWindow];
    [w center];
    return self;
}
- (void)windowDidResize:(NSNotification *)notification { [self layoutWindow]; }
- (void)layoutWindow {
    NSSize size=self.window.contentView.bounds.size;
    _tabs.frame=NSMakeRect(14,size.height-38,220,28);
    _active.frame=NSMakeRect(246,size.height-34,MAX(0,size.width-264),20);
    _scroll.frame=NSMakeRect(0,70,size.width,MAX(0,size.height-118));
    _status.frame=NSMakeRect(18,6,MAX(0,size.width-290),54);
    _save.frame=NSMakeRect(size.width-140,16,126,32);
    _test.frame=NSMakeRect(size.width-244,16,100,32);
    _cancel.frame=_tabs.selectedSegment==1 ? _save.frame : NSMakeRect(size.width-230,16,84,32);
    _revoke.frame=NSMakeRect(size.width-270,16,128,32);
}
- (void)buildConnections {
    _connections=popup(_main,@"已保存的连接",self,@selector(switchRow:),10,12,374);
    button(_main,@"＋ 新增",self,@selector(add:),386,9,94);
    _remove=button(_main,@"删除",self,@selector(remove:),479,9,73);
    _enable=button(_main,@"启用所选",self,@selector(enable:),552,9,110);
    group(_main,@"服务与凭据",48,181);
    _hint=label(_main,@"",166,62,478,YES);
    label(_main,@"服务",28,96,64);
    _provider=popup(_main,@"服务",self,@selector(changeProvider:),98,91,162);
    label(_main,@"连接名称",272,96,66);
    _name=edit(_main,@"连接名称",self,342,92,300);
    label(_main,@"完整地址",28,132,72);
    _endpoint=edit(_main,@"完整 HTTPS 接口地址",self,102,128,540);
    label(_main,@"API 密钥",28,168,72);
    _key=edit(_main,@"API 密钥",self,102,164,540,YES);
    _keyHint=label(_main,@"密钥保存在本机钥匙串，填好后自动读取目录。测试连接会发送短句，可能产生费用。",28,198,614,YES);
    _accountChanged=button(_main,@"我已更换 Codex 登录账号。保存后重新授权，保留本机原有资料。",self,
        @selector(changedAccount:),28,195,614,YES);

    group(_main,@"模型与能力",241,173);
    label(_main,@"刷新后按 ID 保留所选项。没有目录时可手动填写。",167,255,470,YES);
    label(_main,@"模型目录",28,290,72);
    _catalog=popup(_main,@"模型目录",self,@selector(pickModel:),98,285,425);
    _refresh=button(_main,@"刷新目录",self,@selector(refresh:),527,282,118);
    _manualModel=button(_main,@"手动填写 ID",self,@selector(toggleManual:),28,321,132,YES);
    _model=edit(_main,@"模型 ID",self,160,320,482);
    label(_main,@"图片输入",28,361,72);
    _images=popup(_main,@"当前模型的图片输入",self,@selector(changeImage:),98,356,211);
    option(_images,@"自动判断",@"auto");
    option(_images,@"仅文字",@"no");
    option(_images,@"支持图片",@"yes");
    _features=label(_main,@"",322,361,320,YES);
    label(_main,@"图片与思考设置按模型分别保存。仅文字模型可在「多模型协作」中指定识图助手。",28,389,614,YES);

    group(_main,@"思考强度",425,159);
    label(_main,@"档位越高，等待时间和费用可能增加。",167,438,476,YES);
    _manualLevels=button(_main,@"手动设置档位",self,@selector(toggleLevels:),28,470,132,YES);
    _levels=edit(_main,@"思考档位参数",self,161,469,481);
    _levels.placeholderString=@"从低到高用逗号分隔，最多 20 项。留空表示不支持。";
    label(_main,@"输入法指令",30,508,158);
    label(_main,@"独立聊天",236,508,159);
    label(_main,@"DeepSeek 手动补全",443,508,195);
    _instruction=popup(_main,@"指令思考强度",self,nullptr,26,533,189);
    _chat=popup(_main,@"独立聊天思考强度",self,nullptr,232,533,189);
    _manual=popup(_main,@"手动补全思考强度",self,nullptr,439,533,207);
    for (NSString *v in @[@"关闭思考",@"轻量",@"深度",@"最高（Max）"]) option(_manual,v,v);

    NSUInteger first=_main.subviews.count;
    group(_main,@"业务工具",596,202);
    label(_main,@"仅供主动发起的独立聊天使用。连接测试和协作助手不会使用。",167,609,479,YES);
    label(_main,@"连接器",28,646,72);
    _connectors=popup(_main,@"连接器，可选择多项",self,@selector(toggleConnector:),98,641,411);
    button(_main,@"读取连接器",self,@selector(refresh:),513,638,132).tag=1;
    label(_main,@"专家",28,685,72);
    _experts=popup(_main,@"专家",self,@selector(changeBusiness:),98,680,411);
    button(_main,@"读取专家",self,@selector(refresh:),513,677,132).tag=2;
    _business=button(_main,@"我允许本连接在主动提问时调用所选连接器和专家。",self,nullptr,28,721,608,YES);
    label(_main,@"更改选择后请重新确认。取消勾选并保存即可停用这些工具。",28,760,614,YES);
    group(_main,@"独立聊天",810,66);
    _stream=button(_main,@"流式输出",self,nullptr,167,822,126,YES);
    _summary=button(_main,@"显示思考摘要",self,nullptr,312,822,172,YES);
    _stream.toolTip=@"逐步显示回复。关闭后等待完整正文。";
    _summary.toolTip=@"仅展示服务端提供的摘要，不会随正文复制或发送给后续提问。";
    label(_main,@"部分模型不提供思考摘要。",167,849,470,YES);
    _businessControls=[_main.subviews subarrayWithRange:NSMakeRange(first,_main.subviews.count-first)];
}
- (void)buildRoles {
    label(_roles,@"协作授权只对当前主连接生效。变更接收方或传递的内容后，请重新确认。",20,11,637);
    label(_roles,@"先在「模型连接」保存所需连接并启用主模型。要停用单个角色，请选其首项并保存。",20,35,637,YES);
    _editors=@[
        [[EEManagerRole alloc] initWithPage:_roles role:@"vision" title:@"识图助手"
            detail:@"默认只发送图片。选「仅当前模型」关闭辅助识图。" fallback:@"自动 · 使用主模型的识图方式" top:62],
        [[EEManagerRole alloc] initWithPage:_roles role:@"review" title:@"回答复核"
            detail:@"接收问题和草稿。团队复核还会收到计划和模块代码。" fallback:@"关闭复核" top:260],
        [[EEManagerRole alloc] initWithPage:_roles role:@"team" title:@"团队开发"
            detail:@"接收开发计划、接口和模块代码。主模型负责规划。" fallback:@"跟随主模型" top:458]
    ];
    __weak EEManagerWindow *weak=self;
    for (EEManagerRole *editor in _editors) editor.onChange=^{
        EEManagerWindow *owner=weak;
        if (!owner || owner->_cancel.hidden || owner->_tabs.selectedSegment!=1) return;
        [owner stop];
        [owner report:@"协作设置已更改，已停止核对。请重新保存。" error:NO];
    };
}
- (void)report:(NSString *)message error:(BOOL)error {
    _status.stringValue=message ?: @"";
    _status.toolTip=message;
    _status.textColor=error ? NSColor.systemRedColor : NSColor.secondaryLabelColor;
}
- (BOOL)activeAvailable {
    NSDictionary *row=lookup(_rows,_activeID);
    return row && ![row[@"invalid"] boolValue];
}
- (void)stop {
    ++_generation;
    for (id operation in _catalogOperations) [operation cancel];
    _catalogOperations=nil;
    _pendingKinds=nil;
    _reports=nil;
    [_operation cancel];
    _operation=nil;
    _cancel.hidden=YES;
    _test.hidden=_tabs.selectedSegment!=0;
    _save.enabled=_tabs.selectedSegment!=1 || self.activeAvailable;
    _save.hidden=NO;
}
- (void)cancel:(id)sender {
    [self stop];
    [self report:_tabs.selectedSegment==1 ? @"已停止核对，协作更改未保存。" : @"请求已停止。已有模型和目录保持不变。" error:NO];
}
- (void)changePage:(id)sender {
    [self.window makeFirstResponder:nil];
    [self stop];
    BOOL roles=_tabs.selectedSegment==1;
    _scroll.documentView=roles ? _roles : _main;
    [_scroll.documentView scrollPoint:NSZeroPoint];
    _save.title=roles ? @"保存协作设置" : [_editing[@"invalid"] boolValue] ? @"重新保存并启用" : @"保存并启用";
    _revoke.hidden=!roles;
    _revoke.enabled=self.activeAvailable;
    if (roles && !self.activeAvailable) {
        [self report:@"当前主连接不可用，请先在「模型连接」选择可用连接或重新保存。" error:YES];
        return;
    }
    [self report:roles ? @"当前页的更改需单独保存。共享前请核对接收方及费用。" :
        @"保存并启用会切换当前连接。更换模型或密钥后需要重新授权。" error:NO];
    if (!roles && sender) [self scheduleDirectory];
}

- (NSDictionary *)matchingConnection {
    if ([_editing[@"invalid"] boolValue] || _key.stringValue.length ||
        ![selected(_provider) isEqual:_editing[@"provider"]] || ![clean(_endpoint.stringValue) isEqual:_editing[@"endpoint"]])
        return nil;
    return _editing;
}
- (NSString *)modelSelection { return normalizedModel(selected(_provider),clean(_model.stringValue)); }
- (void)showChoices {
    NSString *uid=self.modelSelection;
    NSString *kind=selected(_provider);
    [_catalog removeAllItems];
    BOOL defaultModel=[kind isEqual:@"codex"] || [kind isEqual:@"aioa"];
    if (defaultModel) option(_catalog,@"服务默认模型",@"");
    addModels(_catalog,self.matchingConnection,_entries,kind);
    if (uid.length && !selectValue(_catalog,uid)) option(_catalog,[@"保留当前 ID · " stringByAppendingString:uid],uid);
    if (!uid.length && !defaultModel) {
        option(_catalog,@"请选择模型或手动输入",@"");
        _manualModel.state=NSControlStateValueOn;
    }
    selectValue(_catalog,uid);
    _model.enabled=checked(_manualModel);
}
- (NSArray *)dynamicLevels {
    if (checked(_manualLevels)) return parseLevels(_levels.stringValue);
    return lookup(_entries,self.modelSelection)[@"efforts"];
}
- (void)changeImage:(id)sender { [self showLevels:nil]; }
- (void)showLevels:(NSDictionary *)saved {
    NSString *kind=selected(_provider), *uid=self.modelSelection;
    NSArray *legacy=legacyLevels(kind,uid);
    NSArray *dynamic=self.dynamicLevels;
    if (!checked(_manualLevels)) _levels.stringValue=[dynamic componentsJoinedByString:@", "] ?: @"";
    _levels.enabled=checked(_manualLevels);
    NSArray *levels=dynamic ?: legacy;
    BOOL codex=[kind isEqual:@"codex"];
    BOOL pair=[kind isEqual:@"deepseek"] && [uid isEqual:@"deepseek-v4-pro"] && !dynamic &&
        !checked(_manualLevels) && [selected(_images) isEqual:@"auto"] && !lookup(_entries,uid)[@"images"] &&
        [@[@"https://api.deepseek.com/chat/completions",@"https://api.deepseek.com/v1/chat/completions"]
            containsObject:clean(_endpoint.stringValue)];
    if (pair) {
        NSDictionary *connection=self.matchingConnection;
        NSDictionary *flash=connection ? [EEModel optionsForConnection:connection model:@"deepseek-flash"] : nil;
        NSDictionary *entry=lookup(_entries,@"deepseek-flash");
        pair=!entry[@"images"] && !entry[@"efforts"] && !flash[@"efforts"] &&
            (!flash[@"images"] || [flash[@"images"] isEqual:@"auto"]);
    }
    NSString *fallback=dynamic ? @"模型默认" : codex ? @"自动" : pair ? @"关闭思考" : @"服务默认";
    for (NSString *scene in @[@"instruction",@"chat"]) {
        NSPopUpButton *menu=[scene isEqual:@"chat"] ? _chat : _instruction;
        NSString *prior=selected(menu);
        if (saved) {
            prior=saved[[scene stringByAppendingString:@"Effort"]];
            if (!prior) {
                NSInteger index=[saved[scene] integerValue];
                if (codex && !saved[scene] && saved.count && [uid isEqual:modelID(_editing)])
                    index=[EEModel codexThinkingForChat:menu==_chat];
                prior=index>0 && index<=(NSInteger)legacy.count ? legacy[index-1] : @"";
            }
        }
        effortOptions(menu,levels,prior,fallback);
    }
    _manual.enabled=pair;
}
- (void)showCapabilities:(BOOL)reset {
    NSString *uid=self.modelSelection;
    NSDictionary *entry=lookup(_entries,uid);
    NSString *imageHint=entry[@"images"] ? ([entry[@"images"] boolValue] ? @"支持图片" : @"仅文字") : @"未声明图片能力";
    NSString *effortHint=entry[@"efforts"] ? [NSString stringWithFormat:@"%lu 个思考档位",(unsigned long)[entry[@"efforts"] count]] : @"未声明档位";
    _features.stringValue=!uid.length && ([selected(_provider) isEqual:@"codex"] || [selected(_provider) isEqual:@"aioa"]) ?
        @"服务默认模型 · 单独保存设置" : [NSString stringWithFormat:@"目录 · %@ · %@",imageHint,effortHint];
    NSDictionary *saved=nil;
    if (reset) {
        NSDictionary *row=self.matchingConnection;
        saved=row ? [EEModel optionsForConnection:row model:uid] : @{};
        selectValue(_images,saved[@"images"] ?: @"auto");
        _manualLevels.state=saved[@"efforts"] ? NSControlStateValueOn : NSControlStateValueOff;
        _levels.stringValue=[saved[@"efforts"] componentsJoinedByString:@", "] ?: @"";
        [_manual selectItemAtIndex:MAX(0,MIN(3,[saved[@"manual"] integerValue]))];
    }
    [self showLevels:saved];
}
- (void)pickModel:(id)sender {
    if (_operation) [self stop];
    _manualModel.state=NSControlStateValueOff;
    _model.enabled=NO;
    _model.stringValue=selected(_catalog);
    [self showCapabilities:YES];
    _business.state=NSControlStateValueOff;
}
- (void)toggleManual:(id)sender {
    if (_operation) [self stop];
    _model.enabled=checked(_manualModel);
    if (_model.enabled) [self.window makeFirstResponder:_model];
    else [self pickModel:nil];
}
- (void)toggleLevels:(id)sender {
    if (_operation) [self stop];
    [self showLevels:nil];
    if (_levels.enabled) [self.window makeFirstResponder:_levels];
}
- (void)showConnectors:(NSArray *)list {
    [_connectors removeAllItems];
    option(_connectors,@"",@"");
    NSMutableSet *missing=_connected.mutableCopy;
    for (NSDictionary *r in list) {
        NSString *title=entryTitle(r);
        if ([r[@"enabled"] isEqual:@NO]) title=[@"不可用 · " stringByAppendingString:title];
        option(_connectors,title,r[@"id"]);
        [_connectors.lastItem setEnabled:![r[@"enabled"] isEqual:@NO] || [_connected containsObject:r[@"id"]]];
        [missing removeObject:r[@"id"]];
    }
    for (NSString *uid in missing) option(_connectors,_connectorRows ? [@"不可用 · " stringByAppendingString:uid] : uid,uid);
    [self markConnectors];
}
- (void)markConnectors {
    for (NSMenuItem *item in _connectors.itemArray) {
        if (![item.representedObject length]) continue;
        item.title=[([_connected containsObject:item.representedObject] ? @"✓  " : @"　 ") stringByAppendingString:item.toolTip];
    }
    [_connectors itemAtIndex:0].title=[NSString stringWithFormat:@"已选 %lu 项 · 点选可添加或移除",(unsigned long)_connected.count];
    [_connectors selectItemAtIndex:0];
}
- (void)toggleConnector:(id)sender {
    NSString *uid=selected(_connectors);
    if (!uid.length) return;
    if ([_connected containsObject:uid]) {
        [_connected removeObject:uid];
        if (toolUnavailable(_connectorRows,uid)) _connectors.selectedItem.enabled=NO;
    } else if (!toolUnavailable(_connectorRows,uid)) [_connected addObject:uid];
    [self markConnectors];
    [self changeBusiness:nil];
}
- (void)showExperts:(NSArray *)list selected:(NSString *)uid {
    [_experts removeAllItems];
    option(_experts,@"不指定专家",@"");
    for (NSDictionary *r in list) {
        NSString *title=entryTitle(r);
        if ([r[@"enabled"] isEqual:@NO]) title=[@"不可用 · " stringByAppendingString:title];
        option(_experts,title,r[@"id"]);
        _experts.lastItem.enabled=![r[@"enabled"] isEqual:@NO];
    }
    if (uid.length && !selectValue(_experts,uid)) {
        option(_experts,[(_expertRows ? @"不可用 · " : @"已保存 · ") stringByAppendingString:uid],uid);
        selectValue(_experts,uid);
        if (_expertRows) _experts.lastItem.enabled=NO;
    }
}
- (BOOL)missingTools {
    for (NSString *uid in _connected) if (toolUnavailable(_connectorRows,uid)) return YES;
    return toolUnavailable(_expertRows,selected(_experts));
}
- (void)changeBusiness:(id)sender {
    _business.state=NSControlStateValueOff;
    _business.enabled=_connected.count || selected(_experts).length;
}
- (void)clearDirectories {
    _entries=@[];
    _connectorRows=_expertRows=nil;
    _connected=[NSMutableSet set];
    [self showConnectors:@[]];
    [self showExperts:@[] selected:@""];
    [self changeBusiness:nil];
}
- (void)controlTextDidChange:(NSNotification *)notification {
    if (_operation) [self cancel:nil];
    id field=notification.object;
    if (field==_endpoint || field==_key) {
        [self stop];
        if (field==_endpoint) _key.stringValue=@"";
        [self clearDirectories];
        [self showChoices];
        [self showCapabilities:YES];
        _key.placeholderString=[selected(_provider) isEqual:_editing[@"provider"]] &&
            [clean(_endpoint.stringValue) isEqual:_editing[@"endpoint"]] ?
            @"留空沿用本连接原密钥" : @"请核对地址并填写密钥";
        [self scheduleDirectory];
    }
    if (field==_model) {
        _business.state=NSControlStateValueOff;
        [self showCapabilities:YES];
    }
    if (field==_levels) [self showLevels:nil];
}
- (void)setService:(NSString *)kind {
    BOOL codex=[kind isEqual:@"codex"], business=[kind isEqual:@"aioa"];
    _keyHint.hidden=codex;
    _accountChanged.hidden=!codex;
    _accountChanged.state=NSControlStateValueOff;
    _name.enabled=_endpoint.enabled=_key.enabled=!codex;
    _hint.stringValue=codex ? @"沿用本机 Codex 登录，无需填写 API 密钥。" :
        business ? @"自行填写完整 HTTPS 地址，模型 ID 留空使用服务默认值。" :
        [kind isEqual:@"compatible"] ? @"支持 HTTPS 的 /v1 或完整地址。本机也可填 http://127.0.0.1:端口/v1。" :
        @"请核对密钥将要发送到的 HTTPS 地址。可填 /v1 或完整接口地址。";
    _endpoint.placeholderString=codex ? @"本机 Codex" : business ? @"https://…/v1/responses" : @"https://…/v1 或 …/v1/chat/completions";
    _model.placeholderString=codex || business ? @"留空使用服务默认模型" : @"服务商提供的模型 ID";
    for (NSView *view in _businessControls) view.hidden=!business;
    [_main setFrameSize:NSMakeSize(pageWidth,business ? 890 : 596)];
}
- (void)changedAccount:(id)sender {
    if (!checked(_accountChanged) || ![selected(_provider) isEqual:@"codex"]) return;
    [self stop];
    [self report:@"保存后将重置当前 Codex 连接身份，原协作、截图和任务授权不再生效。请重新核对模型。" error:NO];
}
- (void)changeProvider:(id)sender {
    [self stop];
    _key.stringValue=@"";
    _key.placeholderString=@"请填写新密钥";
    NSString *kind=selected(_provider);
    [self setService:kind];
    _stream.state=NSControlStateValueOn;
    _summary.state=NSControlStateValueOff;
    _endpoint.stringValue=preset(kind);
    if (!_editing || [services() containsObject:_name.stringValue]) _name.stringValue=service(kind);
    _model.stringValue=[kind isEqual:@"deepseek"] ? @"deepseek-flash" : [kind isEqual:@"openai"] ? @"gpt-4.1-mini" : @"";
    [self clearDirectories];
    _manualModel.state=NSControlStateValueOn;
    [self showChoices];
    [self showCapabilities:YES];
}
- (void)editRow:(NSDictionary *)row {
    [self stop];
    [self.window makeFirstResponder:nil];
    _editing=row;
    NSString *kind=row[@"provider"] ?: @"compatible";
    BOOL codex=[kind isEqual:@"codex"];
    [_provider removeAllItems];
    for (NSString *uid in providers()) if ([uid isEqual:@"codex"]==codex) option(_provider,service(uid),uid);
    selectValue(_provider,kind);
    _provider.enabled=!codex;
    _name.stringValue=row[@"name"] ?: @"兼容 API";
    _endpoint.stringValue=row[@"endpoint"] ?: @"";
    _key.stringValue=@"";
    _key.placeholderString=codex ? @"使用当前登录" : row ? @"留空沿用本连接原密钥" : @"仅保存到本机钥匙串";
    _model.stringValue=modelID(row);
    _entries=row[@"catalog"] ?: @[];
    _stream.state=[row[@"aioaStreaming"] isEqual:@NO] ? NSControlStateValueOff : NSControlStateValueOn;
    _summary.state=[row[@"aioaShowSummary"] isEqual:@YES] ? NSControlStateValueOn : NSControlStateValueOff;
    _connectorRows=_expertRows=nil;
    _manualModel.state=_model.stringValue.length && !lookup(_entries,_model.stringValue) ? NSControlStateValueOn : NSControlStateValueOff;
    _connected=[NSMutableSet setWithArray:row[@"connectors"] ?: @[]];
    [self showConnectors:@[]];
    [self showExperts:@[] selected:row[@"expert"]];
    [self changeBusiness:nil];
    _business.state=_business.enabled && [row[@"businessConsent"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
    BOOL invalid=[row[@"invalid"] boolValue];
    _enable.enabled=row && !invalid && ![row[@"id"] isEqual:_activeID];
    _test.enabled=_refresh.enabled=!invalid;
    if (_tabs.selectedSegment==0) _save.title=invalid ? @"重新保存并启用" : @"保存并启用";
    _remove.enabled=row && !codex;
    [self setService:kind];
    if (invalid) _hint.stringValue=@"原配置不可用，核对后重新保存可恢复连接。";
    [self showChoices];
    [self showCapabilities:YES];
    [_main scrollPoint:NSZeroPoint];
}
- (void)switchRow:(id)sender {
    NSDictionary *row=lookup(_rows,selected(_connections));
    [self editRow:row];
    if ([row[@"invalid"] boolValue]) {
        [self report:@"原配置不可用。重新保存将替换原配置，旧协作授权不会恢复。" error:YES];
        return;
    }
    [self report:@"「启用所选」直接使用已保存的信息。如有修改，请点「保存并启用」。" error:NO];
    [self scheduleDirectory];
}
- (void)add:(id)sender {
    if (![_connections itemWithTitle:@"＋ 新连接"]) option(_connections,@"＋ 新连接",@"");
    selectValue(_connections,@"");
    [self editRow:nil];
    [self report:@"填写新连接。测试连接会实际发送一条短句，可能产生费用。" error:NO];
    [self.window makeFirstResponder:_provider];
}
- (void)reload {
    _rows=EEModel.connections;
    _activeID=EEModel.selectedProfile;
    _active.stringValue=[@"主模型　" stringByAppendingString:connectionTitle(lookup(_rows,_activeID),_rows)];
    _active.toolTip=_active.stringValue;
    [_connections removeAllItems];
    for (NSDictionary *row in _rows)
        option(_connections,[([row[@"id"] isEqual:_activeID] && ![row[@"invalid"] boolValue] ? @"使用中 · " : @"")
            stringByAppendingString:connectionTitle(row,_rows)],row[@"id"]);
    if (!selectValue(_connections,_activeID)) {
        option(_connections,@"原连接不可用 · 请选择或新增连接",@"");
        selectValue(_connections,@"");
    }
    [self editRow:lookup(_rows,_activeID)];
    [self loadRoles];
    _revoke.enabled=self.activeAvailable;
}
- (void)loadRoles {
    NSMutableDictionary *settings=EEModel.roleSettings.mutableCopy;
    if (EEModel.primaryVisionOnly) settings[@"vision"]=@{@"id":@"eevee:primary"};
    NSUInteger i=0;
    for (NSString *role in @[@"vision",@"review",@"team"]) [_editors[i++] load:settings[role] connections:_rows];
}

- (NSMutableDictionary *)fields {
    if (checked(_manualLevels) && !self.dynamicLevels) {
        [self report:@"档位最多 20 项，每项限 32 位英文、数字、点、下划线或短横线，不能重复。" error:YES];
        return nil;
    }
    NSString *kind=selected(_provider), *model=self.modelSelection;
    NSArray *legacy=legacyLevels(kind,model);
    NSMutableDictionary *values=[@{@"name":clean(_name.stringValue),@"provider":kind,
        @"endpoint":clean(_endpoint.stringValue),@"model":model,@"catalog":_entries,@"images":selected(_images),
        @"instructionEffort":selected(_instruction),@"chatEffort":selected(_chat),@"manual":@(_manual.indexOfSelectedItem)} mutableCopy];
    if (_editing) {
        values[@"id"]=_editing[@"id"];
        values[@"identity"]=_editing[@"identity"];
    }
    for (NSString *key in @[@"instruction",@"chat"]) {
        NSUInteger i=[legacy indexOfObject:values[[key stringByAppendingString:@"Effort"]]];
        values[key]=i==NSNotFound ? @0 : @(i+1);
    }
    if (checked(_manualLevels)) values[@"efforts"]=self.dynamicLevels;
    if ([kind isEqual:@"codex"] && checked(_accountChanged)) values[@"accountChanged"]=@YES;
    if ([kind isEqual:@"aioa"]) {
        values[@"aioaStreaming"]=@(checked(_stream));
        values[@"aioaShowSummary"]=@(checked(_summary));
    }
    if ([kind isEqual:@"aioa"] && _business.enabled && checked(_business)) {
        if (self.missingTools) {
            [self report:@"所选连接器或专家已不可用，请重新选择或取消授权。" error:YES];
            return nil;
        }
        values[@"businessConsent"]=@YES;
        values[@"connectors"]=[_connected.allObjects sortedArrayUsingSelector:@selector(compare:)];
        values[@"expert"]=selected(_experts);
    }
    return values;
}
- (void)commitRoles:(NSDictionary *)roles {
    NSError *error=nil;
    _updating=YES;
    BOOL ok=[_activeID isEqual:EEModel.selectedProfile] && [EEModel saveRoles:roles error:&error];
    _updating=NO;
    if (!ok) { [self report:error.localizedDescription ?: @"当前主连接已变更，请重新核对授权。" error:YES]; return; }
    [self loadRoles];
    [self report:roles.count ? @"已保存当前主连接的协作设置。" : @"已撤销当前主连接的全部协作授权。" error:NO];
}
- (void)revoke:(id)sender {
    [self stop];
    [self commitRoles:@{}];
}
- (void)confirmRoles:(NSDictionary *)roles {
    if (!self.activeAvailable) { [self report:@"当前主连接不可用，请先选择可用连接。" error:YES]; return; }
    if (!needsCodexLogin(_activeID,roles)) { [self commitRoles:roles]; return; }
    NSUInteger token=[self begin:@"正在核对本机 Codex 登录…"];
    __weak EEManagerWindow *weak=self;
    id operation=[EEModel verifyCodexLogin:^(BOOL ok,NSString *message) {
        EEManagerWindow *owner=weak;
        if (!owner || owner->_generation!=token) return;
        [owner stop];
        if (!ok) {
            [owner report:message.length ? message : @"未能核对 Codex 登录，协作更改未保存。" error:YES];
            return;
        }
        [owner commitRoles:roles];
    }];
    if (token==_generation) _operation=operation;
}
- (void)save:(id)sender {
    [self.window makeFirstResponder:nil];
    [self stop];
    if (_tabs.selectedSegment==1) {
        NSMutableDictionary *roles=[NSMutableDictionary dictionary];
        NSString *problem=nil;
        for (EEManagerRole *editor in _editors) {
            if (![editor collect:roles problem:&problem]) { [self report:problem error:YES]; return; }
        }
        [self confirmRoles:roles.copy];
        return;
    }
    NSDictionary *fields=self.fields;
    if (!fields) return;
    NSArray *connectors=_connectorRows,*experts=_expertRows;
    NSError *error=nil;
    _updating=YES;
    BOOL ok=[EEModel saveConnection:fields key:_key.stringValue error:&error];
    _updating=NO;
    if (!ok) { [self report:error.localizedDescription ?: @"未能保存连接。" error:YES]; return; }
    [self reload];
    if (connectors) [self apply:connectors directory:@"connectors"];
    if (experts) [self apply:experts directory:@"experts"];
    [self report:@"已保存并启用。需要其他模型参与时，请在「多模型协作」核对授权。" error:NO];
    if (!_entries.count || ([fields[@"provider"] isEqual:@"aioa"] && (!connectors || !experts))) [self scheduleDirectory];
}
- (void)enable:(id)sender {
    [self stop];
    if ([_editing[@"invalid"] boolValue] || ![_rows isEqual:EEModel.connections] || ![EEModel selectProfile:_editing[@"id"]]) {
        [self report:@"连接不可用，请重新选择。" error:YES];
        return;
    }
    [self report:@"已启用所选连接。" error:NO];
    [self scheduleDirectory];
}
- (void)remove:(id)sender {
    NSDictionary *row=_editing;
    if (!row || [row[@"id"] isEqual:@"codex"]) return;
    [self stop];
    NSAlert *confirm=[NSAlert new];
    confirm.messageText=@"删除连接和本机钥匙串密钥？";
    confirm.informativeText=[connectionTitle(row,_rows) stringByAppendingString:@"\n使用此连接的协作授权会失效。删除主连接后将切回 Codex。"];
    [confirm addButtonWithTitle:@"取消"];
    [confirm addButtonWithTitle:@"删除"];
    [confirm beginSheetModalForWindow:self.window completionHandler:^(NSModalResponse action) {
        if (action!=NSAlertSecondButtonReturn) return;
        if (![row isEqual:lookup(EEModel.connections,row[@"id"])] || ![EEModel removeProfile:row[@"id"]]) {
            [self report:@"连接已变化或钥匙串不可用，未能删除。" error:YES]; return;
        }
        [self report:@"已移除所选连接。" error:NO];
    }];
}
- (NSUInteger)begin:(NSString *)status {
    [self stop];
    _test.hidden=YES;
    _save.enabled=NO;
    _save.hidden=_tabs.selectedSegment==1;
    [self layoutWindow];
    _cancel.hidden=NO;
    [self report:status error:NO];
    return _generation;
}
- (void)probe:(id)sender {
    NSMutableDictionary *fields=self.fields;
    if (!fields) return;
    [fields removeObjectsForKeys:@[@"connectors",@"expert",@"businessConsent"]];
    NSUInteger token=[self begin:@"正在发送测试短句…"];
    __weak EEManagerWindow *weak=self;
    id operation=[EEModel testConnection:fields.copy key:_key.stringValue completion:^(BOOL ok,NSString *message){
        EEManagerWindow *owner=weak;
        if (!owner || owner->_generation!=token) return;
        [owner stop];
        [owner report:message.length ? message : ok ? @"连接可用。" : @"测试失败，请核对服务与模型。" error:!ok];
    }];
    if (token==_generation) _operation=operation;
}
- (void)apply:(NSArray *)rows directory:(NSString *)kind {
    if ([kind isEqual:@"connectors"]) {
        _connectorRows=rows.copy;
        [self showConnectors:rows];
    } else if ([kind isEqual:@"experts"]) {
        _expertRows=rows.copy;
        [self showExperts:rows selected:selected(_experts)];
    } else {
        // A directory may return IDs only on a subsequent refresh. Carry
        // capabilities forward by exact ID, never by position or display name.
        // Endpoint, service and credential changes empty _entries first.
        NSMutableDictionary *known=[NSMutableDictionary dictionary];
        for (NSDictionary *old in _entries) known[old[@"id"]]=old;
        NSMutableArray *merged=[NSMutableArray array];
        for (NSDictionary *row in rows) {
            NSMutableDictionary *entry=row.mutableCopy;
            for (NSString *key in @[@"images",@"efforts"]) {
                if (!entry[key]) entry[key]=known[row[@"id"]][key];
            }
            [merged addObject:entry.copy];
        }
        NSString *active=self.modelSelection;
        if (merged.count<4096 && known[active] && !lookup(merged,active)) [merged addObject:known[active]];
        _entries=merged.copy;
        [self showChoices];
        [self showCapabilities:NO];
    }
}
// Only the service and its saved credential reference belong in a directory
// request. Never include model options, approved tools or conversation input.
- (NSDictionary *)directorySource {
    if ([_editing[@"invalid"] boolValue]) return nil;
    NSMutableDictionary *source=[@{@"provider":selected(_provider),@"endpoint":clean(_endpoint.stringValue)} mutableCopy];
    NSDictionary *saved=self.matchingConnection;
    if (saved) {
        source[@"id"]=saved[@"id"];
        source[@"identity"]=saved[@"identity"];
    }
    return canReadDirectory(source,_key.stringValue,saved!=nil) ? source.copy : nil;
}
- (NSUInteger)beginDirectories:(NSArray<NSString *> *)kinds {
    NSUInteger token=[self begin:kinds.count==1 ? @"正在读取目录…" : @"正在读取模型、连接器和专家…"];
    _catalogOperations=[NSMutableArray array];
    _pendingKinds=[NSMutableSet setWithArray:kinds];
    _reports=[NSMutableArray array];
    _catalogIssue=NO;
    return token;
}
- (void)received:(NSArray *)rows message:(NSString *)message directory:(NSString *)kind token:(NSUInteger)token {
    if (token!=_generation || ![_pendingKinds containsObject:kind]) return;
    [_pendingKinds removeObject:kind];
    BOOL models=[kind isEqual:@"models"];
    NSString *label=models ? @"模型" : [kind isEqual:@"connectors"] ? @"连接器" : @"专家";
    if (message.length || (models && !rows.count)) {
        _catalogIssue=YES;
        if (message.length && !_pendingKinds.count && !_reports.count) [_reports addObject:message];
        else [_reports addObject:[label stringByAppendingString:@"未读取，保留原选择"]];
    } else {
        [self apply:rows directory:kind];
        [_reports addObject:[NSString stringWithFormat:@"%@ %lu",label,(unsigned long)rows.count]];
        if (models && self.modelSelection.length && !lookup(rows,self.modelSelection)) {
            [_reports addObject:@"当前 ID 未列出，已保留"];
            _catalogIssue=YES;
        }
    }
    if (_pendingKinds.count) return;
    if (self.missingTools) {
        _catalogIssue=YES;
        [_reports addObject:@"请重新核对不可用的工具"];
    }
    NSString *result=[_reports componentsJoinedByString:@" · "];
    [self stop];
    [self report:result error:_catalogIssue];
}
- (void)loadDirectories:(NSArray<NSString *> *)kinds {
    if (EEVaultOffline() || _tabs.selectedSegment!=0 || !self.window.isVisible) return;
    NSDictionary *source=self.directorySource;
    if (!source) {
        [self stop];
        [self report:@"请核对接口地址和密钥。服务不提供目录时可手动填写模型 ID。" error:YES];
        return;
    }
    NSUInteger token=[self beginDirectories:kinds];
    __weak EEManagerWindow *weak=self;
    for (NSString *kind in kinds) {
        if (token!=_generation) break;
        NSMutableDictionary *fields=source.mutableCopy;
        fields[@"directory"]=kind;
        id operation=[EEModel fetchCatalog:fields.copy key:_key.stringValue completion:^(NSArray *rows,NSString *message){
            EEManagerWindow *owner=weak;
            if (!owner || owner->_generation!=token) return;
            if (![source isEqual:owner.directorySource] || !owner.window.isVisible) { [owner stop]; return; }
            [owner received:rows message:message directory:kind token:token];
        }];
        if (operation && token==_generation) [_catalogOperations addObject:operation];
    }
}
- (void)scheduleDirectory {
    if (EEVaultOffline() || !self.window.isVisible || _tabs.selectedSegment!=0) return;
    NSDictionary *source=self.directorySource;
    if (!source) {
        if (_key.stringValue.length)
            [self report:@"请核对接口地址和密钥。也可手动填写模型 ID。" error:YES];
        else if (![_editing[@"invalid"] boolValue])
            [self report:@"填写完整地址和密钥后将自动读取目录。也可手动填写模型 ID。" error:NO];
        return;
    }
    // Editing credentials, switching tabs or closing the panel advances this
    // generation. No queued work retains a password or the window controller.
    NSUInteger token=_generation;
    __weak EEManagerWindow *weak=self;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW,700*NSEC_PER_MSEC),dispatch_get_main_queue(),^{
        EEManagerWindow *owner=weak;
        if (!owner || owner->_generation!=token || ![source isEqual:owner.directorySource]) return;
        [owner loadDirectories:directoryKinds(source[@"provider"])];
    });
}
- (void)refresh:(NSButton *)sender {
    NSArray *kinds=directoryKinds(selected(_provider));
    if (sender.tag>0 && sender.tag<(NSInteger)kinds.count) kinds=@[kinds[sender.tag]];
    [self loadDirectories:kinds];
}
- (void)profileChanged:(NSNotification *)note {
    if (_updating) return;
    [self reload];
    [self report:@"模型或授权已变更，已重新载入当前设置。" error:NO];
}
- (void)open:(BOOL)newConnection {
    BOOL opening=!self.window.isVisible;
    if (opening) {
        [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(profileChanged:) name:EEModelProfileChanged object:nil];
        [self reload];
        [self changePage:nil];
    }
    if (newConnection) {
        _tabs.selectedSegment=0;
        [self changePage:nil];
        [self add:nil];
    }
    [NSApp activateIgnoringOtherApps:YES];
    [self.window makeKeyAndOrderFront:nil];
    if (opening && !newConnection) [self scheduleDirectory];
}
- (void)windowWillClose:(NSNotification *)notification {
    [NSNotificationCenter.defaultCenter removeObserver:self];
    [self stop];
    [self.window makeFirstResponder:nil];
    _key.stringValue=@"";
    if (manager==self) manager=nil;
}
- (BOOL)checkDirectories {
    // Exercise directory callbacks out of order, without a CLI, network,
    // timers or the user's saved credentials.
    NSDictionary *service=@{@"id":@"sample",@"identity":@"fixture",@"name":@"离线",@"provider":@"aioa",
        @"endpoint":@"https://offline.example.invalid/v1/responses",@"model":@"active",@"catalog":@[@{@"id":@"active",@"images":@NO}],
        @"connectors":@[@"tool"],@"expert":@"expert",@"businessConsent":@YES};
    [self editRow:service];
    NSDictionary *source=self.directorySource;
    if (source.count!=4 || ![source[@"identity"] isEqual:@"fixture"] || source[@"connectors"] ||
        !checked(_stream) || checked(_summary) || ![self.fields[@"aioaStreaming"] isEqual:@YES] ||
        ![self.fields[@"aioaShowSummary"] isEqual:@NO]) return NO;
    _stream.state=NSControlStateValueOff;
    _summary.state=NSControlStateValueOn;
    NSDictionary *updated=self.fields;
    if (![updated[@"aioaStreaming"] isEqual:@NO] || ![updated[@"aioaShowSummary"] isEqual:@YES]) return NO;
    [self editRow:updated];
    if (checked(_stream) || !checked(_summary)) return NO;
    NSArray *all=directoryKinds(selected(_provider));
    if (all.count!=3 || directoryKinds(@"compatible").count!=1) return NO;
    NSUInteger first=[self beginDirectories:all];
    [self received:@[@{@"id":@"tool"}] message:@"" directory:@"connectors" token:first];
    [self received:@[] message:@"offline" directory:@"experts" token:first];
    if (_save.enabled || _pendingKinds.count!=1 || _expertRows || ![selected(_experts) isEqual:@"expert"]) return NO;
    [self received:@[@{@"id":@"active"},@{@"id":@"second"}] message:@"" directory:@"models" token:first];
    if (!_save.enabled || !_cancel.hidden || ![lookup(_entries,@"active")[@"images"] isEqual:@NO] ||
        ![selected(_catalog) isEqual:@"active"] || !checked(_business) || !_catalogIssue) return NO;
    NSUInteger retry=[self beginDirectories:all];
    [self received:@[@{@"id":@"late"}] message:@"" directory:@"models" token:first];
    [self received:@[] message:@"offline" directory:@"models" token:retry];
    [self received:@[] message:@"" directory:@"connectors" token:retry];
    [self received:@[@{@"id":@"expert",@"enabled":@NO}] message:@"" directory:@"experts" token:retry];
    if (!self.missingTools || self.fields || !lookup(_entries,@"second") || lookup(_entries,@"late")) return NO;
    _business.state=NSControlStateValueOff;
    if (!self.fields || self.fields[@"businessConsent"]) return NO;
    NSUInteger pending=[self beginDirectories:all];
    _key.stringValue=@"offline";
    [self controlTextDidChange:[NSNotification notificationWithName:NSControlTextDidChangeNotification object:_key]];
    [self received:@[@{@"id":@"late"}] message:@"" directory:@"models" token:pending];
    if (_entries.count || _connected.count || checked(_business) || _pendingKinds ||
        ![self.directorySource isEqual:@{@"provider":@"aioa",@"endpoint":service[@"endpoint"]}]) return NO;
    _endpoint.stringValue=@"https://other.example.invalid/v1/responses";
    [self controlTextDidChange:[NSNotification notificationWithName:NSControlTextDidChangeNotification object:_endpoint]];
    if (_key.stringValue.length || self.directorySource) return NO;
    [self editRow:@{@"id":@"codex",@"identity":@"codex",@"name":@"Codex",
                    @"provider":@"codex",@"model":@"",@"endpoint":@""}];
    if (!self.directorySource || !_stream.hidden || !_summary.hidden || self.fields[@"aioaShowSummary"]) return NO;
    NSDictionary *custom=@{@"provider":@"compatible",@"endpoint":@"https://offline.example.invalid/v1/chat/completions"};
    return canReadDirectory(custom,@"offline",NO) && !canReadDirectory(custom,@"",NO) &&
        !canReadDirectory(custom,@"invalid key",NO) && !canReadDirectory(@{@"provider":@"compatible",
            @"endpoint":@"https://offline.example.invalid/v1/chat/completions?query"},@"offline",NO);
}
- (BOOL)checkModelOptions {
    NSDictionary *invalid=@{@"id":@"codex",@"name":@"Codex",@"provider":@"codex",@"identity":@"unavailable",
        @"model":@"",@"endpoint":@"",@"invalid":@YES};
    NSDictionary *business=@{@"id":@"business",@"name":@"离线测试",@"provider":@"aioa",@"identity":@"business",
        @"endpoint":@"https://offline.example.invalid/v1/responses",@"model":@"AIOA",@"images":@"no",
        @"manual":@1,@"efforts":@[@"brief"],@"instructionEffort":@"brief",@"chatEffort":@"",
        @"catalog":@[@{@"id":@"text",@"images":@YES,@"efforts":@[@"low"]}],
        @"modelOptions":@[@{@"model":@"specific",@"images":@"yes",@"efforts":@[@"careful"],@"manual":@2,
            @"chatEffort":@"careful"},@{@"model":@"text",@"images":@"no",@"efforts":@[]}]};
    [self editRow:business];
    if (![self.fields[@"model"] isEqual:@""] || selectValue(_catalog,@"AIOA") || !selectValue(_catalog,@"specific")) return NO;
    [self pickModel:nil];
    if (![selected(_images) isEqual:@"yes"] || selected(_instruction).length || ![selected(_chat) isEqual:@"careful"] ||
        _manual.indexOfSelectedItem!=2 || !selectValue(_catalog,@"")) return NO;
    [self pickModel:nil];
    if (![selected(_images) isEqual:@"no"] || ![selected(_instruction) isEqual:@"brief"] || selected(_chat).length ||
        _manual.indexOfSelectedItem!=1 || _model.stringValue.length || ![self.fields[@"model"] isEqual:@""]) return NO;
    _key.stringValue=@"temporary";
    [self controlTextDidChange:[NSNotification notificationWithName:NSControlTextDidChangeNotification object:_key]];
    if (selectValue(_catalog,@"specific") || ![selected(_images) isEqual:@"auto"] || checked(_manualLevels)) return NO;

    NSDictionary *codex=@{@"id":@"codex",@"name":@"Codex",@"identity":@"codex",@"provider":@"codex",@"endpoint":@"",
        @"model":@"named",@"images":@"yes",@"instruction":@2,@"chat":@1,
        @"modelOptions":@[@{@"model":@"",@"images":@"no",@"instruction":@1,@"chat":@3}]};
    [self editRow:codex];
    if (_accountChanged.hidden || checked(_accountChanged) || self.fields[@"accountChanged"]) return NO;
    _accountChanged.state=NSControlStateValueOn;
    if (![self.fields[@"accountChanged"] isEqual:@YES]) return NO;
    _accountChanged.state=NSControlStateValueOff;
    if (![selected(_instruction) isEqual:@"medium"] || !selectValue(_catalog,@"")) return NO;
    [self pickModel:nil];
    if (![self.fields[@"model"] isEqual:@""] || ![selected(_images) isEqual:@"no"] ||
        ![selected(_instruction) isEqual:@"low"] || ![selected(_chat) isEqual:@"high"]) return NO;
    [self editRow:invalid];
    if (_enable.enabled || _test.enabled || _refresh.enabled || !_save.enabled || ![self.fields[@"model"] isEqual:@""]) return NO;
    for (EEManagerRole *editor in _editors) if (![editor checkTargets:@[invalid,business]]) return NO;
    return YES;
}
- (BOOL)check {
    if (![self checkDirectories] || ![self checkModelOptions]) return NO;
    NSArray *catalog=@[@{@"id":@"visible",@"name":@"支持图片",@"images":@YES,@"efforts":@[@"light",@"deep"]},
                       @{@"id":@"text",@"images":@NO,@"efforts":@[]}];
    NSDictionary *row=@{@"id":@"sample",@"name":@"测试连接",@"identity":@"sample",@"model":@"visible",
        @"provider":@"compatible",@"endpoint":@"https://offline.example.invalid/v1/chat/completions",
        @"catalog":catalog,@"chatEffort":@"deep",@"images":@"auto"};
    _activeID=row[@"id"];
    _rows=@[row];
    [self editRow:row];
    [self changePage:nil];
    if (!_model.stringValue.length || ![selected(_chat) isEqual:@"deep"] || _key.stringValue.length) return NO;
    [self apply:@[catalog[1],catalog[0]] directory:@"models"];
    if (![selected(_catalog) isEqual:@"visible"] || ![selected(_chat) isEqual:@"deep"]) return NO;
    [self apply:@[@{@"id":@"visible"},@{@"id":@"text"}] directory:@"models"];
    if (![selected(_chat) isEqual:@"deep"] || ![lookup(_entries,@"text")[@"images"] isEqual:@NO]) return NO;
    [self apply:@[@{@"id":@"visible",@"efforts":@[],@"images":@NO}] directory:@"models"];
    if (_chat.enabled || ![lookup(_entries,@"visible")[@"images"] isEqual:@NO]) return NO;
    [self apply:@[catalog[1]] directory:@"models"];
    if (![_model.stringValue isEqual:@"visible"] || ![selected(_catalog) isEqual:@"visible"]) return NO;
    if (parseLevels(@"low,low") || parseLevels(@"a,,b") || parseLevels(@"<key>") || parseLevels(@"").count ||
        ![parseLevels(@"low， medium,high") isEqual:@[@"low",@"medium",@"high"]]) return NO;
    _key.stringValue=@"temporary";
    _endpoint.stringValue=@"https://other.example.invalid/v1/chat/completions";
    [self controlTextDidChange:[NSNotification notificationWithName:NSControlTextDidChangeNotification object:_endpoint]];
    if (_key.stringValue.length || _entries.count) return NO;
    selectValue(_provider,@"aioa");
    [self changeProvider:nil];
    if (_endpoint.stringValue.length || _business.hidden || _business.enabled) return NO;
    [self showConnectors:@[@{@"id":@"test"}]];
    selectValue(_connectors,@"test");
    [self toggleConnector:nil];
    if (!_business.enabled || checked(_business) || self.fields[@"connectors"]) return NO;
    _business.state=NSControlStateValueOn;
    if (![self.fields[@"connectors"] isEqual:@[@"test"]]) return NO;
    for (NSView *v in _businessControls) if (v.hidden || !NSContainsRect(_main.bounds,v.frame)) return NO;
    selectValue(_provider,@"deepseek");
    [self changeProvider:nil];
    _model.stringValue=@"deepseek-v4-pro";
    [self showCapabilities:YES];
    if (!_manual.enabled) return NO;
    selectValue(_images,@"yes");
    [self changeImage:nil];
    if (_manual.enabled) return NO;
    selectValue(_images,@"auto");
    _entries=@[@{@"id":_model.stringValue,@"images":@NO}];
    [self showCapabilities:YES];
    if (_manual.enabled) return NO;
    _entries=@[@{@"id":_model.stringValue,@"efforts":@[@"custom"]}];
    [self showCapabilities:YES];
    if (_manual.enabled || !selectValue(_chat,@"custom")) return NO;
    _entries=@[@{@"id":@"deepseek-flash",@"images":@YES}];
    [self showCapabilities:YES];
    if (_manual.enabled) return NO;
    _entries=@[];
    _endpoint.stringValue=@"https://offline.example.invalid/v1/chat/completions";
    [self showCapabilities:YES];
    if (_manual.enabled) return NO;
    [self editRow:@{@"id":@"deep",@"name":@"DeepSeek",@"provider":@"deepseek",@"identity":@"deep",
        @"endpoint":preset(@"deepseek"),@"model":@"deepseek-v4-pro",@"images":@"auto",
        @"modelOptions":@[@{@"model":@"deepseek-flash",@"efforts":@[]}]}];
    if (_manual.enabled) return NO;

    NSDictionary *apiRoles=@{@"vision":@{@"id":@"sample"}};
    if (needsCodexLogin(@"codex",@{}) || needsCodexLogin(@"codex",@{@"primaryVisionOnly":@YES}) ||
        needsCodexLogin(@"sample",apiRoles) ||
        !needsCodexLogin(@"codex",apiRoles) || !needsCodexLogin(@"sample",@{@"review":@{@"id":@"codex"}})) return NO;
    _tabs.selectedSegment=1;
    [self changePage:nil];
    for (EEManagerRole *editor in _editors) {
        [editor load:@{@"id":@"sample",@"model":@"visible",@"effort":@"light",@"consent":@YES,
            @"includeImageDraft":@YES,@"includeQuestion":@YES}
            connections:_rows];
        NSUInteger pending=[self begin:@"模拟核对"];
        if (_revoke.hidden || !_save.hidden || _cancel.hidden || ![editor check]) return NO;
        if (pending==_generation || !_cancel.hidden || _save.hidden) return NO;
    }
    for (NSView *page in @[_main,_roles]) {
        for (NSView *v in page.subviews) if (!v.hidden && !NSContainsRect(page.bounds,v.frame)) return NO;
    }
    return YES;
}
@end

void EEOpenModelManager(BOOL newConnection) {
    if (!manager) manager=[EEManagerWindow new];
    [manager open:newConnection];
}
BOOL EETestModelManager(void) {
    EEManagerWindow *offline=[EEManagerWindow new];
    return [offline check];
}
