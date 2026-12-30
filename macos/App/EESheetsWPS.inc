// WPS varies by version. Trust only a focused accessibility table in the
// single running application. Do not focus windows, paste, simulate keys,
// request accessibility permission, or fall back to another application.
namespace wps {
constexpr NSUInteger maxRead=128, maxWrite=16;

BOOL applicationID(NSString *identifier) {
    return [identifier isEqual:@"com.kingsoft.wpsoffice.mac"] ||
           [identifier isEqual:@"com.kingsoft.wpsoffice.mac.global"];
}
NSRunningApplication *application() {
    NSRunningApplication *candidate=nil;
    for (NSRunningApplication *app in NSWorkspace.sharedWorkspace.runningApplications) {
        if (!applicationID(app.bundleIdentifier.lowercaseString) || app.terminated) continue;
        if (candidate || app.processIdentifier<=0) return nil;
        candidate=app;
    }
    return candidate;
}
BOOL element(id value,pid_t pid) {
    pid_t owner=0;
    return value && CFGetTypeID((__bridge CFTypeRef)value)==AXUIElementGetTypeID() &&
        AXUIElementGetPid((__bridge AXUIElementRef)value,&owner)==kAXErrorSuccess && owner==pid;
}
id attr(id object,NSString *name) {
    if (!object || CFGetTypeID((__bridge CFTypeRef)object)!=AXUIElementGetTypeID()) return nil;
    CFTypeRef value=nullptr;
    if (AXUIElementCopyAttributeValue((__bridge AXUIElementRef)object,(__bridge CFStringRef)name,&value)!=kAXErrorSuccess)
        return nil;
    return CFBridgingRelease(value);
}
BOOL same(id a,id b) {
    return a && b && CFEqual((__bridge CFTypeRef)a,(__bridge CFTypeRef)b);
}
BOOL safe(id item) {
    return ![attr(item,@"AXProtectedContent") isEqual:@YES] &&
        ![attr(item,@"AXSubrole") isEqual:@"AXSecureTextField"];
}
NSString *label(id value) {
    return [value isKindOfClass:NSString.class] && [value length]<=255 && !restricted(value) &&
        !matches(value,@"[\\t\\r\\n]") ? trim(value) : @"";
}
int coordinate(id data,int limit) {
    CFRange span={};
    if (!data || CFGetTypeID((__bridge CFTypeRef)data)!=AXValueGetTypeID() ||
        !AXValueGetValue((__bridge AXValueRef)data,kAXValueCFRangeType,&span) ||
        span.length!=1 || span.location<0 || span.location>=limit) return 0;
    return (int)span.location+1;
}
BOOL scalar(id s) {
    return [s isKindOfClass:NSString.class] && [s length]<=8192 && !restricted(s) && !matches(s,@"[\\r\\n\\t]");
}
BOOL literalCell(NSString *value,id hasFormula,id expression) {
    // Formula metadata is optional and not portable. A displayed value
    // alone cannot prove that the original cell contains no formula.
    if (hasFormula && hasFormula!=(__bridge id)kCFBooleanFalse) return NO;
    if (expression && ![expression isEqual:@""]) return NO;
    return (hasFormula || expression) && scalar(value) && [plainCell(value) isEqual:value];
}
NSArray *selection(id table) {
    CFArrayRef values=nullptr;
    if (!table || AXUIElementCopyAttributeValues((__bridge AXUIElementRef)table,CFSTR("AXSelectedCells"),
            0,maxRead+1,&values)!=kAXErrorSuccess || !values) return nil;
    NSArray *cells=CFBridgingRelease(values);
    return cells.count && cells.count<=maxRead ? cells : nil;
}
NSDictionary *record(id cell,id window,pid_t pid) {
    if (!element(cell,pid) || !same(attr(cell,@"AXWindow"),window) ||
        ![attr(cell,@"AXRole") isEqual:@"AXCell"] || !safe(cell)) return nil;
    int row=coordinate(attr(cell,@"AXRowIndexRange"),eesheets::lastRow);
    int col=coordinate(attr(cell,@"AXColumnIndexRange"),eesheets::lastColumn);
    if (!row || !col) return nil;
    id value=attr(cell,@"AXValue");
    BOOL text=[value isKindOfClass:NSString.class];
    if ([value isKindOfClass:NSNumber.class]) value=[value stringValue];
    if (!scalar(value)) return nil;
    Boolean settable=false;
    BOOL editable=text && [attr(cell,@"AXEnabled") isEqual:@YES] &&
        AXUIElementIsAttributeSettable((__bridge AXUIElementRef)cell,CFSTR("AXValue"),&settable)==kAXErrorSuccess &&
        settable && literalCell(value,attr(cell,@"AXHasFormula"),attr(cell,@"AXFormula"));
    return @{@"row":@(row),@"col":@(col),@"value":[value copy],@"cell":cell,@"editable":@(editable)};
}

// Reconstruct row-major order; AXSelectedCells has no order guarantee.
// Unique coordinates plus area equality reject holes and disjoint ranges.
NSDictionary *layout(NSArray *records,NSString *title,NSString *sheet) {
    if (!records.count || records.count>maxRead || !title.length) return nil;
    int top=eesheets::lastRow,left=eesheets::lastColumn,bottom=0,right=0;
    BOOL editable=sheet.length && records.count<=maxWrite;
    NSMutableDictionary *byAddress=[NSMutableDictionary dictionary];
    NSMutableSet *seen=[NSMutableSet set];
    for (NSDictionary *item in records) {
        int r=[item[@"row"] intValue],c=[item[@"col"] intValue];
        if (r<1 || r>eesheets::lastRow || c<1 || c>eesheets::lastColumn ||
            !scalar(item[@"value"]) || !item[@"cell"] || [seen containsObject:item[@"cell"]]) return nil;
        NSString *key=address(r,c);
        if (byAddress[key]) return nil;
        byAddress[key]=item;
        [seen addObject:item[@"cell"]];
        top=MIN(top,r); left=MIN(left,c); bottom=MAX(bottom,r); right=MAX(right,c);
        if (![item[@"editable"] isEqual:@YES]) editable=NO;
    }
    Range range{top,left,bottom-top+1,right-left+1};
    if (!range.fits(range.height,range.width) || (NSUInteger)range.size()!=records.count) return nil;
    NSMutableString *text=[NSMutableString string];
    NSMutableArray *cells=[NSMutableArray array], *values=[NSMutableArray array];
    for (int r=top;r<=bottom;++r) for (int c=left;c<=right;++c) {
        NSDictionary *item=byAddress[address(r,c)];
        if (!item) return nil;
        if (c>left) [text appendString:@"\t"];
        else if (r>top) [text appendString:@"\n"];
        [text appendString:item[@"value"]];
        if (text.length>200000) return nil;
        [cells addObject:item[@"cell"]];
        [values addObject:item[@"value"]];
    }
    NSString *location=target(range,range.height,range.width);
    NSString *reason=editable ? @"" : records.count>maxWrite ? @"WPS 直接写入每次最多 16 格。请缩小范围或使用复制。" :
        !sheet.length ? @"无法核对工作表名称，仅可读取显示值。请使用复制。" :
        @"WPS 未确认每格都为可写的无公式文本，仅可读取显示值。请使用复制或导出。";
    NSMutableDictionary *snapshot=[@{@"range":location,@"text":text.copy,@"cells":cells.copy,@"values":values.copy,
        @"title":title,@"sheet":sheet ?: @"",@"writable":@(editable),
        @"label":[NSString stringWithFormat:@"%@ · %@ · %@",title,sheet.length ? sheet : @"未提供工作表名",location]} mutableCopy];
    if (!editable) snapshot[@"writeReason"]=reason;
    return snapshot.copy;
}
NSDictionary *identity(NSRunningApplication *app,id root) {
    pid_t pid=app.processIdentifier;
    if (!pid || app.terminated || !element(root,pid) || IsSecureEventInputEnabled()) return nil;
    id window=attr(root,@"AXFocusedWindow"), focus=attr(root,@"AXFocusedUIElement");
    if (!element(window,pid) || ![attr(window,@"AXRole") isEqual:@"AXWindow"] ||
        [attr(window,@"AXModal") isEqual:@YES] || [attr(window,@"AXMinimized") isEqual:@YES] ||
        !safe(window) || !element(focus,pid) || !same(attr(focus,@"AXWindow"),window)) return nil;
    id table=focus;
    for (int i=0;i<12 && element(table,pid);++i) {
        NSString *role=attr(table,@"AXRole");
        if (!safe(table)) return nil;
        if ([role isEqual:@"AXTable"]) {
            if (!same(attr(table,@"AXWindow"),window)) return nil;
            NSString *title=label(attr(window,@"AXTitle")), *sheet=label(attr(table,@"AXTitle"));
            if (!title.length) return nil;
            return @{@"app":app,@"pid":@(pid),@"window":window,@"table":table,
                @"title":title,@"sheet":sheet,@"identifier":label(attr(table,@"AXIdentifier"))};
        }
        // Never use the currently active text editor, formula bar, or a
        // selected control in some unrelated part of the WPS window.
        if (![role isEqual:@"AXCell"] && ![role isEqual:@"AXRow"] && ![role isEqual:@"AXColumn"]) break;
        table=attr(table,@"AXParent");
    }
    return nil;
}
BOOL sameTarget(NSDictionary *snapshot,NSDictionary *state) {
    for (NSString *field in @[@"app",@"pid",@"window",@"table",@"title",@"sheet",@"identifier"])
        if (![snapshot[field] isEqual:state[field]]) return NO;
    return YES;
}
NSArray *replacement(NSDictionary *snapshot,NSDictionary *plan) {
    if (![snapshot[@"writable"] isEqual:@YES] || ![snapshot[@"range"] isEqual:plan[@"range"]] ||
        ![plan[@"count"] isEqual:@0] || ![plan[@"pixel"] isEqual:@NO]) return nil;
    Range range;
    if (!parseTarget(snapshot[@"range"],range) || !range.fits(range.height,range.width) ||
        (NSUInteger)range.size()>maxWrite || range.size()!=(int)[snapshot[@"values"] count]) return nil;
    NSArray *rows=plan[@"rows"];
    if (![rows isKindOfClass:NSArray.class] || rows.count!=(NSUInteger)range.height) return nil;
    NSMutableArray *flat=[NSMutableArray array], *lines=[NSMutableArray array];
    for (NSArray *row in rows) {
        if (![row isKindOfClass:NSArray.class] || row.count!=(NSUInteger)range.width) return nil;
        for (NSString *s in row) {
            if (!scalar(s) || ![plainCell(s) isEqual:s]) return nil;
            [flat addObject:s.copy];
        }
        [lines addObject:[row componentsJoinedByString:@"\t"]];
    }
    return [[lines componentsJoinedByString:@"\r\n"] isEqual:plan[@"tsv"]] ? flat.copy : nil;
}
}

NSDictionary *wpsSelection(NSString *__autoreleasing *error) {
    *error=@"需辅助功能权限和可核对的 WPS 选区。也可以复制 TSV。";
    if (!NSThread.isMainThread || EEVaultOffline() || IsSecureEventInputEnabled() || !AXIsProcessTrusted()) return nil;
    NSRunningApplication *app=wps::application();
    if (!app) { *error=@"请仅打开一个 WPS 实例并选中连续区域，或使用复制。"; return nil; }
    pid_t pid=app.processIdentifier;
    id root=CFBridgingRelease(AXUIElementCreateApplication(pid));
    if (!root) return nil;
    AXUIElementSetMessagingTimeout((__bridge AXUIElementRef)root,0.4f);
    NSDictionary *state=wps::identity(app,root);
    *error=@"WPS 未公开可核对的连续选区。请退出单元格编辑，最多选 128 格，不含合并单元格，或复制 TSV。";
    if (!state) return nil;
    NSArray *cells=wps::selection(state[@"table"]);
    if (!cells.count) return nil;
    NSTimeInterval start=NSProcessInfo.processInfo.systemUptime;
    NSMutableArray *records=[NSMutableArray arrayWithCapacity:cells.count];
    for (id cell in cells) {
        if (NSProcessInfo.processInfo.systemUptime-start>3 || IsSecureEventInputEnabled()) return nil;
        NSDictionary *item=wps::record(cell,state[@"window"],pid);
        if (!item) return nil;
        [records addObject:item];
    }
    NSMutableDictionary *snapshot=[wps::layout(records,state[@"title"],state[@"sheet"]) mutableCopy];
    if (!snapshot) return nil;
    *error=@"WPS 窗口或选区已变化，请重新核对。";
    NSArray *again=wps::selection(state[@"table"]);
    if (![app isEqual:wps::application()] || !wps::sameTarget(state,wps::identity(app,root)) ||
        again.count!=cells.count || ![[NSSet setWithArray:cells] isEqualToSet:[NSSet setWithArray:again]]) return nil;
    [snapshot addEntriesFromDictionary:state];
    *error=nil;
    return snapshot.copy;
}

BOOL wpsCurrent(NSDictionary *snapshot,NSDictionary *now,NSArray *expected) {
    return [now[@"writable"] isEqual:@YES] && wps::sameTarget(snapshot,now) &&
        [snapshot[@"range"] isEqual:now[@"range"]] && [snapshot[@"cells"] isEqual:now[@"cells"]] &&
        [expected isEqual:now[@"values"]];
}
BOOL wpsWrite(NSDictionary *snapshot,NSDictionary *plan,NSString *__autoreleasing *error) {
    *error=@"请先核对 WPS 原选区。仅可写入不含公式、前缀或底色的普通文字，最多 16 格。";
    if (!NSThread.isMainThread || EEVaultOffline() || IsSecureEventInputEnabled() || !AXIsProcessTrusted()) return NO;
    NSArray *values=wps::replacement(snapshot,plan);
    if (!values.count || values.count!=[snapshot[@"cells"] count]) return NO;
    NSMutableArray *expected=[snapshot[@"values"] mutableCopy];
    NSUInteger confirmed=0;
    NSString *issue=nil;
    NSDictionary *current=wpsSelection(&issue);
    NSTimeInterval start=NSProcessInfo.processInfo.systemUptime;
    for (NSUInteger i=0;i<values.count;++i) {
        if (!wpsCurrent(snapshot,current,expected) || IsSecureEventInputEnabled() ||
            NSProcessInfo.processInfo.systemUptime-start>8) {
            *error=confirmed ? [NSString stringWithFormat:@"选区、内容或权限已变化或超时。已确认写入 %lu 格，请检查 WPS，勿重复写入。",(unsigned long)confirmed] :
                issue ?: @"WPS 工作表、选区、原内容或权限已变化，未写入。请重新预览。";
            return NO;
        }
        if ([expected[i] isEqual:values[i]]) continue;
        id cell=current[@"cells"][i];
        AXError result=AXUIElementSetAttributeValue((__bridge AXUIElementRef)cell,CFSTR("AXValue"),
                                                     (__bridge CFTypeRef)values[i]);
        expected[i]=values[i];
        // Never retry a write or attempt rollback. WPS may already have
        // committed the edit, autoformatted the value, or moved the focus.
        current=result==kAXErrorSuccess ? wpsSelection(&issue) : nil;
        if (!wpsCurrent(snapshot,current,expected)) {
            *error=[NSString stringWithFormat:@"已确认写入 %lu 格，第 %lu 格写入未确认。可能只写入部分内容，已停止。请在 WPS 检查，勿重复操作。",
                (unsigned long)confirmed,(unsigned long)i+1];
            return NO;
        }
        ++confirmed;
    }
    *error=nil;
    return YES;
}

BOOL testWPSSelection(void) {
    // Synthetic records only. Never enumerate or touch a running application.
    auto cell=[](int row,int col,NSString *value,BOOL writable) -> NSDictionary * {
        return @{@"row":@(row),@"col":@(col),@"value":value,@"cell":address(row,col),@"editable":@(writable)};
    };
    CFRange unit={2,1}, merged={2,2};
    id one=CFBridgingRelease(AXValueCreate(kAXValueCFRangeType,&unit));
    id multi=CFBridgingRelease(AXValueCreate(kAXValueCFRangeType,&merged));
    if (wps::coordinate(one,5)!=3 || wps::coordinate(multi,5) || wps::coordinate(one,2) ||
        wps::applicationID(@"com.other.wps") || !wps::applicationID(@"com.kingsoft.wpsoffice.mac") ||
        !wps::literalCell(@"正常",@NO,nil) || wps::literalCell(@"未知",nil,nil) ||
        wps::literalCell(@"12",@NO,@"=6+6") || wps::literalCell(@"=A1",@NO,@"")) return NO;
    NSDictionary *b2=cell(2,2,@"甲",YES), *c2=cell(2,3,@"乙",YES), *b3=cell(3,2,@"丙",YES), *c3=cell(3,3,@"丁",YES);
    NSMutableDictionary *snapshot=[wps::layout(@[c3,b3,b2,c2],@"测试.xlsx",@"表一") mutableCopy];
    if (![snapshot[@"text"] isEqual:@"甲\t乙\n丙\t丁"] || ![snapshot[@"range"] isEqual:@"B2:C3"] ||
        ![snapshot[@"writable"] isEqual:@YES] || wps::layout(@[b2,c3],@"测试",@"表一") ||
        wps::layout(@[b2,b2],@"测试",@"表一") || wps::layout(@[cell(1,2,@"a\tb",YES)],@"测试",@"表一") ||
        [wps::layout(@[b2],@"测试",@"")[@"writable"] boolValue] ||
        [wps::layout(@[cell(2,2,@"未知",NO)],@"测试",@"表一")[@"writable"] boolValue]) return NO;
    NSString *error=nil;
    Range area{2,2,2,2};
    NSDictionary *plan=grid(@"一\t二\n三\t四",area,Grid,2,2,0,0,&error);
    if (![wps::replacement(snapshot,plan) isEqual:@[@"一",@"二",@"三",@"四"]] ||
        wps::replacement(snapshot,grid(@"=A1",area,Fill,2,2,0,0,&error)) ||
        wps::replacement(snapshot,grid(@"A",Range{},Grid,0,0,0,0,&error))) return NO;
    [snapshot addEntriesFromDictionary:@{@"app":@"wps",@"pid":@1,@"window":@"w",@"table":@"t",@"identifier":@"sheet"}];
    if (!wpsCurrent(snapshot,snapshot,snapshot[@"values"])) return NO;
    for (NSString *field in @[@"app",@"pid",@"window",@"table",@"sheet",@"identifier",@"title",@"range",@"cells",@"values",@"writable"]) {
        NSMutableDictionary *changed=snapshot.mutableCopy;
        [changed removeObjectForKey:field];
        if (wpsCurrent(snapshot,changed,snapshot[@"values"])) return NO;
    }
    return YES;
}
