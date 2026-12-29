#import "EEModelManager.h"
#import "EEModel.h"
#import "EEProvider.h"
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
NSString *modelID(NSDictionary *row) {
    if ([row[@"provider"] isEqual:@"aioa"] && [row[@"model"] isEqual:@"AIOA"]) return @"";
    return row[@"model"] ?: @"";
}
NSString *destination(NSDictionary *row) {
    if (!row) return @"原连接不可用";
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
NSArray *legacyLevels(NSString *provider,NSString *model) {
    if ([provider isEqual:@"codex"]) return @[@"low",@"medium",@"high",@"ultra"];
    if ([provider isEqual:@"deepseek"] && [model isEqual:@"deepseek-v4-pro"]) return @[@"low",@"high",@"max"];
    return @[];
}
BOOL needsCodexLogin(NSString *primary,NSDictionary *roles) {
    if (!roles.count) return NO;
    if ([primary isEqual:@"codex"]) return YES;
    for (NSString *role in roles) if ([roles[role][@"id"] isEqual:@"codex"]) return YES;
    return NO;
}
NSArray *levelsFor(NSDictionary *connection,NSString *model) {
    NSString *uid=model.length ? model : modelID(connection);
    if ([uid isEqual:modelID(connection)] && connection[@"efforts"]) return connection[@"efforts"];
    return lookup(connection[@"catalog"],uid)[@"efforts"] ?: legacyLevels(connection[@"provider"],uid);
}
NSNumber *imageInput(NSDictionary *connection,NSString *model) {
    NSString *uid=model.length ? model : modelID(connection);
    if ([uid isEqual:modelID(connection)]) {
        if ([connection[@"images"] isEqual:@"yes"]) return @YES;
        if ([connection[@"images"] isEqual:@"no"]) return @NO;
    }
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
    group(page,title,y,review ? 186 : 156);
    label(page,detail,163,y+14,481,YES);
    label(page,@"连接",28,y+48,52);
    _connection=popup(page,[title stringByAppendingString:@"连接"],self,@selector(pickConnection:),82,y+43,306);
    _models=popup(page,[title stringByAppendingString:@"子模型"],self,@selector(pickModel:),398,y+43,248);
    label(page,@"模型 ID",28,y+82,54);
    _model=edit(page,[title stringByAppendingString:@"模型 ID"],self,86,y+79,302);
    _model.placeholderString=@"留空使用连接当前模型";
    label(page,@"思考",404,y+82,46);
    _effort=popup(page,[title stringByAppendingString:@"思考强度"],self,@selector(requireConsent:),448,y+78,198);
    if (review) {
        _includeImages=button(page,@"允许复核带图指令的文字草稿，草稿可能包含图中信息。原图不会转发。",self,
                              @selector(requireConsent:),28,y+112,612,YES);
    }
    _consent=button(page,@"",self,@selector(didChange:),28,y+(review ? 145 : 115),612,YES);
    return self;
}
- (NSDictionary *)connection { return lookup(_connections,selected(_connection)); }
- (void)didChange:(id)sender { if (_onChange) _onChange(); }
- (void)requireConsent:(id)sender {
    _consent.state=NSControlStateValueOff;
    [self didChange:sender];
}
- (void)updateEffort:(NSString *)value {
    NSDictionary *row=self.connection;
    NSString *uid=clean(_model.stringValue);
    effortOptions(_effort,levelsFor(row,uid),value,@"跟随服务默认");
    BOOL blocked=[_role isEqual:@"vision"] && [imageInput(row,uid) isEqual:@NO];
    _consent.enabled=row && !blocked;
    _consent.title=!row ? @"未启用独立协作连接" : blocked ? @"所选模型仅支持文字，请改选支持图片的模型。" :
        [NSString stringWithFormat:@"允许「%@」将上述资料发送给所选模型，可能产生额外费用。",_title];
    _consent.toolTip=row ? connectionTitle(row,_connections) : nil;
    [_consent setAccessibilityLabel:_consent.title];
    _includeImages.enabled=row!=nil;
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
    if (manual) [_model.window makeFirstResponder:_model];
}
- (void)pickConnection:(id)sender {
    NSDictionary *row=self.connection;
    [_models removeAllItems];
    option(_models,@"使用连接当前模型",@"");
    for (NSDictionary *entry in row[@"catalog"]) option(_models,entryTitle(entry),entry[@"id"]);
    if (row) option(_models,@"手动填写 ID",NSNull.null);
    _models.enabled=row!=nil;
    [self pickModel:nil];
}
- (void)load:(NSDictionary *)choice connections:(NSArray *)rows {
    _connections=rows;
    [_connection removeAllItems];
    option(_connection,_fallback,@"");
    for (NSDictionary *row in rows) option(_connection,connectionTitle(row,rows),row[@"id"]);
    NSString *identifier=choice[@"id"];
    if (identifier.length && !selectValue(_connection,identifier)) {
        option(_connection,@"原连接已移除，请重新选择",identifier);
        selectValue(_connection,identifier);
    }
    [self pickConnection:nil];
    if (!self.connection) return;
    NSString *uid=choice[@"model"] ?: @"";
    if (!selectValue(_models,uid)) [_models selectItemAtIndex:_models.numberOfItems-1];
    _model.enabled=_models.selectedItem.representedObject==NSNull.null;
    _model.stringValue=uid;
    [self updateEffort:choice[@"effort"]];
    BOOL valid=_consent.enabled && [choice[@"consent"] boolValue] && [selected(_effort) isEqual:choice[@"effort"] ?: @""];
    if (valid && [choice[@"includeImageDraft"] boolValue]) _includeImages.state=NSControlStateValueOn;
    if (valid) _consent.state=NSControlStateValueOn;
}
- (BOOL)collect:(NSMutableDictionary *)settings problem:(NSString **)problem {
    if (!selected(_connection).length) return YES;
    if (!self.connection || !_consent.enabled || !checked(_consent)) {
        *problem=[NSString stringWithFormat:@"请核对「%@」的接收方并勾选授权，或选择首项取消分工。",_title];
        return NO;
    }
    NSMutableDictionary *choice=[@{@"id":selected(_connection),@"model":clean(_model.stringValue),
        @"effort":selected(_effort),@"consent":@YES} mutableCopy];
    if (_includeImages) choice[@"includeImageDraft"]=@(checked(_includeImages));
    choice[@"identity"]=self.connection[@"identity"];
    settings[_role]=choice.copy;
    return YES;
}
- (BOOL)check {
    NSString *problem=nil;
    NSMutableDictionary *out=[NSMutableDictionary dictionary];
    if (![self collect:out problem:&problem] || ![out[_role][@"model"] isEqual:@"visible"]) return NO;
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
}

@implementation EEManagerWindow {
    NSSegmentedControl *_tabs;
    NSScrollView *_scroll;
    EEManagerPage *_main, *_roles;
    NSTextField *_active, *_status, *_name, *_endpoint, *_key, *_model, *_levels, *_features, *_hint;
    NSPopUpButton *_connections, *_provider, *_catalog, *_images, *_instruction, *_chat, *_manual;
    NSButton *_save, *_test, *_cancel, *_revoke, *_enable, *_remove, *_manualModel, *_manualLevels;
    NSButton *_business;
    NSPopUpButton *_experts, *_connectors;
    NSArray<EEManagerRole *> *_editors;
    NSArray<NSView *> *_businessControls;
    NSArray<NSDictionary *> *_rows, *_entries;
    NSMutableSet *_connected;
    NSDictionary *_editing;
    NSString *_activeID;
    id _operation;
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
    _main=[[EEManagerPage alloc] initWithFrame:NSMakeRect(0,0,pageWidth,812)];
    _roles=[[EEManagerPage alloc] initWithFrame:NSMakeRect(0,0,pageWidth,596)];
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
    label(_main,@"密钥存入本机钥匙串。读取目录仅查询列表，测试连接会发送短句，可能产生费用。",28,198,614,YES);

    group(_main,@"模型与能力",241,173);
    label(_main,@"刷新后按 ID 保留所选项。没有目录时可手动填写。",167,255,470,YES);
    label(_main,@"模型目录",28,290,72);
    _catalog=popup(_main,@"模型目录",self,@selector(pickModel:),98,285,425);
    button(_main,@"刷新目录",self,@selector(refresh:),527,282,118);
    _manualModel=button(_main,@"手动填写 ID",self,@selector(toggleManual:),28,321,132,YES);
    _model=edit(_main,@"模型 ID",self,160,320,482);
    label(_main,@"图片输入",28,361,72);
    _images=popup(_main,@"当前模型的图片输入",self,@selector(changeImage:),98,356,211);
    option(_images,@"自动判断",@"auto");
    option(_images,@"仅文字",@"no");
    option(_images,@"支持图片",@"yes");
    _features=label(_main,@"",322,361,320,YES);
    label(_main,@"使用仅文字模型时，可以在「多模型协作」中指定识图助手。",28,389,614,YES);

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
    _businessControls=[_main.subviews subarrayWithRange:NSMakeRange(first,_main.subviews.count-first)];
}
- (void)buildRoles {
    label(_roles,@"协作授权只对当前主连接生效。变更接收方或传递的内容后，请重新确认。",20,11,637);
    label(_roles,@"先在「模型连接」保存所需连接并启用主模型。要停用单个角色，请选其首项并保存。",20,35,637,YES);
    _editors=@[
        [[EEManagerRole alloc] initWithPage:_roles role:@"vision" title:@"识图助手"
            detail:@"只接收本次获准的图片。识图记录交给主模型回答。" fallback:@"使用主模型的识图方式" top:62],
        [[EEManagerRole alloc] initWithPage:_roles role:@"review" title:@"回答复核"
            detail:@"接收问题和草稿。团队复核还会收到计划和模块代码。" fallback:@"关闭复核" top:230],
        [[EEManagerRole alloc] initWithPage:_roles role:@"team" title:@"团队开发"
            detail:@"接收开发计划、接口和模块代码。主模型负责规划。" fallback:@"跟随主模型" top:428]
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
- (void)stop {
    ++_generation;
    [_operation cancel];
    _operation=nil;
    _cancel.hidden=YES;
    _test.hidden=_tabs.selectedSegment!=0;
    _save.enabled=YES;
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
    _save.title=roles ? @"保存协作设置" : @"保存并启用";
    _revoke.hidden=!roles;
    [self report:roles ? @"当前页的更改需单独保存。共享前请核对接收方及费用。" :
        @"保存并启用会切换当前连接。更换模型或密钥后需要重新授权。" error:NO];
}

- (void)showChoices {
    NSString *uid=clean(_model.stringValue);
    NSString *kind=selected(_provider);
    NSDictionary *item=lookup(_entries,uid);
    [_catalog removeAllItems];
    BOOL defaultModel=[kind isEqual:@"codex"] || [kind isEqual:@"aioa"];
    if (defaultModel) option(_catalog,@"服务默认模型",@"");
    if (uid.length && !item) option(_catalog,[@"保留当前 ID · " stringByAppendingString:uid],uid);
    for (NSDictionary *entry in _entries) option(_catalog,entryTitle(entry),entry[@"id"]);
    if (!uid.length && !defaultModel) {
        option(_catalog,@"请选择模型或手动输入",@"");
        _manualModel.state=NSControlStateValueOn;
    }
    selectValue(_catalog,uid);
    _model.enabled=checked(_manualModel);
}
- (NSArray *)dynamicLevels {
    if (checked(_manualLevels)) return parseLevels(_levels.stringValue);
    return lookup(_entries,clean(_model.stringValue))[@"efforts"];
}
- (void)changeImage:(id)sender { [self showLevels:NO]; }
- (void)showLevels:(BOOL)restore {
    NSString *kind=selected(_provider), *uid=clean(_model.stringValue);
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
    NSString *fallback=dynamic ? @"模型默认" : codex ? @"自动" : pair ? @"关闭思考" : @"服务默认";
    for (NSString *scene in @[@"instruction",@"chat"]) {
        NSPopUpButton *menu=[scene isEqual:@"chat"] ? _chat : _instruction;
        NSString *prior=selected(menu);
        if (restore) {
            prior=_editing[[scene stringByAppendingString:@"Effort"]];
            if (!prior) {
                NSInteger index=codex ? [EEModel codexThinkingForChat:menu==_chat] : [_editing[scene] integerValue];
                prior=index>0 && index<=(NSInteger)legacy.count ? legacy[index-1] : @"";
            }
        }
        effortOptions(menu,levels,prior,fallback);
    }
    _manual.enabled=pair;
}
- (void)showCapabilities:(BOOL)reset {
    NSString *uid=clean(_model.stringValue);
    NSDictionary *entry=lookup(_entries,uid);
    NSString *imageHint=entry[@"images"] ? ([entry[@"images"] boolValue] ? @"支持图片" : @"仅文字") : @"未声明图片能力";
    NSString *effortHint=entry[@"efforts"] ? [NSString stringWithFormat:@"%lu 个思考档位",(unsigned long)[entry[@"efforts"] count]] : @"未声明档位";
    _features.stringValue=[NSString stringWithFormat:@"目录 · %@ · %@",imageHint,effortHint];
    BOOL same=[uid isEqual:modelID(_editing)] && [selected(_provider) isEqual:_editing[@"provider"]] &&
              [clean(_endpoint.stringValue) isEqual:_editing[@"endpoint"]];
    if (reset) {
        selectValue(_images,same ? (_editing[@"images"] ?: @"auto") : @"auto");
        _manualLevels.state=same && _editing[@"efforts"] ? NSControlStateValueOn : NSControlStateValueOff;
        _levels.stringValue=same ? ([_editing[@"efforts"] componentsJoinedByString:@", "] ?: @"") : @"";
        [_manual selectItemAtIndex:same ? MAX(0,MIN(3,[_editing[@"manual"] integerValue])) : 0];
        [_instruction removeAllItems];
        [_chat removeAllItems];
    }
    [self showLevels:reset && same];
}
- (void)pickModel:(id)sender {
    [self stop];
    _manualModel.state=NSControlStateValueOff;
    _model.enabled=NO;
    _model.stringValue=selected(_catalog);
    [self showCapabilities:YES];
    _business.state=NSControlStateValueOff;
}
- (void)toggleManual:(id)sender {
    [self stop];
    _model.enabled=checked(_manualModel);
    if (_model.enabled) [self.window makeFirstResponder:_model];
    else [self pickModel:nil];
}
- (void)toggleLevels:(id)sender {
    [self stop];
    [self showLevels:NO];
    if (_levels.enabled) [self.window makeFirstResponder:_levels];
}
- (void)showConnectors:(NSArray *)list {
    [_connectors removeAllItems];
    option(_connectors,@"",@"");
    NSMutableSet *missing=_connected.mutableCopy;
    for (NSDictionary *r in list) {
        option(_connectors,entryTitle(r),r[@"id"]);
        [_connectors.lastItem setEnabled:![r[@"enabled"] isEqual:@NO] || [_connected containsObject:r[@"id"]]];
        [missing removeObject:r[@"id"]];
    }
    for (NSString *uid in missing) option(_connectors,uid,uid);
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
    if ([_connected containsObject:uid]) [_connected removeObject:uid];
    else [_connected addObject:uid];
    [self markConnectors];
    [self changeBusiness:nil];
}
- (void)showExperts:(NSArray *)list selected:(NSString *)uid {
    [_experts removeAllItems];
    option(_experts,@"不指定专家",@"");
    for (NSDictionary *r in list) {
        option(_experts,entryTitle(r),r[@"id"]);
        _experts.lastItem.enabled=![r[@"enabled"] isEqual:@NO];
    }
    if (uid.length && !selectValue(_experts,uid)) {
        option(_experts,[@"已保存 · " stringByAppendingString:uid],uid);
        selectValue(_experts,uid);
    }
}
- (void)changeBusiness:(id)sender {
    _business.state=NSControlStateValueOff;
    _business.enabled=_connected.count || selected(_experts).length;
}
- (void)clearDirectories {
    _entries=@[];
    _connected=[NSMutableSet set];
    [self showConnectors:@[]];
    [self showExperts:@[] selected:@""];
    [self changeBusiness:nil];
}
- (void)controlTextDidChange:(NSNotification *)notification {
    if (_operation) [self cancel:nil];
    id field=notification.object;
    if (field==_endpoint || field==_key) {
        if (field==_endpoint) _key.stringValue=@"";
        [self clearDirectories];
        [self showChoices];
        [self showCapabilities:field==_endpoint];
        _key.placeholderString=[clean(_endpoint.stringValue) isEqual:_editing[@"endpoint"]] ?
            @"留空沿用本连接原密钥" : @"地址已更改，请填写新密钥";
    }
    if (field==_model) {
        _business.state=NSControlStateValueOff;
        [self showCapabilities:YES];
    }
    if (field==_levels) [self showLevels:NO];
}
- (void)setService:(NSString *)kind {
    BOOL codex=[kind isEqual:@"codex"], business=[kind isEqual:@"aioa"];
    _name.enabled=_endpoint.enabled=_key.enabled=!codex;
    _hint.stringValue=codex ? @"沿用本机 Codex 登录，无需填写 API 密钥。" :
        business ? @"自行填写完整 HTTPS 地址，模型 ID 留空使用服务默认值。" : @"请核对密钥将要发送到的 HTTPS 地址。";
    _endpoint.placeholderString=codex ? @"本机 Codex" : business ? @"https://…/v1/responses" : @"https://…/v1/chat/completions";
    _model.placeholderString=codex || business ? @"留空使用服务默认模型" : @"服务商提供的模型 ID";
    for (NSView *view in _businessControls) view.hidden=!business;
    [_main setFrameSize:NSMakeSize(pageWidth,business ? 812 : 596)];
}
- (void)changeProvider:(id)sender {
    [self stop];
    _key.stringValue=@"";
    _key.placeholderString=@"请填写新密钥";
    NSString *kind=selected(_provider);
    [self setService:kind];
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
    _manualModel.state=_model.stringValue.length && !lookup(_entries,_model.stringValue) ? NSControlStateValueOn : NSControlStateValueOff;
    _connected=[NSMutableSet setWithArray:row[@"connectors"] ?: @[]];
    [self showConnectors:@[]];
    [self showExperts:@[] selected:row[@"expert"]];
    [self changeBusiness:nil];
    _business.state=_business.enabled && [row[@"businessConsent"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
    _enable.enabled=row && ![row[@"id"] isEqual:_activeID];
    _remove.enabled=row && !codex;
    [self setService:kind];
    [self showChoices];
    [self showCapabilities:YES];
    [_main scrollPoint:NSZeroPoint];
}
- (void)switchRow:(id)sender {
    NSDictionary *row=lookup(_rows,selected(_connections));
    [self editRow:row];
    [self report:@"「启用所选」直接使用已保存的信息。如有修改，请点「保存并启用」。" error:NO];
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
        option(_connections,[([row[@"id"] isEqual:_activeID] ? @"使用中 · " : @"") stringByAppendingString:connectionTitle(row,_rows)],row[@"id"]);
    selectValue(_connections,_activeID);
    [self editRow:lookup(_rows,_activeID)];
    [self loadRoles];
}
- (void)loadRoles {
    NSDictionary *settings=EEModel.roleSettings;
    NSUInteger i=0;
    for (NSString *role in @[@"vision",@"review",@"team"]) [_editors[i++] load:settings[role] connections:_rows];
}

- (NSMutableDictionary *)fields {
    if (checked(_manualLevels) && !self.dynamicLevels) {
        [self report:@"档位最多 20 项，每项限 32 位英文、数字、点、下划线或短横线，不能重复。" error:YES];
        return nil;
    }
    NSString *kind=selected(_provider), *model=clean(_model.stringValue);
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
    if ([kind isEqual:@"aioa"] && _business.enabled && checked(_business)) {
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
    NSError *error=nil;
    _updating=YES;
    BOOL ok=[EEModel saveConnection:fields key:_key.stringValue error:&error];
    _updating=NO;
    if (!ok) { [self report:error.localizedDescription ?: @"未能保存连接。" error:YES]; return; }
    [self reload];
    [self report:@"已保存并启用。需要其他模型参与时，请在「多模型协作」核对授权。" error:NO];
}
- (void)enable:(id)sender {
    [self stop];
    if (![_rows isEqual:EEModel.connections] || ![EEModel selectProfile:_editing[@"id"]]) {
        [self report:@"连接不可用，请重新选择。" error:YES];
        return;
    }
    [self report:@"已启用所选连接。" error:NO];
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
    if ([kind isEqual:@"connectors"]) [self showConnectors:rows];
    else if ([kind isEqual:@"experts"]) [self showExperts:rows selected:selected(_experts)];
    else {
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
        NSString *active=clean(_model.stringValue);
        if (merged.count<4096 && known[active] && !lookup(merged,active)) [merged addObject:known[active]];
        _entries=merged.copy;
        [self showChoices];
        [self showCapabilities:NO];
    }
}
- (void)refresh:(NSButton *)sender {
    NSString *kind=@[@"models",@"connectors",@"experts"][sender.tag];
    NSMutableDictionary *fields=self.fields;
    if (!fields) return;
    [fields removeObjectsForKeys:@[@"connectors",@"expert",@"businessConsent"]];
    fields[@"directory"]=kind;
    NSUInteger token=[self begin:@"正在读取目录…"];
    __weak EEManagerWindow *weak=self;
    id operation=[EEModel fetchCatalog:fields.copy key:_key.stringValue completion:^(NSArray *rows,NSString *message){
        EEManagerWindow *owner=weak;
        if (!owner || owner->_generation!=token) return;
        [owner stop];
        if (message.length || !rows.count) {
            [owner report:message.length ? message : @"没有可用选项，保留原有目录。" error:YES];
            return;
        }
        [owner apply:rows directory:kind];
        [owner report:[NSString stringWithFormat:@"已读取 %lu 项。请核对选择后保存。",(unsigned long)rows.count] error:NO];
    }];
    if (token==_generation) _operation=operation;
}
- (void)profileChanged:(NSNotification *)note {
    if (_updating) return;
    [self reload];
    [self report:@"模型或授权已变更，已重新载入当前设置。" error:NO];
}
- (void)open:(BOOL)newConnection {
    if (!self.window.isVisible) {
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
}
- (void)windowWillClose:(NSNotification *)notification {
    [NSNotificationCenter.defaultCenter removeObserver:self];
    [self stop];
    [self.window makeFirstResponder:nil];
    _key.stringValue=@"";
    if (manager==self) manager=nil;
}
- (BOOL)check {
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
    _entries=@[];
    _endpoint.stringValue=@"https://offline.example.invalid/v1/chat/completions";
    [self showCapabilities:YES];
    if (_manual.enabled) return NO;

    NSDictionary *apiRoles=@{@"vision":@{@"id":@"sample"}};
    if (needsCodexLogin(@"codex",@{}) || needsCodexLogin(@"sample",apiRoles) ||
        !needsCodexLogin(@"codex",apiRoles) || !needsCodexLogin(@"sample",@{@"review":@{@"id":@"codex"}})) return NO;
    _tabs.selectedSegment=1;
    [self changePage:nil];
    for (EEManagerRole *editor in _editors) {
        [editor load:@{@"id":@"sample",@"model":@"visible",@"effort":@"light",@"consent":@YES,@"includeImageDraft":@YES}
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
