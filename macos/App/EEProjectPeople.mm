#import "EEProjectPeople.h"
namespace {
NSString *trim(NSString *s) { return [s stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet]; }
BOOL basic(NSString *s, NSUInteger max) {
    return [s isKindOfClass:NSString.class] && s.length<=max && [s isEqual:trim(s)] &&
        [s rangeOfString:@"(?i)[\\p{Cc}\\p{Cf}|@/\\\\:]|[0-9]{7}|[a-z0-9_-]{40}|secret|token|passwd|password|密钥|密码"
            options:NSRegularExpressionSearch].location==NSNotFound;
}
NSString *label(NSDictionary *row) {
    return [row[@"tag"] length] ? [NSString stringWithFormat:@"%@ · %@",row[@"name"],row[@"tag"]] : row[@"name"];
}
}
BOOL EEProjectContactsValid(NSArray *rows) {
    if (![rows isKindOfClass:NSArray.class] || rows.count>160) return NO;
    NSMutableSet *seen=[NSMutableSet set];
    for (NSDictionary *row in rows) {
        if (![row isKindOfClass:NSDictionary.class] || !basic(row[@"name"],50) || ![row[@"name"] length] ||
            !basic(row[@"tag"],50) || !basic(row[@"author"],80) || ![row[@"author"] length]) return NO;
        NSString *key=[NSString stringWithFormat:@"%@|%@",[row[@"name"] lowercaseString],[row[@"tag"] lowercaseString]];
        if ([seen containsObject:key]) return NO;
        [seen addObject:key];
    }
    return YES;
}
NSDictionary *EEProjectMatchContact(NSArray *rows, NSString *query) {
    NSString *q=query.lowercaseString;
    NSDictionary *result=nil, *qualified=nil;
    NSUInteger count=0;
    for (NSDictionary *row in rows) {
        NSString *author=[row[@"author"] lowercaseString], *name=[row[@"name"] lowercaseString];
        if (!(name.length>=2 && [q containsString:name]) && !(author.length>=3 && [q containsString:author])) continue;
        if (result && ![[result[@"name"] lowercaseString] isEqual:name]) return nil;
        if ([row[@"tag"] length] && [q containsString:[row[@"tag"] lowercaseString]]) {
            if (qualified) return nil;
            qualified=row;
        }
        result=row;
        ++count;
    }
    return count>1 ? qualified : result;
}

@interface EEProjectPeopleEditor : NSObject <NSTextFieldDelegate>
@property(copy) NSArray *rows;
@property(copy) NSArray *(^load)(void);
@property(strong) NSPopUpButton *picker;
@property(strong) NSTextField *search, *name, *tag;
@property(strong) NSComboBox *account;
@end
@implementation EEProjectPeopleEditor
- (void)controlTextDidChange:(NSNotification *)note {
    [_picker removeAllItems];
    [_picker addItemWithTitle:@"新增联系人"];
    _picker.lastItem.tag=-1;
    NSString *find=trim(_search.stringValue);
    NSInteger i=0;
    for (NSDictionary *row in _rows) {
        NSString *title=[NSString stringWithFormat:@"%@　→　%@",label(row),row[@"author"]];
        if (!find.length || [title localizedCaseInsensitiveContainsString:find]) {
            [_picker addItemWithTitle:title];
            _picker.lastItem.tag=i;
        }
        ++i;
    }
    [_picker selectItemAtIndex:0];
    [self select:nil];
}
- (void)select:(id)sender {
    NSInteger i=_picker.selectedItem.tag;
    NSDictionary *row=i<0 ? nil : _rows[i];
    _name.stringValue=row[@"name"] ?: @"";
    _tag.stringValue=row[@"tag"] ?: @"";
    _account.stringValue=row[@"author"] ?: @"";
}
- (void)authors:(NSButton *)sender {
    sender.enabled=NO;
    sender.title=@"正在读取…";
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED,0),^{
        NSArray *authors=self.load();
        dispatch_async(dispatch_get_main_queue(),^{
            [self.account removeAllItems];
            [self.account addItemsWithObjectValues:authors];
            sender.title=authors.count ? @"已加载，请下拉选择" : @"未找到作者";
            sender.enabled=YES;
        });
    });
}
- (NSArray *)edit {
    NSAlert *a=[NSAlert new];
    a.window.sharingType=NSWindowSharingNone;
    a.messageText=@"本项目联系人与 Git 作者";
    a.informativeText=@"仅在本机加密保存。同名时请填单位或账号标识。查询只使用唯一匹配，历史贡献不能证明当前分工。";
    NSView *v=[[NSView alloc] initWithFrame:NSMakeRect(0,0,422,151)];
    _search=[NSTextField textFieldWithString:@""];
    _search.placeholderString=@"搜索已绑定的姓名、标识或 Git 作者";
    _search.delegate=self;
    _search.frame=NSMakeRect(0,124,422,24);
    _picker=[[NSPopUpButton alloc] initWithFrame:NSMakeRect(0,91,422,28) pullsDown:NO];
    _picker.target=self;
    _picker.action=@selector(select:);
    _name=[NSTextField textFieldWithString:@""];
    _name.frame=NSMakeRect(0,60,198,24);
    _name.placeholderString=@"姓名";
    _tag=[NSTextField textFieldWithString:@""];
    _tag.frame=NSMakeRect(205,60,217,24);
    _tag.placeholderString=@"单位或标识（可选）";
    _account=[[NSComboBox alloc] initWithFrame:NSMakeRect(0,22,238,29)];
    _account.placeholderString=@"Git 作者名（不含邮箱）";
    NSButton *button=[NSButton buttonWithTitle:@"读取本地 Git 作者" target:self action:@selector(authors:)];
    button.frame=NSMakeRect(246,22,176,29);
    button.enabled=_load!=nil;
    button.toolTip=@"先选中已授权的项目目录。仅从该目录最近的提交中读取可用作者名。";
    for (NSView *field in @[_search,_picker,_name,_tag,_account,button]) [v addSubview:field];
    [self controlTextDidChange:[NSNotification notificationWithName:NSControlTextDidChangeNotification object:_search]];
    a.accessoryView=v;
    [a addButtonWithTitle:@"保存绑定"];
    [a addButtonWithTitle:@"取消"];
    [a addButtonWithTitle:@"解除绑定…"].hasDestructiveAction=YES;
    for (;;) {
        NSInteger action=[a runModal], index=_picker.selectedItem.tag;
        if (action!=NSAlertFirstButtonReturn && action!=NSAlertThirdButtonReturn) return nil;
        NSMutableArray *items=_rows.mutableCopy;
        if (action==NSAlertThirdButtonReturn) {
            if (index<0) { a.informativeText=@"请先选择要解除的绑定。"; continue; }
            NSAlert *confirm=[NSAlert new];
            confirm.messageText=@"解除所选绑定？";
            [confirm addButtonWithTitle:@"取消"];
            [confirm addButtonWithTitle:@"解除"];
            if ([confirm runModal]!=NSAlertSecondButtonReturn) continue;
            [items removeObjectAtIndex:index];
        } else {
            NSDictionary *row=@{@"name":trim(_name.stringValue),@"tag":trim(_tag.stringValue),@"author":trim(_account.stringValue)};
            if (index<0) [items addObject:row]; else items[index]=row;
        }
        if (EEProjectContactsValid(items)) return items.copy;
        a.informativeText=@"请填写姓名及作者名，避免重复或敏感信息。每项目最多 160 条。";
    }
}
@end

NSArray *EEProjectEditContacts(NSArray *rows, NSArray *(^loadAuthors)(void)) {
    EEProjectPeopleEditor *editor=[EEProjectPeopleEditor new];
    editor.rows=rows ?: @[];
    editor.load=loadAuthors;
    return [editor edit];
}
BOOL EETestProjectPeople(void) {
    NSDictionary *one=@{@"name":@"测试甲",@"tag":@"蓝组",@"author":@"AuthorA"};
    NSDictionary *two=@{@"name":@"测试甲",@"tag":@"绿组",@"author":@"AuthorB"};
    NSDictionary *three=@{@"name":@"测试甲",@"tag":@"红组",@"author":@"AuthorC"};
    return EEProjectContactsValid(@[one,two]) && !EEProjectContactsValid(@[one,one]) &&
        [EEProjectMatchContact(@[one,two,three],@"红组测试甲") isEqual:three] &&
        !EEProjectContactsValid(@[@{@"name":@"姓名",@"tag":@"",@"author":@"name@example.org"}]) &&
        !EEProjectMatchContact(@[one,two],@"测试甲") && [EEProjectMatchContact(@[one,two],@"测试甲 蓝组") isEqual:one];
}
