using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme {
  internal partial class PanelApp {
    // Keep the tab strip pinned above the editor. Only the selected editor
    // is mounted; generation and task ownership stay on each command card.
    sealed class DesktopCommandTabs:DockPanel {
      const int VisibleTabs=3;
      readonly PanelApp owner;
      readonly ContentControl editor=new ContentControl{
        HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
      readonly UniformGrid strip=new UniformGrid{Rows=1,Columns=VisibleTabs};
      readonly DockPanel bar=new DockPanel{Margin=new Thickness(0,0,0,7)};
      readonly Button before,after;
      internal readonly Button NewTab;
      int first;
      sealed class Tab:Border {
        internal readonly Button Open,Close;
        readonly TextBlock title,state;
        internal DesktopCommandView Card;
        internal Tab(PanelApp owner){
          Margin=new Thickness(0,0,5,0);
          CornerRadius=new CornerRadius(9);
          BorderThickness=new Thickness(1);
          var row=new DockPanel();Child=row;
          Close=Button("×","关闭指令标签",()=>Card?.RequestClose());
          Close.FontSize=16;Close.Width=24;Close.Height=26;
          Close.Margin=new Thickness(0,0,3,0);
          SetDock(Close,Dock.Right);row.Children.Add(Close);
          Open=Button("","切换指令",()=>{if(Card!=null)owner.SelectDesktopCommand(Card);});
          Open.Padding=new Thickness(10,4,0,4);
          Open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
          var text=new StackPanel();
          title=new TextBlock{FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap};
          state=new TextBlock{FontSize=11,Margin=new Thickness(0,1,0,0),TextTrimming=TextTrimming.CharacterEllipsis};
          text.Children.Add(title);text.Children.Add(state);
          Open.Content=text;row.Children.Add(Open);
        }
        internal void Update(DesktopCommandView card,int index,bool selected){
          Card=card;
          Visibility=card==null?Visibility.Collapsed:Visibility.Visible;
          if(card==null){Open.ToolTip=null;title.Text=state.Text="";return;}
          var (caption,status,ink)=card.TabInfo();
          title.Text=caption;
          title.FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal;
          title.Foreground=selected?SkinUI.Accent:SkinUI.Ink;
          state.Text=status;state.Foreground=ink;
          Background=selected?SkinUI.Card:SkinUI.Soft;
          BorderBrush=selected?SkinUI.Accent:Brushes.Transparent;
          string label="指令 "+(index+1)+" · "+caption+" · "+status;
          Open.ToolTip=label;
          AutomationProperties.SetName(Open,label);
          AutomationProperties.SetItemStatus(Open,selected?"当前标签":"");
          AutomationProperties.SetName(Close,"关闭指令 "+(index+1));
        }
      }
      static Button Button(string content,string tip,Action action){
        var b=new Button{Content=content,ToolTip=tip,Padding=new Thickness(0),
          Background=Brushes.Transparent,Foreground=SkinUI.Muted,Cursor=Cursors.Hand,FontSize=13};
        AutomationProperties.SetName(b,tip);
        b.Click+=(s,e)=>action();
        return b;
      }
      internal DesktopCommandTabs(PanelApp owner){
        this.owner=owner;
        SetDock(bar,Dock.Top);Children.Add(bar);
        NewTab=Button("＋ 新指令","新建独立指令标签",owner.NewDesktopCommand);
        NewTab.Foreground=SkinUI.Accent;NewTab.Background=SkinUI.Soft;
        NewTab.FontWeight=FontWeights.SemiBold;NewTab.Width=92;
        NewTab.Height=36;NewTab.Margin=new Thickness(4,0,0,0);
        SetDock(NewTab,Dock.Right);bar.Children.Add(NewTab);
        before=Button("‹","前面的指令",()=>Move(first-1));
        after=Button("›","后面的指令",()=>Move(first+VisibleTabs));
        foreach(var b in new[]{before,after}){
          b.Width=24;b.FontSize=20;
          SetDock(b,b==after?Dock.Right:Dock.Left);
          bar.Children.Add(b);
        }
        for(int i=0;i<VisibleTabs;i++)strip.Children.Add(new Tab(owner));
        bar.Children.Add(strip);Children.Add(editor);
        PreviewKeyDown+=(s,e)=>{
          if(e.Key!=Key.Tab||Keyboard.Modifiers!=ModifierKeys.Control&&Keyboard.Modifiers!=(ModifierKeys.Control|ModifierKeys.Shift))return;
          e.Handled=true;
          int count=owner.desktopCards.Count;
          if(count>1&&!e.IsRepeat)Move((owner.desktopCards.IndexOf(owner.desktopCommand)+
            (Keyboard.Modifiers==ModifierKeys.Control?1:count-1))%count);
        };
      }
      void Move(int index){
        if(index>=0&&index<owner.desktopCards.Count)owner.SelectDesktopCommand(owner.desktopCards[index]);
      }
      internal void Select(DesktopCommandView card){
        editor.Content=card;
        Refresh();
      }
      internal void Refresh(){
        var all=owner.desktopCards;
        int index=all.IndexOf(owner.desktopCommand);
        if(index<0)return;
        first=Math.Max(0,Math.Min(Math.Min(first,all.Count-VisibleTabs),index));
        if(index>=first+VisibleTabs)first=index-VisibleTabs+1;
        bar.Height=all.Count==1?36:48;
        strip.Visibility=all.Count==1?Visibility.Collapsed:Visibility.Visible;
        before.Visibility=after.Visibility=all.Count>VisibleTabs?Visibility.Visible:Visibility.Collapsed;
        before.IsEnabled=first>0;after.IsEnabled=first+VisibleTabs<all.Count;
        for(int i=0;i<VisibleTabs;i++){
          int at=first+i;
          ((Tab)strip.Children[i]).Update(at<all.Count?all[at]:null,at,at==index);
        }
        int queued=all.Count(c=>c.Waiting);
        int active=all.Count(c=>c.Generating)-queued;
        var status=active+queued==0?null:"生成中 "+active+" / "+DesktopGenerationQueue.Limit+
          (queued>0?"  ·  排队 "+queued:"");
        NewTab.ToolTip=status??"新建独立指令标签";
        owner.deskView.SetCommandCount(status);
      }
      internal void Detach(){
        editor.Content=null;
        if(Parent is ContentControl holder)holder.Content=null;
        owner.deskView?.SetCommandCount(null);
      }
#if CHECK
      internal Button TabButton(DesktopCommandView card,bool close=false){
        var tab=strip.Children.Cast<Tab>().FirstOrDefault(t=>t.Card==card);
        return close?tab?.Close:tab?.Open;
      }
      internal Button Previous=>before;
      internal Button Next=>after;
#endif
    }
  }
}
