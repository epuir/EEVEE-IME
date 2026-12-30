using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    volatile bool nextWords=true;
    void InitPredictionControls(){
      var next=Get<CheckBox>("NextWords");
      next.IsChecked=nextWords;
      next.Click+=(s,e)=>{
        bool on=next.IsChecked==true;
        try{
#if !CHECK
          using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            key.SetValue("NextWords",on?1:0);
#endif
          nextWords=on;
          Label("ProfileStatus").Text=on?(imeContext?"已开启本机连续联想。":"开启参考前文后即可显示联想。"):"已关闭连续联想。";
        }catch{
          next.IsChecked=nextWords;
          Label("ProfileStatus").Text="无法保存连续联想设置，请重试。";
        }
      };
      choices.PreviewMouseRightButtonUp+=(sender,e)=>{
        if(busy||WritingMode||currentPage!="Compose"||target?.Embedded!=null||!habits.Available)return;
        var row=HitChoice(e.GetPosition(choices));
        if(row==null||row.Kind=="原文")return;
        e.Handled=true;
        var menu=new ContextMenu{PlacementTarget=choices,Background=SkinUI.Card,Foreground=SkinUI.Ink};
        var forget=new MenuItem{Header="忘记这个词的选词习惯",ToolTip="仅移除本软件中学到的偏好和组词。内置词和手动词条会保留。"};
        var source=choices.ItemsSource;
        var code=keys.Text.Trim().ToLowerInvariant();
        var app=CurrentApp;
        forget.Click+=(s,args)=>{
          if(closing||currentPage!="Compose"||busy||WritingMode||choices.ItemsSource!=source||CurrentApp!=app)return;
          bool removed=habits.Forget(code,row.Text,app);
          if(removed)Refresh();
          Note(removed?"已忘记这个词的选词习惯。":"没有对应的学习记录。");
        };
        menu.Items.Add(forget);
        menu.IsOpen=true;
      };
    }
    // The client sends confirmed choices only. No provider, clipboard,
    // surrounding document, or automatic insertion is involved here.
    async Task<string> TypingAction(string[] parts,string app,uint caller){
      const string empty="-\t";
      if(string.IsNullOrEmpty(app)||parts==null||parts.Length<2)return empty;
      string op=parts[0];
      if(op=="n+"){
        if(!nextWords||!imeContext||parts.Length!=2)return empty;
        var items=habits.Predict(parts[1],app);
        return items.Length==0||!nextWords||!imeContext?empty:"+\t联想\t"+string.Join("\t",items);
      }
      if(op=="f+"){
        if(parts.Length!=3)return empty;
        return habits.Forget(parts[1],parts[2],app)?"+\t已忘记":"-\t没有学习记录";
      }
      if((op!="l+"&&op!="L+")||parts.Length!=7)return null;
      for(int i=1;i<7;i+=2){
        if(parts[i].Length>78||parts[i].Any(c=>c!='\''&&(c<'a'||c>'z')))return null;
        if(parts[i+1].Length>0&&!SharedChat.Han(parts[i+1],i==1?96:6))return null;
      }
      if(parts[2].Length==0)return null;
      if(parts[1].Length>0)habits.Record(parts[1],Lexicon.UsesSyllables(parts[1],op=="L+"),parts[2],app);
      if(imeContext&&parts[4].Length>0)
        habits.JoinSelections(engine,app,parts[1],parts[2],parts[3],parts[4],parts[5],parts[6]);
      await RecordTopic(app,parts[2],caller).ConfigureAwait(false);
      return null;
    }
  }
}
