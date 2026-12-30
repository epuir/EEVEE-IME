// Integrated with the control center. Never derive navigation or actions from search text.
namespace teach {
enum { Title, Keywords, Steps, Quiz, Left, Right, Correct, Destination };
NSArray<NSArray *> *catalog() {
    return @[
        @[@"拼音选词",@"打字 你好 拼音 选词 简拼 中文 补全 锁定",
          [NSString stringWithFormat:@"1   切换到 EEVEE，键入 nihao。\n2   空格选第一项，数字键选其他候选。\n3   按 %@ 锁定简拼中的字。联网补全需要配置模型。",EEShortcutLabel(EEShortcutLock)],
          @"普通拼音需要配置模型吗？",@"不用，离线可用",@"每次都需要",@0,@(PadPage)],
        @[@"AI 指令",@"指令 固定 备选 追问 候选 连续 生成 翻译",
          @"1   在普通文本框输入 <给我三个会议标题>。\n2   核对结果后选一条，或点「固定」。\n3   继续点选不同答案。按 Esc 结束本次选择。",
          @"如何连续选用多个结果？",@"反复生成",@"先固定候选",@1,@(PadPage)],
        @[@"桌面助手",@"终端 桌面 特效 脚本 飘雪 星星 倒计时 标签 排队",
          [NSString stringWithFormat:@"1   按 %@ 打开桌面 AI 指令，填写需求。\n2   新建标签可以同时准备其他方案。\n3   核对命令、工作目录和权限后再决定是否运行。",EEShortcutLabel(EEShortcutDesktop)],
          @"运行前先检查什么？",@"命令和工作目录",@"只看名称",@0,@(TerminalPage)],
        @[@"图片与截图",@"图片 截图 识图 屏幕 录屏 权限 附件",
          [NSString stringWithFormat:@"1   确认所用连接支持图片。\n2   输入拼音后按 %@ 预览窗口。\n3   检查图片中是否含有私人信息，核对接收服务后再提交。",EEShortcutLabel(EEShortcutVision)],
          @"预览中发现敏感内容怎么办？",@"直接发送",@"取消或重新选区",@1,@(AI)],
        @[@"网页与检索",@"网址 浏览器 官网 网站 网页 搜索 联网 天气 收藏",
          @"1   独立聊天输入 /web 和公开关键词。\n2   在检索窗确认关键词与接收方。\n3   核对来源和日期，可点「带回聊天」。",
          @"适合公开检索的是哪一项？",@"某地天气",@"内部项目代号",@0,@(SitesPage)],
        @[@"表格与公式",@"表格 数据 Excel WPS Numbers 单元格 公式 像素 TSV",
          @"1   打开「表格与公式」，填写目标范围。\n2   选填充公式，检查首行公式和相对引用。\n3   预览后复制、导出或核对原选区再写入。",
          @"准备覆盖已有数据前应怎么做？",@"直接覆盖",@"备份并复核范围",@1,@(-1)],
        @[@"创作与脚本",@"创作 代码 Cocos Blender 建模 Python 脚本 JavaScript",
          @"1   在编辑器说明目标和软件版本。\n2   预览生成的脚本，核对诊断和资源路径。\n3   先备份再尝试，语法检查无法验证执行效果。",
          @"通过语法检查等于可以安全运行吗？",@"仍需核对",@"肯定安全",@0,@(PadPage)],
        @[@"记忆与项目",@"记忆 任务 资料库 项目 同事 Git 需求 单子 Bug",
          [NSString stringWithFormat:@"1   按 %@ 绑定本机资料。\n2   选择允许访问项目的来源应用。\n3   查询时检查命中范围。查需求和 Bug 另需在工作空间授权。",EEShortcutLabel(EEShortcutProjects)],
          @"谁可以引用已绑定的资料？",@"所有软件",@"获授权的来源",@1,@(ProjectsPage)],
        @[@"模型管理",@"配置 模型 连接 密钥 服务 账号 Codex API 协作 DeepSeek AIOA",
          @"1   在 AI 能力中打开模型管理器。\n2   选择服务，核对地址、模型和图片能力。\n3   再按需要开启协作。不同服务会独立处理请求并可能收费。",
          @"更换协作账号后需要做什么？",@"重新核对授权",@"直接沿用旧权限",@0,@(AI)]
    ];
}
NSInteger match(NSString *question) {
    NSInteger score=0,selected=-1,i=0;
    for (NSArray *item in catalog()) {
        NSInteger points=0;
        for (NSString *key in [item[Keywords] componentsSeparatedByString:@" "])
            if ([question rangeOfString:key options:NSCaseInsensitiveSearch].location!=NSNotFound) points+=key.length;
        if (points>score) { score=points; selected=i; }
        ++i;
    }
    return selected;
}
BOOL done(NSInteger idx) {
    return [prefs() boolForKey:[NSString stringWithFormat:@"EELesson%ld",(long)idx]];
}
NSUInteger count() { NSUInteger n=0; for (NSInteger i=0;i<9;++i) if (done(i)) ++n; return n; }
NSString *hint(NSInteger page) {
    if (EEVaultOffline() || [prefs() boolForKey:@"EEGuideHintsOff"]) return nil;
    NSString *tip=@{@(PadPage):@"试试输入 nihao 再按空格。更多练习在「学习中心」。",
                    @(HomePage):@"第一次使用？点右上角「帮助」中的「学习中心」试试三步入门。",
                    @(AI):@"先选主模型，再分别核对识图和复核的接收服务。",
                    @(ChatsPage):@"试试 /web 加公开关键词。发送前可以检查内容。",
                    @(TerminalPage):@"生成方案后先核对脚本，切换标签不会执行它。",
                    @(WorkspacePage):@"先确认连接与查询权限，再试试查我的需求。"}[@(page)];
    NSString *key=[NSString stringWithFormat:@"EEGuideSeen%ld",(long)page];
    if (!tip || [prefs() boolForKey:key]) return nil;
    [prefs() setBool:YES forKey:key];
    return tip;
}
}
@interface EELearningView : NSView
@property(copy) void (^openPage)(NSInteger);
- (void)selectTab:(NSInteger)tab;
- (BOOL)checks;
@end

@implementation EELearningView {
    NSInteger _tab,_lesson,_step;
    BOOL _pinned;
    NSString *_chosen;
    NSTextField *_box,*_notice,*_sample,*_progress;
    NSTextView *_article;
    EEModel *_mentor;
    NSTimer *_clock;
    EEEffectsCanvas *_scene;
    NSView *_stage;
    NSUInteger _epoch;
    NSMutableArray<NSButton *> *_lessons;
}
- (instancetype)initWithFrame:(NSRect)frame {
    if (!(self=[super initWithFrame:frame])) return nil;
    _step=MIN(2,MAX(0,[prefs() integerForKey:@"EEGuideStep"]));
    [self selectTab:[prefs() boolForKey:@"EEGuideTourDone"] ? 1 : 0];
    return self;
}
- (void)cancel {
    ++_epoch;
    [_mentor cancel]; _mentor=nil;
    [_clock invalidate]; _clock=nil; _scene=nil;
}
- (void)viewWillMoveToSuperview:(NSView *)view {
    if (!view) [self cancel];
    [super viewWillMoveToSuperview:view];
}
- (NSButton *)choice:(NSString *)title x:(CGFloat)x y:(CGFloat)y w:(CGFloat)w tag:(NSInteger)tag action:(SEL)action {
    NSButton *b=button(self,self,action,title,x,y,w,tag);
    b.font=[NSFont systemFontOfSize:13 weight:NSFontWeightMedium];
    return b;
}
- (NSTextField *)input:(NSString *)placeholder y:(CGFloat)y {
    NSTextField *entry=[[NSTextField alloc] initWithFrame:rect(self,18,y,373,30)];
    entry.font=[NSFont systemFontOfSize:15]; entry.placeholderString=placeholder;
    entry.autoresizingMask=NSViewMinYMargin;
    [self addSubview:entry];
    return entry;
}
- (void)reading:(CGFloat)y height:(CGFloat)height {
    NSScrollView *sc=[[NSScrollView alloc] initWithFrame:rect(self,17,y,NSWidth(self.bounds)-34,height)];
    sc.hasVerticalScroller=YES; sc.autoresizingMask=NSViewWidthSizable|NSViewMinYMargin;
    _article=[[NSTextView alloc] initWithFrame:sc.contentView.bounds];
    _article.editable=NO; _article.richText=NO;
    _article.autoresizingMask=NSViewWidthSizable;
    _article.textContainer.widthTracksTextView=YES;
    _article.font=[NSFont systemFontOfSize:14];
    _article.textContainerInset=NSMakeSize(7,9);
    sc.documentView=_article; [self addSubview:sc];
}
- (void)progress {
    _progress.stringValue=[NSString stringWithFormat:@"已完成 %lu / 9",(unsigned long)teach::count()];
    for (NSButton *b in _lessons) {
        NSString *name=teach::catalog()[b.tag][teach::Title];
        b.title=teach::done(b.tag) ? [@"✓ " stringByAppendingString:name] : name;
        b.state=b.tag==_lesson ? NSControlStateValueOn : NSControlStateValueOff;
    }
}
- (void)tab:(NSButton *)b { [self selectTab:b.tag]; }
- (void)selectTab:(NSInteger)tab {
    [self cancel];
    for (NSView *v in self.subviews.copy) [v removeFromSuperview];
    _tab=tab; _pinned=NO; _chosen=@"";
    _lessons=[NSMutableArray array];
    _box=_notice=_sample=nil; _article=nil; _stage=nil;
    CGFloat w=NSWidth(self.bounds);
    NSArray *sections=@[@"三步入门",@"全部课程",@"问伊布",@"新版介绍"];
    for (NSInteger i=0;i<4;++i) {
        NSButton *b=[self choice:sections[i] x:i*104 y:0 w:102 tag:i action:@selector(tab:)];
        [b setButtonType:NSButtonTypePushOnPushOff]; b.state=tab==i ? NSControlStateValueOn : NSControlStateValueOff;
    }
    _progress=text(self,@"",432,6,w-436,13,YES);
    tile(self,42,382);
    if (!tab) [self tour];
    else if (tab==1) {
        for (NSInteger i=0;i<9;++i) {
            NSButton *b=[self choice:@"" x:12+(i%3)*180 y:52+32*(i/3) w:176 tag:i action:@selector(lesson:)];
            [b setButtonType:NSButtonTypePushOnPushOff];
            [_lessons addObject:b];
        }
        [self reading:155 height:107];
        _notice=text(self,@"",19,273,w-41,14);
        [self choice:@"" x:16 y:300 w:173 tag:0 action:@selector(answer:)];
        [self choice:@"" x:196 y:300 w:173 tag:1 action:@selector(answer:)];
        [self choice:@"前往功能 ↗" x:380 y:300 w:164 tag:0 action:@selector(visit:)];
        [self chooseLesson:_lesson];
        [self choice:@"重做入门练习" x:16 y:369 w:169 tag:0 action:@selector(restart:)];
        [self choice:@"继续上次练习" x:193 y:369 w:165 tag:0 action:@selector(tab:)];
    } else if (tab==2) {
        text(self,@"先查本机教程",18,59,w-38,18);
        _box=[self input:@"例如，如何设置截图识图？" y:98];
        _box.target=self; _box.action=@selector(find:);
        [self choice:@"查教程" x:401 y:97 w:139 tag:0 action:@selector(find:)];
        [self reading:143 height:195];
        _article.string=@"只搜索随安装包提供的课程。需要模型解释时，先核对问题、课程和接收方。";
        [self choice:@"请 AI 详解…" x:15 y:358 w:139 tag:0 action:@selector(explain:)];
        [self choice:@"停止" x:160 y:358 w:83 tag:0 action:@selector(stop:)];
        [self choice:@"查看匹配课程" x:252 y:358 w:160 tag:0 action:@selector(related:)];
    } else {
        text(self,[version() stringByAppendingString:@"    ·    Mac 新版介绍"],18,62,w-40,19);
        [self reading:104 height:184];
        _article.string=@"指令中心\n在「AI 指令」选「自由编程」并插入示例，打开绘图面板后点运行。可导出独立 Mac 或 Windows 应用。\n\n聊天与表情包\n输入 <表情 鼓掌> 搜图。聊天会遮盖能识别的敏感值，自动查证按窗口授权。\n\n工作空间与输入\n在工作空间打开伊布记忆，管理连续联想和本机组词。WPS 可新建工作簿，原选区写入取决于辅助功能支持。";
        NSButton *tips=[NSButton checkboxWithTitle:@"显示首次使用提示" target:self action:@selector(hints:)];
        tips.frame=rect(self,20,311,200,28); tips.autoresizingMask=NSViewMinYMargin;
        tips.state=[prefs() boolForKey:@"EEGuideHintsOff"] ? NSControlStateValueOff : NSControlStateValueOn;
        [self addSubview:tips];
        [self choice:@"重置首次提示" x:230 y:309 w:155 tag:0 action:@selector(resetHints:)];
        _notice=text(self,@"重置不会清空答题进度。",19,361,w-39,13,YES);
    }
    [self progress];
}
- (void)hints:(NSButton *)b {
    [prefs() setBool:b.state!=NSControlStateValueOn forKey:@"EEGuideHintsOff"];
}
- (void)resetHints:(id)sender {
    for (NSUInteger i=0;i<titles().count;++i)
        [prefs() removeObjectForKey:[NSString stringWithFormat:@"EEGuideSeen%lu",(unsigned long)i]];
    _notice.stringValue=@"已重置，下次打开对应功能页时会按上方开关显示提示。";
}
- (void)finish:(NSInteger)lesson {
    if (!EEVaultOffline()) [prefs() setBool:YES forKey:[NSString stringWithFormat:@"EELesson%ld",(long)lesson]];
    [self progress];
}
- (void)chooseLesson:(NSInteger)index {
    _lesson=index;
    NSArray *item=teach::catalog()[index];
    _article.string=item[teach::Steps];
    [_article scrollRangeToVisible:NSMakeRange(0,0)];
    _notice.stringValue=item[teach::Quiz];
    for (NSView *v in self.subviews) if ([v isKindOfClass:NSButton.class]) {
        NSButton *option=(NSButton *)v;
        if (option.action==@selector(answer:)) option.title=item[teach::Left+option.tag];
    }
    [self progress];
}
- (void)lesson:(NSButton *)b { [self chooseLesson:b.tag]; }
- (void)answer:(NSButton *)b {
    if (b.tag==[teach::catalog()[_lesson][teach::Correct] integerValue]) {
        [self finish:_lesson]; _notice.stringValue=@"答对了！可继续下一课，或打开对应功能。";
    } else _notice.stringValue=@"再看一下上面的步骤，换一个答案试试。";
}
- (void)visit:(id)sender {
    NSInteger dest=[teach::catalog()[_lesson][teach::Destination] integerValue];
    if (dest==-1) EEOpenSheets(@"");
    else if (_openPage) _openPage(dest);
}
- (NSInteger)findLesson {
    [self cancel];
    NSString *q=[_box.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    NSInteger i=q.length && q.length<=200 ? teach::match(q) : -1;
    if (i<0) _article.string=@"没有匹配的课程。请试试「拼音」「固定」「桌面」「截图」「网页」「表格」「创作」「项目」或「模型」，问题限 200 字。";
    else {
        NSArray *item=teach::catalog()[i];
        _article.string=[NSString stringWithFormat:@"%@\n\n%@",item[teach::Title],item[teach::Steps]];
    }
    [_article scrollRangeToVisible:NSMakeRange(0,0)];
    return i;
}
- (void)find:(id)sender { [self findLesson]; }
- (void)related:(id)sender {
    NSInteger i=[self findLesson];
    if (i>=0) { _lesson=i; [self selectTab:1]; }
}
- (void)stop:(id)sender { [self findLesson]; }
- (void)explain:(id)sender {
    if ([self findLesson]<0 || EEVaultOffline()) return;
    NSString *question=_box.stringValue.copy;
    if (!EEAllowsSharing(question,200)) { _article.string=@"请移除敏感信息后重试，未发送。"; return; }
    NSString *prompt=[NSString stringWithFormat:@"问题\n%@\n\n本机教程\n%@",question,_article.string];
    NSString *provider=EERecipient();
    NSUInteger epoch=_epoch;
    NSAlert *a=[NSAlert new];
    a.messageText=[NSString stringWithFormat:@"请 %@ 详解？",EEProviderLabel()];
    a.informativeText=[@"只发送以下内容，可能计费。不会附图、调用业务连接器或读取其他记录。\n\n" stringByAppendingString:prompt];
    [a addButtonWithTitle:@"取消"]; [a addButtonWithTitle:@"确认发送"];
    if ([a runModal]!=NSAlertSecondButtonReturn || epoch!=_epoch || ![question isEqual:_box.stringValue] ||
        ![provider isEqual:EERecipient()]) return;
    _mentor=[EEModel new];
    _article.string=@"正在解释本课步骤…";
    __weak EELearningView *weak=self;
    BOOL (^current)(void)=^BOOL{
        EELearningView *page=weak;
        return page && page->_epoch==epoch && [question isEqual:page->_box.stringValue] && [provider isEqual:EERecipient()];
    };
    [_mentor chat:prompt instructions:@"仅根据提供的 EEVEE Mac 教程解释操作。资料不足请直说，不编造菜单或快捷键。"
        jpeg:nil valid:current completion:^(NSString *reply,NSString *error){
            EELearningView *page=weak;
            if (!page || epoch!=page->_epoch) return;
            page->_article.string=current() ? (reply.length ? reply : error ?: @"未得到回答。") : @"问题或服务已变更，请重新查询。";
            page->_mentor=nil;
        }];
}
- (void)tour {
    CGFloat w=NSWidth(self.bounds);
    NSImageView *hero=[[NSImageView alloc] initWithFrame:rect(self,20,63,68,68)];
    hero.autoresizingMask=NSViewMinYMargin;
    hero.image=skin(EESkinIndex()); hero.imageScaling=NSImageScaleProportionallyUpOrDown;
    [self addSubview:hero];
    text(self,@[@"01   拼出第一句话",@"02   连续选两个标题",@"03   预览桌面特效"][_step],106,70,w-128,21);
    text(self,@"离线练习  ·  不写入原窗口，不运行脚本",107,105,w-128,13,YES);
    _notice=text(self,@"",21,149,w-42,14);
    if (!_step) {
        _notice.stringValue=@"输入 nihao，再点「你好」或按回车。";
        _box=[self input:@"用英文键入 nihao" y:194];
        _box.target=self; _box.action=@selector(spell:);
        [self choice:@"1   你好" x:405 y:192 w:133 tag:0 action:@selector(spell:)];
        [self choice:@"2   你号" x:405 y:229 w:133 tag:1 action:@selector(spell:)];
    } else if (_step==1) {
        _notice.stringValue=@"先点「固定」，再依次点选两个不同的标题。";
        [self choice:@"固定" x:17 y:206 w:95 tag:0 action:@selector(pin:)];
        [self choice:@"沿海慢行" x:124 y:206 w:122 tag:1 action:@selector(pick:)];
        [self choice:@"海边日记" x:254 y:206 w:122 tag:2 action:@selector(pick:)];
        [self choice:@"风的方向" x:384 y:206 w:122 tag:3 action:@selector(pick:)];
    } else {
        _notice.stringValue=@"选一个效果，只在下方预览。";
        _stage=[[NSView alloc] initWithFrame:rect(self,20,185,347,142)];
        _stage.wantsLayer=YES; _stage.layer.masksToBounds=YES; _stage.layer.cornerRadius=10;
        _stage.layer.backgroundColor=[NSColor colorWithSRGBRed:.08 green:.11 blue:.24 alpha:1].CGColor;
        _stage.autoresizingMask=NSViewMinYMargin;
        [self addSubview:_stage];
        for (NSInteger i=0;i<3;i++)
            [self choice:@[@"飘雪",@"星星",@"倒计时"][i] x:387 y:184+45*i w:137 tag:i action:@selector(play:)];
    }
    _sample=text(self,@"",22,_step==2 ? 330 : 269,w-48,15);
    [self choice:@"跳过入门" x:17 y:373 w:115 tag:0 action:@selector(skip:)];
    if (_step>0) [self choice:@"上一步" x:257 y:373 w:123 tag:-1 action:@selector(advance:)];
    [self choice:_step<2 ? @"下一步" : @"查看全部课程" x:388 y:373 w:154 tag:1 action:@selector(advance:)];
}
- (void)spell:(NSControl *)sender {
    NSString *s=_box.stringValue.lowercaseString;
    BOOL right=([s isEqual:@"nihao"] || [s isEqual:@"你好"]) && (sender==_box || sender.tag==0);
    _sample.stringValue=right ? @"你好！试试下一步的固定候选。" : @"再试一次，输入 nihao 后选择第一项。";
    if (right) [self finish:0];
}
- (void)pin:(NSButton *)b {
    _pinned=!_pinned; b.title=_pinned ? @"取消固定" : @"固定"; _chosen=@""; _sample.stringValue=@"";
}
- (void)pick:(NSButton *)b {
    if (!_pinned) { _sample.stringValue=@"先固定候选，才能连续点选。"; return; }
    if ([_chosen containsString:b.title]) return;
    BOOL second=_chosen.length>0;
    _chosen=[_chosen stringByAppendingString:b.title]; _sample.stringValue=_chosen;
    if (second) { [self finish:1]; _notice.stringValue=@"已经连续填入两个标题，点下一步试试特效。"; }
}
- (void)play:(NSButton *)b {
    [self cancel]; [self finish:2];
    [_scene.layer removeFromSuperlayer];
    for (CALayer *layer in _stage.layer.sublayers.copy) [layer removeFromSuperlayer];
    for (NSView *v in _stage.subviews.copy) [v removeFromSuperview];
    _scene=[[EEEffectsCanvas alloc] initWithSeed:71];
    [_stage.layer addSublayer:_scene.layer];
    BOOL count=b.tag==2;
    NSTextField *digits=[NSTextField labelWithString:@"3"];
    if (count) {
        digits.frame=NSMakeRect(20,36,307,72); digits.font=[NSFont monospacedDigitSystemFontOfSize:54 weight:NSFontWeightBold];
        digits.alignment=NSTextAlignmentCenter; digits.textColor=NSColor.whiteColor; [_stage addSubview:digits];
    }
    EEWeather::Settings settings; settings.kind=b.tag==1 ? EEWeather::Stars : EEWeather::Snow;
    __weak EELearningView *weak=self;
    __block int frames=0;
    _clock=[NSTimer scheduledTimerWithTimeInterval:1.0/25 repeats:YES block:^(NSTimer *t) {
        EELearningView *page=weak;
        if (!page || ++frames>100) { [t invalidate]; return; }
        if (count) digits.stringValue=frames>=75 ? @"完成" : [NSString stringWithFormat:@"%d",3-frames/25];
        else [page->_scene preview:settings size:CGSizeMake(347,142) seconds:1.0/25];
    }];
    _sample.stringValue=@"预览约 4 秒，不会开启桌面效果。";
}
- (void)skip:(id)sender {
    [prefs() setBool:YES forKey:@"EEGuideTourDone"]; [self selectTab:1];
}
- (void)restart:(id)sender {
    [prefs() setBool:NO forKey:@"EEGuideTourDone"]; _step=0;
    [prefs() setInteger:0 forKey:@"EEGuideStep"]; [self selectTab:0];
}
- (void)advance:(NSButton *)b {
    if (b.tag>0 && _step==2) { [self skip:nil]; return; }
    _step=MIN(2,MAX(0,_step+b.tag)); [prefs() setInteger:_step forKey:@"EEGuideStep"]; [self selectTab:0];
}
- (BOOL)checks {
    if (!EEVaultOffline() || teach::catalog().count!=9 || teach::match(@"写 Excel 公式")!=5 ||
        teach::match(@"怎么固定候选")!=1 || teach::match(@"无匹配的描述")!=-1) return NO;
    for (NSInteger i=0;i<3;++i) { _step=i; [self selectTab:0]; if (!_notice.stringValue.length) return NO; }
    [self selectTab:1];
    for (NSInteger i=0;i<9;++i) { [self chooseLesson:i]; if (!_article.string.length || !_notice.stringValue.length) return NO; }
    [self selectTab:2]; _box.stringValue=@"如何联网查天气";
    if ([self findLesson]!=4 || ![_article.string containsString:@"/web"]) return NO;
    [self selectTab:3];
    return _article.string.length>0;
}
@end
