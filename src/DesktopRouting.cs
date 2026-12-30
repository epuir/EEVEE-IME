using System;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // Resolve the requested task locally, before reserving a slot or choosing
  // the provider protocol. Never inspect a reply, clipboard or running task.
  internal static class DesktopRouting {
    internal enum Route { Free, PowerShell, Unsupported }
    static Regex Rule(string pattern)=>new Regex(pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,
      TimeSpan.FromMilliseconds(100));

    // Treat a requested target as a constraint, not as a hint to silently
    // replace a portable tool with a Windows-only approximation.
    static readonly Regex portable=Rule(
      @"跨(?:平台|系统|端)|多平台|双平台|双系统通用|两(?:个)?(?:系统|平台|端)(?:通用|都|兼容|运行)|苹果电脑|苹果系统|苹果笔记本|"+
      @"(?<![a-z0-9])(?:mac(?:\s?os|book|mini|版)?(?!\s*(?:地址|address))|os\s?x|darwin)(?![a-z0-9])|"+
      @"cross[ -]?platform|(?:导出|打包|输出).{0,16}\.app(?![a-z])");
    static readonly Regex explicitShell=Rule(
      @"(?<![a-z0-9])(?:powershell|pwsh|cmd(?:\.exe)?|\.?ps1|win32|winforms|wpf)(?![a-z0-9])|命令提示符|"+
      @"(?:在|只在|输出到)(?:控制台|终端)(?:中|内|里)?(?:显示|输出|打印)|(?:写|生成|执行|运行).{0,6}(?:终端|系统|批处理)命令");
    // Actual machine state and side effects take priority over decorative
    // words such as "snow" in a filename or "countdown" before shutdown.
    static readonly Regex operation=Rule(
      @"(?:文件(?:夹)?|目录|磁盘|硬盘|盘符|回收站|缓存|注册表|进程|环境变量|系统服务|系统设置|系统信息|系统日志|驱动程序|"+
      @"启动项|开机自启|计划任务|剪贴板|网络连接|网络配置|网络速度|网速|网卡|网关|端口|防火墙|蓝牙|打印机|设备管理|电源选项|"+
      @"(?:[a-z]|系统|本地)盘|[a-z]:[\\/]|\\\\[a-z0-9]|磁盘空间|剩余空间|内存占用|可用内存|资源占用|电池电量|"+
      @"(?:cpu|gpu|内存|显卡|处理器)(?:使用|占用|温度|负载|监控|利用|频率|状态|信息)|mac地址|ip地址|"+
      @"重命名|批量改名|解压|压缩包|备份|清理垃圾|关机|重启电脑|重启系统|注销电脑|锁屏|定时休眠|模拟(?:按键|键盘|鼠标)|"+
      @"开机(?:时间|多久|时长)|音量|静音|系统监控|系统资源|系统负载|电源管理|系统亮度|显示器亮度|硬件信息|硬件配置|"+
      @"(?:电脑|系统|主机|屏幕).{0,8}(?:休眠|睡眠|锁定|声音|亮度调|调低亮度|调高亮度|分辨率|刷新率|运行了多久)|"+
      @"(?:批量|转换|压缩|调整大小|缩放|改名|裁剪|整理).{0,8}(?:图片|照片|视频|音乐|音频|格式)|"+
      @"(?:图片|照片|视频|音频).{0,6}(?:压缩|转换|转成|转为|批处理|改名|批量|格式转换)|"+
      @"自动(?:点击|打开|运行|启动|输入|整理|清理|复制|粘贴|执行)|连点器|自动化|截屏|截图|录屏|录音|"+
      @"(?:安装|卸载|启动|打开|关闭|退出|结束|运行|重启|切换|查找|列出|管理|最小化|最大化|置顶|隐藏|移动|排列).{0,10}"+
      @"(?:应用|程序|软件|浏览器|网页|网站|记事本|计算器|资源管理器|窗口|任务管理器|服务|微信|飞书|钉钉|游戏|chrome|edge|excel|word)|"+
      @"(?:查看|显示|获取|监测|检查|列出|查询|监控|读取|统计).{0,10}(?:配置|硬件|系统版本|内存|cpu|gpu|电量|分辨率|网速|ip\b|系统时间|运行时长)|"+
      @"(?:调整|改变|设置|切换|调高|调低|控制|更换|修改).{0,7}(?:壁纸|分辨率|音量|默认应用|系统亮度|显示器亮度|刷新率)|"+
      @"(?:整理|清理|归类|分类|扫描|遍历|新建|复制|移动|删除|查找|压缩|重命名|导入|读取|写入|保存到|下载到).{0,10}"+
      @"(?:桌面|下载|文档|照片|图片|视频|音频|音乐|表格|数据|日志|快捷方式|路径|后缀)|"+
      @"(?:下载|上传|访问|请求|调用|打开).{0,12}(?:https?://|接口|网站|api|网址|壁纸|软件|文档|图片|视频)|"+
      @"(?:列出|扫描|打开|管理|查找|批量|打印|转换|修改|读取|写入).{0,14}(?:pdf|excel|word|csv|xlsx?|txt|json|png|jpe?g)|"+
      @"(?:^|\s)(?:get-|set-|new-|remove-|start-|stop-|write-output|ipconfig|tasklist|ping\s|netstat)|"+
      @"(?<![a-z])(?:files?|folders?|directories|directory|clipboard|processes|registry|disk space|shutdown|reboot|"+
      @"rename|backup|open (?:an? |the )?(?:app|browser|notepad|calculator)|cpu usage|memory usage|mac address)(?![a-z]))");
    static readonly Regex systemVerb=Rule(
      @"(?:打开|启动|运行|关闭|重启|清理|整理|删除|复制|移动|新建|创建|安装|卸载|查找|搜索|检查|扫描|查看|统计|列出|获取|"+
      @"下载|上传|备份|同步|转换|定时|自动|执行|管理|修改|设置|切换|控制|播放|快捷键|系统|脚本命令|服务状态|进程|"+
      @"\b(?:launch|open|close|delete|list|copy|move|clean|execute|install|uninstall|system|restart|schedule)\b)");
    static readonly Regex visual=Rule(
      @"桌面(?:上|动画|挂件|宠物|小工具)|屏幕(?:上|中央|中间|显示|出现)|悬浮|透明(?:背景|窗)|护眼|柔光|夜间遮罩|蒙层|"+
      @"特效|动效|动画|粒子|倒计时|飘雪|下雨|烟花|萤火虫|星轨|星球|星空|时钟|桌宠|跟随鼠标|鼠标跟随|鼠标轨迹|绘制|画一|"+
      @"\b(?:overlay|countdown|particles?|animation|animate|fireworks?|snow|rain|clock|visual effects?)\b");
    static readonly Regex omitted=Rule(
      @"(?:倒计时结束|结束后|秒后|分钟后|到时|到点)(?:后)?(?:自动)?关闭(?:本|自己的|该|这个)?窗口|"+
      @"(?:导出|打包|生成)(?:为|成|一个)?\s*(?:exe|app|可执行)\s*文件|"+
      @"(?:不需要|不要求|不要|不用|无需|不必|别用|禁止|不使用|不操作|不读写)(?:\s|再|支持|考虑|兼容|使用|调用|读写|访问|操作|管理|任何|本地)*"+
      @"(?:跨平台|跨系统|macos|mac|苹果电脑|powershell|文件夹?|系统命令|系统接口|系统设置|剪贴板|网络|截图|关机)");

    internal static Route Resolve(string request){
      try{
        string text=omitted.Replace(request??""," ");
        string compact=Regex.Replace(text,@"\s+","");
        bool system=operation.IsMatch(text)||operation.IsMatch(compact);
        if(portable.IsMatch(text)||portable.IsMatch(compact))
          return system?Route.Unsupported:Route.Free;
        if(explicitShell.IsMatch(text)||system)return Route.PowerShell;
        if(visual.IsMatch(text)||TerminalVisual.From(text)!=null)return Route.Free;
        // Keep the portable renderer for new or unrecognized creative tasks.
        return systemVerb.IsMatch(text)?Route.PowerShell:Route.Free;
      }catch(RegexMatchTimeoutException){
        throw new InvalidOperationException("未能判断任务类型。请在「更多」中手动选择模式。");
      }
    }
  }
}
