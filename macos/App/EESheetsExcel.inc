// Included in EESheets.mm. Script source is constant. Values and previously
// read workbook identities travel as Apple event descriptors, never as code.
using Descriptor=NSAppleEventDescriptor;

NSRunningApplication *excelApplication() {
    NSArray *apps=[NSRunningApplication runningApplicationsWithBundleIdentifier:@"com.microsoft.Excel"];
    return apps.count==1 ? apps.firstObject : nil;
}
Descriptor *excelValues(NSArray *rows) {
    Descriptor *matrix=[Descriptor listDescriptor];
    for (NSArray *row in rows) {
        Descriptor *line=[Descriptor listDescriptor];
        for (NSString *s in row) [line insertDescriptor:[Descriptor descriptorWithString:s] atIndex:0];
        [matrix insertDescriptor:line atIndex:0];
    }
    return matrix;
}
// Encode adjacent runs, not script fragments. Even a user-provided table can
// only target cells inside the reviewed rectangle.
Descriptor *excelPaint(NSDictionary *plan) {
    Descriptor *runs=[Descriptor listDescriptor];
    if (![plan[@"pixel"] boolValue]) return runs;
    Range region;
    if (!parseTarget(plan[@"range"],region) || (int)[plan[@"rows"] count]!=region.height ||
        !region.fits(region.height,region.width)) return nil;
    int r=region.row;
    for (NSArray *row in plan[@"rows"]) {
        if ((int)row.count!=region.width) return nil;
        for (int i=0;i<region.width;) {
            NSUInteger k=[glyphs() indexOfObject:row[i]];
            if (k>=eesheets::xlsx::rgb.size()) return nil;
            int end=i+1;
            while (end<region.width && [row[end] isEqual:row[i]]) ++end;
            if (runs.numberOfItems>=1400) return nil;
            unsigned rgb=eesheets::xlsx::rgb[k];
            Descriptor *run=[Descriptor listDescriptor];
            NSString *span=target(Range{r,region.col+i,1,end-i},1,end-i);
            [run insertDescriptor:[Descriptor descriptorWithString:span] atIndex:0];
            for (int shift : {16,8,0})
                [run insertDescriptor:[Descriptor descriptorWithInt32:(rgb>>shift)&255] atIndex:0];
            [runs insertDescriptor:run atIndex:0];
            i=end;
        }
        ++r;
    }
    return runs;
}
Descriptor *excelOperation(NSRunningApplication *app,Descriptor *snapshot,NSDictionary *plan,NSString **error,BOOL squares=NO) {
    if (!app || app.terminated || app.processIdentifier!=excelApplication().processIdentifier || EEVaultOffline()) {
        *error=@"Excel 窗口已关闭或进程已变化，请重新核对。";
        return nil;
    }
    Descriptor *runs=excelPaint(plan);
    if (!runs) { *error=@"像素画分色区过多或超出范围，请另存为 XLSX。"; return nil; }
    static const char *source=R"EE(on inspectcells(priorState, replacementBlock, paintRuns, fitSquares)
    with timeout of 30 seconds
        tell application id "com.microsoft.Excel"
            set sheetRef to active sheet
            set bookPath to full name of active workbook
            set sheetLabel to name of sheetRef
            set cellBlock to selection
            set loc to get address of cellBlock
            set nr to count of rows of cellBlock
            set nc to count of columns of cellBlock
            if loc contains "," or loc contains ";" or loc contains "!" or nr > 500 or nc > 64 or nr * nc > 8000 then error number -1703
            set fixedBlock to range loc of sheetRef
            if (protect contents of sheetRef) is not false then error number -1719
            if (merge cells of fixedBlock) is not false then error number -1719
            if (hidden of entire row of fixedBlock) is not false then error number -1719
            if (hidden of entire column of fixedBlock) is not false then error number -1719
            if (has array of fixedBlock) is not false then error number -1719
            set blockData to formula of fixedBlock
            set currentState to {bookPath, sheetLabel, loc, nr, nc, blockData}
            if priorState is {} then return currentState
            considering case, diacriticals, punctuation, white space
                if currentState is not equal to priorState then error number -1728
                if (full name of active workbook) is not bookPath or (name of active sheet) is not sheetLabel then error number -1728
                if (get address of selection) is not loc then error number -1728
            end considering
            if nr is 1 and nc is 1 then
                set formula of fixedBlock to item 1 of item 1 of replacementBlock
            else
                set formula of fixedBlock to replacementBlock
            end if
            if (count of paintRuns) > 0 then
                repeat with runSpec in paintRuns
                    set paintAddress to item 1 of runSpec
                    set paintBlock to range paintAddress of sheetRef
                    set color of interior object of paintBlock to {item 2 of runSpec, item 3 of runSpec, item 4 of runSpec}
                end repeat
                if fitSquares then
                    set column width of fixedBlock to 3
                    set row height of fixedBlock to (width of first cell of fixedBlock)
                end if
            end if
            return true
        end tell
    end timeout
end inspectcells)EE";
    NSAppleScript *bridge=[[NSAppleScript alloc] initWithSource:[NSString stringWithUTF8String:source]];
    Descriptor *event=[Descriptor appleEventWithEventClass:kASAppleScriptSuite eventID:kASSubroutineEvent
        targetDescriptor:nil returnID:kAutoGenerateReturnID transactionID:kAnyTransactionID];
    [event setParamDescriptor:[Descriptor descriptorWithString:@"inspectcells"] forKeyword:keyASSubroutineName];
    Descriptor *arguments=[Descriptor listDescriptor];
    [arguments insertDescriptor:snapshot ?: [Descriptor listDescriptor] atIndex:1];
    [arguments insertDescriptor:excelValues(plan[@"rows"]) atIndex:2];
    [arguments insertDescriptor:runs atIndex:3];
    [arguments insertDescriptor:[Descriptor descriptorWithBoolean:squares] atIndex:4];
    [event setParamDescriptor:arguments forKeyword:keyDirectObject];
    NSDictionary *issue=nil;
    Descriptor *result=[bridge executeAppleEvent:event error:&issue];
    if (!result) {
        NSInteger code=[issue[NSAppleScriptErrorNumber] integerValue];
        *error=code==-1743 ? @"未获 Excel 自动化权限，请在系统设置中核对或使用复制。" :
            code==-1728 ? @"工作簿、选区或内容变化，已停止操作。请重新预览。" :
            code==-1719 ? @"无法安全操作此范围。请检查保护、合并、隐藏行列、数组公式或混合区域。" :
            [NSString stringWithFormat:@"Excel 未确认操作（%ld），请检查选区、自动化权限和实际内容，勿重复写入。",(long)code];
    }
    return result;
}

NSDictionary *excelSelection(Descriptor *snapshot) {
    if (snapshot.numberOfItems!=6) return nil;
    NSString *book=[snapshot descriptorAtIndex:1].stringValue;
    NSString *sheet=[snapshot descriptorAtIndex:2].stringValue;
    NSString *location=[snapshot descriptorAtIndex:3].stringValue;
    Range cellRange;
    if (!book.length || !sheet.length || restricted(book) || restricted(sheet) ||
        !parseTarget(location,cellRange) || cellRange.height!=[snapshot descriptorAtIndex:4].int32Value ||
        cellRange.width!=[snapshot descriptorAtIndex:5].int32Value ||
        !cellRange.fits(cellRange.height,cellRange.width)) return nil;
    Descriptor *values=[snapshot descriptorAtIndex:6];
    NSMutableString *text=[NSMutableString string];
    BOOL one=cellRange.size()==1 && values.descriptorType!=typeAEList;
    if (!one && values.numberOfItems!=cellRange.height) return nil;
    for (int i=1;i<=cellRange.height;++i) {
        Descriptor *row=one ? values : [values descriptorAtIndex:i];
        if (!one && row.numberOfItems!=cellRange.width) return nil;
        if (i>1) [text appendString:@"\n"];
        for (int j=1;j<=cellRange.width;++j) {
            Descriptor *value=one ? values : [row descriptorAtIndex:j];
            NSString *s=(value.descriptorType==typeType && value.typeCodeValue==cMissingValue) ? @"" : value.stringValue;
            if (!s || s.length>8192 || restricted(s) || matches(s,@"[\\t\\r\\n]")) return nil;
            if (j>1) [text appendString:@"\t"];
            [text appendString:s];
            if (text.length>200000) return nil;
        }
    }
    NSString *range=target(cellRange,cellRange.height,cellRange.width);
    return @{@"range":range,@"text":text.copy,@"label":[NSString stringWithFormat:@"%@ · %@ · %@",book,sheet,range]};
}
BOOL testExcelSelection() {
    NSDictionary *tile=@{@"pixel":@YES,@"range":@"Z2:AB2",@"rows":@[@[@"🟥",@"🟥",@"⬜"]]};
    Descriptor *runs=excelPaint(tile);
    if (runs.numberOfItems!=2 || ![[[runs descriptorAtIndex:1] descriptorAtIndex:1].stringValue isEqual:@"Z2:AA2"] ||
        ![[[runs descriptorAtIndex:2] descriptorAtIndex:1].stringValue isEqual:@"AB2"] ||
        excelPaint(@{@"pixel":@YES,@"range":@"A1",@"rows":@[@[@"bad"]]})) return NO;
    Descriptor *sample=[Descriptor listDescriptor];
    for (NSString *s in @[@"Test.xlsx",@"Sheet 1",@"$B$2:$C$3"])
        [sample insertDescriptor:[Descriptor descriptorWithString:s] atIndex:0];
    for (int i=0;i<2;++i) [sample insertDescriptor:[Descriptor descriptorWithInt32:2] atIndex:0];
    [sample insertDescriptor:excelValues(@[@[@"a",@"=B2"],@[@"b",@"3"]]) atIndex:0];
    NSDictionary *data=excelSelection(sample);
    if (![data[@"text"] isEqual:@"a\t=B2\nb\t3"] || ![data[@"range"] isEqual:@"B2:C3"]) return NO;
    [sample removeDescriptorAtIndex:3];
    [sample insertDescriptor:[Descriptor descriptorWithString:@"A1:B4"] atIndex:3];
    if (excelSelection(sample)) return NO;
    [sample removeDescriptorAtIndex:3];
    [sample insertDescriptor:[Descriptor descriptorWithString:@"A1,C1"] atIndex:3];
    return !excelSelection(sample);
}
