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
Descriptor *excelOperation(NSRunningApplication *app,Descriptor *snapshot,NSArray *rows,NSString **error) {
    if (!app || app.terminated || app.processIdentifier!=excelApplication().processIdentifier || EEVaultOffline()) {
        *error=@"Excel 窗口已关闭或进程已变化，请重新核对。";
        return nil;
    }
    static const char *source=R"EE(on inspectcells(priorState, replacementBlock)
    with timeout of 12 seconds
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
    [arguments insertDescriptor:excelValues(rows) atIndex:2];
    [event setParamDescriptor:arguments forKeyword:keyDirectObject];
    NSDictionary *issue=nil;
    Descriptor *result=[bridge executeAppleEvent:event error:&issue];
    if (!result) {
        NSInteger code=[issue[NSAppleScriptErrorNumber] integerValue];
        *error=code==-1743 ? @"未获 Excel 自动化权限，请在系统设置中核对或使用复制。" :
            code==-1728 ? @"工作簿、选区或内容变化，已停止操作。请重新预览。" :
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
