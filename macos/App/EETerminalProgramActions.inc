// Included in EETerminalEditor. The editor, queue, versions and running jobs
// stay alive across layout switches. Only the source pane is collapsed.
- (void)focusLayout:(BOOL)focused {
    if (!_desktop || _focused==focused) return;
    _focused=focused;
    for (NSView *v in @[_command.enclosingScrollView,_heading,_inspectButton,_copyButton,_example]) v.hidden=focused;
    _focusButton.title=focused ? @"展开编辑" : @"专注模式";
    _focusButton.toolTip=focused ? @"显示脚本编辑区，保留本页需求和方案" : @"收起脚本编辑区，展开本页需求";
    CGFloat y=focused ? NSMaxY(_command.enclosingScrollView.frame)+25 : 402;
    CGFloat delta=y-NSMaxY(_send.frame);
    for (NSView *v in @[_mode,_history,_solo,_cancel,_send]) {
        v.frame=NSOffsetRect(v.frame,0,delta);
        BOOL right=v==_cancel || v==_send;
        v.autoresizingMask=focused ? (right ? topRight : topLeft) : (right ? bottomRight : bottomLeft);
    }
    NSScrollView *area=_request.enclosingScrollView;
    [area setFrameSize:NSMakeSize(NSWidth(area.frame),NSHeight(area.frame)+delta)];
    area.autoresizingMask=focused ? NSViewWidthSizable|NSViewHeightSizable : bottomWide;
}
- (void)focusToggle:(id)sender {
    BOOL focused=!_focused;
    [self focusLayout:focused];
    if (!EEVaultOffline()) {
        [NSUserDefaults.standardUserDefaults setBool:focused forKey:@"EEDesktopFocus"];
        for (EETerminalEditor *room in desktopPages()) [room focusLayout:focused];
    }
    [_surface.window makeFirstResponder:focused ? _request : _command];
}
- (BOOL)isDrawing:(NSString *)source {
    return _desktop && (EEProgram::marked(source) || _engine==EEProgram::Drawing ||
        (_engine==EEProgram::Auto && _resolved==EEProgram::Drawing));
}
- (void)updateModeTitle {
    BOOL drawing=[self isDrawing:_command.string];
    _heading.stringValue=drawing ? @"编辑区 · 自由编程 · 支持粘贴完整程序" :
        _engine==EEProgram::Auto && _resolved==EEProgram::Auto ?
        @"编辑区 · 自动识别绘图程序或 zsh 命令" : @"编辑区 · 完整 zsh 命令 · 运行前请核对";
    _chooser.toolTip=drawing ? @"当前按跨平台绘图程序处理" :
        _resolved==EEProgram::Shell || _engine==EEProgram::Shell ? @"当前按 macOS zsh 命令处理" :
        @"在本机判断任务类型。桌面特效使用自由编程，系统操作使用 zsh";
    _chooseDirectory.hidden=_folder.hidden=drawing;
    _programNote.hidden=!drawing;
    _saveVersion.title=[[[self preview] objectForKey:@"drawing"] boolValue] ? @"收藏预览程序" : @"另存预览到最近";
    _save.title=drawing ? @"收藏编辑区" : @"另存编辑区";
    _exportButton.enabled=!_cancel.enabled && ((_adopt.enabled && [[self preview][@"drawing"] boolValue]) ||
        [self isDrawing:_command.string]);
    [_mode setEnabled:!drawing forSegment:2];
    if (drawing && _mode.selectedSegment==2) _mode.selectedSegment=0;
}
- (void)engineChanged:(id)sender {
    EEProgram::Route choice=(EEProgram::Route)_chooser.indexOfSelectedItem;
    if (_engine==choice) return;
    if (_versions.count || _turns.count || _job || _player || _command.string.length) {
        [_chooser selectItemAtIndex:_engine];
        EETerminalEditor *room=[EETerminalEditor createCommand];
        if (!room) return;
        room->_request.string=_request.string.length ? _request.string : (_lastQuestion ?: @"");
        [room->_chooser selectItemAtIndex:choice];
        [room engineChanged:nil];
        [room present];
        [room notice:@"原方案已保留。只复制了需求，请核对后发送。"];
        return;
    }
    _engine=choice;
    _resolved=EEProgram::Auto;
    [self busy:NO];
    [self notice:_chooser.toolTip];
}
- (NSString *)programTitle {
    return EETerminalName(_name.stringValue) ?: EETerminalName([self preview][@"title"]) ?: @"桌面绘图";
}
- (void)saveProgram:(NSString *)code {
    NSString *error=EEProgram::problem(code);
    if (error) { [self notice:error]; return; }
    NSString *title=[self programTitle];
    if (!approve(@"收藏自由程序？",@"加密保存到本机「程序库」。可在这里重新打开或删除，不会自动运行。",@"收藏",
        @"名称",title,@"完整程序",code)) return;
    if (EEProgram::update(@{@"name":title,@"script":code},NO)) [self notice:@"已保存到「程序库」。"];
    else [self notice:@"未保存。请检查本机钥匙串或程序库是否已满（最多 64 份）。"];
}
- (void)programLibrary:(id)sender {
    NSArray *items=EEProgram::saved();
    if (!items.count) { [self notice:items ? @"程序库为空。可收藏编辑区或预览版的绘图程序。" : @"无法读取程序库，请检查钥匙串。"]; return; }
    NSAlert *a=alert(@"我的自由程序",@"保存在本机。打开后可查看源码、调节、运行或导出。",@"新标签打开");
    [a addButtonWithTitle:@"删除…"];
    NSPopUpButton *list=[[NSPopUpButton alloc] initWithFrame:NSMakeRect(0,0,412,32) pullsDown:NO];
    for (NSDictionary *entry in items)
        [list addItemWithTitle:[NSString stringWithFormat:@"%ld · %@",(long)list.numberOfItems+1,entry[@"name"]]];
    a.accessoryView=list;
    NSModalResponse choice=[a runModal];
    if (list.indexOfSelectedItem<0) return;
    NSDictionary *item=items[list.indexOfSelectedItem];
    if (choice==NSAlertThirdButtonReturn) {
        if (approve(@"从程序库删除？",@"已打开的标签保持不变。",@"确认删除",@"名称",item[@"name"],@"完整程序",item[@"script"]) &&
            !EEProgram::update(item,YES)) [self notice:@"删除失败，请重新打开程序库。"];
    } else if (choice==NSAlertSecondButtonReturn) {
        EETerminalEditor *room=[EETerminalEditor createCommand];
        if (!room) return;
        [room->_chooser selectItemAtIndex:EEProgram::Drawing];
        [room engineChanged:nil];
        room->_name.stringValue=item[@"name"];
        room->_command.string=item[@"script"];
        [room focusLayout:NO];
        [room present];
        [room inspect:nil];
    }
}
- (void)exportProgram:(id)sender {
    NSDictionary *version=[self preview];
    NSString *script=_command.string.copy;
    BOOL preview=version && [version[@"drawing"] boolValue] && ![version[@"issue"] length];
    if (preview && script.length && ![script isEqual:version[@"script"]]) {
        NSAlert *pick=alert(@"选择导出版本",@"两份程序内容不同。下一步选择导出平台。",@"预览版");
        [pick addButtonWithTitle:@"编辑区"];
        NSModalResponse selected=[pick runModal];
        if (selected!=NSAlertSecondButtonReturn && selected!=NSAlertThirdButtonReturn) return;
        preview=selected==NSAlertSecondButtonReturn;
    }
    if (preview) script=version[@"script"];
    NSString *error=EEProgram::problem(script);
    if (error) { [self notice:error]; return; }
    EESceneExport(_surface.window,script,[self programTitle]);
}
- (void)playerEnded:(NSTask *)task {
    if (!_player || task!=_player) return;
    _player=nil;
    _runStatus.toolTip=_runStatus.stringValue=task.terminationStatus ? @"绘图面板已停止" : @"绘图面板已关闭";
    [self busy:_cancel.enabled];
}
- (void)runProgram:(NSString *)code {
    NSString *error=EEProgram::problem(code);
    if (error) { [self notice:error]; return; }
    NSString *title=[self programTitle];
    if (!approve(@"打开独立绘图面板？",@"在独立面板中点击运行，可随时调节和停止。若程序使用鼠标位置，仅作绘图输入。",@"打开面板",
        @"名称",title,@"完整绘图程序",code)) return;
    _player=EESceneLaunch(code,title,&error);
    if (!_player) { [self notice:error.length ? error : @"未能打开绘图面板。"]; return; }
    // The launcher owns terminationHandler to clean up its temporary app.
    // Observe the child without replacing that handler or blocking AppKit.
    NSTask *player=_player;
    __weak EETerminalEditor *weak=self;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY,0),^{
        [player waitUntilExit];
        dispatch_async(dispatch_get_main_queue(),^{ [weak playerEnded:player]; });
    });
    if (_resolved==EEProgram::Auto && !_versions.count) _resolved=EEProgram::Drawing;
    _runStatus.toolTip=_runStatus.stringValue=@"绘图面板已打开";
    [self busy:NO];
    [self notice:@"请在独立面板里启动和调节特效。关闭面板或点击「停止运行」可退出。"];
}
- (void)localProgram:(NSString *)code {
    NSString *error=EEProgram::problem(code);
    if (error || _versions.count>=64) { [self notice:error ?: @"已达本页版本上限。"]; return; }
    if (_job || (_versions.count && _resolved==EEProgram::Shell) || _command.string.length) {
        EETerminalEditor *room=[EETerminalEditor createCommand];
        if (!room) return;
        [room localProgram:code];
        [room present];
        return;
    }
    _resolved=EEProgram::Drawing;
    if (_engine==EEProgram::Shell) { _engine=EEProgram::Drawing; [_chooser selectItemAtIndex:_engine]; }
    NSUInteger i=[self remember:@{@"title":@"本地绘图程序",@"script":code,@"issue":@"",@"drawing":@YES} source:@"本地粘贴"];
    [_picker selectItemAtIndex:i+1];
    _request.string=@"";
    [self pick:nil];
    [self notice:@"已在本机检查完整程序，没有调用模型。可直接打开、收藏或导出。"];
}
