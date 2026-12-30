using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EeveeIme {
  internal static class ChoiceKeys {
    internal static int Index(string prefix,int count,KeyEventArgs e){
      for(int i=0;i<count;i++)if(Shortcuts.Match(prefix+(i+1),e))return i;
      return -1;
    }
    internal static string Labels(string prefix,int count){
      if(count<1)return "";
      int first=Shortcuts.Code(prefix+"1");
      if(count>1&&(first&255)==0x31&&Enumerable.Range(2,count-1).All(i=>Shortcuts.Code(prefix+i)==first+i-1))
        return Shortcuts.Label(prefix+"1")+"–"+count;
      return string.Join("、",Enumerable.Range(1,count).Select(i=>Shortcuts.Label(prefix+i)));
    }
  }

  internal partial class PanelApp {
    bool panelCommand,panelSubmitting;
    const int HotId=0x493,TaskHot=0x495,TerminalHot=0x496,DesktopHot=0x497,DesktopOpener=0x498;
    DesktopShortcut desktopOpener;
    static readonly Dictionary<string,(int HotId,string Title)> globalShortcuts=new Dictionary<string,(int,string)>{
      {"Panel",(HotId,"唤起面板")},{"Tasks",(TaskHot,"工作空间")},{"Terminal",(TerminalHot,"指令中心的当前任务")},
      {"DesktopCommand",(DesktopHot,"桌面 AI 指令")}
    };
    readonly HashSet<string> registeredHotkeys=new HashSet<string>();
    bool HotRegistered(string id)=>registeredHotkeys.Contains(id);
    bool RegisterShortcut(string id,int code){
      if(code==0)return true; // Unassigned after migrating an existing binding.
      if(!Native.RegisterHotKey(hwnd,globalShortcuts[id].HotId,0x4000u|(uint)(code>>8),(uint)(code&255)))return false;
      registeredHotkeys.Add(id);
      return true;
    }
    bool DispatchHotkey(int id){
      Action show;
      switch(id){
        case HotId:show=ActivateForInput;break;
        case TaskHot:show=OpenTasks;break;
        case TerminalHot:show=RevealTerminal;break;
        case DesktopHot:show=OpenDesktopCommand;break;
        case DesktopOpener:
          // Recheck on the dispatcher too: the user may have switched
          // windows after Windows queued the hotkey.
          var source=desktopOpener;
          show=()=>{if(source?.CanOpen()==true)OpenDesktopCommand();};break;
        default:return false;
      }
      if(!transferring&&!closing&&recording==null)
        Window.Dispatcher.BeginInvoke(new Action(()=>{if(!closing&&!transferring&&recording==null)show();}));
      return true;
    }
#if CHECK
    internal bool TestHotkey(string action)=>DispatchHotkey(globalShortcuts[action].HotId);
#endif
    void RegisterStartupShortcuts(){
      foreach(string id in globalShortcuts.Keys){
        int code=Shortcuts.Code(id);
        if(RegisterShortcut(id,code))continue;
        // Legacy backups apply only to the factory bindings. Never shadow a
        // user-selected key or claim that a different key was registered.
        int backup=id=="Panel"&&code==0x34a?0x320:0;
        if(backup!=0&&!Shortcuts.Current.ContainsValue(backup)&&RegisterShortcut(id,backup))
          Shortcuts.Current[id]=backup;
      }
      WatchDesktop(Shortcuts.Code("Command"));
    }
    void WatchDesktop(int code){
      if(system&&!closing&&hwnd!=IntPtr.Zero&&desktopOpener==null)
        desktopOpener=new DesktopShortcut(hwnd,DesktopOpener,code);
    }
    void PauseGlobalShortcuts(){
      desktopOpener?.Dispose();
      desktopOpener=null;
      if(!system||hwnd==IntPtr.Zero)return;
      foreach(string id in registeredHotkeys)Native.UnregisterHotKey(hwnd,globalShortcuts[id].HotId);
      registeredHotkeys.Clear();
    }
    void ResumeGlobalShortcuts(){
      if(!system||hwnd==IntPtr.Zero||closing)return;
      foreach(string id in globalShortcuts.Keys)if(!HotRegistered(id))RegisterShortcut(id,Shortcuts.Code(id));
      WatchDesktop(Shortcuts.Code("Command"));
      RefreshShortcutHints();
    }
    bool ApplyGlobalShortcuts(Dictionary<string,int> desired,out string error){
      error="";
      if(!system||hwnd==IntPtr.Zero)return true;
      // Release first so two keys can be exchanged in one save. Reapply even
      // when the desired map equals Current (rollback after a file error).
      var unavailable=globalShortcuts.Keys.Where(id=>!HotRegistered(id)&&desired[id]==Shortcuts.Code(id)).ToArray();
      PauseGlobalShortcuts();
      foreach(string id in globalShortcuts.Keys){
        if(RegisterShortcut(id,desired[id])||unavailable.Contains(id))continue;
        error="「"+globalShortcuts[id].Title+"」的快捷键已被占用或由系统保留，请换一个。";
        PauseGlobalShortcuts();
        ResumeGlobalShortcuts();
        return false;
      }
      WatchDesktop(desired["Command"]);
      return true;
    }

    void KeyPress(object s,KeyEventArgs e){
      if(RecordShortcut(e)||e.Key==Key.ImeProcessed||e.Key==Key.DeadCharProcessed)return;
      if(learning!=null){
        if(Hit("PanelCancel")&&learning.CloseTip()){e.Handled=true;return;}
        if(currentPage=="LearningPage"){
          if(Hit("PanelCancel")){e.Handled=true;if(!e.IsRepeat)learning.Back();}
          else if(Hit("Help")){e.Handled=true;if(!e.IsRepeat)ToggleHelp();}
          return;
        }
      }
      if(currentPage=="TerminalPage"){
        if(deskView.Composing&&!terminalTalk.Active&&desktopCommand?.Choosing==true)return;
        if(!terminalTalk.Active&&Hit("PanelCancel")){
          e.Handled=true;
          if(!e.IsRepeat)deskView.Back();
        }
        return;
      }
      if(currentPage=="Compose"&&(panelEffort.IsDropDownOpen||panelEffort.IsKeyboardFocusWithin))return;
      if(currentPage=="SettingsPage"&&(Get<ComboBox>("DefaultCodexEffort").IsDropDownOpen||
         Get<ComboBox>("ImeProThinking").IsDropDownOpen||Get<ComboBox>("ProCommandThinking").IsDropDownOpen||
         Get<ComboBox>("VisionRoute").IsDropDownOpen||
         Get<ComboBox>("TerminalContext").IsDropDownOpen))return;
      bool Hit(string id)=>Shortcuts.Match(id,e);
      if(currentPage=="SkinPage"&&Hit("PanelCancel")){e.Handled=true;CloseSkins();return;}
      if(currentPage=="ShortcutPage"&&Hit("PanelCancel")){e.Handled=true;CloseShortcutPage();return;}
      if(Hit("Help")){e.Handled=true;if(!e.IsRepeat)ToggleHelp();return;}
      if(currentPage=="WebsitesPage"){
        if(Visible("WebFormat")){
          if(Hit("PanelCancel")){e.Handled=true;if(!e.IsRepeat)CloseWebFormat();}
          return;
        }
        if(Hit("PanelCancel")&&Visible("WebEdit")){
          e.Handled=true;
          if(!webBusy&&!e.IsRepeat){WebBackToList();DrawWebsites();}
          return;
        }
        if(!webBusy&&Visible("WebBrowse")&&Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.F){
          e.Handled=true;
          var search=Get<TextBox>("WebSearch");search.Focus();search.SelectAll();
          return;
        }
      }
      if(currentPage=="Compose"&&WritingMode&&!context.IsKeyboardFocusWithin){
        if(panelStickers!=null&&StickerKey(e))return;
        if(embeddedDraft&&Hit("PanelSpace")){
          e.Handled=true;if(!e.IsRepeat)Confirm(false);return;
        }
        if(Hit("Reject")&&B("RejectOptions").IsVisible&&!busy){
          e.Handled=true;if(!e.IsRepeat)ContinuePanel(true);return;
        }
        if(choices.Items.Count>1&&!busy){
          int slot=ChoiceKeys.Index("Pick",Math.Min(choices.Items.Count,5),e);
          if(slot>=0){e.Handled=true;choices.SelectedIndex=slot;choices.ScrollIntoView(choices.SelectedItem);return;}
          if(Hit("Up")||Hit("Down")){e.Handled=true;Move(Hit("Up")?-1:1);return;}
        }
        if(Hit("Cancel")){e.Handled=true;keys.Clear();FocusKeys();return;}
        bool literal=Hit("Literal");
        if(Hit("DraftEnter")||literal){
          e.Handled=true;
          if(!e.IsRepeat&&(literal||!busy))Confirm(literal);
          return;
        }
        if(Hit("Generate")&&keys.IsKeyboardFocusWithin){
          e.Handled=true;
          if(!e.IsRepeat&&!busy){
            keys.CaretIndex=keys.Text.Length;
            if(keys.Text.EndsWith(">",StringComparison.Ordinal))Refresh(true,true);
            else{
              panelSubmitting=true;
              try{InsertPanelText(">");}finally{panelSubmitting=false;}
            }
          }
          return;
        }
        if((Hit("PreviousPage")||Hit("NextPage"))&&choices.Items.Count>0){
          var scroll=FindScroll(choices);
          if(scroll!=null){e.Handled=true;if(Hit("NextPage"))scroll.PageDown();else scroll.PageUp();}
          return;
        }
        if(Hit("PanelComplete")||Hit("PanelLearn"))e.Handled=true;
        return;
      }
      if(Hit("PanelCancel")){
        e.Handled=true;
        if(currentPage=="SettingsPage"){SettingsBack();return;}
        if(currentPage=="TasksPage"){TasksBack();return;}
        if(currentPage=="HelpPage"){ToggleHelp();return;}
        if(currentPage=="DictionaryPage"){GoHub(dictOrigin);return;}
        if(currentPage=="HomePage"){Dismiss();return;}
        if(currentPage!="Compose")GoHub("HomePage");
        else if(context.IsKeyboardFocusWithin)FocusKeys();else Dismiss();return;
      }
      if(currentPage=="Compose"&&Hit("PanelComplete")){e.Handled=true;if(!e.IsRepeat)Expand(false);return;}
      if(currentPage=="DictionaryPage"){
        if(Hit("DictionarySave")){e.Handled=true;if(!e.IsRepeat)Save();}
        return;
      }
      if(currentPage!="Compose")return;
      if(context.IsKeyboardFocusWithin){
        if(Hit("PanelEnter")&&InputMethod.Current.ImeState!=InputMethodState.On){e.Handled=true;FocusKeys();}
        return;
      }
      if(Hit("PanelMode")){e.Handled=true;if(!e.IsRepeat)Mode(!full);return;}
      if(Hit("PanelLearn")&&keys.Text.Trim().Length>0){e.Handled=true;if(!e.IsRepeat)OpenBook(true);return;}
      if((Hit("PanelPrevious")||Hit("PanelNext"))&&choices.Items.Count>0){
        e.Handled=true;if(!e.IsRepeat)TurnPage(Hit("PanelPrevious")?-1:1);return;
      }
      int pick=ChoiceKeys.Index("PanelPick",7,e);
      if(pick>=0){
        e.Handled=true;
        string slot=(pick+1).ToString();
        var item=choices.Items.Cast<Candidate>().FirstOrDefault(c=>c.Number==slot);
        if(!busy&&item!=null&&!e.IsRepeat){choices.SelectedItem=item;Confirm(false);}return;
      }
      if(!keys.IsKeyboardFocusWithin&&!choices.IsKeyboardFocusWithin)return;
      if(Hit("Command")&&keys.IsKeyboardFocusWithin&&keys.SelectionStart==0){
        e.Handled=true;if(!e.IsRepeat){panelCommand=true;InsertPanelText("<");}return;
      }
      if(Hit("PanelSeparate")){e.Handled=true;InsertPanelText(" ");return;}
      bool up=Hit("PanelUp")||Hit("PanelPrevTab");
      if((up||Hit("PanelDown")||Hit("PanelTab"))&&choices.Items.Count>0){
        e.Handled=true;Move(up?-1:1);return;
      }
      bool raw=Hit("PanelRaw");
      if(Hit("PanelEnter")||Hit("PanelSpace")||raw){
        e.Handled=true;if(!e.IsRepeat)Confirm(raw);
      }else if(e.Key==Key.Space&&Keyboard.Modifiers==ModifierKeys.Shift){
        // A TextBox also inserts whitespace for Shift+Space without a binding.
        e.Handled=true;
      }
    }
    void InsertPanelText(string text){
      int start=keys.SelectionStart;
      // WPF uses 0 for an unlimited TextBox (including the panel draft).
      if(keys.MaxLength>0&&keys.Text.Length-keys.SelectionLength+text.Length>keys.MaxLength)return;
      keys.SelectedText=text;
      keys.CaretIndex=start+text.Length;
    }

    static string KeyHint(string id)=>Shortcuts.Label(id);
    string GlobalHint(string id)=>Shortcuts.Code(id)==0?"未设置":
      !system||hwnd==IntPtr.Zero||HotRegistered(id)?KeyHint(id):"快捷键被占用";
    void RefreshShortcutHints(){
      shortcut=GlobalHint("Panel");
      refreshTerminalHints?.Invoke();
      RefreshDesktopCommandMenu();
      if(tray!=null)tray.Text="EEVEE输入法   "+shortcut;
      B("Help").ToolTip="使用帮助  "+KeyHint("Help");
      B("QuickCompose").ToolTip="打开独立输入面板   "+shortcut;
      B("Hide").ToolTip="隐藏到托盘  "+KeyHint("PanelCancel");
      B("PreviousPage").ToolTip="查看上一页  "+KeyHint("PanelPrevious");
      B("NextPage").ToolTip="生成不同的候选  "+KeyHint("PanelNext");
      B("Edit").ToolTip="将缩写与改好的文字保存在个人词库  "+KeyHint("PanelLearn");
      B("Expand").ToolTip="调用大模型还原整句  "+KeyHint("PanelComplete");
      B("Save").ToolTip="保存词条  "+KeyHint("DictionarySave");
      Label("RejectShortcut").Text=KeyHint("Reject")+"    都不是我想要的";
      Label("ThinkingShortcut").Text=KeyHint("Complete")+"  ·  手动文字补全";
      if(providers.SelectedIndex>=0)ProviderUseHint(ModelProfile.Providers[providers.SelectedIndex]);
      if(currentPage=="HelpPage")Label("HelpText").Text=ShortcutHelp();
      foreach(var room in discussions)room.RefreshShortcutHints();
      TaskBadge();
      UpdateShortcutGuide();
      Footer();
    }
    void UpdateShortcutGuide(){
      var guide=Label("Guide");
      guide.Text=WritingMode?KeyHint("Up")+" "+KeyHint("Down")+" 选项     "+KeyHint("DraftEnter")+" 确认     "+KeyHint("Cancel")+" 清空":
        KeyHint("PanelUp")+" "+KeyHint("PanelDown")+" 选词     "+KeyHint("PanelSpace")+" 确认     "+KeyHint("PanelCancel")+" 收起";
      guide.ToolTip=guide.Text;
    }
    string ShortcutHelp(){
      string K(string id)=>KeyHint(id);
      return "系统输入法  ·  Win + 空格切到 EEVEE，默认混拼，全拼和首字母可以混着打。按 "+K("Spelling")+" 可手动切换到简拼。\n"+
        "按 "+K("Confirm")+" 或 "+ChoiceKeys.Labels("Pick",7)+" 上屏（6、7 为模型原句），"+K("Raw")+" 保留字母，"+K("Cancel")+" 取消。\n"+
        "按 "+K("Language")+" 或点击「中 / 英」切换。Caps Lock 临时直输大写。按 "+K("Command")+" 打开 AI 指令。\n"+
        "选字后按 "+K("Generate")+" 开始创作。"+K("DraftEnter")+" 确认结果，"+K("Cancel")+" 取消。\n"+
        "桌面 AI 指令  ·  单击桌面空白处后按 "+K("Command")+"，或按 "+GlobalHint("DesktopCommand")+" 打开任务中心的「AI 指令」。\n"+
        "指令中心  ·  "+GlobalHint("Terminal")+" 打开当前任务列表。\n"+
        GlobalHint("Tasks")+" 打开工作空间，直接添加项目文件或文件夹，无需固定任务。\n"+
        "需要翻译时，在 AI 指令中写明目标语言和原文，例如「把明天见翻译成英文」。提交前请检查截图开关。\n"+
        K("PreviousPage")+" / "+K("NextPage")+" 翻页，系统候选框也可用 "+K("PreviousAlt")+" 和 "+K("NextAlt")+"。\n"+
        "点候选框右上角「设置」或按 "+K("Settings")+" 打开「AI 能力」。快捷键在「输入设置」调整。\n"+
        "在「伊布记忆」的「长期记忆」中可按软件查找、删除选词或暂停学习。\n"+
        K("Complete")+" 使用所选服务及前文，"+K("Shot")+" 预览截图。\n\n"+
        "面板  ·  先点要输入的文本框，再按 "+shortcut+" 唤出 EEVEE 输入法。直接打开时，确认会复制所选文字。\n"+
        K("PanelComplete")+"   智能补全整句\n"+
        K("PanelUp")+" "+K("PanelDown")+" 或 "+K("PanelPrevTab")+" / "+K("PanelTab")+"   切换候选        "+K("PanelSpace")+" 或 "+K("PanelEnter")+"   确认\n"+
        ChoiceKeys.Labels("PanelPick",7)+"   直接选用对应候选\n"+
        K("PanelRaw")+"   保留原文        "+K("PanelLearn")+"   修改并记住\n"+
        K("PanelMode")+"   切换拼音模式        "+K("PanelCancel")+"   返回或收起\n\n"+
        K("PanelSeparate")+" 输入分隔空格，全拼可以用单引号分词。\n"+
        "减号隐藏到系统托盘。关闭按钮退出输入法，有终端任务时只隐藏面板。";
    }
  }
}
