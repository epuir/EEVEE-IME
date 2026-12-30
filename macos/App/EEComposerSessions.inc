// Included inside EEComposer. A parked composer has no IMK client, cannot
// type, and never reads a new field on behalf of a pending model request.
- (BOOL)parked { return _parked; }
- (BOOL)idle { return !_parked && _mode==Mode::Typing && !_spelling.length && !_pinnedAnswers.count; }
- (void)rememberOrigin {
    _sessionTarget=nil; _originApp=nil;
    if (EEVaultOffline() || ![prefs() boolForKey:@"EERetainCompositions"]) return;
    NSString *app=[self clientID];
    if (!EEAllowedApp(app) || EEAddressProtectsDraft(app) || EEIsTerminal(app) || ![self foreground:app]) return;
    NSRunningApplication *origin=NSWorkspace.sharedWorkspace.frontmostApplication;
    if (![origin.bundleIdentifier isEqual:app]) return;
    EEPadTarget *target=[EEPadTarget fromShortcut:origin];
    // Without accessibility permission, preserve only a manual copy. Reject
    // a field explicitly identified as sensitive or otherwise unsuitable.
    if (!target.bundle.length && !target.needsPermission) return;
    _originApp=origin;
    if (![target.bundle isEqual:app]) return;
    @try {
        if (![target matchesSelection:_client.selectedRange]) return;
        [target prepareCapture];
        if (target.canCapture) _sessionTarget=target;
    } @catch (NSException *exception) {}
}
- (BOOL)matchesOriginal:(id<IMKTextInput,NSObject>)client {
    if (!_sessionTarget || !client || [self secureInput] || _originApp.terminated ||
        ![_originApp isEqual:NSWorkspace.sharedWorkspace.frontmostApplication]) return NO;
    @try {
        if (![[client bundleIdentifier] isEqual:_sessionTarget.bundle]) return NO;
        NSRange caret=client.selectedRange,mark=client.markedRange;
        if (!mark.length || mark.location==NSNotFound) {
            if (![_sessionTarget matchesSelection:caret] || ![_sessionTarget matchesCaptureOrigin]) return NO;
            // Some hosts drop preedit when deactivated. Repaint our own UI
            // without synthesizing an edit in that case.
            _marked=NO;
            return YES;
        }
        if (_mode!=Mode::Typing || !_marked || mark.length!=_spelling.length ||
            ![_sessionTarget matchesMark:mark selection:caret]) return NO;
        NSRange actual=NSMakeRange(NSNotFound,0);
        NSString *raw=[client stringFromRange:mark actualRange:&actual];
        return NSEqualRanges(mark,actual) && [raw isEqual:_spelling];
    } @catch (NSException *exception) { return NO; }
}
- (NSString *)savedText {
    if (_mode==Mode::Answer && _index<_choices.count) return _choices[_index];
    if (_mode==Mode::Typing) return _spelling;
    if (!_spelling.length) return _draft.copy;
    NSMutableString *value=_draft.mutableCopy;
    if (_caret<=value.length) [value insertString:_spelling atIndex:_caret];
    return value;
}
- (void)updateCard {
    if (!_parked) return;
    NSString *state=_mode==Mode::Typing ? @"拼音" : _mode==Mode::Waiting ? @"生成中…" :
        _mode==Mode::Answer ? @"候选已就绪" : @"指令草稿";
    _cardTitle.stringValue=[NSString stringWithFormat:@"EEVEE  ·  %@  ·  %@",_originApp.localizedName ?: @"原应用",state];
    _cardInfo.stringValue=_sessionTarget ? @"返回原输入框继续 · 15 分钟内有效" : @"无法核对原输入框 · 仅可复制";
}
- (void)copySaved:(id)sender {
    if (!_parked || [self secureInput]) return;
    NSString *text=[self savedText];
    if (!text.length) { NSBeep(); return; }
    NSPasteboard *board=NSPasteboard.generalPasteboard;
    [board clearContents];
    _cardInfo.stringValue=[board setString:text forType:NSPasteboardTypeString] ? @"已复制，请核对后手动粘贴" : @"复制失败";
}
- (void)returnSaved:(id)sender {
    if (!_parked || [self secureInput]) return;
    _requested=YES;
    if (![_sessionTarget raiseOriginalWindow]) {
        _requested=NO;
        _cardInfo.stringValue=@"无法返回原窗口，请复制";
        return;
    }
    if (_parked) _cardInfo.stringValue=@"请切回原输入框，按方向键继续";
}
- (void)closeSaved:(id)sender { if (_parked) [self finish:NO]; }
- (void)sourceQuit:(NSNotification *)note {
    if ([note.userInfo[NSWorkspaceApplicationKey] isEqual:_originApp]) [self closeSaved:nil];
}
+ (void)layoutCards {
    NSRect frame=NSScreen.mainScreen.visibleFrame;
    NSUInteger index=0;
    NSUInteger rows=MAX(1,(NSInteger)((NSHeight(frame)-16)/100));
    for (EEComposer *item in parked) {
        CGFloat x=NSMaxX(frame)-318-(index/rows)*316;
        CGFloat y=NSMaxY(frame)-104-(index%rows)*100;
        [item->_card setFrameOrigin:NSMakePoint(MAX(NSMinX(frame),x),y)];
        ++index;
    }
}
- (void)removeCard {
    if (!_parked) return;
    _parked=_requested=NO;
    [NSWorkspace.sharedWorkspace.notificationCenter removeObserver:self];
    [_expiry invalidate]; _expiry=nil;
    [_card orderOut:nil]; _card=nil; _cardTitle=nil; _cardInfo=nil;
    [parked removeObjectIdenticalTo:self];
    [EEComposer layoutCards];
}
- (BOOL)parkableContent {
    if (_address || _script || _crop || _manualMedia || _frames.count || _pinnedAnswers.count ||
        _writingScript || _referenceCount) return NO;
    if (_mode==Mode::Typing) return _spelling.length && !_sessionTarget.replaced;
    if (_mode==Mode::Draft) return _draft.length || _spelling.length;
    if (_mode==Mode::Waiting) return _backgroundAnswer && _floating;
    return _mode==Mode::Answer && _floating && _index<_choices.count;
}
- (BOOL)park {
    if (_parked) return YES;
    if (!_originApp || _originApp.terminated || ![prefs() boolForKey:@"EERetainCompositions"] ||
        [self secureInput] || !EEAllowedApp(_originApp.bundleIdentifier) || ![self parkableContent]) return NO;
    if (!parked) parked=[NSMutableArray array];
    if (parked.count>=8) [parked.firstObject closeSaved:nil];
    [self stopPrediction];
    [_paging cancel]; _paging=nil;
    [_writingField forget]; _writingField=nil;
    [_panel hide];
    _parked=YES; _resumed=NO; _requested=NO;
    _client=nil;
    [parked addObject:self];
    _card=[[EESavedPanel alloc] initWithContentRect:NSMakeRect(0,0,306,92)
        styleMask:NSWindowStyleMaskBorderless|NSWindowStyleMaskNonactivatingPanel backing:NSBackingStoreBuffered defer:NO];
    _card.releasedWhenClosed=NO;
    _card.hidesOnDeactivate=NO;
    _card.sharingType=NSWindowSharingNone;
    _card.restorable=NO;
    _card.level=NSFloatingWindowLevel;
    _card.movableByWindowBackground=YES;
    _card.collectionBehavior=NSWindowCollectionBehaviorCanJoinAllSpaces|NSWindowCollectionBehaviorFullScreenAuxiliary;
    _cardTitle=[NSTextField labelWithString:@""];
    _cardTitle.font=[NSFont boldSystemFontOfSize:13];
    _cardTitle.frame=NSMakeRect(12,62,280,20);
    _cardTitle.lineBreakMode=NSLineBreakByTruncatingMiddle;
    [_card.contentView addSubview:_cardTitle];
    _cardInfo=[NSTextField labelWithString:@""];
    _cardInfo.frame=NSMakeRect(12,40,280,19);
    _cardInfo.textColor=NSColor.secondaryLabelColor;
    [_card.contentView addSubview:_cardInfo];
    SEL actions[]={@selector(returnSaved:),@selector(copySaved:),@selector(closeSaved:)};
    for (NSUInteger i=0;i<3;++i) {
        NSButton *button=[NSButton buttonWithTitle:@[@"回原窗口",@"复制",@"关闭"][i] target:self action:actions[i]];
        button.frame=NSMakeRect(7+i*98,6,94,30);
        button.enabled=i!=0 || _sessionTarget!=nil;
        [_card.contentView addSubview:button];
    }
    [self updateCard];
    [EEComposer layoutCards];
    [_card orderFrontRegardless];
    NSNotificationCenter *center=NSWorkspace.sharedWorkspace.notificationCenter;
    [center addObserver:self selector:@selector(sourceQuit:) name:NSWorkspaceDidTerminateApplicationNotification object:nil];
    for (NSNotificationName name in @[NSWorkspaceSessionDidResignActiveNotification,NSWorkspaceScreensDidSleepNotification,
             NSWorkspaceWillSleepNotification])
        [center addObserver:self selector:@selector(closeSaved:) name:name object:nil];
    __weak EEComposer *weak=self;
    _expiry=[NSTimer timerWithTimeInterval:900 repeats:NO block:^(__unused NSTimer *timer){ [weak closeSaved:nil]; }];
    [NSRunLoop.mainRunLoop addTimer:_expiry forMode:NSRunLoopCommonModes];
    return YES;
}
+ (instancetype)resumeForClient:(id)client onActivation:(BOOL)activation {
    if (!client || !parked.count || ![prefs() boolForKey:@"EERetainCompositions"]) return nil;
    for (EEComposer *item in [parked.copy reverseObjectEnumerator]) {
        if (!item->_requested && !activation) continue;
        if (![item matchesOriginal:client]) {
            if (item->_requested) item->_cardInfo.stringValue=@"原窗口、控件或选区未匹配，可复制";
            continue;
        }
        [item removeCard];
        item->_client=client;
        item->_resumed=YES;
        [item refresh];
        return item;
    }
    return nil;
}
+ (void)closeParked {
    for (EEComposer *item in parked.copy) [item closeSaved:nil];
}
+ (BOOL)testParkedSessions {
    if (!EEVaultOffline() || parked.count) return NO;
    EEComposer *first=[EEComposer new], *second=[EEComposer new];
    first->_mode=Mode::Typing; first->_spelling=@"nihao";
    second->_mode=Mode::Draft; second->_draft=[@"前后" mutableCopy]; second->_spelling=@"zhong"; second->_caret=1;
    if (![first parkableContent] || ![second parkableContent] || ![[second savedText] isEqual:@"前zhong后"]) return NO;
    second->_manualMedia=YES;
    if ([second parkableContent]) return NO;
    second->_manualMedia=NO; second->_mode=Mode::Waiting;
    if ([second parkableContent]) return NO;
    second->_floating=[[EEAnswerWindow alloc] initWithQuestion:@"示例" bundle:@"org.example.Editor"];
    second->_backgroundAnswer=YES;
    if (![second parkableContent]) return NO;
    parked=[NSMutableArray arrayWithObjects:first,second,nil];
    first->_parked=second->_parked=YES;
    @try {
        second->_choices=@[@"候选甲",@"候选乙"]; second->_index=1; second->_mode=Mode::Answer;
        if (![second parkableContent] || ![[second savedText] isEqual:@"候选乙"] ||
            ![[first savedText] isEqual:@"nihao"] || [self resumeForClient:nil onActivation:YES]) return NO;
        [first closeSaved:nil];
        if (first.parked || !second.parked || parked.count!=1 || first->_spelling.length) return NO;
        [self closeParked];
        return !parked.count && !second.parked && !second->_choices.count;
    } @finally { [self closeParked]; }
}
