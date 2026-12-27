using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EeveeIme {
  // The evidence pane lives for the lifetime of the window. Replacing a
  // summary never discards a selection, a scroll position or a zoomed image.
  internal sealed class TaskBriefView:DockPanel {
    readonly TaskWebContent original;
    readonly ScrollViewer overview=new ScrollViewer{HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
      VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly Button briefTab,sourceTab,copy,run;
    readonly CheckBox automatic;
    readonly TextBlock status=Label("",13,SkinUI.Muted);
    readonly bool canGenerate;
    string plain;

    internal TaskBriefView(TaskWebContent original,Action generate,Func<bool,bool> setAuto){
      this.original=original;
      var bar=new DockPanel{Margin=new Thickness(-3,0,-3,10)};
      SetDock(bar,Dock.Top);Children.Add(bar);
      var actions=new StackPanel{Orientation=Orientation.Horizontal};
      SetDock(actions,Dock.Right);bar.Children.Add(actions);
      automatic=new CheckBox{Name="TaskBriefAuto",Content="自动总结",FontSize=13,Foreground=SkinUI.Ink,
        VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0),IsEnabled=setAuto!=null,
        ToolTip="仅对本项目的这个子任务生效。保存快照后，将正文和已勾选图片发给 Codex 总结。"};
      automatic.Click+=(s,e)=>automatic.IsChecked=setAuto(automatic.IsChecked==true);
      actions.Children.Add(automatic);
      copy=StitchWindow.Chip("TaskBriefCopy","复制摘要","复制任务摘要，不含原文或附件",Copy);
      actions.Children.Add(copy);
      canGenerate=generate!=null;
      run=StitchWindow.Chip("TaskBriefGenerate","生成摘要","用 Codex 总结已保存的正文和图片",()=>generate?.Invoke());
      run.Background=SkinUI.Selected;actions.Children.Add(run);
      var tabs=new StackPanel{Orientation=Orientation.Horizontal};bar.Children.Add(tabs);
      briefTab=StitchWindow.Chip("TaskBriefTab","任务概览","查看这份快照的 AI 总结",()=>ShowSource(false));
      sourceTab=StitchWindow.Chip("TaskBriefSource","原文与图片","核对原始快照和附件",()=>ShowSource(true));
      tabs.Children.Add(briefTab);tabs.Children.Add(sourceTab);
      var notice=new Border{Background=SkinUI.Wash,BorderBrush=SkinUI.Border,BorderThickness=new Thickness(1),
        CornerRadius=new CornerRadius(8),Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,0,0,10),Child=status};
      SetDock(notice,Dock.Top);Children.Add(notice);
      var body=new Grid();body.Children.Add(overview);body.Children.Add(original);Children.Add(body);
      ShowSource(false);
    }

    void ShowSource(bool enabled){
      original.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
      overview.Visibility=enabled?Visibility.Collapsed:Visibility.Visible;
      void Mark(Button b,bool selected){
        b.Background=selected?SkinUI.Soft:Brushes.Transparent;
        b.Foreground=selected?SkinUI.Accent:SkinUI.Muted;
        b.FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal;
      }
      Mark(briefTab,!enabled);Mark(sourceTab,enabled);
    }

    void Copy(){
      if(string.IsNullOrEmpty(plain))return;
      try{Clipboard.SetText(plain);copy.Content="已复制";}
      catch{copy.Content="请重试";}
    }

    internal void Update(TaskBrief brief,bool working,string error,bool auto){
      automatic.IsChecked=auto;
      run.IsEnabled=canGenerate&&!working;
      run.Content=working?"总结中…":brief==null?"生成摘要":"重新总结";
      copy.Content="复制摘要";copy.IsEnabled=brief!=null;
      status.Text=working?"Codex 正在总结这份快照，可先查看原文与图片。":error??"";
      ((Border)status.Parent).Visibility=string.IsNullOrWhiteSpace(status.Text)?Visibility.Collapsed:Visibility.Visible;
      plain=null;
      if(brief==null){
        var message=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        message.Children.Add(Label(working?"正在整理任务信息":"这份快照还没有摘要",18,SkinUI.Ink,true));
        message.Children.Add(Label(working?"完成后将在这里显示。":"点「生成摘要」整理需求、进展、相关人员和下一步建议。",14,SkinUI.Muted));
        overview.Content=message;
      }else overview.Content=Build(brief);
      overview.ScrollToHome();
    }

    static TextBlock Label(string text,int size,Brush color,bool strong=false)=>new TextBlock{
      Text=text,FontSize=size,Foreground=color,TextWrapping=TextWrapping.Wrap,LineHeight=size+8,
      FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal};
    // Read-only fields let people copy a single note or name as well as the full summary.
    static TextBox Selectable(string text,int size,bool strong=false){
      var field=new TextBox{Text=text,IsReadOnly=true,IsUndoEnabled=false,IsInactiveSelectionHighlightEnabled=true,
        FontSize=size,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
        BorderThickness=new Thickness(0),Padding=new Thickness(0),Foreground=SkinUI.Ink,
        TextWrapping=TextWrapping.Wrap,Background=Brushes.Transparent,SelectionBrush=SkinUI.Highlight};
      TextBlock.SetLineHeight(field,size+9);
      return field;
    }
    static Border PanelBox(FrameworkElement content,Brush fill)=>new Border{Child=content,Background=fill,
      BorderBrush=SkinUI.Border,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(17,14,17,14)};

    FrameworkElement Build(TaskBrief b){
      var sections=new List<string>();
      var sheet=new StackPanel{Margin=new Thickness(1,2,9,8)};
      StackPanel Part(string title,string body,bool lead=false){
        string value=string.IsNullOrWhiteSpace(body)?"快照中未说明。":body.Trim();
        var section=new StackPanel();
        var heading=Label(title,lead?13:16,SkinUI.Accent,true);
        heading.Margin=new Thickness(0,0,0,5);section.Children.Add(heading);
        section.Children.Add(Selectable(value,lead?17:14,lead));
        sections.Add(title+Environment.NewLine+value);
        return section;
      }
      sheet.Children.Add(PanelBox(Part("任务需求",b.Goal,true),SkinUI.Wash));
      var columns=new Grid{Margin=new Thickness(0,14,0,0)};
      columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
      columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
      columns.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
      columns.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
      sheet.Children.Add(columns);
      var detail=new StackPanel();
      var main=PanelBox(detail,SkinUI.Paper);
      columns.Children.Add(main);
      void Add(string title,string value){
        if(detail.Children.Count!=0)detail.Children.Add(new Border{Height=1,Background=SkinUI.Soft,Margin=new Thickness(0,14,0,14)});
        detail.Children.Add(Part(title,value));
      }
      Add("目前进展",b.Progress);Add("待确认",b.Risks);Add("建议行动",b.Next);
      var list=b.People??Array.Empty<TaskBriefPerson>();
      var people=new StackPanel();
      var side=PanelBox(people,SkinUI.Paper);
      columns.Children.Add(side);
      people.Children.Add(Label("相关人员"+(list.Length>0?"  ·  "+list.Length:""),16,SkinUI.Accent,true));
      var roster=new List<string>();
      foreach(var person in list){
        if(string.IsNullOrWhiteSpace(person?.Name))continue;
        string name=person.Name.Trim(),note=string.IsNullOrWhiteSpace(person.Note)?"分工待确认。":person.Note.Trim();
        roster.Add(name+"　"+note);
        var row=new DockPanel{Margin=new Thickness(0,13,0,0)};
        var avatar=Label(StringInfo.GetNextTextElement(name),14,SkinUI.Accent,true);
        avatar.HorizontalAlignment=HorizontalAlignment.Center;avatar.VerticalAlignment=VerticalAlignment.Center;
        row.Children.Add(new Border{Child=avatar,Width=30,Height=30,CornerRadius=new CornerRadius(15),
          Background=SkinUI.Soft,Margin=new Thickness(0,1,9,0),VerticalAlignment=VerticalAlignment.Top});
        var notes=new StackPanel();row.Children.Add(notes);
        notes.Children.Add(Selectable(name,14,true));notes.Children.Add(Selectable(note,13));people.Children.Add(row);
      }
      if(roster.Count==0){
        const string empty="快照中没有可核对的人员信息。";
        people.Children.Add(Label(empty,13,SkinUI.Muted));roster.Add(empty);
      }
      sections.Add("相关人员"+Environment.NewLine+string.Join(Environment.NewLine,roster));
      void Reflow(bool narrow){
        Grid.SetColumnSpan(main,narrow?2:1);
        Grid.SetColumn(side,narrow?0:1);Grid.SetRow(side,narrow?1:0);Grid.SetColumnSpan(side,narrow?2:1);
        side.Margin=narrow?new Thickness(0,12,0,0):new Thickness(14,0,0,0);
      }
      Reflow(overview.ActualWidth<740);
      columns.SizeChanged+=(s,e)=>{if(e.WidthChanged)Reflow(e.NewSize.Width<730);};
      string source=(b.Created>0?new DateTime(b.Created,DateTimeKind.Utc).ToLocalTime().ToString("MM-dd HH:mm")+"   ·   ":"")+
        (b.ImageCount>0?"参考 "+b.ImageCount+" 张图片   ·   ":"")+"AI 总结仅反映快照内容，人员分工和建议请对照原文核实。";
      var caption=Label(source,12,SkinUI.Muted);
      caption.Margin=new Thickness(2,12,0,0);sheet.Children.Add(caption);
      plain=string.Join(Environment.NewLine+Environment.NewLine,sections);
      return sheet;
    }
  }
}
