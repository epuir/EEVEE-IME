using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Threading;

namespace EeveeIme {
  internal partial class PanelApp {
    ComboBox panelEffort;
    internal static readonly string[] TextLevels={"关闭","轻量","深度","最高"};
    static bool TextScale(ModelProfile p)=>p.Has(ModelFeatures.TextThinking)&&!p.SupportsEffortPicker;
    bool dynamicEditor;
    static int DefaultChoice(ModelProfile p)=>p==null?ReasoningPolicy.Default:ReasoningPolicy.Selected(p);
    void ResetCommandPicker(){
      panelEffort.ItemsSource=ReasoningPolicy.Scale(profile);
      panelEffort.SelectedIndex=DefaultChoice(profile);
    }
    void ShowThinking(ModelProfile p,bool preserve=false){
      bool prior=editingSettings;
      editingSettings=true;
      try{
        // A background refresh may reorder levels after the user has already
        // chosen one. Rebind the unsaved choice by ID, never by position.
        bool keep=preserve&&dynamicEditor,removed=false;
        dynamicEditor=ReasoningPolicy.Dynamic(p);
        Show("ThinkingOptions",TextScale(p));
        Show("TextThinkingOptions",TextScale(p));
        Show("CodexEffortOptions",p.SupportsEffortPicker);
        var levels=ReasoningPolicy.Scale(p);
        int Selection(ComboBox box,bool typing=false){
          if(!keep||!dynamicEditor)return ReasoningPolicy.Selected(p,typing);
          if(box.SelectedIndex==0)return 0;
          int index=Array.IndexOf(levels,box.SelectedItem as string);
          if(index<0)removed=true;
          return index;
        }
        if(TextScale(p)){
          var typing=Get<ComboBox>("ImeProThinking");
          var command=Get<ComboBox>("ProCommandThinking");
          int manual=Selection(typing,true),request=Selection(command);
          typing.IsSynchronizedWithCurrentItem=command.IsSynchronizedWithCurrentItem=false;
          typing.ItemsSource=command.ItemsSource=dynamicEditor?levels:new[]{"关闭思考","轻量思考","深度思考","最高思考 · Max"};
          typing.SelectedIndex=manual;
          command.SelectedIndex=request;
        }
        if(p.SupportsEffortPicker){
          var picker=Get<ComboBox>("DefaultCodexEffort");
          int current=Selection(picker);
          picker.ItemsSource=levels;
          picker.SelectedIndex=current;
          Label("DefaultCodexEffortHint").Text=dynamicEditor?
            "按所选模型提供的档位推理。点击「保存并启用」后生效。较高档位可能增加耗时和额度消耗。":
            "自动根据任务选择档位。普通打字始终使用 Low。";
        }
        if(removed)Label("ModelFeaturesLabel").Text+="\n原思考档位已不可用，请重新选择。";
      }finally{editingSettings=prior;}
    }
    void ReadThinking(ModelProfile p){
      if(!p.HasCommandPicker)return;
      var choice=Get<ComboBox>(p.SupportsEffortPicker?"DefaultCodexEffort":"ProCommandThinking");
      var typing=Get<ComboBox>("ImeProThinking");
      if(ReasoningPolicy.Dynamic(p)){
        var labels=ReasoningPolicy.Scale(p);
        if(!(choice.ItemsSource is string[] source)||!System.Linq.Enumerable.SequenceEqual(labels,source))
          throw new InvalidOperationException("模型档位已变化，请核对后重新选择。");
        p.EffortSelection=ReasoningPolicy.SelectedId(p,choice.SelectedIndex);
        if(TextScale(p))p.TypingSelection=ReasoningPolicy.SelectedId(p,typing.SelectedIndex);
      }else if(p.SupportsEffortPicker)p.DefaultEffort=ReadDefaultEffort(choice.SelectedIndex);
      else{
        if(choice.SelectedIndex>=0)p.ProCommandThinking=choice.SelectedIndex;
        p.TypingThinking=typing.SelectedIndex;
      }
    }

    internal static int ReadDefaultEffort(object value)=>
      value is int n&&n>=0&&n<ReasoningPolicy.Labels.Length?n:0;

    void InitCodexEffort(){
      panelEffort=Get<ComboBox>("PanelEffort");
      var defaults=Get<ComboBox>("DefaultCodexEffort");
      var hint=Label("DefaultCodexEffortHint");
      void Describe(){
        hint.Text=ReasoningPolicy.Default==0?"自动根据任务选择档位。普通打字始终使用 Low。":
          "普通打字始终使用 Low。较高档位可能增加耗时和额度消耗。";
      }
      defaults.IsSynchronizedWithCurrentItem=panelEffort.IsSynchronizedWithCurrentItem=false;
      defaults.ItemsSource=ReasoningPolicy.Labels;
      defaults.SelectedIndex=ReadDefaultEffort(ReasoningPolicy.Default);
      ResetCommandPicker();
      panelEffort.DropDownClosed+=(s,e)=>FocusKeys();
      Describe();
      defaults.SelectionChanged+=(s,e)=>{
        int next=defaults.SelectedIndex;
        if(next<0||editingSettings||dynamicEditor||ReasoningPolicy.Dynamic(profile)||!profile.SupportsEffortPicker||!EditingCurrent()||next==ReasoningPolicy.Default)return;
        var old=profile.DefaultEffort;
        try{
          profile.DefaultEffort=next;
#if !CHECK
          ProviderSettings.Save(settingsFolder,profile);
          using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions)){
            if(profile.Provider==ModelProfile.CodexId)options.SetValue("CodexEffort",next,Microsoft.Win32.RegistryValueKind.DWord);
            options.SetValue("ModelEffort",next,Microsoft.Win32.RegistryValueKind.DWord);
          }
#endif
          ReasoningPolicy.Default=next;
          panelEffort.SelectedIndex=next;
          Describe();
        }catch{
          profile.DefaultEffort=old;
          defaults.SelectedIndex=ReadDefaultEffort(ReasoningPolicy.Default);
          hint.Text="保存失败，仍使用 "+ReasoningPolicy.Labels[ReasoningPolicy.Default]+"。";
        }
      };
    }

    DispatcherTimer StartPanelEffort(Discussion chat,CancellationToken ct){
      var writer=profile;
      bool textScale=TextScale(writer);
      int choice=panelEffort.SelectedIndex<0?DefaultChoice(profile):panelEffort.SelectedIndex;
      if(textScale)chat.TextThinkingChoice=(Thinking)ReasoningPolicy.Encode(writer,choice);
      else chat.EffortChoice=ReasoningPolicy.Encode(writer,choice);
      int current=0;
      chat.EffortStatus=level=>Volatile.Write(ref current,level);
      // This override belongs only to the submitted command. Editing the
      // next draft cancels this token before drawing a new status.
      panelEffort.SelectedIndex=DefaultChoice(profile);
      Show("PanelEffortPicker",false);
      Show("PanelEffortRun",true);
      var status=Label("PanelEffortStatus");
      var elapsed=Stopwatch.StartNew();
      var timer=new DispatcherTimer(DispatcherPriority.Background,Window.Dispatcher){Interval=TimeSpan.FromMilliseconds(200)};
      void Render(){
        if(ct.IsCancellationRequested||closing||currentPage!="Compose"){timer.Stop();return;}
        int actual=Volatile.Read(ref current);
        string level=textScale?ReasoningPolicy.Scale(writer)[choice]:actual>0?
          (choice==0?"自动 · ":"")+ReasoningPolicy.Display(writer,actual):choice==0?"判断中":ReasoningPolicy.Scale(writer)[choice];
        status.Text=level+"  ·  "+elapsed.Elapsed.TotalSeconds.ToString("0.0")+" 秒";
      }
      timer.Tick+=(s,e)=>Render();
      Render();timer.Start();
      return timer;
    }
  }
}
