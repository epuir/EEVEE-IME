using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme{
  internal partial class PanelApp{
    Dictionary<string,int> shortcutDraft;
    readonly Dictionary<string,Button> recordButtons=new Dictionary<string,Button>();
    readonly Dictionary<string,Button> resetButtons=new Dictionary<string,Button>();
    ShortcutSpec recording;
    bool preparingShortcuts;

    void InitShortcutPage(){
      On("ShortcutSettings",OpenShortcutPage);
      On("ShortcutBack",CloseShortcutPage);
      On("ShortcutSave",SaveShortcuts);
      On("ShortcutReset",()=>{
        StopRecording();
        shortcutDraft=Shortcuts.Defaults();
        UpdateBindings("已恢复默认，保存后生效");
      });
      var group=Get<ComboBox>("ShortcutGroup");
      group.Items.Add("全部场景");
      foreach(var title in Shortcuts.All.Select(a=>a.Group).Distinct())group.Items.Add(title);
      group.SelectedIndex=0;
      group.SelectionChanged+=(s,e)=>RenderBindings();
      Get<TextBox>("ShortcutSearch").TextChanged+=(s,e)=>RenderBindings();
      Window.PreviewMouseDown+=(s,e)=>{
        if(recording!=null&&!recordButtons[recording.Id].IsMouseOver)StopRecording();
      };
      Window.Deactivated+=(s,e)=>StopRecording();
      Window.IsVisibleChanged+=(s,e)=>{if(!Window.IsVisible)StopRecording();};
    }

    void OpenShortcutPage(){
      shortcutDraft=new Dictionary<string,int>(Shortcuts.Current);
      preparingShortcuts=true;
      Get<ComboBox>("ShortcutGroup").SelectedIndex=0;
      Get<TextBox>("ShortcutSearch").Clear();
      preparingShortcuts=false;
      Page("ShortcutPage");
      RenderBindings();
    }
    void CloseShortcutPage(){
      StopRecording();
      GoHub(keysOrigin);
      if(currentPage=="InputPage")B("ShortcutSettings").Focus();
    }

    void RenderBindings(){
      if(preparingShortcuts||currentPage!="ShortcutPage")return;
      StopRecording();
      var filter=Get<ComboBox>("ShortcutGroup");
      string query=Get<TextBox>("ShortcutSearch").Text.Trim();
      Show("ShortcutPlaceholder",query.Length==0);
      var rows=Get<StackPanel>("ShortcutRows").Children;
      rows.Clear();recordButtons.Clear();resetButtons.Clear();
      string last=null;
      foreach(var a in Shortcuts.All){
        if(filter.SelectedIndex>0&&a.Group!=(string)filter.SelectedItem)continue;
        string description=a.Group+" "+a.Title+" "+Shortcuts.Display(shortcutDraft[a.Id])+" "+Shortcuts.Display(a.Default);
        description+=" "+Shortcuts.Display(shortcutDraft[a.Id]).Replace("空格","Space").Replace("回车","Enter").Replace("退格","Backspace");
        if(a.Id=="Terminal")description+=" 终端任务中心";
        if(description.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
        if(last!=a.Group){
          last=a.Group;
          rows.Add(new TextBlock{Text=last,FontWeight=FontWeights.SemiBold,FontSize=13,Foreground=SkinUI.Accent,
            Margin=new Thickness(10,10,0,5)});
        }
        var row=new Grid{Height=43,Margin=new Thickness(2,0,0,0)};
        var caption=new TextBlock{Text=a.Title,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,233,0),
          TextTrimming=TextTrimming.CharacterEllipsis};
        row.Children.Add(caption);
        var button=new Button{Width=162,Height=33,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,0,61,0),
          FontSize=13,Padding=new Thickness(2),ToolTip="点击录制，默认 "+Shortcuts.Display(a.Default)};
        InputMethod.SetIsInputMethodEnabled(button,false);
        AutomationProperties.SetName(button,a.Title+" · 更改快捷键");
        button.Click+=(s,e)=>BeginRecording(a);
        button.LostKeyboardFocus+=(s,e)=>{if(recording==a)StopRecording();};
        recordButtons[a.Id]=button;
        row.Children.Add(button);
        var reset=new Button{Content="重置",Width=56,Height=32,HorizontalAlignment=HorizontalAlignment.Right,Padding=new Thickness(3),FontSize=12,
          Foreground=SkinUI.Accent,ToolTip="恢复为 "+Shortcuts.Display(a.Default)};
        AutomationProperties.SetName(reset,"重置"+a.Title);
        reset.Click+=(s,e)=>{StopRecording();shortcutDraft[a.Id]=a.Default;UpdateBindings();};
        resetButtons[a.Id]=reset;
        row.Children.Add(reset);
        rows.Add(row);
      }
      if(recordButtons.Count==0)rows.Add(new TextBlock{Text="没找到匹配的快捷键，试试其他功能名称",Margin=new Thickness(16,30,0,0)});
      Label("ShortcutCount").Text=recordButtons.Count+" 项";
      Get<ScrollViewer>("ShortcutScroll").ScrollToTop();
      UpdateBindings();
    }

    void ShowShortcutStatus(string text,bool error=false){
      var status=Label("ShortcutStatus");
      status.Text=text;
      status.Foreground=error?SkinUI.Danger:SkinUI.Muted;
    }
    void UpdateBindings(string notice=null){
      foreach(var a in Shortcuts.All){
        Button button;if(!recordButtons.TryGetValue(a.Id,out button))continue;
        int key=shortcutDraft[a.Id];
        bool active=recording==a,custom=key!=a.Default;
        bool occupied=recording==null&&system&&hwnd!=IntPtr.Zero&&globalShortcuts.ContainsKey(a.Id)&&
          key!=0&&key==Shortcuts.Code(a.Id)&&!HotRegistered(a.Id);
        button.Content=active?"请按快捷键…":Shortcuts.Display(key)+(occupied?" · 占用":"");
        button.ToolTip=occupied?"快捷键已被占用，点击更换组合":"点击录制，默认 "+Shortcuts.Display(a.Default);
        button.FontWeight=custom||active?FontWeights.SemiBold:FontWeights.Normal;
        button.Background=active?SkinUI.Highlight:custom?SkinUI.Selected:SkinUI.Wash;
        resetButtons[a.Id].Visibility=custom?Visibility.Visible:Visibility.Hidden;
      }
      var conflict=Shortcuts.Validate(shortcutDraft);
      int changed=shortcutDraft.Count(p=>Shortcuts.Code(p.Key)!=p.Value);
      B("ShortcutSave").IsEnabled=recording==null&&conflict==null&&changed>0;
      ShowShortcutStatus(recording!=null?"请按下新组合，点击其他位置取消录制":conflict??notice??(changed>0?
        "已修改 "+changed+" 项，保存后生效。返回将放弃修改。":"点击按键开始录制。指令候选与面板共用选项键。"),recording==null&&conflict!=null);
    }

    void BeginRecording(ShortcutSpec spec){
      bool cancel=recording==spec;
      StopRecording();
      if(cancel)return;
      recordButtons[spec.Id].Focus();
      recording=spec;
      PauseGlobalShortcuts();
      UpdateBindings();
    }
    void StopRecording(){
      if(recording==null)return;
      recording=null;
      ResumeGlobalShortcuts();
      UpdateBindings();
    }
    bool RecordShortcut(KeyEventArgs e){
      if(recording==null)return false;
      e.Handled=true;
      if(!e.IsRepeat)CaptureShortcut(Shortcuts.ReadKey(e));
      return true;
    }
    void CaptureShortcut(int code){
      if(recording==null||code==0)return;
      var error=Shortcuts.Invalid(recording,code);
      if(error!=null){ShowShortcutStatus(error,true);return;}
      shortcutDraft[recording.Id]=code;
      StopRecording();
    }
    void SaveShortcuts(){
      StopRecording();
      string error=Shortcuts.Validate(shortcutDraft);
      if(error!=null||!ApplyGlobalShortcuts(shortcutDraft,out error)){ShowShortcutStatus(error,true);return;}
      try{Shortcuts.Store(shortcutDraft);}
      catch(Exception){
        string ignored;
        ApplyGlobalShortcuts(Shortcuts.Current,out ignored);
        ShowShortcutStatus("写入失败，请检查当前用户的设置权限",true);
        return;
      }
      RefreshShortcutHints();
      UpdateBindings("快捷键已保存，已应用到当前用户。");
    }
#if CHECK
    internal void TestBinding(string id,int code){
      BeginRecording(Shortcuts.All.Single(a=>a.Id==id));
      CaptureShortcut(code);
    }
#endif
  }
}
