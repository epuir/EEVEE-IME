using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed partial class LearningCenter {
      static Border Steps(GuideLesson lesson){
        var lines=new StackPanel();
        int number=0;
        foreach(var step in lesson.Steps){
          var line=new DockPanel();
          var index=Badge((++number).ToString());
          index.VerticalAlignment=VerticalAlignment.Top;
          line.Children.Add(Space(index,right:10));
          line.Children.Add(Text(step,13.5));
          lines.Children.Add(Space(line,number==1?0:10));
        }
        return Card(lines);
      }
      void Lesson(string id){
        var item=GuideCatalog.Find(id);
        if(item==null){Library();return;}
        Start("lesson");lessonId=id;
        var header=new DockPanel();
        Right(header,Btn("全部课程",Library,false,"GuideBack"));
        header.Children.Add(Space(Buddy(48),right:10));
        var detail=new StackPanel();
        var title=Row();
        title.Children.Add(Text(item.Title,21,null,true));
        if(State.Done.Contains(id))title.Children.Add(Space(Badge("已完成",true),left:10));
        detail.Children.Add(title);detail.Children.Add(Text(item.Summary,13,SkinUI.Muted));
        header.Children.Add(detail);
        Add(Space(header,bottom:15));
        Add(Steps(item));
        var quiz=new StackPanel();
        var q=Row();q.Children.Add(Space(Badge("试一题"),right:9));
        q.Children.Add(Text(item.Quiz,14,null,true));quiz.Children.Add(q);
        var result=Text("选一个答案，看看掌握了没有。",13,SkinUI.Muted);
        var options=new UniformGrid{Columns=2,Margin=new Thickness(-4,11,-4,7)};
        Button Option(bool correct){
          var button=Btn(correct?item.Correct:item.Alternative,()=>{
            if(correct){
              State.Complete(id);
              result.Foreground=SkinUI.Success;
              result.Text="答对了！这节课已完成。";
            }else{
              result.Foreground=SkinUI.Accent;
              result.Text="再想一想。"+item.Tip;
            }
          },false,correct?"GuideCorrect":"GuideAlternative");
          button.Background=SkinUI.Card;
          button.SetResourceReference(Control.BorderBrushProperty,"HubRule");
          button.Click+=(s,e)=>{
            if(correct){
              button.Background=SkinUI.SuccessSurface;button.Foreground=SkinUI.Success;
              foreach(Button other in options.Children)if(other!=button)other.IsEnabled=false;
            }else button.Foreground=SkinUI.Danger;
          };
          return Space(button,0,4,0,4);
        }
        bool first=Guid.NewGuid().ToByteArray()[0]%2==0;
        options.Children.Add(Option(first));options.Children.Add(Option(!first));
        quiz.Children.Add(options);quiz.Children.Add(result);
        Add(Space(Card(quiz,15,"HubSide"),13));
        var actions=Row();
        bool trial=starter.Contains(id);
        if(trial)actions.Children.Add(Space(Btn("动手练习",()=>Practice(id,false),true,"TryLesson"),right:9));
        actions.Children.Add(Space(Btn(item.ActionLabel,()=>Navigate(item.Target),!trial,"LessonGo"),right:9));
        if(id=="memory")actions.Children.Add(Space(Btn("伊布记忆",()=>Navigate("MemoryPage")),right:9));
        if(id=="desktop")actions.Children.Add(Space(Btn("查看任务",()=>Navigate("TerminalPage")),right:9));
        if(id=="input")actions.Children.Add(Space(Btn("设置快捷键",()=>Navigate("ShortcutPage")),right:9));
        actions.Children.Add(Btn("问伊布",()=>Ask(item.Question),false,"LessonAsk"));
        Add(Space(actions,15));
      }
      void News(){
        Start("news");State.Review(Version);Badge();Toolbar();
        var hero=new DockPanel();Right(hero,Space(Buddy(94),right:9));
        var head=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        head.Children.Add(Badge("Windows  "+Version,true));
        head.Children.Add(Space(Text("新功能，跟着伊布试一次",21,null,true),4));
        head.Children.Add(Text("刚接触这套输入法？从三个离线练习开始。",13,SkinUI.Muted));
        hero.Children.Add(head);Add(Card(hero,17,"HubSky"));
        void Feature(string version,string title,string description,string label,Action open){
          var row=new DockPanel();Right(row,Space(Btn(label,open),left:15));
          var about=new StackPanel();
          var caption=Row();
          caption.Children.Add(Space(Badge(version),right:8));caption.Children.Add(Text(title,15,null,true));
          about.Children.Add(caption);about.Children.Add(Space(Text(description,13,SkinUI.Muted),5));
          row.Children.Add(about);Add(Space(Card(row,14),12));
        }
        Feature("2.99.39","一次添加，所有模型都能查表","在工作空间添加表格文件夹。到资源管理器试试「春节活动相关的表」。查看候选的工作表和单元格位置，点击填入文件名。保存表格后本机索引自动更新。","工作空间",()=>Navigate("TasksPage"));
        Feature("2.99.38","在资源管理器里查项目","已授权的工作空间默认可从所有未排除的软件查询。结果会标出本轮是否查过项目。可在「使用权限」改回仅允许勾选的软件。","工作空间",()=>Navigate("TasksPage"));
        Feature("2.99.37","先调参数，再运行或导出","在「最近」选中可调脚本。右上角可以收藏和导出，底部可查看原命令、讨论修改或运行。本次调整不会改写原收藏。","查看任务",()=>Navigate("TerminalPage"));
        Feature("2.99.36","上屏后接着选词","试试打出「明天」，再依次点击「早上」「几点」。直接打字会继续输入，Esc 收起联想。右键候选序号可忘记本软件里的选词习惯。","输入设置",()=>Navigate("InputPage"));
        Feature("2.99.35","聊天遇到敏感内容也能继续","讨论密码和密钥时，识别出的具体值会显示为「[已脱敏]」。历史写入失败时可在本窗口继续追问，关闭前请保留所需的非敏感内容。","打开对话",()=>Navigate("ChatPage"));
        Feature("2.99.34","自动选择指令模式","直接描述需求。桌面特效和跨平台绘图用自由编程，Windows 系统操作用 PowerShell。点「•••」可手动切换。已有方案时换模式，会在新标签备好草稿。","打开指令",()=>Navigate("Desktop"));
        Feature("2.99.33","继续使用旧版脚本","旧收藏可直接运行，粘贴完整旧版脚本会自动识别，仍可调参和导出。","打开指令",()=>Navigate("Desktop"));
        Feature("2.99.32","用代码画出自己的桌面特效","试试「用星光画一颗跟随鼠标旋转的立体星球，颜色和转速可调」。核对后运行，或点「… → 导出」保存 Windows 和 Mac 版。","试写程序",()=>Navigate("Desktop"));
        Feature("2.99.31","一份场景，两种系统","在「AI 指令」输入「飘雪背景，中央倒计时 10 秒」。选择方案，点「… → 导出」，即可离线生成带调节面板的 Windows EXE 或 Mac 应用。","试写场景",()=>Navigate("Desktop"));
        Feature("2.99.30","把旧脚本发给 Mac 用户","在「导出」里选 macOS。六屏护眼模式可本地打包为应用，其他 Windows 脚本可点「AI 转成 Mac 版」。先核对代码，再导出 ZIP。","导出任务",()=>Navigate("TerminalPage"));
        Feature("2.99.29","给独立工具换主题","新版 EXE 内置 9 款伊布主题。点右上角「主题」换伊布，点太阳或月亮切换日夜。GitHub 按钮打开项目主页。","导出任务",()=>Navigate("TerminalPage"));
        Feature("2.99.28","导出独立工具","在「当前」「最近」或「收藏」里选择脚本，点「导出」。可存为 PS1、独立 EXE 或带调节面板的 EXE。分享前请核对脚本中的路径和私人信息。","查看任务",()=>Navigate("TerminalPage"));
        Feature("2.99.27","精简侧栏与专注模式","指令中心右上角点「专注」隐藏侧栏，点「显示侧栏」恢复。模型和外观在左下角的「设置」里。","打开指令",()=>Navigate("Desktop"));
        Feature("2.99.26","桌面和终端共用脚本检查","试试「让桌面飘雪，速度和密度可调」。生成后会逐项检查，自动尝试修复语法。特效方案不足时会再补一次。","试写指令",()=>Navigate("Desktop"));
        Feature("2.99.25","多标签桌面指令","点「＋ 新指令」继续提交。最多 "+DesktopGenerationQueue.Limit+" 条同时生成，超出后依次排队，每条都能单独取消。","打开指令",()=>Navigate("Desktop"));
        Feature("2.99.24","学习中心","离线练习、按功能查找操作步骤、记录学习进度。首次提示可以随时关闭或重置。","开始练习",()=>Practice("input",true));
        Feature("2.99.23","桌面 AI 指令进了任务中心","按 "+app.GlobalHint("DesktopCommand")+" 写指令，按 "+app.GlobalHint("Terminal")+" 管理任务。运行中也能写新指令。","了解用法",()=>Lesson("desktop"));
        Feature("2.99.22","一个地方管理模型","选择主模型，分别授权识图、复核和团队开发。服务没有提供能力信息时可手动填写。","模型管理",()=>Lesson("models"));
      }
    }
  }
}
