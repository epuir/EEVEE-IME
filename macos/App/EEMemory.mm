#import "EEMemory.h"
#import "EEVault.h"
#import "EEWork.h"
#import "EECompletion.h"

namespace {
NSString *const area = @"memory";
NSNotificationName const updated = @"EEMemoryUpdated";
constexpr NSTimeInterval lifetime = 30*60;
constexpr NSUInteger taskLimit = 96;

// The vault contains only manually entered task details and settings.
// Never derive persistent names, summaries or keywords from journal entries.
NSDictionary *book;
NSMutableArray<NSDictionary *> *journal;
NSTimer *expiry;
NSString *recipient;
NSUInteger revision = 1;

NSString *trim(NSString *text) {
    return [text stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet];
}
BOOL validText(NSString *text, NSUInteger limit, BOOL optional = NO) {
    if (![text isKindOfClass:NSString.class] || text.length > limit) return NO;
    if (!text.length) return optional;
    if (!trim(text).length || [text rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location != NSNotFound ||
        [text rangeOfCharacterFromSet:NSCharacterSet.newlineCharacterSet].location != NSNotFound) return NO;
    static NSRegularExpression *sensitive = [NSRegularExpression regularExpressionWithPattern:
        @"密码|口令|验证码|校验码|动态码|密钥|令牌|私钥|助记词|身份证|银行卡|"
         "password|passwd|passphrase|bearer|secret|token|(?:access|api|private)[ _-]?key|cookie|authorization|credential|"
         "\\b(?:otp|pwd|pin|cvv|mfa)\\b|(?:sk-|ghp_|akia)[a-z0-9_-]{8,}|[a-z0-9_+/=-]{24,}|\\d{6,}|[●•]{2,}|"
         "://|www\\.|mailto:|[\\w.+-]{1,64}@\\S+|[a-z0-9-]+\\.[a-z]{2,}(?![a-z])|"
         "(?:\\d{1,3}\\.){3}\\d{1,3}|/Users/|[a-z]:\\\\"
        options:NSRegularExpressionCaseInsensitive error:NULL];
    NSString *normalized = text.precomposedStringWithCompatibilityMapping;
    return sensitive && ![sensitive firstMatchInString:normalized options:0 range:NSMakeRange(0,normalized.length)];
}
NSDictionary *task(NSString *identifier) {
    for (NSDictionary *item in book[@"tasks"]) if ([item[@"id"] isEqual:identifier]) return item;
    return nil;
}
BOOL validBook(NSDictionary *data) {
    if (![data isKindOfClass:NSDictionary.class] || ![data[@"version"] isEqual:@1] ||
        ![data[@"tasks"] isKindOfClass:NSArray.class] || [data[@"tasks"] count] > taskLimit ||
        ![data[@"fixed"] isKindOfClass:NSString.class] || ![data[@"auto"] isKindOfClass:NSNumber.class] ||
        ![data[@"paused"] isKindOfClass:NSNumber.class]) return NO;
    NSMutableSet *titles = [NSMutableSet set], *ids = [NSMutableSet set];
    BOOL found = ![data[@"fixed"] length];
    for (NSDictionary *entry in data[@"tasks"]) {
        if (![entry isKindOfClass:NSDictionary.class] || ![entry[@"id"] isKindOfClass:NSString.class] ||
            ![[NSUUID alloc] initWithUUIDString:entry[@"id"]] || [ids containsObject:entry[@"id"]] ||
            !validText(entry[@"title"],40) || [titles containsObject:[entry[@"title"] lowercaseString]] ||
            !validText(entry[@"summary"],2000,YES) || !validText(entry[@"preference"],300,YES) ||
            !validText(entry[@"keywords"],120,YES) || ![entry[@"archived"] isKindOfClass:NSNumber.class]) return NO;
        [titles addObject:[entry[@"title"] lowercaseString]];
        [ids addObject:entry[@"id"]];
        if ([entry[@"id"] isEqual:data[@"fixed"]] && ![entry[@"archived"] boolValue]) found = YES;
    }
    return found && (![data[@"auto"] boolValue] || ![data[@"fixed"] length]);
}
BOOL load() {
    if (book) return YES;
    NSDictionary *data = EEVaultRead(area);
    if (!data) return NO;
    if (!data.count) data = @{@"version":@1,@"tasks":@[],@"fixed":@"",@"auto":@NO,@"paused":@NO};
    if (!validBook(data)) return NO;
    book = data;
    return YES;
}

void expire();
void scheduleExpiry() {
    [expiry invalidate];
    expiry = nil;
    if (journal.count) {
        NSDate *deadline = [journal.firstObject[@"time"] dateByAddingTimeInterval:lifetime];
        expiry = [NSTimer timerWithTimeInterval:MAX(0.01,deadline.timeIntervalSinceNow) repeats:NO block:^(NSTimer *timer) {
            expire();
            if (expiry == timer) scheduleExpiry();
        }];
        [NSRunLoop.mainRunLoop addTimer:expiry forMode:NSRunLoopCommonModes];
    }
}
void changed() {
    ++revision;
    scheduleExpiry();
    [NSNotificationCenter.defaultCenter postNotificationName:updated object:nil];
}
void expire() {
    NSDate *now = NSDate.date;
    NSUInteger before = journal.count;
    for (NSUInteger i=journal.count; i>0; --i) {
        NSTimeInterval age = [now timeIntervalSinceDate:journal[i-1][@"time"]];
        if (age < 0 || age >= lifetime) [journal removeObjectAtIndex:i-1];
    }
    if (journal.count != before) changed();
}
void resetSession() {
    recipient = EERecipient();
    [journal removeAllObjects];
    changed();
}
void reconcile() {
    if (!journal) {
        journal = [NSMutableArray array];
        recipient = EERecipient();
        NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
        [center addObserverForName:EEAccessChanged object:nil queue:nil usingBlock:^(NSNotification *note) {
            if (!note.object || [note.object isEqual:area]) resetSession();
        }];
        [center addObserverForName:EECompletionChanged object:nil queue:nil usingBlock:^(__unused NSNotification *note) {
            if (![recipient isEqual:EERecipient()]) resetSession();
        }];
    }
    if (![recipient isEqual:EERecipient()]) resetSession();
    else if (journal.count) expire();
}
BOOL save(NSDictionary *changes) {
    if (!book) return NO;
    NSMutableDictionary *next = book.mutableCopy;
    [next addEntriesFromDictionary:changes];
    if (!validBook(next) || !EEVaultWrite(area,next)) return NO;
    book = next.copy;
    for (NSDictionary *row in journal.reverseObjectEnumerator.allObjects) {
        NSDictionary *entry = task(row[@"task"]);
        if (!entry || [entry[@"archived"] boolValue]) [journal removeObjectIdenticalTo:row];
    }
    changed();
    return YES;
}
BOOL updateTask(NSString *identifier, NSDictionary *value) {
    NSMutableArray *tasks = [book[@"tasks"] mutableCopy];
    NSMutableDictionary *changes = [NSMutableDictionary dictionaryWithObject:tasks forKey:@"tasks"];
    if (!identifier) {
        [tasks addObject:value];
        changes[@"fixed"] = value[@"id"];
        changes[@"auto"] = @NO;
    } else {
        NSDictionary *original = task(identifier);
        if (!original) return NO;
        NSUInteger i = [tasks indexOfObject:original];
        if (i == NSNotFound) return NO;
        if (value) tasks[i] = value;
        else [tasks removeObjectAtIndex:i];
        if ([identifier isEqual:book[@"fixed"]] && (!value || [value[@"archived"] boolValue])) changes[@"fixed"] = @"";
    }
    return save(changes);
}
BOOL allowed(NSString *bundle) {
    return bundle.length && EEAccessAllowed(area,bundle);
}
// IMK does not reliably distinguish a browser address bar from page content.
BOOL browser(NSString *bundle) {
    return [bundle rangeOfString:@"(?:^|[.-])(?:safari|safaritechnologypreview|chrome|chromium|firefox|firefoxdeveloperedition|"
        "browser|brave|edge|edgemac|vivaldi|opera|operagx|atlas|duckduckgo|zen|waterfox|orion|qqbrowser|360browser)(?:[.-]|$)"
        options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location != NSNotFound;
}
// Automatic mode matches existing topics locally. Never guess between two
// topics with equally specific matches or restore an archived topic.
NSDictionary *resolve(NSString *text) {
    if (![book[@"auto"] boolValue]) return task(book[@"fixed"]);
    NSDictionary *best = nil;
    NSUInteger longest = 0;
    NSCharacterSet *delimiters = [NSCharacterSet characterSetWithCharactersInString:@",，;；、 "];
    for (NSDictionary *entry in book[@"tasks"]) {
        if ([entry[@"archived"] boolValue]) continue;
        NSArray *keys = [[entry[@"keywords"] componentsSeparatedByCharactersInSet:delimiters] arrayByAddingObject:entry[@"title"]];
        for (NSString *term in keys) {
            if (term.length < 2 || term.length < longest || ![text localizedCaseInsensitiveContainsString:term]) continue;
            if (term.length > longest) { best = entry; longest = term.length; }
            else if (best != entry) best = nil;
        }
    }
    if (longest) return best;
    if (![book[@"paused"] boolValue]) {
        for (NSDictionary *row in journal.reverseObjectEnumerator)
            if (allowed(row[@"source"])) return task(row[@"task"]);
    }
    return nil;
}
NSArray<NSDictionary *> *records(NSString *identifier) {
    NSMutableArray *items = [NSMutableArray array];
    NSMutableDictionary *checked = [NSMutableDictionary dictionary];
    for (NSDictionary *row in journal.reverseObjectEnumerator) {
        if (![row[@"task"] isEqual:identifier]) continue;
        NSString *source = row[@"source"];
        if (!checked[source]) checked[source] = @(allowed(source));
        if ([checked[source] boolValue]) [items addObject:row];
    }
    return items;
}
BOOL amend(NSDictionary *row, NSString *replacement) {
    reconcile();
    NSUInteger i = [journal indexOfObjectIdenticalTo:row];
    if (i == NSNotFound || !allowed(row[@"source"])) return NO;
    if (replacement) {
        if (!validText(replacement,120)) return NO;
        NSMutableDictionary *copy = row.mutableCopy;
        copy[@"text"] = trim(replacement);
        copy[@"kind"] = @"手动修正";
        journal[i] = copy.copy; // Keep the original source and expiration.
    } else [journal removeObjectAtIndex:i];
    changed();
    return YES;
}
void clearRows(NSString *identifier) {
    for (NSDictionary *row in records(identifier)) [journal removeObjectIdenticalTo:row];
    changed();
}
NSString *sourceName(NSString *bundle) {
    return [bundle isEqual:@"eevee.chat"] ? @"EEVEE 聊天" : [bundle componentsSeparatedByString:@"."].lastObject;
}
NSString *brief(NSDictionary *entry) {
    NSString *text = [entry[@"summary"] length] ?
        [NSString stringWithFormat:@"%@ · %@",entry[@"title"],entry[@"summary"]] : entry[@"title"];
    if (text.length <= 180) return text;
    return [text substringToIndex:[text rangeOfComposedCharacterSequenceAtIndex:180].location];
}
}

NSUInteger EEMemoryRevision(void) {
    reconcile();
    return revision;
}

NSArray<NSDictionary *> *EEMemoryTopics(void) {
    if (!NSThread.isMainThread || !load()) return nil;
    NSMutableArray *items = [NSMutableArray array];
    for (NSDictionary *entry in book[@"tasks"]) {
        if (![entry[@"archived"] boolValue])
            [items addObject:@{@"id":entry[@"id"],@"title":entry[@"title"]}];
    }
    return items.copy;
}
BOOL EEPinMemoryTopic(NSString *identifier) {
    if (!NSThread.isMainThread || !identifier.length || !load()) return NO;
    NSDictionary *entry = task(identifier);
    return entry && ![entry[@"archived"] boolValue] && save(@{@"fixed":identifier,@"auto":@NO});
}
NSString *EEMemoryTopicForSearch(NSString *bundle, NSString *query) {
    if (!NSThread.isMainThread || !allowed(bundle) || !validText(query,8000)) return nil;
    reconcile();
    return load() ? resolve(query)[@"id"] : nil;
}

void EEMemoryRecord(NSString *bundle, NSString *text, BOOL instruction) {
    if (!allowed(bundle) || (!instruction && browser(bundle)) || !validText(text,120)) return;
    reconcile();
    if (!load() || [book[@"paused"] boolValue]) return;
    NSString *identifier = resolve(text)[@"id"];
    if (!identifier) return;
    NSArray *recent = records(identifier);
    NSDictionary *last = recent.firstObject;
    NSString *kind = instruction ? @"AI 指令" : @"确认上屏";
    NSString *value = trim(text);
    if ([last[@"source"] isEqual:bundle] && [last[@"text"] isEqual:value] && [last[@"kind"] isEqual:kind] &&
        [last[@"time"] timeIntervalSinceNow] > -15) return;
    if (recent.count >= 24) [journal removeObjectIdenticalTo:recent.lastObject];
    if (journal.count >= 128) [journal removeObjectAtIndex:0];
    [journal addObject:@{@"task":identifier,@"source":bundle.copy,@"kind":kind,@"text":value.copy,@"time":NSDate.date}];
    changed();
}

NSString *EEMemoryContext(NSString *bundle, NSString *prompt, BOOL completion) {
    if (!allowed(bundle) || (completion && (!EEMayUseBrief(bundle) || browser(bundle))) ||
        (!completion && prompt.length && !validText(prompt,8000))) return @"";
    reconcile();
    if (!load()) return @"";
    NSDictionary *entry = resolve(prompt ?: @"");
    if (!entry) return @"";
    if (completion) return brief(entry);
    NSMutableDictionary *result = [@{@"任务":entry[@"title"],@"摘要":entry[@"summary"],@"偏好":entry[@"preference"]} mutableCopy];
    if (![book[@"paused"] boolValue]) {
        NSMutableArray *recent = [NSMutableArray array];
        for (NSDictionary *row in records(entry[@"id"])) {
            [recent insertObject:@{@"来源":sourceName(row[@"source"]),@"类型":row[@"kind"],@"内容":row[@"text"]} atIndex:0];
            if (recent.count==8) break;
        }
        if (recent.count) result[@"短期记录"] = recent;
    }
    NSData *json = [NSJSONSerialization dataWithJSONObject:result options:0 error:NULL];
    return json ? [[NSString alloc] initWithData:json encoding:NSUTF8StringEncoding] : @"";
}

namespace {
NSAlert *dialog(NSString *title, NSString *details, NSString *action, BOOL confirm = NO) {
    NSAlert *a = [NSAlert new];
    a.messageText = title;
    a.informativeText = details;
    [a addButtonWithTitle:confirm ? @"取消" : action];
    [a addButtonWithTitle:confirm ? action : @"取消"];
    a.window.sharingType = NSWindowSharingNone;
    a.window.restorable = NO;
    return a;
}
BOOL confirmed(NSString *title, NSString *details, NSString *action) {
    return [dialog(title,details,action,YES) runModal] == NSAlertSecondButtonReturn;
}
NSTextField *input(NSView *base, CGFloat y, NSString *caption, NSString *value, NSString *placeholder) {
    NSTextField *label = [NSTextField labelWithString:caption];
    label.frame = NSMakeRect(0,y+2,62,21);
    NSTextField *field = [NSTextField textFieldWithString:value ?: @""];
    field.frame = NSMakeRect(66,y,394,25);
    field.placeholderString = placeholder;
    [field setAccessibilityLabel:caption];
    [base addSubview:label];
    [base addSubview:field];
    return field;
}
NSTextView *summaryEditor(NSView *base, NSString *value) {
    NSTextField *label = [NSTextField labelWithString:@"摘要"];
    label.frame = NSMakeRect(0,134,62,21);
    [base addSubview:label];
    NSScrollView *scroll = [[NSScrollView alloc] initWithFrame:NSMakeRect(66,80,394,78)];
    scroll.borderType = NSBezelBorder;
    scroll.hasVerticalScroller = YES;
    NSTextView *editor = [[NSTextView alloc] initWithFrame:NSMakeRect(0,0,scroll.contentSize.width,scroll.contentSize.height)];
    editor.minSize = scroll.contentSize;
    editor.maxSize = NSMakeSize(CGFLOAT_MAX,CGFLOAT_MAX);
    editor.verticallyResizable = YES;
    editor.horizontallyResizable = NO;
    editor.autoresizingMask = NSViewWidthSizable;
    editor.textContainer.widthTracksTextView = YES;
    editor.textContainerInset = NSMakeSize(2,3);
    editor.richText = NO;
    editor.allowsUndo = NO;
    editor.automaticTextCompletionEnabled = NO;
    editor.automaticTextReplacementEnabled = NO;
    editor.automaticSpellingCorrectionEnabled = NO;
    editor.continuousSpellCheckingEnabled = NO;
    editor.string = value ?: @"";
    editor.font = [NSFont systemFontOfSize:13];
    [editor setAccessibilityLabel:label.stringValue];
    scroll.documentView = editor;
    [base addSubview:scroll];
    return editor;
}
}

@interface EEMemoryView : NSView <NSTableViewDelegate,NSTableViewDataSource>
@end
@implementation EEMemoryView {
    NSTextField *_state, *_policy, *_scope, *_summary, *_preference, *_caption, *_empty, *_message;
    NSButton *_access, *_autoTopic, *_shortTerm, *_create, *_pin, *_edit, *_archive, *_deleteTask;
    NSButton *_correct, *_remove, *_clear;
    NSPopUpButton *_picker;
    NSScrollView *_scroll;
    NSTableView *_table;
    NSArray<NSDictionary *> *_rows;
    NSString *_viewing;
    NSDateFormatter *_clock;
}
- (BOOL)isFlipped { return YES; }
- (instancetype)initWithFrame:(NSRect)frame {
    if (!(self = [super initWithFrame:frame])) return nil;
    self.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable;
    auto label = ^NSTextField *(NSString *text, BOOL heading) {
        NSTextField *s = [NSTextField labelWithString:text];
        s.font = heading ? [NSFont systemFontOfSize:14 weight:NSFontWeightSemibold] : [NSFont systemFontOfSize:12];
        s.textColor = heading ? NSColor.labelColor : NSColor.secondaryLabelColor;
        s.lineBreakMode = NSLineBreakByTruncatingTail;
        [self addSubview:s];
        return s;
    };
    auto button = ^NSButton *(NSString *title, SEL action) {
        NSButton *b = [NSButton buttonWithTitle:title target:self action:action];
        [self addSubview:b];
        return b;
    };
    _state = label(@"",YES);
    _access = button(@"使用权限…",@selector(access:));
    _policy = label(@"主动指令可附摘要、偏好及最近 8 条记录。补全另行授权后仅附任务名和短摘要。",NO);
    _scope = label(@"",NO);
    _autoTopic = [NSButton checkboxWithTitle:@"本机自动归类" target:self action:@selector(automatic:)];
    _autoTopic.toolTip = @"取消固定，按任务名或关键词匹配已有任务。未命中时沿用最近 30 分钟的话题。不会联网整理。";
    _shortTerm = [NSButton checkboxWithTitle:@"启用短期记录" target:self action:@selector(toggleShort:)];
    _shortTerm.toolTip = @"暂停后不再收集或引用记录。现有记录仍将在 30 分钟后过期。";
    _picker = [[NSPopUpButton alloc] initWithFrame:NSZeroRect pullsDown:NO];
    _picker.target = self;
    _picker.action = @selector(browse:);
    [_picker setAccessibilityLabel:@"查看任务，不改变当前固定任务"];
    _picker.lineBreakMode = NSLineBreakByTruncatingTail;
    [self addSubview:_picker];
    [self addSubview:_autoTopic];
    [self addSubview:_shortTerm];
    _create = button(@"新建…",@selector(edit:));
    _pin = button(@"固定",@selector(pin:));
    _edit = button(@"编辑…",@selector(edit:));
    _archive = button(@"归档",@selector(archive:));
    _deleteTask = button(@"删除…",@selector(deleteTask:));
    _summary = label(@"",NO);
    _preference = label(@"",NO);
    _caption = label(@"",YES);
    _correct = button(@"修正…",@selector(correct:));
    _remove = button(@"移除",@selector(remove:));
    _clear = button(@"清空…",@selector(clear:));
    _scroll = [NSScrollView new];
    _scroll.hasVerticalScroller = YES;
    _scroll.autohidesScrollers = YES;
    _scroll.borderType = NSBezelBorder;
    _table = [[NSTableView alloc] initWithFrame:NSMakeRect(0,0,frame.size.width,150)];
    _table.usesAlternatingRowBackgroundColors = YES;
    _table.allowsColumnReordering = NO;
    _table.rowHeight = 25;
    _table.columnAutoresizingStyle = NSTableViewLastColumnOnlyAutoresizingStyle;
    NSArray *names = @[@"时间",@"来源应用",@"类型",@"内容"];
    CGFloat widths[] = {50,114,70,270};
    for (NSUInteger i=0; i<names.count; i++) {
        NSTableColumn *column = [[NSTableColumn alloc] initWithIdentifier:names[i]];
        column.title = names[i];
        column.width = widths[i];
        column.resizingMask = i==3 ? NSTableColumnAutoresizingMask : NSTableColumnNoResizing;
        [_table addTableColumn:column];
    }
    _table.delegate = self;
    _table.dataSource = self;
    _table.target = self;
    _table.doubleAction = @selector(correct:);
    _scroll.documentView = _table;
    [self addSubview:_scroll];
    _clock = [NSDateFormatter new];
    _clock.dateFormat = @"HH:mm";
    _empty = label(@"",NO);
    _empty.alignment = NSTextAlignmentCenter;
    _message = label(@"",NO);
    reconcile();
    load();
    [NSNotificationCenter.defaultCenter addObserver:self selector:@selector(refresh:) name:updated object:nil];
    [self refresh:nil];
    return self;
}
- (void)layout {
    [super layout];
    CGFloat w = NSWidth(self.bounds), h = NSHeight(self.bounds);
    _state.frame = NSMakeRect(0,4,w-126,22);
    _access.frame = NSMakeRect(w-116,0,116,30);
    _policy.frame = NSMakeRect(0,33,w,19);
    _autoTopic.frame = NSMakeRect(0,57,133,23);
    _shortTerm.frame = NSMakeRect(140,57,132,23);
    _scope.frame = NSMakeRect(280,60,w-280,20);
    _picker.frame = NSMakeRect(0,90,w-376,30);
    _create.frame = NSMakeRect(w-371,89,73,31);
    _pin.frame = NSMakeRect(w-298,89,86,31);
    _edit.frame = NSMakeRect(w-212,89,72,31);
    _archive.frame = NSMakeRect(w-140,89,68,31);
    _deleteTask.frame = NSMakeRect(w-72,89,72,31);
    _summary.frame = NSMakeRect(0,127,w,20);
    _preference.frame = NSMakeRect(0,150,w,20);
    _caption.frame = NSMakeRect(0,184,w-230,23);
    _correct.frame = NSMakeRect(w-224,179,77,31);
    _remove.frame = NSMakeRect(w-147,179,70,31);
    _clear.frame = NSMakeRect(w-77,179,77,31);
    _scroll.frame = NSMakeRect(0,216,w,MAX(80,h-249));
    [_table sizeLastColumnToFit];
    _empty.frame = NSMakeRect(10,NSMidY(_scroll.frame)+2,w-20,20);
    _message.frame = NSMakeRect(0,h-24,w,20);
}
- (void)error:(NSString *)message {
    _message.textColor = NSColor.systemRedColor;
    _message.stringValue = message;
}
- (void)refresh:(NSNotification *)note {
    BOOL enabled = EEAccessOn(area);
    _state.stringValue = [NSString stringWithFormat:@"跨应用记忆 · %@   %@",enabled ? @"已开启" : @"已关闭",EEProviderLabel()];
    _state.toolTip = _state.stringValue;
    BOOL automatic = [book[@"auto"] boolValue];
    _autoTopic.state = automatic ? NSControlStateValueOn : NSControlStateValueOff;
    _shortTerm.state = enabled && book && ![book[@"paused"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
    _autoTopic.enabled = book != nil;
    _shortTerm.enabled = enabled && book;
    _create.enabled = book && [book[@"tasks"] count] < taskLimit;
    NSDictionary *active = resolve(@"");
    _scope.stringValue = active ? [NSString stringWithFormat:@"%@ · %@",automatic ? @"最近" : @"固定",active[@"title"]] :
        (automatic ? @"按任务名或关键词在本机匹配" : @"未固定任务，暂不记录或引用");
    _scope.toolTip = _scope.stringValue;
    NSDictionary *entry = task(_viewing) ?: active ?: [book[@"tasks"] firstObject];
    _viewing = entry[@"id"];
    [_picker removeAllItems];
    for (NSDictionary *item in book[@"tasks"]) {
        NSString *prefix = [item[@"archived"] boolValue] ? @"归档 · " : @"";
        NSMenuItem *option = [[NSMenuItem alloc] initWithTitle:[prefix stringByAppendingString:item[@"title"]]
            action:nullptr keyEquivalent:@""];
        option.representedObject = item[@"id"];
        [_picker.menu addItem:option];
        if ([item[@"id"] isEqual:_viewing]) [_picker selectItem:option];
    }
    if (!entry) [_picker addItemWithTitle:@"还没有任务"];
    _picker.enabled = _edit.enabled = _archive.enabled = _deleteTask.enabled = entry != nil;
    _pin.enabled = entry && ![entry[@"archived"] boolValue];
    _pin.title = [_viewing isEqual:book[@"fixed"]] ? @"取消固定" : @"固定";
    _archive.title = [entry[@"archived"] boolValue] ? @"恢复" : @"归档";
    _summary.stringValue = entry ? [@"摘要    " stringByAppendingString:[entry[@"summary"] length] ? entry[@"summary"] : @"未填写"] :
        @"新建一个任务，填写目标、写作偏好或用于本机归类的关键词。";
    _preference.stringValue = entry ? [@"偏好    " stringByAppendingString:[entry[@"preference"] length] ? entry[@"preference"] : @"未填写"] :
        @"在「使用权限」中选择允许参与的应用。";
    _summary.toolTip = _summary.stringValue;
    _preference.toolTip = _preference.stringValue;
    _rows = records(_viewing);
    [_table deselectAll:nil];
    [_table reloadData];
    _correct.enabled = _remove.enabled = NO;
    _clear.enabled = _empty.hidden = _rows.count > 0;
    _caption.stringValue = [NSString stringWithFormat:@"短期记录 · %lu / 24",(unsigned long)_rows.count];
    _empty.stringValue = !enabled ? @"跨应用记忆尚未开启" :
        (_shortTerm.state == NSControlStateValueOff ? @"已暂停新增和引用短期记录" : @"此任务还没有短期记录");
    _message.textColor = NSColor.secondaryLabelColor;
    _message.stringValue = @"记录仅在内存中保留 30 分钟。改动权限、切换模型服务或重启会清空记录。";
    if (!book) [self error:@"任务资料暂时不可读，未做更改。请检查钥匙串后重新打开本页。"];
}
- (NSInteger)numberOfRowsInTableView:(NSTableView *)view { return _rows.count; }
- (NSView *)tableView:(NSTableView *)view viewForTableColumn:(NSTableColumn *)column row:(NSInteger)i {
    NSDictionary *row = _rows[i];
    NSString *name = column.identifier;
    NSString *value = [name isEqual:@"时间"] ? [_clock stringFromDate:row[@"time"]] :
        [name isEqual:@"来源应用"] ? sourceName(row[@"source"]) : [name isEqual:@"类型"] ? row[@"kind"] : row[@"text"];
    NSTextField *field = [NSTextField labelWithString:value];
    field.lineBreakMode = NSLineBreakByTruncatingTail;
    field.toolTip = [name isEqual:@"来源应用"] ? row[@"source"] : value;
    return field;
}
- (NSDictionary *)selected {
    NSInteger i = _table.selectedRow;
    return i >= 0 && (NSUInteger)i < _rows.count ? _rows[i] : nil;
}
- (void)tableViewSelectionDidChange:(NSNotification *)note {
    _correct.enabled = _remove.enabled = [self selected] != nil;
}
- (void)access:(id)sender { EEManageAccess(area); [self refresh:nil]; }
- (void)browse:(id)sender { _viewing = _picker.selectedItem.representedObject; [self refresh:nil]; }
- (void)failed {
    [self refresh:nil];
    [self error:@"未能保存更改。请检查钥匙串及输入内容后重试。"];
}
- (void)automatic:(id)sender {
    BOOL on = _autoTopic.state == NSControlStateValueOn;
    if (on && !confirmed(@"启用本机自动归类？",
        @"取消当前固定任务。优先匹配已有任务的名称或关键词，否则沿用最近 30 分钟的话题。匹配到多个同等结果时不引用。", @"开启")) {
        [self refresh:nil]; return;
    }
    if (!save(@{@"auto":@(on),@"fixed":@""})) [self failed];
}
- (void)toggleShort:(id)sender {
    if (!save(@{@"paused":@(_shortTerm.state == NSControlStateValueOff)})) [self failed];
}
- (void)pin:(id)sender {
    if (!save(@{@"fixed":[_viewing isEqual:book[@"fixed"]] ? @"" : _viewing,@"auto":@NO})) [self failed];
}
- (void)edit:(id)sender {
    NSDictionary *entry = sender == _create ? nil : task(_viewing);
    NSAlert *a = dialog(entry ? @"编辑任务" : @"新建并固定任务",
        @"资料加密保存在本机。请使用单行文字，勿填网址或凭据。摘要最多 2000 字，偏好最多 300 字。关键词只在本机匹配。",
        entry ? @"保存" : @"创建并固定");
    NSView *form = [[NSView alloc] initWithFrame:NSMakeRect(0,0,460,198)];
    NSTextField *name = input(form,171,@"任务名",entry[@"title"],@"1 到 40 字，例如 活动联调");
    NSTextView *summary = summaryEditor(form,entry[@"summary"]);
    NSTextField *preference = input(form,42,@"偏好",entry[@"preference"],@"例如 先说结论，尽量简短");
    NSTextField *keywords = input(form,4,@"关键词",entry[@"keywords"],@"逗号分隔，每个至少两字，共 120 字以内");
    a.accessoryView = form;
    a.window.initialFirstResponder = name;
    while ([a runModal] == NSAlertFirstButtonReturn) {
        NSString *title = trim(name.stringValue);
        BOOL duplicate = NO;
        for (NSDictionary *other in book[@"tasks"])
            if (other != entry && [other[@"title"] caseInsensitiveCompare:title] == NSOrderedSame) duplicate = YES;
        if (duplicate) { a.informativeText = @"这个任务名已使用，请换一个名字。"; continue; }
        NSDictionary *value = @{@"id":entry[@"id"] ?: NSUUID.UUID.UUIDString,@"title":title,@"summary":trim(summary.string),
            @"preference":trim(preference.stringValue),@"keywords":trim(keywords.stringValue),@"archived":entry[@"archived"] ?: @NO};
        if (!validText(title,40) || !validText(value[@"summary"],2000,YES) || !validText(value[@"preference"],300,YES) ||
            !validText(value[@"keywords"],120,YES)) {
            a.informativeText = @"请填写任务名并检查长度，移除换行、网址或疑似敏感内容。"; continue;
        }
        if (!updateTask(entry[@"id"],value)) { a.informativeText = @"保存失败，请检查钥匙串后重试。"; continue; }
        _viewing = value[@"id"];
        [self refresh:nil];
        return;
    }
}
- (void)archive:(id)sender {
    NSMutableDictionary *entry = task(_viewing).mutableCopy;
    BOOL archive = ![entry[@"archived"] boolValue];
    if (archive && !confirmed(@"归档此任务？",@"将停止引用并清除该任务的短期记录。手填资料仍可恢复。",@"归档")) return;
    entry[@"archived"] = @(archive);
    if (!updateTask(_viewing,entry.copy)) [self failed];
}
- (void)deleteTask:(id)sender {
    if (confirmed(@"永久删除当前查看的任务？",@"任务资料及其短期记录将一起删除，无法撤销。",@"删除") &&
        !updateTask(_viewing,nil)) [self failed];
}
- (void)correct:(id)sender {
    NSDictionary *row = [self selected];
    if (!row) return;
    NSAlert *a = dialog(@"修正短期记录",@"最多 120 字，不改变原来源和过期时间。",@"保存");
    NSTextField *field = [NSTextField textFieldWithString:row[@"text"]];
    field.frame = NSMakeRect(0,0,430,26);
    a.accessoryView = field;
    a.window.initialFirstResponder = field;
    while ([a runModal] == NSAlertFirstButtonReturn) {
        if (!validText(field.stringValue,120)) {
            a.informativeText = @"请填写单行文字，移除网址或疑似敏感内容。"; continue;
        }
        if (!amend(row,field.stringValue)) [self error:@"记录已失效，未保存修改。"];
        return;
    }
}
- (void)remove:(id)sender {
    NSDictionary *row = [self selected];
    if (row && !amend(row,nil)) [self error:@"该记录已失效。"];
}
- (void)clear:(id)sender {
    if (confirmed(@"清空当前任务的短期记录？",@"仅清除正在查看的任务记录，保留摘要和偏好。",@"清空")) clearRows(_viewing);
}
@end

NSView *EEMemoryPage(NSRect frame) { return [[EEMemoryView alloc] initWithFrame:frame]; }

BOOL EETestMemory(void) {
    if (!EEVaultOffline()) return NO;
    NSString *editor = @"org.example.Editor", *messenger = @"org.example.Messenger", *other = @"org.example.Other";
    if (!allowed(editor) || !allowed(messenger) || allowed(other)) return NO;
    reconcile();
    if (!load() || [book[@"tasks"] count] || journal.count) return NO;
    NSDictionary *initial = book;
    auto context = ^NSDictionary *(NSString *prompt) {
        NSString *s = EEMemoryContext(messenger,prompt,NO);
        if (!s.length) return nil;
        return [NSJSONSerialization JSONObjectWithData:[s dataUsingEncoding:NSUTF8StringEncoding] options:0 error:nullptr];
    };
#define CHECK_MEMORY(...) do { if (!(__VA_ARGS__)) { NSLog(@"Memory check failed at line %d",__LINE__); return NO; } } while (0)
    @try {
        NSString *a = NSUUID.UUID.UUIDString, *b = NSUUID.UUID.UUIDString;
        NSDictionary *first = @{@"id":a,@"title":@"活动联调",@"summary":@"核对验收范围",
            @"preference":@"优先说结论",@"keywords":@"入口、奖励、排期",@"archived":@NO};
        NSDictionary *second = @{@"id":b,@"title":@"摄影",@"summary":@"学习构图",
            @"preference":@"简洁",@"keywords":@"相机、镜头、排期",@"archived":@NO};
        CHECK_MEMORY(updateTask(nil,first) && !updateTask(nil,first));
        CHECK_MEMORY([book[@"fixed"] isEqual:a] && [EEVaultRead(area) isEqual:book]);
        CHECK_MEMORY(browser(@"com.apple.Safari") && browser(@"com.google.Chrome") && !browser(editor));
        EEMemoryRecord(other,@"未授权输入",NO);
        for (NSString *bad in @[@"两\n行",@"制\t表",@"验证码",@"https://example.org",@"example.org/path",
                @"a@example.org",@"Bearer value",@"sk-abcdefghijk",@"API Key",@"１２３４５６",
                [@"字" stringByPaddingToLength:121 withString:@"字" startingAtIndex:0]]) {
            EEMemoryRecord(editor,bad,NO);
        }
        CHECK_MEMORY(!journal.count && !EEMemoryContext(other,@"问一下",NO).length);
        EEMemoryRecord(editor,@"活动入口需要换色",NO);
        EEMemoryRecord(editor,@"活动入口需要换色",NO);
        EEMemoryRecord(messenger,@"提醒测试核对",YES);
        NSArray *both = context(@"进度如何")[@"短期记录"];
        CHECK_MEMORY(both.count==2 && [both[0][@"来源"] isEqual:@"Editor"] && [both[1][@"类型"] isEqual:@"AI 指令"]);
        CHECK_MEMORY([both[0][@"内容"] isEqual:@"活动入口需要换色"] && [EEVaultRead(area) isEqual:book]);
        CHECK_MEMORY(!EEMemoryContext(editor,@"wenti",YES).length && [brief(first) isEqual:@"活动联调 · 核对验收范围"]);
        CHECK_MEMORY(brief(@{@"title":@"例子",@"summary":[@"一" stringByPaddingToLength:300
            withString:@"字" startingAtIndex:0]}).length==180);
        NSDictionary *old = journal.firstObject;
        NSUInteger version = EEMemoryRevision();
        CHECK_MEMORY(!amend(old,@"密码") && amend(old,@"换成蓝色按钮") && EEMemoryRevision()!=version);
        CHECK_MEMORY(!amend(old,@"旧操作") && [journal.firstObject[@"time"] isEqual:old[@"time"]]);
        CHECK_MEMORY(amend(journal.lastObject,nil) && [context(@"再问")[@"短期记录"][0][@"内容"] isEqual:@"换成蓝色按钮"]);
        CHECK_MEMORY(save(@{@"paused":@YES}));
        EEMemoryRecord(messenger,@"暂停期间",YES);
        NSDictionary *paused = context(@"进度");
        CHECK_MEMORY(journal.count==1 && !paused[@"短期记录"] && [paused[@"摘要"] isEqual:first[@"summary"]]);
        CHECK_MEMORY(save(@{@"paused":@NO}) && updateTask(nil,second));
        CHECK_MEMORY(!context(@"进度")[@"短期记录"] && records(a).count==1);
        CHECK_MEMORY(save(@{@"fixed":@"",@"auto":@YES}));
        CHECK_MEMORY(EEMemoryTopics().count==2 && !EEMemoryTopics().firstObject[@"summary"]);
        CHECK_MEMORY([EEMemoryTopicForSearch(editor,@"入口") isEqual:a] && !EEMemoryTopicForSearch(other,@"入口"));
        CHECK_MEMORY(!context(@"排期") && [context(@"相机")[@"任务"] isEqual:@"摄影"]);
        EEMemoryRecord(messenger,@"练习使用镜头",NO);
        CHECK_MEMORY([context(@"继续")[@"任务"] isEqual:@"摄影"] && [context(@"奖励")[@"任务"] isEqual:@"活动联调"]);
        clearRows(a);
        CHECK_MEMORY(!records(a).count && records(b).count==1 && task(a));
        NSMutableDictionary *archived = second.mutableCopy;
        archived[@"archived"] = @YES;
        CHECK_MEMORY(updateTask(b,archived) && !journal.count && !context(@"相机"));
        CHECK_MEMORY(!EEPinMemoryTopic(b) && EEMemoryTopics().count==1);
        CHECK_MEMORY(updateTask(b,nil) && EEPinMemoryTopic(a) && [EEMemoryTopicForSearch(editor,@"进度") isEqual:a]);
        for (int i=0;i<30;++i) EEMemoryRecord(editor,[NSString stringWithFormat:@"测试记录%d",i],NO);
        NSArray *recent = context(@"进度")[@"短期记录"];
        CHECK_MEMORY(journal.count==24 && recent.count==8 && [recent[0][@"内容"] isEqual:@"测试记录22"] &&
            [recent[7][@"内容"] isEqual:@"测试记录29"]);
        for (NSUInteger i=0;i<journal.count;++i) {
            NSMutableDictionary *row = journal[i].mutableCopy;
            row[@"time"] = [NSDate dateWithTimeIntervalSinceNow:-lifetime];
            journal[i] = row;
        }
        CHECK_MEMORY(!context(@"进度")[@"短期记录"] && !journal.count);
        EEMemoryRecord(editor,@"权限变动前",NO);
        CHECK_MEMORY(journal.count==1);
        [NSNotificationCenter.defaultCenter postNotificationName:EEAccessChanged object:area];
        CHECK_MEMORY(!journal.count && [EEVaultRead(area) isEqual:book]);
        book = nil;
        CHECK_MEMORY(load() && [book[@"fixed"] isEqual:a] && !context(@"进度")[@"短期记录"]);
        return updateTask(a,nil) && [book isEqual:initial];
    } @finally {
        book = initial;
        resetSession();
    }
#undef CHECK_MEMORY
}
