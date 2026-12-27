#if CHECK
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EeveeIme {
  internal static partial class Checks {
    internal static void CheckTaskBriefView(){
      var captured=DateTime.UtcNow.AddMinutes(-2).Ticks;
      var brief=new TaskBrief{Created=DateTime.UtcNow.Ticks,ImageCount=1,
        Goal="点击夏日庆典的「前往集市」，直接打开本期活动商店并保留奖励进度。",
        Progress="已补齐商店入口配置。客户端仍需接入按钮跳转，暂未看到测试结果。\n最新回复建议在下个版本一起验收。",
        Risks="下个版本的发布时间和验收人尚未确定。",
        Next="先确认按钮关联的商店编号，再验证未解锁、已解锁和活动结束三种状态。返回活动页时，检查奖励进度是否保持。",
        People=new[]{
          new TaskBriefPerson{Name="林夏",Note="创建任务，上传了活动页截图。"},
          new TaskBriefPerson{Name="周禾",Note="回复已补充商店入口配置。"},
          new TaskBriefPerson{Name="顾晨",Note="在评论里建议推迟到下个版本验收。"},
          new TaskBriefPerson{Name="江宁",Note="任务单参与者，未注明分工。"}}};
      int requested=0;
      bool auto=false;
      var snapshot=new TaskWebPreview("夏日庆典 · 商店入口跳转","模拟的工作单原文",new[]{WebPicture(2)},
        brief,captured,false,()=>requested++,value=>auto=value);
      T Part<T>(DependencyObject node,string name) where T:FrameworkElement{
        if(node is T part&&part.Name==name)return part;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){
          var found=Part<T>(VisualTreeHelper.GetChild(node,i),name);
          if(found!=null)return found;
        }
        return null;
      }
      try{
        snapshot.Show();snapshot.UpdateLayout();
        var copy=ButtonIn(snapshot,"TaskBriefCopy");
        var run=ButtonIn(snapshot,"TaskBriefGenerate");
        var toggle=Part<CheckBox>(snapshot,"TaskBriefAuto");
        Assert(copy.IsEnabled&&run.IsVisible&&ButtonIn(snapshot,"TaskWebImage1")?.IsVisible!=true&&
          requested==0&&toggle.IsChecked==false,"Task brief: cached summary opens first without generating or granting access");
        ChatSnap(snapshot,"-task-brief");
        Press(snapshot,"TaskBriefSource");snapshot.UpdateLayout();
        Press(snapshot,"TaskWebImage1");snapshot.UpdateLayout();
        Press(snapshot,"TaskBriefGenerate");snapshot.UpdateBrief(brief,true,null,true);snapshot.UpdateLayout();
        Assert(requested==1&&!run.IsEnabled&&toggle.IsChecked==true&&ButtonIn(snapshot,"TaskWebZoom").IsVisible,
          "Task brief: updating keeps the full image open and suppresses duplicate requests");
        snapshot.UpdateBrief(brief,false,"网络暂时不可用，保留上次摘要。",true);
        snapshot.UpdateLayout();
        Assert(run.IsEnabled&&copy.IsEnabled&&ButtonIn(snapshot,"TaskWebZoom").IsVisible,
          "Task brief: failed retry keeps the previous summary and source");
        Press(snapshot,"TaskWebCloseImage");Press(snapshot,"TaskBriefTab");
        snapshot.Width=620;snapshot.Height=510;snapshot.UpdateBrief(brief,false,null,false);snapshot.UpdateLayout();
        toggle.IsChecked=true;toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Assert(auto&&toggle.IsChecked==true&&run.ActualWidth>50&&ButtonIn(snapshot,"TaskBriefSource").ActualWidth>55,
          "Task brief: narrow window retains source and opt-in controls");
        ChatSnap(snapshot,"-task-brief-compact");
        snapshot.UpdateBrief(null,false,null,false);
        Assert(!copy.IsEnabled&&run.IsEnabled&&requested==1,"Task brief: no automatic generation for unreviewed legacy snapshots");
      }finally{snapshot.Close();}
    }
  }
}
#endif
