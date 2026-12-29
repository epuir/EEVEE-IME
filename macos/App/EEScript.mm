#import "EEScript.h"
#import "EEModel.h"
#import "EEReview.h"
#import "EEWork.h"
#import "EEVault.h"
#import <JavaScriptCore/JavaScriptCore.h>

namespace {
BOOL match(NSString *s, NSString *pattern) {
    return s.length && [s rangeOfString:pattern options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound;
}
BOOL safeText(NSString *s) {
    return s.length && s.length<=200000 && !match(s,@"[\\x00-\\x08\\x0b\\x0c\\x0e-\\x1f\\u202a-\\u202e\\u2066-\\u2069]|"
        @"\\b(?:bearer\\s+\\S+|password\\s*[:=]|secret\\s*[:=]|token\\s*[:=]|api[_ -]?key\\s*[:=])|"
        @"-----BEGIN(?:\\s+[A-Z0-9]+)*\\s+PRIVATE\\s+KEY|(?:sk-|ghp_|github[_]pat[_])[a-z0-9_-]{16,}");
}
BOOL syntax(NSString *s) {
    if (!safeText(s) || match(s,@"[\\r\\n\\u2028\\u2029]")) return NO;
    // Parse only. No JSEvaluateScript, no native objects, no embedded browser.
    JSGlobalContextRef context=JSGlobalContextCreate(nullptr);
    JSStringRef source=JSStringCreateWithUTF8CString(s.UTF8String);
    bool ok=source && JSCheckScriptSyntax(context,source,nullptr,1,nullptr);
    if (source) JSStringRelease(source);
    JSGlobalContextRelease(context);
    return ok;
}
NSArray<NSString *> *unpack(NSString *json,EEScriptKind kind) {
    if (!json.length || json.length>1048576) return @[];
    id root=[NSJSONSerialization JSONObjectWithData:[json dataUsingEncoding:NSUTF8StringEncoding] options:0 error:nullptr];
    if (![root isKindOfClass:NSDictionary.class] || ![root[@"choices"] isKindOfClass:NSArray.class]) return @[];
    NSArray *items=root[@"choices"];
    if (items.count>10) return @[];
    NSMutableOrderedSet *set=[NSMutableOrderedSet orderedSet];
    for (id item in items) {
        if (![item isKindOfClass:NSString.class]) continue;
        NSString *s=[item stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
        if (!safeText(s) || [s containsString:@"\x60\x60\x60"]) continue;
        if (kind==EEScriptJavaScript && !syntax(s)) continue;
        [set addObject:s];
        if (kind==EEScriptPython) break;
    }
    return set.array;
}
NSString *interpreter(void) {
    NSFileManager *fm=NSFileManager.defaultManager;
    NSString *base=@"/Applications/Blender.app/Contents/Resources";
    NSArray *names=[fm contentsOfDirectoryAtPath:base error:nullptr];
    for (NSString *name in [names sortedArrayUsingSelector:@selector(compare:)].reverseObjectEnumerator) {
        if (!match(name,@"\\A[0-9]+\\.[0-9]+\\z")) continue;
        NSString *dir=[[base stringByAppendingPathComponent:name] stringByAppendingPathComponent:@"python/bin"];
        for (NSString *binary in [fm contentsOfDirectoryAtPath:dir error:nullptr]) {
            if (!match(binary,@"\\Apython3\\.[0-9]{1,2}\\z")) continue;
            NSString *file=[dir stringByAppendingPathComponent:binary];
            if ([file.stringByResolvingSymlinksInPath isEqual:file] && [fm isExecutableFileAtPath:file]) return file;
        }
    }
    for (NSString *file in @[@"/Applications/Xcode.app/Contents/Developer/usr/bin/python3",
                             @"/Library/Developer/CommandLineTools/usr/bin/python3"])
        if ([fm isExecutableFileAtPath:file]) return file;
    return nil;
}
BOOL parsePython(NSString *path,NSString *code) {
    if (!path.length || !safeText(code)) return NO;
    NSPipe *input=[NSPipe pipe];
    NSTask *task=[NSTask new];
    task.executableURL=[NSURL fileURLWithPath:path];
    // Isolated, no site customization and no bytecode. Source only enters
    // ast.parse as UTF-8 on stdin. Do not import bpy or run user statements.
    task.arguments=@[@"-I",@"-S",@"-B",@"-c",@"import ast,sys\nast.parse(sys.stdin.buffer.read().decode('utf-8'))"];
    task.environment=@{@"PATH":@"/usr/bin:/bin", @"HOME":@"/var/empty"};
    task.currentDirectoryURL=[NSURL fileURLWithPath:@"/" isDirectory:YES];
    task.standardInput=input;
    task.standardOutput=NSFileHandle.fileHandleWithNullDevice;
    task.standardError=NSFileHandle.fileHandleWithNullDevice;
    @try {
        if (![task launchAndReturnError:nullptr]) return NO;
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW,5*NSEC_PER_SEC),dispatch_get_global_queue(QOS_CLASS_UTILITY,0),^{
            if (task.running) [task terminate];
        });
        BOOL sent=[input.fileHandleForWriting writeData:[code dataUsingEncoding:NSUTF8StringEncoding] error:nullptr];
        [input.fileHandleForWriting closeFile];
        [task waitUntilExit];
        return sent && task.terminationStatus==0;
    } @catch (NSException *exception) {
        if (task.running) [task terminate];
        return NO;
    }
}
}
EEScriptKind EEScriptFor(NSString *app, NSString *request) {
    if (match(request,@"\\A(?:/blender\\b|Blender\\s*(?:脚本|Python|建模|代码|[:：]))") ||
        ([app.lowercaseString isEqual:@"org.blenderfoundation.blender"] &&
         match(request,@"脚本|建模|\\bpython\\b|\\bbpy\\b|代码"))) return EEScriptPython;
    if (match(request,@"\\A(?:/cocos\\b|(?:给我|生成|写一条)?\\s*Cocos(?:\\s*Creator)?\\s*(?:Console|控制台|命令|JS\\b))") ||
        ([app.lowercaseString containsString:@"cocos"] && match(request,@"Console\\s*命令|控制台命令"))) return EEScriptJavaScript;
    return EEScriptNone;
}
void EEPrepareScript(EEScriptKind kind, NSString *request, EEModel *model, BOOL (^valid)(void),
                     void (^completion)(NSArray<NSString *> *, NSString *)) {
    if (EEVaultOffline() || !valid() || !safeText(request) || kind==EEScriptNone) {
        completion(@[],@"请核对输入位置、长度和敏感内容"); return;
    }
    BOOL python=kind==EEScriptPython;
    NSString *path=python ? interpreter() : nil;
    NSString *language=python ? @"Blender Python" : @"Cocos Creator Console JavaScript";
    NSString *checker=python ? (path ?: @"未找到本机 Python，只能复制未验证草稿") : @"JavaScriptCore";
    NSString *label=[NSString stringWithFormat:@"%@ · %@\n只发送下方文字。语法检查使用 %@。不会执行脚本。",language,EEProviderLabel(),checker];
    EEReview(label,request,@"确认生成",valid,^(BOOL accept) {
        if (!accept || !valid()) { completion(@[],@"已取消生成"); return; }
        NSString *specific=python ? @"只写一个可在 Blender 文本编辑器使用的 Python 脚本，保留缩进和换行。" :
            @"只写 Cocos Creator Console 单行 JavaScript 命令，不含换行。可给不同方案。";
        NSString *rules=[specific stringByAppendingString:@"不联网，不读写本机文件，不启动外部程序。不要代码围栏或解释。"
            @"仅返回 JSON 对象，choices 字段为脚本字符串数组，最多 10 个。"];
        [model chat:request instructions:rules jpeg:nil valid:valid completion:^(NSString *text,NSString *error) {
            if (!valid()) return;
            if (error.length) { completion(@[],error); return; }
            dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED,0),^{
                NSArray *options=unpack(text,kind);
                BOOL parsed=options.count && (!python || !path || parsePython(path,options.firstObject));
                dispatch_async(dispatch_get_main_queue(),^{
                    if (!valid()) return;
                    if (!parsed) { completion(@[],@"没有通过检查的脚本，请缩短或调整要求重试"); return; }
                    completion(options,python && !path ? @"未找到本机 Python · 仅供复制和人工检查" :
                        @"语法已检查 · 仅复制 · 运行前请自行审阅");
                });
            });
        }];
    });
}
BOOL EETestScripts(void) {
    NSArray *items=unpack(@"{\"choices\":[\"const x = 1;\",\"const x = 1;\",\"function (\",\"let y\\n= 2;\"]}",EEScriptJavaScript);
    return items.count==1 && !syntax(@"if (") && syntax(@"throw Error('parse only')") &&
        EEScriptFor(@"org.example.Editor",@"给我 Cocos Console 命令")==EEScriptJavaScript &&
        EEScriptFor(@"org.blenderfoundation.blender",@"用 Python 建模")==EEScriptPython &&
        !EEScriptFor(@"org.example.Editor",@"解释 Python 列表") &&
        !safeText(@"token=fixture") && !unpack(@"[]",EEScriptPython).count &&
        unpack(@"{\"choices\":[\"x = 1\\ny = 2\"]}",EEScriptPython).count==1;
}
