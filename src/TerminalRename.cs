using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EeveeIme {
  internal sealed partial class TerminalCenterView {
    EffectRecord renaming;
    FavoriteNaming namer;
    CancellationTokenSource suggestion;
    TextBox NameBox=>Get<TextBox>("FavoriteName");
    string DisplayTitle(EffectState state)=>hub.FavoriteFor(state)?.FavoriteName??state.Title;
    string NamingHint=>namer==null?"只修改收藏的显示名称。":
      "点击「AI 命名」会把"+(renaming.Script?"命令或脚本片段":"效果参数")+"发给 "+namer.Provider+"，可能消耗额度。建议可编辑，保存后生效。";

    void InitRename(){
      Get<Button>("RenameCurrent").Click+=(s,e)=>BeginRename();
      Get<Button>("RenameRecord").Click+=(s,e)=>BeginRename();
      Get<Button>("CancelName").Click+=(s,e)=>EndRename();
      Get<Button>("SaveName").Click+=(s,e)=>SaveName();
      Get<Button>("SuggestName").Click+=async (s,e)=>await SuggestName();
      NameBox.TextChanged+=(s,e)=>{
        if(renaming==null)return;
        CancelSuggestion();
        Label("NameLength").Text=NameBox.Text.Length+" / "+FavoriteNaming.Limit;
        Label("RenameHint").Text=NamingHint;
        Get<Button>("SaveName").IsEnabled=FavoriteNaming.Valid(NameBox.Text.Trim());
      };
      NameBox.KeyDown+=(s,e)=>{
        // Let the IME handle composition keys first.
        if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None){
          e.Handled=true;
          if(!e.IsRepeat)SaveName();
        }
      };
    }
    void BeginRename(){
      if(closed||libraryBusy||loadingRecords||renaming!=null||examples&&page==Page.Current)return;
      var item=page==Page.Current?hub.FavoriteFor(selected):hub.FavoriteFor(record);
      if(item==null){Notice("请先收藏这个任务，再修改名称。");return;}
      CancelClear();
      renaming=item;
      namer=hub.CreateNamer?.Invoke();
      Get<Button>("SuggestName").IsEnabled=namer!=null;
      Get<Grid>("CenterBody").IsEnabled=false;
      Get<Grid>("RenameLayer").Visibility=Visibility.Visible;
      NameBox.Text=item.Title;
      NameBox.Focus();NameBox.SelectAll();
    }
    void CancelSuggestion(){
      var active=suggestion;
      if(active==null)return;
      suggestion=null;
      active.Cancel();
      Get<Button>("SuggestName").Content="✦ AI 命名";
    }
    void EndRename(){
      if(renaming==null)return;
      CancelSuggestion();
      renaming=null;namer=null;
      NameBox.IsUndoEnabled=false;NameBox.Clear();NameBox.IsUndoEnabled=true;
      Get<Grid>("RenameLayer").Visibility=Visibility.Collapsed;
      Get<Grid>("CenterBody").IsEnabled=true;
      if(!closed)(page==Page.Current?tasks:records).Focus();
    }
    void SaveName(){
      if(renaming==null||closed)return;
      CancelSuggestion();
      var error=hub.RenameFavorite(renaming,NameBox.Text);
      if(error!=null){Label("RenameHint").Text=error;return;}
      EndRename();
      Notice("收藏名称已保存。");
    }
    async Task SuggestName(){
      if(closed||renaming==null||namer==null)return;
      if(suggestion!=null){CancelSuggestion();Label("RenameHint").Text=NamingHint;return;}
      var button=Get<Button>("SuggestName");
      button.Content="停止生成";
      Label("RenameHint").Text="正在拟定名称…  直接输入即可停止生成。";
      using(var request=new CancellationTokenSource(TimeSpan.FromSeconds(45))){
        suggestion=request;
        try{
          string value=await namer.Suggest(renaming,request.Token);
          if(suggestion!=request||closed)return;
          suggestion=null;
          button.Content="✦ AI 命名";
          NameBox.Text=value;NameBox.Focus();NameBox.SelectAll();
          Label("RenameHint").Text="已生成建议。"+NamingHint;
        }catch(Exception ex){
          if(suggestion!=request||closed)return;
          Label("RenameHint").Text=ex is OperationCanceledException?"命名超时，请重试或手动输入。":
            ex is InvalidOperationException?ex.Message:"暂时无法生成名称，请手动输入。";
        }finally{
          if(suggestion==request){suggestion=null;button.Content="✦ AI 命名";}
        }
      }
    }
  }
}
