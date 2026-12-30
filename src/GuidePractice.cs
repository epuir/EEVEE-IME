using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme {
  // Exercises deliberately have no PanelApp, model, command broker, or external
  // target. Even the candidate insertion is scoped to this little practice pad.
  internal sealed partial class GuidePractice:Border,IDisposable {
    const string Phrase="我想去旅游",Spelling="woxiangquly",Question="帮我给一只橘猫起名字";
    readonly string id;
    readonly StackPanel root=new StackPanel();
    Action<string> completed;
    TextBlock help;
    TextBlock placeholder;
    TextBox edit;
    Button sample,submit;
    CheckBox pin;
    UniformGrid candidates;
    bool disposed,filled,inserting;

    internal GuidePractice(string id,Action<string> completed){
      this.id=id;
      this.completed=completed;
      Child=root;
      Background=SkinUI.Card;
      SetResourceReference(BorderBrushProperty,"HubRule");
      BorderThickness=new Thickness(1);
      CornerRadius=new CornerRadius(15);
      Padding=new Thickness(18,15,18,14);
      VerticalAlignment=VerticalAlignment.Top;
      var head=new DockPanel();
      var badge=new Border{Background=SkinUI.SuccessSurface,CornerRadius=new CornerRadius(7),
        Padding=new Thickness(9,4,9,4),Child=Text("离线演示",12,SkinUI.Success)};
      DockPanel.SetDock(badge,Dock.Right);
      head.Children.Add(badge);
      var title=Text(id=="desktop"?"选一个效果，在下方预览":id=="input"?"输入 "+Spelling:
        Shortcuts.Code("Command")==0x4bc&&Shortcuts.Code("Generate")==0x4be?"输入 <"+Question+">":"输入「"+Question+"」",16,SkinUI.Ink);
      title.FontWeight=FontWeights.SemiBold;
      head.Children.Add(title);
      root.Children.Add(head);
      help=Text("",13,SkinUI.Muted);
      help.TextWrapping=TextWrapping.Wrap;
      help.Margin=new Thickness(0,10,0,0);
      switch(id){
        case "input":case "command": BuildPad();break;
        case "desktop":BuildStage();break;
        default:throw new ArgumentOutOfRangeException(nameof(id));
      }
      root.Children.Add(help);
      IsVisibleChanged+=(sender,e)=>{if(!IsVisible)StopStage();};
      Unloaded+=(sender,e)=>StopStage();
    }
    static TextBlock Text(string value,double size,Brush color)=>new TextBlock{
      Text=value,FontSize=size,Foreground=color,VerticalAlignment=VerticalAlignment.Center
    };
    Button MakeButton(string label,Action click,bool primary=false){
      var b=new Button{Content=label,FontSize=14,Padding=new Thickness(11,7,11,7)};
      if(primary)b.SetResourceReference(StyleProperty,"primary");
      else b.Background=SkinUI.Soft;
      b.Click+=(s,e)=>{if(!disposed)click();};
      return b;
    }
    void Finish(string message){
      if(disposed)return;
      var done=completed;
      completed=null;
      done?.Invoke(message);
    }
    void BuildPad(){
      bool command=id=="command";
      var instruction=Text(command?
        "用 "+Shortcuts.Label("Command")+" 开始，"+Shortcuts.Label("Generate")+" 提交。这里只显示预置名字，不调用模型。":
        "前面用全拼 wo xiang qu，最后的「旅游」只打首字母 ly。",13,SkinUI.Muted);
      instruction.TextWrapping=TextWrapping.Wrap;
      instruction.Margin=new Thickness(0,6,0,13);
      root.Children.Add(instruction);
      var row=new DockPanel();
      root.Children.Add(row);
      sample=MakeButton("填入示例",()=>{
        edit.Text=command?((Shortcuts.Code("Command")==0x4bc?"<":"")+Question):Spelling;
        FocusEnd();
      });
      sample.Margin=new Thickness(8,0,0,0);
      DockPanel.SetDock(sample,Dock.Right);
      row.Children.Add(sample);
      if(command){
        submit=MakeButton("生成",Generate,true);
        submit.Margin=new Thickness(8,0,0,0);
        DockPanel.SetDock(submit,Dock.Right);
        row.Children.Add(submit);
      }
      edit=new TextBox{FontSize=16,MaxLength=100,MinHeight=40,Padding=new Thickness(10,6,10,6),
        VerticalContentAlignment=VerticalAlignment.Center,IsUndoEnabled=false};
      edit.SetResourceReference(StyleProperty,"field");
      AutomationProperties.SetName(edit,command?"指令练习框":"拼音练习框");
      // Do not opt into InternalIme here. Its live command shortcut and cloud
      // completions must never run on the practice string.
      InputMethod.SetIsInputMethodEnabled(edit,command);
      row.Children.Add(edit);
      var tools=new DockPanel{Margin=new Thickness(0,12,0,7),MinHeight=27};
      root.Children.Add(tools);
      if(command){
        pin=new CheckBox{Content="固定候选",FontSize=13,VerticalAlignment=VerticalAlignment.Center};
        pin.Checked+=(s,e)=>{if(candidates.IsVisible)help.Text="候选已固定。选中一个后，试试继续打字再选一个。";};
        pin.Unchecked+=(s,e)=>{if(filled)HideChoices();};
        DockPanel.SetDock(pin,Dock.Right);
        tools.Children.Add(pin);
      }
      tools.Children.Add(Text(command?"名字候选":"拼音候选",13,SkinUI.Muted));
      candidates=new UniformGrid{Rows=1,Columns=command?5:1,HorizontalAlignment=command?HorizontalAlignment.Stretch:HorizontalAlignment.Left};
      var answers=new Grid();
      placeholder=Text("",13,SkinUI.Muted);
      var empty=new Border{CornerRadius=new CornerRadius(8),Padding=new Thickness(11,0,11,0),
        Background=SkinUI.Wash,Child=placeholder};
      answers.Children.Add(empty);
      answers.Children.Add(candidates);
      candidates.IsVisibleChanged+=(s,e)=>empty.Visibility=candidates.IsVisible?Visibility.Hidden:Visibility.Visible;
      root.Children.Add(answers);
      var words=command?new[]{"橘子","年糕","奶糖","金宝","布丁"}:new[]{Phrase};
      for(int i=0;i<words.Length;i++){
        string word=words[i];
        string key=Shortcuts.Label("Pick"+(i+1));
        var choice=MakeButton((key.Length>4?"":key+"  ")+word,()=>Choose(word));
        choice.Margin=new Thickness(0,0,i==words.Length-1?0:7,0);
        choice.ToolTip=word+"  ·  "+key;
        choice.MinHeight=40;
        candidates.Children.Add(choice);
      }
      edit.TextChanged+=(s,e)=>Changed();
      edit.PreviewKeyDown+=KeyDownInPad;
      Changed();
    }
    void FocusEnd(){
      edit.Focus();
      edit.CaretIndex=edit.Text.Length;
    }
    void HideChoices(){
      candidates.Visibility=Visibility.Hidden;
      placeholder.Text=filled?"✓  已选中并填入":id=="command"?"提交后，这里会出现 5 个名字":"输入完成后，点选这里的候选词";
      help.Text=filled?"已填入练习框。点「填入示例」可以再练一次。":
        id=="command"?"可以先点「填入示例」，再点「生成」。":"大写、小写都可以。想看示范就点「填入示例」。";
    }
    void Changed(){
      if(disposed||inserting)return;
      if(id=="input"){
        if(filled&&edit.Text==Phrase)return;
        filled=false;
        string s=edit.Text.Trim().Replace(" ","").ToLowerInvariant();
        if(s==Spelling||s==Phrase||s=="woxiangqulvyou"||s=="wxqly"||s=="woxiangqly"){
          candidates.Visibility=Visibility.Visible;
          help.Text="点选「我想去旅游」，或按 "+Shortcuts.Label("Confirm")+" 选中首项。";
        }else{
          HideChoices();
          if(!Spelling.StartsWith(s,StringComparison.Ordinal))help.Text="核对一下字母，也可以点「填入示例」再练习。";
        }
      }else{
        if(filled&&pin.IsChecked==true&&candidates.Visibility==Visibility.Visible&&
           !edit.Text.StartsWith("<",StringComparison.Ordinal))return;
        filled=false;
        HideChoices();
        if(edit.Text.EndsWith(">",StringComparison.Ordinal)||edit.Text.EndsWith("》",StringComparison.Ordinal))Generate();
      }
    }
    void Generate(){
      if(disposed)return;
      string question=edit.Text.Trim().Trim('<','>','《','》','＜','＞').Trim();
      // On an EEVEE-only machine the practice pad receives raw letters, just
      // like the spelling exercise. Recognise this one sample locally too.
      if(question!=Question&&question!="帮我给橘猫起名字"&&question!="帮我给一只橘猫取名字"&&
        !question.Replace(" ","").Equals("bangwogeiyizhijumaoqimingzi",StringComparison.OrdinalIgnoreCase)){
        help.Text="这次只练习给橘猫起名字。点「填入示例」试一下。";
        return;
      }
      candidates.Visibility=Visibility.Visible;
      help.Text="点名字填入练习框。想连续选多个，可以先勾选「固定候选」。";
      FocusEnd();
    }
    void Choose(string word){
      if(disposed||candidates.Visibility!=Visibility.Visible)return;
      bool append=filled;
      filled=true;
      inserting=true;
      try{
        if(append){
          int position=edit.SelectionStart;
          edit.SelectedText=word;
          edit.CaretIndex=position+word.Length;
          edit.Focus();
        }else{
          edit.Text=word;
          FocusEnd();
        }
      }finally{inserting=false;}
      if(pin?.IsChecked==true)help.Text="选项会留在这里。可以移动光标、补充文字，再选一个。";
      else HideChoices();
      Finish(id=="input"?"已选中「我想去旅游」。":"已填入「"+word+"」。");
    }
    void KeyDownInPad(object sender,KeyEventArgs e){
      if(disposed||e.Key==Key.ImeProcessed||e.Key==Key.DeadCharProcessed)return;
      if(TryKey(Shortcuts.ReadKey(e),e.IsRepeat))e.Handled=true;
    }
    bool TryKey(int key,bool repeat=false){
      if(disposed||key==0)return false;
      if(id=="command"){
        if(key==Shortcuts.Code("Command")){
          if(!repeat){edit.Text="<";FocusEnd();}
          return true;
        }
        if(key==Shortcuts.Code("Generate")||key==Shortcuts.Code("DraftEnter")){
          if(!repeat)Generate();
          return true;
        }
      }
      if(candidates.Visibility!=Visibility.Visible)return false;
      for(int i=0;i<candidates.Children.Count;i++){
        if(!(id=="input"&&key==Shortcuts.Code("Confirm"))&&key!=Shortcuts.Code("Pick"+(i+1)))continue;
        if(!repeat)((Button)candidates.Children[i]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return true;
      }
      return false;
    }
    public void Dispose(){
      if(disposed)return;
      disposed=true;
      completed=null;
      StopStage();
    }
  }
}
