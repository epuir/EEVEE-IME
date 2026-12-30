#import "EELexicon.h"
#import "EECompletion.h"

namespace {
NSString *const manualKey = @"CustomWords";
NSString *const learnedKey = @"Picks";
NSString *const joinedKey = @"EEJoinedSpellings";
constexpr NSUInteger maxLearned = 256, maxCustom = 1024;

#ifdef EE_LEXICON_TESTS
NSUserDefaults *testDefaults;
NSUserDefaults *prefs() { return testDefaults; }
#else
NSUserDefaults *prefs() { return NSUserDefaults.standardUserDefaults; }
#endif

NSString *trim(NSString *value) {
    return [value stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet];
}

// Match the local engine's alphabet and syllable separator. Treat each
// spelling as an exact key; a short abbreviation never expands inside prose.
NSString *code(NSString *text) {
    if (![text isKindOfClass:NSString.class] || !text.length || text.length > 128) return nil;
    BOOL letter = NO;
    for (NSUInteger i=0; i<text.length; ++i) {
        unichar c = [text characterAtIndex:i];
        if ((c>='a' && c<='z') || (c>='A' && c<='Z')) letter = YES;
        else if (c=='\'' && letter) letter = NO;
        else return nil;
    }
    return letter ? text.lowercaseString : nil;
}

BOOL validWord(NSString *word) {
    return [word isKindOfClass:NSString.class] && word.length && word.length <= 240 &&
        [trim(word) isEqual:word] && [word rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location == NSNotFound &&
        [word rangeOfCharacterFromSet:NSCharacterSet.newlineCharacterSet].location == NSNotFound;
}
NSDictionary *entries(NSString *key) { return [prefs() dictionaryForKey:key] ?: @{}; }
NSArray *joinedKeys() { return [prefs() stringArrayForKey:joinedKey] ?: @[]; }
void savePicks(NSDictionary *picks,NSString *key,BOOL joined) {
    // Keep the original single bounded table for editing and deletion. Only
    // verified local compounds may appear outside a standard dictionary page.
    NSMutableSet *allowed=[NSMutableSet setWithArray:joinedKeys()];
    [allowed intersectSet:[NSSet setWithArray:picks.allKeys]];
    if (joined) [allowed addObject:key]; else [allowed removeObject:key];
    if (allowed.count) [prefs() setObject:allowed.allObjects forKey:joinedKey];
    else [prefs() removeObjectForKey:joinedKey];
    if (picks.count) [prefs() setObject:picks forKey:learnedKey];
    else [prefs() removeObjectForKey:learnedKey];
}

// Bound learning to the most recent local lookup. Raw input, model responses
// and a custom phrase absent from the engine never become learned records.
NSString *lastSpelling;
NSArray<NSString *> *lastLocal;
void resetLookup() { lastSpelling = nil; lastLocal = nil; }
void refreshCandidates() {
    resetLookup();
#ifndef EE_LEXICON_TESTS
    EEPreferencesChanged();
#endif
}
}

#ifdef EE_LEXICON_TESTS
void EELexiconUseTestDefaults(NSUserDefaults *defaults) {
    resetLookup();
    testDefaults = defaults;
}
#endif

NSArray<NSString *> *EEPreferredWords(NSString *spelling, NSArray<NSString *> *standard) {
    resetLookup();
    NSString *key = code(spelling);
    if (!key) return standard;
    NSString *custom = entries(manualKey)[key];
    NSString *picked = nil;
    if ([prefs() boolForKey:@"Learn"]) {
        lastSpelling = [key copy];
        lastLocal = [standard copy];
        NSString *favorite = entries(learnedKey)[key];
        if (validWord(favorite) && ([standard containsObject:favorite] || [joinedKeys() containsObject:key])) picked = favorite;
    }
    if (!validWord(custom)) custom = nil;
    if (!custom && !picked) return standard;
    NSMutableOrderedSet *result = [NSMutableOrderedSet orderedSet];
    if (custom) [result addObject:custom];
    if (picked) [result addObject:picked];
    [result addObjectsFromArray:standard];
    return result.array;
}

NSArray<NSString *> *EERankPrefix(NSString *spelling,NSString *prefix,NSString *topic,NSArray<NSString *> *page) {
    if (!prefix.length || prefix.length>512 || !code(spelling)) return page;
    NSUInteger latest=NSNotFound;
    NSString *recent=nil;
    for (NSString *word in page) {
        if (word.length<2 || word.length>prefix.length ||
            [word rangeOfComposedCharacterSequenceAtIndex:0].length==word.length) continue;
        NSRange match=[prefix rangeOfString:word options:NSBackwardsSearch|NSLiteralSearch];
        if (match.location!=NSNotFound && (latest==NSNotFound || match.location>latest ||
            (match.location==latest && word.length>recent.length))) {
            latest=match.location; recent=word;
        }
    }
    if (!recent && !topic.length) return page;
    NSString *custom=entries(manualKey)[spelling];
    NSString *picked=[prefs() boolForKey:@"Learn"] ? entries(learnedKey)[spelling] : nil;
    NSMutableOrderedSet *order=[NSMutableOrderedSet orderedSet];
    if (validWord(custom) && [page containsObject:custom]) [order addObject:custom];
    if (validWord(picked) && [page containsObject:picked]) [order addObject:picked];
    if (topic.length) [order addObject:topic];
    if (recent) [order addObject:recent];
    [order addObjectsFromArray:page];
    return order.array;
}

BOOL EERememberWord(NSString *spelling, NSString *word) {
    NSString *key = code(spelling);
    BOOL eligible = [lastSpelling isEqual:key] && validWord(word) && [lastLocal containsObject:word];
    resetLookup();
    if (!eligible || ![prefs() boolForKey:@"Learn"] || [word isEqual:entries(manualKey)[key]]) return NO;
    NSMutableDictionary *picks = [entries(learnedKey) mutableCopy];
    if ([word isEqual:picks[key]]) return YES;
    if (!picks[key] && picks.count >= maxLearned) [picks removeObjectForKey:picks.allKeys.firstObject];
    picks[key] = word;
    savePicks(picks,key,NO);
    return YES;
}

void EERememberJoined(NSString *spelling, NSString *word) {
    NSString *key=code(spelling);
    if (!key || ![prefs() boolForKey:@"Learn"] || !validWord(word) || word.length<2 || word.length>6 ||
        [word rangeOfString:@"\\A[\\u3400-\\u9fff]+\\z" options:NSRegularExpressionSearch].location==NSNotFound ||
        entries(manualKey)[key]) return;
    NSMutableDictionary *picks=[entries(learnedKey) mutableCopy];
    if (picks[key]) return;
    if (picks.count>=maxLearned) [picks removeObjectForKey:picks.allKeys.firstObject];
    picks[key]=word;
    savePicks(picks,key,YES);
}

BOOL EELearnedWord(NSString *spelling, NSString *word) {
    NSString *key=code(spelling);
    return key && [prefs() boolForKey:@"Learn"] && [entries(learnedKey)[key] isEqual:word];
}
void EEForgetWord(NSString *spelling, NSString *word) {
    if (!EELearnedWord(spelling,word)) return;
    NSString *key=code(spelling);
    NSMutableDictionary *picks=[entries(learnedKey) mutableCopy];
    [picks removeObjectForKey:key];
    for (NSString *other in joinedKeys()) if ([picks[other] isEqual:word]) [picks removeObjectForKey:other];
    savePicks(picks,key,NO);
    refreshCandidates();
}

void EEClearLearning(void) {
    resetLookup();
    [prefs() removeObjectForKey:learnedKey];
    [prefs() removeObjectForKey:joinedKey];
}

// The page owns both actions and table data. No auxiliary controller needs
// to outlive the host window or be kept alive by a global variable.
@interface EELexiconView : NSView <NSTableViewDataSource, NSTableViewDelegate, NSSearchFieldDelegate>
@end

@implementation EELexiconView {
    NSButton *_learn, *_continuation, *_clear, *_save, *_remove;
    NSTextField *_privacy, *_count, *_message, *_empty, *_codeTitle, *_wordTitle, *_code, *_word;
    NSSegmentedControl *_section;
    NSSearchField *_search;
    NSBox *_separator;
    NSScrollView *_scroll;
    NSTableView *_table;
    NSDictionary *_values;
    NSArray<NSString *> *_keys;
}

- (BOOL)isFlipped { return YES; }
- (BOOL)manual { return _section.selectedSegment==0; }
- (NSString *)storageKey { return [self manual] ? manualKey : learnedKey; }

- (instancetype)initWithFrame:(NSRect)frame {
    if (!(self = [super initWithFrame:frame])) return nil;
    self.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable;
    _learn = [NSButton checkboxWithTitle:@"记住本机选词" target:self action:@selector(toggle:)];
    _learn.toolTip = @"只学习本地候选。能核对输入框时，相邻选词也可组成短词。关闭时保留已有记录。";
    _continuation = [NSButton checkboxWithTitle:@"上屏后连续联想" target:self action:@selector(continuation:)];
    _continuation.toolTip = @"能核对同一输入框时，按本机词库显示可点选的后续词。不会自动填入或联网。";
    _clear = [NSButton buttonWithTitle:@"清空选词记录…" target:self action:@selector(clear:)];
    _privacy = [NSTextField labelWithString:@"常用词和选词记录仅保存在本机。请勿保存密码、密钥等敏感信息。"];
    _separator = [NSBox new];
    _separator.boxType = NSBoxSeparator;
    _section = [NSSegmentedControl segmentedControlWithLabels:@[@"常用词",@"选词记录"]
        trackingMode:NSSegmentSwitchTrackingSelectOne target:self action:@selector(changeSection:)];
    _section.selectedSegment = 0;
    _count = [NSTextField labelWithString:@""];
    _search = [NSSearchField new];
    _search.placeholderString = @"搜索拼音或词语";
    _search.delegate = self;
    _search.sendsSearchStringImmediately = YES;
    _search.target = self;
    _search.action = @selector(filter:);
    _search.recentsAutosaveName = nil;
    _search.maximumRecents = 0;
    [_search setAccessibilityLabel:_search.placeholderString];

    _scroll = [NSScrollView new];
    _scroll.hasVerticalScroller = YES;
    _scroll.autohidesScrollers = YES;
    _scroll.borderType = NSBezelBorder;
    _table = [[NSTableView alloc] initWithFrame:NSMakeRect(0,0,frame.size.width,180)];
    _table.rowHeight = 26;
    _table.usesAlternatingRowBackgroundColors = YES;
    _table.allowsMultipleSelection = NO;
    _table.allowsColumnReordering = NO;
    _table.columnAutoresizingStyle = NSTableViewLastColumnOnlyAutoresizingStyle;
    NSTableColumn *pinyin = [[NSTableColumn alloc] initWithIdentifier:@"code"];
    pinyin.title = @"拼音或简拼";
    pinyin.width = 163;
    pinyin.resizingMask = NSTableColumnNoResizing;
    NSTableColumn *word = [[NSTableColumn alloc] initWithIdentifier:@"word"];
    word.title = @"词语";
    word.resizingMask = NSTableColumnAutoresizingMask;
    [_table addTableColumn:pinyin];
    [_table addTableColumn:word];
    _table.delegate = self;
    _table.dataSource = self;
    _scroll.documentView = _table;
    _empty = [NSTextField labelWithString:@""];
    _empty.alignment = NSTextAlignmentCenter;
    _message = [NSTextField labelWithString:@""];
    _codeTitle = [NSTextField labelWithString:@"拼音或简拼"];
    _wordTitle = [NSTextField labelWithString:@"常用词"];
    _code = [NSTextField textFieldWithString:@""];
    _word = [NSTextField textFieldWithString:@""];
    _code.identifier = @"LexiconSpelling";
    _word.identifier = @"LexiconWord";
    _code.placeholderString = @"例如 hytl";
    _word.placeholderString = @"例如 欢迎讨论";
    [_code setAccessibilityLabel:_codeTitle.stringValue];
    [_word setAccessibilityLabel:_wordTitle.stringValue];
    _code.delegate = self;
    _code.nextKeyView = _word;
    _save = [NSButton buttonWithTitle:@"保存" target:self action:@selector(save:)];
    _save.bezelColor = NSColor.controlAccentColor;
    _remove = [NSButton buttonWithTitle:@"删除选中项" target:self action:@selector(remove:)];
    for (NSTextField *label in @[_privacy,_count,_message,_empty,_codeTitle,_wordTitle]) {
        label.font = [NSFont systemFontOfSize:12];
        label.textColor = NSColor.secondaryLabelColor;
        label.lineBreakMode = NSLineBreakByTruncatingTail;
    }
    for (NSView *v in @[_learn,_continuation,_clear,_privacy,_separator,_section,_count,_search,_scroll,_empty,_message,
                        _codeTitle,_wordTitle,_code,_word,_save,_remove]) [self addSubview:v];
    [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(preferencesChanged:)
        name:NSUserDefaultsDidChangeNotification object:prefs()];
    [self changeSection:nil];
    return self;
}

- (void)layout {
    [super layout];
    CGFloat w = self.bounds.size.width, h = self.bounds.size.height;
    BOOL edit = [self manual];
    _learn.frame = NSMakeRect(0,0,150,25);
    _continuation.frame = NSMakeRect(155,0,w-310,25);
    _clear.frame = NSMakeRect(w-145,0,145,28);
    _privacy.frame = NSMakeRect(0,30,w,19);
    _separator.frame = NSMakeRect(0,57,w,1);
    _section.frame = NSMakeRect(0,71,186,27);
    _count.frame = NSMakeRect(199,76,w-444,19);
    _search.frame = NSMakeRect(w-230,71,230,25);
    _scroll.frame = NSMakeRect(0,108,w,MAX(40,h-(edit ? 211 : 162)));
    [_table sizeLastColumnToFit];
    _empty.frame = NSMakeRect(12,NSMidY(_scroll.frame)+3,w-24,20);
    _message.frame = edit ? NSMakeRect(0,h-92,w,20) : NSMakeRect(0,h-35,w-120,20);
    _codeTitle.frame = NSMakeRect(0,h-62,155,18);
    _wordTitle.frame = NSMakeRect(169,h-62,w-380,18);
    _code.frame = NSMakeRect(0,h-40,157,25);
    _word.frame = NSMakeRect(169,h-40,w-363,25);
    _save.frame = NSMakeRect(w-185,h-42,71,29);
    _remove.frame = NSMakeRect(w-110,h-42,110,29);
}

- (void)status:(NSString *)text error:(BOOL)error {
    _message.stringValue = text;
    _message.textColor = error ? NSColor.systemRedColor : NSColor.secondaryLabelColor;
}

- (void)preferencesChanged:(NSNotification *)notification {
    if (!NSThread.isMainThread) {
        dispatch_async(dispatch_get_main_queue(), ^{ [self preferencesChanged:nil]; });
        return;
    }
    _learn.state = [prefs() boolForKey:@"Learn"] ? NSControlStateValueOn : NSControlStateValueOff;
    _continuation.state = [prefs() boolForKey:@"EEContinuation"] ? NSControlStateValueOn : NSControlStateValueOff;
    _clear.enabled = entries(learnedKey).count>0;
    if (![_values isEqual:entries([self storageKey])]) [self filter:nil];
}

- (void)changeSection:(id)sender {
    BOOL edit = [self manual];
    for (NSView *view in @[_codeTitle,_wordTitle,_code,_word,_save]) view.hidden = !edit;
    [self status:edit ? @"常用词优先显示。选中一行可编辑，同一拼音只保存一条。" :
        @"仅记录你选中的本地候选，最多保留 256 条。" error:NO];
    _values = nil;
    [self preferencesChanged:nil];
    self.needsLayout = YES;
}

- (void)filter:(id)sender {
    _values = entries([self storageKey]);
    NSString *query = trim(_search.stringValue);
    NSMutableArray *keys = [NSMutableArray array];
    for (NSString *key in _values) {
        NSString *phrase = _values[key];
        if (![code(key) isEqual:key] || !validWord(phrase)) continue;
        if (!query.length || [key localizedCaseInsensitiveContainsString:query] ||
            [phrase localizedCaseInsensitiveContainsString:query]) [keys addObject:key];
    }
    _keys = [keys sortedArrayUsingSelector:@selector(compare:)];
    [_table deselectAll:nil];
    [_table reloadData];
    _remove.enabled = NO;
    _count.stringValue = [NSString stringWithFormat:@"%lu 条",(unsigned long)_keys.count];
    _empty.hidden = _keys.count>0;
    _empty.stringValue = query.length ? @"没有匹配的拼音或词语" :
        ([self manual] ? @"在下方添加第一条常用词" : @"开启「记住本机选词」后，选词记录会显示在这里");
    [self updateSave];
}

- (void)updateSave {
    NSString *key = code(trim(_code.stringValue));
    _save.title = key && entries(manualKey)[key] ? @"更新" : @"保存";
}
- (void)controlTextDidChange:(NSNotification *)notice {
    if (notice.object == _search) [self filter:nil];
    else if (notice.object == _code) [self updateSave];
}
- (NSInteger)numberOfRowsInTableView:(NSTableView *)table { return (NSInteger)_keys.count; }
- (NSView *)tableView:(NSTableView *)table viewForTableColumn:(NSTableColumn *)column row:(NSInteger)row {
    NSTextField *label = (NSTextField *)[table makeViewWithIdentifier:column.identifier owner:self];
    BOOL spelling = [column.identifier isEqual:@"code"];
    if (!label) {
        label = [NSTextField labelWithString:@""];
        label.identifier = column.identifier;
        label.lineBreakMode = NSLineBreakByTruncatingTail;
        label.font = spelling ? [NSFont monospacedSystemFontOfSize:12 weight:NSFontWeightRegular] : [NSFont systemFontOfSize:13];
    }
    NSString *key = _keys[(NSUInteger)row];
    label.stringValue = spelling ? key : _values[key];
    label.toolTip = label.stringValue;
    return label;
}
- (NSString *)selection {
    NSUInteger i = (NSUInteger)_table.selectedRow;
    return i<_keys.count ? _keys[i] : nil;
}
- (void)tableViewSelectionDidChange:(NSNotification *)notification {
    NSString *key = [self selection];
    _remove.enabled = key != nil;
    if (!key || ![self manual]) return;
    _code.stringValue = key;
    _word.stringValue = _values[key];
    [self updateSave];
}
- (void)toggle:(id)sender {
    [prefs() setBool:_learn.state == NSControlStateValueOn forKey:@"Learn"];
    refreshCandidates();
}
- (void)continuation:(id)sender {
    [prefs() setBool:_continuation.state == NSControlStateValueOn forKey:@"EEContinuation"];
    refreshCandidates();
}
- (void)clear:(id)sender {
    NSAlert *alert = [NSAlert new];
    alert.messageText = @"清空本机选词记录？";
    alert.informativeText = @"手动保存的常用词会保留。清空后无法恢复。";
    [alert addButtonWithTitle:@"取消"];
    [alert addButtonWithTitle:@"清空记录"].hasDestructiveAction = YES;
    if ([alert runModal] != NSAlertSecondButtonReturn) return;
    EEClearLearning();
    refreshCandidates();
    [self preferencesChanged:nil];
    [self status:@"已清空选词记录。" error:NO];
}
- (void)save:(id)sender {
    if (![self manual]) return;
    NSString *key = code(trim(_code.stringValue)), *word = trim(_word.stringValue);
    if (!key) { [self status:@"请用 1 至 128 个英文字母输入拼音或简拼，音节之间可用英文单引号。" error:YES]; return; }
    if (!validWord(word)) { [self status:@"请填写 1 至 240 个字符的单行常用词。" error:YES]; return; }
    NSMutableDictionary *items = [entries(manualKey) mutableCopy];
    BOOL update = items[key]!=nil;
    if (!update && items.count>=maxCustom) {
        [self status:@"最多保存 1,024 条常用词，请先删除不再使用的词条。" error:YES];
        return;
    }
    items[key] = word;
    [prefs() setObject:items forKey:manualKey];
    refreshCandidates();
    _code.stringValue = _word.stringValue = _search.stringValue = @"";
    [self filter:nil];
    NSUInteger row = [_keys indexOfObject:key];
    if (row != NSNotFound) [_table scrollRowToVisible:(NSInteger)row];
    [self status:update ? @"已更新常用词。" : @"已添加常用词，输入对应拼音即可选用。" error:NO];
    [self.window makeFirstResponder:_code];
}
- (void)remove:(id)sender {
    NSString *key = [self selection];
    if (!key) return;
    NSString *storage = [self storageKey];
    NSMutableDictionary *items = [entries(storage) mutableCopy];
    if (![items[key] isEqual:_values[key]]) { [self filter:nil]; return; }
    [items removeObjectForKey:key];
    if (![self manual]) savePicks(items,key,NO);
    else if (items.count) [prefs() setObject:items forKey:storage];
    else [prefs() removeObjectForKey:storage];
    refreshCandidates();
    if ([self manual] && [_code.stringValue isEqual:key]) _code.stringValue = _word.stringValue = @"";
    [self preferencesChanged:nil];
    [self status:[self manual] ? @"已删除常用词。" : @"已删除选词记录。" error:NO];
}
@end

NSView *EELexiconPage(NSRect frame) { return [[EELexiconView alloc] initWithFrame:frame]; }
