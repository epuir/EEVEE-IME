#import "EEScene.h"
#import "EECandidates.h"
#import <JavaScriptCore/JavaScriptCore.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#include <vector>
#include <cmath>
#include "EESceneParser.inc"

BOOL EESceneLooksLike(NSString *code) {
    return [scene::trim(code).lowercaseString hasPrefix:@"<#eeveepanel:"];
}
NSString *EESceneError(NSString *code) { return scene::parse(code,nil); }
NSString *EESceneDemo(void) {
    return @"<#EeveePanel:range|速度|1|10|1|3;color|星光|#FFCC66;range|星数|12|180|1|90#>EeveeJS/1;duration|0;"
    @"function draw(g,t,dt,w,h,p,s,mouse){s.a=(s.a||0)+dt*p[0]*0.25;"
    @"const x=mouse.inside?mouse.x:w/2,y=mouse.inside?mouse.y:h/2;"
    @"for(let i=0;i<p[2];i++){const a=i*2.4+s.a,r=12*Math.sqrt(i+1);"
    @"g.glow(x+Math.cos(a)*r,y+Math.sin(a)*r,9,p[1],0.88);}}";
}
NSString *EEScenePrompt(void) {
    return [@"只生成 EEVEE 跨平台绘图，不模拟系统操作。每份脚本单行，最多 24000 字符，不要代码围栏或单行注释。"
            @"格式 <#EeveePanel:控件;控件#>EeveeJS/1;duration|秒数;function draw(g,t,dt,w,h,p,s,mouse){...}。"
            @"1 至 16 个不同名称控件，格式 range|名称|最小|最大|步长|默认、color|名称|#RRGGBB、toggle|名称|0或1、choice|名称|默认下标|选项一|选项二。"
            @"时长 0 至 86400 秒，0 手动停止，可用 @1 引用第一个滑块。p[0] 起实时读取各参数，颜色是整数，选项从 0 起。"
            @"严格模式 JS，顶层仅定义常量和函数，不使用模块、异步、动态代码、DOM、定时器、文件、系统或网络。t 和 dt 是秒，"
            @"w h 是屏幕宽高，左上原点，透明画布逐帧重绘，s 保留状态，mouse 有 inside,x,y。最多 4096 条绘图命令。"
            @"c 为十六进制 RGB 整数，a 为 0 到 1。支持 g.circle(x,y,r,c,a)、g.ellipse(x,y,rx,ry,c,a)、g.glow(x,y,r,c,a)、"
            @"g.ring(x,y,r,线宽,c,a)、g.text(x,y,字号,c,a,文字)、g.image(0至8,x,y,尺寸,a)、g.rect(x,y,宽,高,c,a)、"
            @"g.gradient(x,y,宽,高,顶色,底色,a)、g.line(x1,y1,x2,y2,线宽,c,a)、g.poly([x1,y1,x2,y2,x3,y3],c,a)、"
            @"g.beginPath()、g.moveTo(x,y)、g.lineTo(x,y)、g.bezierTo(cx1,cy1,cx2,cy2,x,y)、g.closePath()、"
            @"g.fill(c,a)、g.stroke(线宽,c,a)、g.project(x,y,z,焦距) 返回 {x,y,scale}。示例\n" stringByAppendingString:EESceneDemo()];
}

namespace scene {
NSDictionary *settings(NSString *code,NSString *name) {
    NSMutableDictionary *task=[NSMutableDictionary dictionary];
    if (parse(code,task).length) return nil;
    static const unsigned colors[][8]={
#include "Skins.inc"
    };
    NSMutableArray *themes=[NSMutableArray array];
    for (int i=0;i<18;++i) {
        const unsigned *c=colors[i];
        [themes addObject:@{@"Name":EESkins()[i%9],@"Ink":@(c[0]),@"Accent":@(c[1]),@"Paper":@(c[2]),@"Wash":@(c[3]),
                            @"Soft":@(c[4]),@"Border":@(c[5]),@"Selected":@(c[6])}];
    }
    task[@"Themes"]=themes;
    task[@"Skin"]=@(EESkinIndex());
    task[@"Dark"]=@([[NSApp.effectiveAppearance bestMatchFromAppearancesWithNames:@[NSAppearanceNameAqua,NSAppearanceNameDarkAqua]]
                     isEqual:NSAppearanceNameDarkAqua]);
    task[@"Title"]=name.length && name.length<=60 && !matches(name,@"[\\p{C}\\p{Zl}\\p{Zp}/:\\\\]")?name:@"伊布桌面场景";
    return task;
}
NSURL *resource(NSString *name) {
    return [NSBundle.mainBundle.resourceURL URLByAppendingPathComponent:name];
}
// The fixed player contains two reserved CLR manifest resources. The length
// prefix controls what the standard .NET resource reader can see. Never alter
// an instruction, resource offset, or user-supplied executable.
BOOL store(NSMutableData *exe,NSString *key,uint32_t capacity,NSData *payload) {
    if (!payload.length || payload.length>capacity) return NO;
    NSMutableData *slot=[NSMutableData dataWithBytes:&capacity length:4];
    [slot appendData:[key dataUsingEncoding:NSUTF8StringEncoding]];
    NSRange range=[exe rangeOfData:slot options:0 range:NSMakeRange(0,exe.length)];
    if (range.location==NSNotFound || range.location+4+capacity>exe.length) return NO;
    uint32_t size=(uint32_t)payload.length;
    [exe replaceBytesInRange:NSMakeRange(range.location,4) withBytes:&size];
    [exe replaceBytesInRange:NSMakeRange(range.location+4,size) withBytes:payload.bytes];
    return YES;
}
NSData *windows(NSString *code,NSDictionary *task) {
    if (!task) return nil;
    NSMutableData *exe=[NSMutableData dataWithContentsOfURL:resource(@"Scene.windows.bin")];
    uint32_t version=2;
    NSMutableData *info=[NSMutableData dataWithBytes:&version length:4];
    for (NSString *value in @[task[@"Title"],@"EEVEE"]) {
        NSData *data=[value dataUsingEncoding:NSUTF8StringEncoding];
        NSUInteger n=data.length;
        while (n>=128) {
            uint8_t byte=(n&127)|128;
            [info appendBytes:&byte length:1]; n>>=7;
        }
        uint8_t last=n;
        [info appendBytes:&last length:1]; [info appendData:data];
    }
    NSArray *values=task[@"Values"];
    uint8_t metadata[]={1,0,[task[@"Skin"] unsignedCharValue],0,0,0,[task[@"Dark"] unsignedCharValue],(uint8_t)values.count};
    [info appendBytes:metadata length:sizeof(metadata)];
    for (NSNumber *value in values) {
        double d=value.doubleValue;
        [info appendBytes:&d length:sizeof(d)];
    }
    return store(exe,@"EEVEE-METADATA-01",1024,info) &&
           store(exe,@"EEVEE-DRAWINGS-01",73728,[code dataUsingEncoding:NSUTF8StringEncoding]) ? exe:nil;
}
NSURL *scratch() {
    NSURL *path=[NSFileManager.defaultManager.temporaryDirectory URLByAppendingPathComponent:NSUUID.UUID.UUIDString isDirectory:YES];
    return [NSFileManager.defaultManager createDirectoryAtURL:path withIntermediateDirectories:NO
        attributes:@{NSFilePosixPermissions:@0700} error:nil]?path:nil;
}
void clear(NSURL *path) { if (path) [NSFileManager.defaultManager removeItemAtURL:path error:nil]; }
BOOL tool(NSString *path,NSArray *args) {
    NSTask *job=[NSTask new];
    job.executableURL=[NSURL fileURLWithPath:path]; job.arguments=args;
    job.standardInput=NSFileHandle.fileHandleWithNullDevice;
    if (![job launchAndReturnError:nil]) return NO;
    [job waitUntilExit];
    return job.terminationStatus==0;
}
NSURL *mac(NSURL *folder,NSDictionary *task) {
    if (!folder || !task) return nil;
    NSFileManager *fm=NSFileManager.defaultManager;
    NSURL *app=[folder URLByAppendingPathComponent:@"EEVEE Scene.app"];
    NSURL *contents=[app URLByAppendingPathComponent:@"Contents"];
    NSURL *resources=[contents URLByAppendingPathComponent:@"Resources"];
    NSURL *exe=[contents URLByAppendingPathComponent:@"MacOS/Scene"];
    NSDictionary *info=@{@"CFBundlePackageType":@"APPL",@"CFBundleVersion":@"1",@"CFBundleShortVersionString":@"1.0",
        @"CFBundleIdentifier":@"com.github.epuir.eevee.scene",@"LSMinimumSystemVersion":@"13.0",
        @"CFBundleName":task[@"Title"],@"CFBundleExecutable":@"Scene",@"CFBundleIconFile":@"EEVEE.icns",
        @"NSHighResolutionCapable":@YES};
    if (![fm createDirectoryAtURL:resources withIntermediateDirectories:YES attributes:nil error:nil] ||
        ![fm createDirectoryAtURL:exe.URLByDeletingLastPathComponent withIntermediateDirectories:YES attributes:nil error:nil] ||
        ![fm copyItemAtURL:resource(@"Scene.universal") toURL:exe error:nil] ||
        ![fm setAttributes:@{NSFilePosixPermissions:@0755} ofItemAtPath:exe.path error:nil] ||
        ![info writeToURL:[contents URLByAppendingPathComponent:@"Info.plist"] error:nil] ||
        ![task writeToURL:[resources URLByAppendingPathComponent:@"Task.plist"] error:nil]) return nil;
    for (int i=-2;i<9;++i) {
        NSString *file=i==-2?@"EEVEE.icns":i==-1?@"QuickJS-LICENSE.txt":[NSString stringWithFormat:@"Skin%d.png",i];
        if (![fm copyItemAtURL:resource(file) toURL:[resources URLByAppendingPathComponent:file] error:nil]) return nil;
    }
    return tool(@"/usr/bin/codesign",@[@"--force",@"--sign",@"-",@"--timestamp=none",app.path])?app:nil;
}
NSData *archive(NSURL *folder,NSDictionary *task) {
    NSURL *app=mac(folder,task);
    NSURL *zip=[folder URLByAppendingPathComponent:@"Scene.zip"];
    if (!app || !tool(@"/usr/bin/ditto",@[@"-c",@"-k",@"--norsrc",@"--keepParent",app.path,zip.path])) return nil;
    return [NSData dataWithContentsOfURL:zip];
}
}

NSTask *EESceneLaunch(NSString *code,NSString *title,NSString **error) {
    NSDictionary *task=scene::settings(code,title);
    NSURL *folder=scene::scratch();
    NSURL *app=scene::mac(folder,task);
    if (app) {
        NSTask *player=[NSTask new];
        player.executableURL=[app URLByAppendingPathComponent:@"Contents/MacOS/Scene"];
        player.environment=@{@"HOME":NSHomeDirectory(),@"PATH":@"/usr/bin:/bin",@"TMPDIR":NSTemporaryDirectory()};
        player.terminationHandler=^(NSTask *){scene::clear(folder);};
        if ([player launchAndReturnError:nil]) return player;
    }
    scene::clear(folder);
    if (error) *error=task?@"无法创建独立绘图窗口，请核对安装包、磁盘空间及系统权限。":EESceneError(code);
    return nil;
}
void EESceneExport(NSWindow *window,NSString *code,NSString *title) {
    NSDictionary *task=scene::settings(code,title);
    if (!task) { NSBeep(); return; }
    NSAlert *confirm=[NSAlert new];
    confirm.messageText=@"导出独立绘图应用";
    confirm.informativeText=@"在本机打包脚本、默认参数和调节面板，无需安装 EEVEE。脚本和标题可读，请先移除私人信息。Mac 包仅本机签名，未经 Apple 公证。";
    [confirm addButtonWithTitle:@"macOS 通用 ZIP"];
    [confirm addButtonWithTitle:@"Windows x64 EXE"];
    [confirm addButtonWithTitle:@"取消"].keyEquivalent=@"\e";
    NSModalResponse choice=[confirm runModal];
    if (choice!=NSAlertFirstButtonReturn && choice!=NSAlertSecondButtonReturn) return;
    BOOL win=choice==NSAlertSecondButtonReturn;
    NSSavePanel *save=NSSavePanel.savePanel;
    NSString *suffix=win?@"exe":@"zip";
    save.allowedContentTypes=@[[UTType typeWithFilenameExtension:suffix]];
    save.nameFieldStringValue=[@"EEVEE Scene" stringByAppendingPathExtension:suffix];
    [save beginSheetModalForWindow:window completionHandler:^(NSModalResponse answer) {
        if (answer!=NSModalResponseOK || ![save.URL.pathExtension.lowercaseString isEqual:suffix]) return;
        NSURL *destination=save.URL;
        dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED,0),^{
            NSURL *dir=win?nil:scene::scratch();
            NSData *package=win?scene::windows(code,task):scene::archive(dir,task);
            NSError *issue=nil;
            BOOL ok=[package writeToURL:destination options:NSDataWritingAtomic error:&issue];
            scene::clear(dir);
            dispatch_async(dispatch_get_main_queue(),^{
                if (ok) [NSWorkspace.sharedWorkspace activateFileViewerSelectingURLs:@[destination]];
                else {
                    NSAlert *alert=[NSAlert new];
                    alert.messageText=@"未能导出绘图应用";
                    alert.informativeText=issue.localizedDescription?:@"请检查播放器资源、磁盘空间和签名工具。";
                    [alert runModal];
                }
            });
        });
    }];
}
BOOL EETestScene(void) {
    NSString *legacy=@"<#EeveePanel:color|雪|#AABBCC;toggle|开关|1#>EeveeScene/1;duration|60;snow|@1|100|40|5|75|@2";
    NSString *demo=EESceneDemo();
    NSDictionary *v1=scene::settings(legacy,@"飘雪"),*v2=scene::settings(demo,@"星光");
    if (!v1 || !v2 || ![v1[@"Layers"][0][@"Enabled"] isEqual:@(-2)] || ![v2[@"Values"][1] isEqual:@0xFFCC66] ||
        ![v2[@"Version"] isEqual:@2] || ![v2[@"JavaScript"] hasPrefix:@"function draw"]) return NO;
    for (NSString *bad in @[[legacy stringByReplacingOccurrencesOfString:@"@2" withString:@"@1"],
        [legacy stringByReplacingOccurrencesOfString:@"100" withString:@"501"],
        [demo stringByReplacingOccurrencesOfString:@"速度" withString:@"星光"],
        [demo stringByReplacingOccurrencesOfString:@"|1|10|" withString:@"|11|10|"],
        [demo stringByAppendingString:@"("],[demo stringByAppendingString:@"eval('')"],
        @"<#EeveePanel:toggle|开关|1#>EeveeJS/1;duration|1;'function draw(){}'",@"echo hello"])
        if (!EESceneError(bad).length) return NO;
    NSData *exe=scene::windows(demo,v2);
    if (exe.length<100000 || memcmp(exe.bytes,"MZ",2)!=0 ||
        [exe rangeOfData:[demo dataUsingEncoding:NSUTF8StringEncoding] options:0 range:NSMakeRange(0,exe.length)].location==NSNotFound) return NO;
    NSURL *folder=scene::scratch();
    BOOL ok=scene::archive(folder,v2).length>100000 &&
        scene::tool(@"/usr/bin/codesign",@[@"--verify",@"--strict",@"--all-architectures",
        [folder URLByAppendingPathComponent:@"EEVEE Scene.app"].path]);
    scene::clear(folder);
    return ok;
}
