- (void)link:(id)sender {
    if (_chosen[@"scene"] && !EEControlEffect(_chosen,EEEffectAudio)) issue(@"特效已变化，请重新选择。");
}
- (void)stopAll:(id)sender {
    if (_scope.selectedSegment!=Current) return;
    NSMutableArray<EETerminalJob *> *jobs=[NSMutableArray array];
    for (EETerminalJob *job in _desk.jobs) if (job.active && !job.stopping) [jobs addObject:job];
    NSArray<NSDictionary *> *effects=EEEffectTasks();
    if (!jobs.count && !effects.count) return;
    NSString *details=[NSString stringWithFormat:@"停止 %lu 个脚本进程组和 %lu 项内置任务，包括已暂停的任务和独立后台。"
        @"脚本未保存的内容可能丢失。保留最近、收藏和登录自启设置。",(unsigned long)jobs.count,(unsigned long)effects.count];
    if ([alert(@"确认关闭全部任务？",details,@"关闭全部") runModal]!=NSAlertSecondButtonReturn) return;
    [self cancelTune];
    BOOL complete=YES;
    // Only act on the exact snapshots that were counted in the confirmation.
    for (EETerminalJob *job in jobs)
        if (job.active && !job.stopping && ![job stop]) complete=NO;
    for (NSDictionary *task in effects)
        if (!EEControlEffect(task,EEEffectStop)) complete=NO;
    if (!complete) issue(@"部分任务状态已变化或无法停止，请检查当前列表。");
}
- (void)cancelTune {
    if (!_tuner) return;
    EEModel *model=_tuner;
    _tuner=nil;
    _tuningTask=nil;
    [model cancel];
    _run.title=@"AI 调节…";
    _note.stringValue=@"本次 AI 调节已取消。";
}
- (void)adjustEffect:(NSString *)request {
    if (!_chosen[@"scene"] || EEVaultOffline() || _tuner) return;
    NSDictionary *task=_chosen;
    NSString *recipient=EEModel.collaborationIdentity;
    NSAlert *a=alert(@"如何调整这项特效？",task[@"details"],@"预览请求");
    NSView *base=[[NSView alloc] initWithFrame:NSMakeRect(0,0,430,86)];
    NSTextView *field=textArea(base,base.bounds,bottomWide,YES);
    field.string=request ?: @"";
    a.accessoryView=base;
    a.window.initialFirstResponder=field;
    if ([a runModal]!=NSAlertSecondButtonReturn) return;
    NSString *question=[field.string stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (!question.length || !EEAllowsSharing(question,1024)) { issue(@"请填写不含隐私信息的调节需求，最多 1024 字。"); return; }
    NSString *rules=@"只调整选中的一项本地桌面特效，不执行命令，不调用工具。只返回一个 JSON 对象，只写需修改的字段。"
        @"允许 speed（0.2 到 4）、density（0.1 到 3）、wind（-3 到 3，左负右正）、color（#RRGGBB 或 default）、"
        @"paused（布尔值）、pile（仅飘雪，布尔值）。不能修改类型、交互或音乐授权。不能满足时返回空对象。";
    NSString *prompt=[NSString stringWithFormat:@"当前特效\n%@\n\n本次要求\n%@",task[@"details"],question];
    NSString *details=[NSString stringWithFormat:@"仅发送下列文字给 %@，可能产生费用。不会附图、音乐、文件路径、脚本或其他任务。回复需要确认才生效。",EEProviderLabel()];
    if (!approve(@"确认请求 AI 调节？",details,@"确认发送",@"处理要求",rules,@"本次完整内容",prompt)) return;
    if (![recipient isEqual:EEModel.collaborationIdentity] || ![task isEqual:_chosen] ||
        ![EEEffectTasks() containsObject:task] || !self.window.visible) {
        issue(@"模型或特效状态已变化，请重新预览。"); return;
    }
    _tuningTask=task;
    _tuner=[EEModel new];
    _run.title=@"取消调节";
    _note.stringValue=@"正在为选中特效生成调整建议…";
    __weak EETerminalView *weak=self;
    __weak EEModel *token=_tuner;
    BOOL (^valid)(void)=^BOOL{
        EETerminalView *owner=weak;
        return owner && token && owner->_tuner==token && owner.window.visible &&
            [recipient isEqual:EEModel.collaborationIdentity] && [task isEqual:owner->_chosen] && [EEEffectTasks() containsObject:task];
    };
    [_tuner chat:prompt instructions:rules jpeg:nil valid:valid completion:^(NSString *reply,NSString *error) {
        EETerminalView *owner=weak;
        if (!owner || !token || owner->_tuner!=token) return;
        BOOL current=valid();
        owner->_tuner=nil;
        owner->_tuningTask=nil;
        owner->_run.title=@"AI 调节…";
        if (!current) { owner->_note.stringValue=@"模型或任务已变化，未应用。"; return; }
        NSDictionary *patch=!error.length && reply.length && reply.length<1024 ?
            [NSJSONSerialization JSONObjectWithData:[reply dataUsingEncoding:NSUTF8StringEncoding] options:0 error:nullptr] : nil;
        NSString *after=EEPreviewEffectChange(task,patch);
        if (!after || [after isEqual:task[@"details"]]) {
            owner->_note.stringValue=@"没有可安全应用的改动，请改用手动调节。"; return;
        }
        owner->_note.stringValue=@"尚未应用调整。";
        if (!approve(@"确认应用这些参数？",@"只影响选中任务本次运行。不会改写收藏、登录项或权限。",@"应用参数",
            @"当前参数",task[@"details"],@"建议参数",after)) return;
        if (![recipient isEqual:EEModel.collaborationIdentity] || ![task isEqual:owner->_chosen] || !EEApplyEffectChange(task,patch)) {
            owner->_note.stringValue=@"目标已变化，没有应用。"; return;
        }
        owner->_note.stringValue=@"已调整选中的特效。";
    }];
}
