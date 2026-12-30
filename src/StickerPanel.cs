using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme {
  internal partial class PanelApp {
    StickerBrowser panelStickers;
    void OpenPanelStickers(){
      if(busy||closing||transferring||currentPage!="Compose"||WritingMode||target?.Embedded!=null||
         !CommandToolSession.Allowed(target?.App,target?.Field??FieldKind.Text))return;
      bool empty=string.IsNullOrWhiteSpace(keys.Text);
      var word=Selected();
      if(!empty&&!StickerCommand.Safe(word)){Note("请先选一个简短的词，再搜表情。");return;}
      panelCommand=true;panelSubmitting=true;
      try{keys.Text=empty?"<我的表情收藏>":"<表情 "+word+">";}
      finally{panelSubmitting=false;}
      keys.CaretIndex=keys.Text.Length;FocusKeys();
    }
    void ClosePanelStickers(){
      if(panelStickers==null)return;
      panelStickers=null;
      Get<UniformGrid>("StickerTiles").Children.Clear();
      Show("StickerTiles",false);Show("StickerEmpty",false);Show("StickerTools",false);
      Show("CompositionActions",true);Show("Configure",true);
    }
    async void StickerClick(string action){
      if(panelStickers==null||busy||closing||currentPage!="Compose"||pending==null)return;
      await PanelStickerAction(action,pending.Token);
    }
    bool StickerKey(KeyEventArgs e){
      string action=null;
      if(Shortcuts.Match("NextPage",e))action="next";
      else if(Shortcuts.Match("PreviousPage",e)&&panelStickers.Local)action="prev";
      else if(Keyboard.Modifiers==ModifierKeys.None){
        int i=e.Key>=Key.NumPad0?e.Key-Key.NumPad1:e.Key-Key.D1;
        if(i>=0&&i<panelStickers.Items.Length)action="copy"+i;
      }
      if(action==null)return false;
      e.Handled=true;
      if(!e.IsRepeat)StickerClick(action);
      return true;
    }
    async Task PanelStickerAction(string action,CancellationToken ct,WindowShot source=null,ModelProfile writer=null,
        Func<bool> toolCurrent=null){
      var view=panelStickers;
      bool Current()=>!ct.IsCancellationRequested&&!closing&&panelStickers==view;
      var tiles=Get<UniformGrid>("StickerTiles");
      var tools=Get<StackPanel>("StickerTools");
      Show("PanelEffortPicker",false);Show("PanelAddPicture",false);
      Show("Configure",false);Show("Options",false);Show("CompositionActions",false);
      Show("StickerTools",true);Show("StickerTiles",true);
      busy=true;tiles.IsEnabled=tools.IsEnabled=false;
      string failure=null;
      bool offline=action=="saved"||view.Keyword.Length==0||view.Local&&action!="back";
      if(action=="find"){
        Label("Caption").Text=offline?"我的表情收藏":view.Recommendation?"推荐表情":"表情包 · "+view.Keyword;
        Show("StickerPrev",false);Show("StickerSaved",!offline);
        B("StickerSaved").Content="我的收藏";
        B("StickerNext").Content=offline?"下一页":"换一批";
      }
      string waiting=source!=null?"正在结合当前对话挑选表情，表情服务只收到通用词…":action=="find"||action=="next"?
        (offline?"正在读取本机收藏…":"正在搜索表情…"):"正在更新表情…";
      Label("ModelTip").Text=waiting;
      Label("StickerEmpty").Text=waiting;
      Label("Guide").Text="点击图片复制，点 ☆ 收藏";
      Label("Guide").ToolTip="数字键 1–6 复制，PgDn 换一批，Esc 清空";
      Show("StickerEmpty",tiles.Children.Count==0);
      try{
        using var lease=Commands.Enter();
        if(lease==null)return;
        await Task.Run(async ()=>{
          bool Valid()=>Current()&&toolCurrent?.Invoke()!=false&&
            (source==null||profile==writer&&target==source.EditorTarget&&source.CurrentForWriting());
          if(source!=null)view.SelectReaction(await ChooseStickerReaction(writer,source,Valid,ct).ConfigureAwait(false));
          await view.Apply(action,image=>CopySticker(image,Current,ct),Valid,ct).ConfigureAwait(false);
        },ct);
      }catch(OperationCanceledException)when(ct.IsCancellationRequested){return;}
       catch(Exception error){failure=StickerError(error,action);}
      finally{
        if(Current()){
          busy=false;tiles.IsEnabled=tools.IsEnabled=true;
        }
      }
      if(!Current())return;
      Label("Caption").Text=(view.Local?"我的表情收藏":"表情包 · "+view.Keyword)+"   ·   第 "+view.Page+" 页";
      Label("ModelTip").Text=failure??view.Status;
      Show("StickerPrev",view.Local&&view.Page>1);
      Show("StickerSaved",!view.Local||view.Keyword.Length!=0);
      B("StickerSaved").Content=view.Local?"返回搜索":"我的收藏";
      B("StickerNext").Content=view.Local?"下一页":view.Items.Length==0?"重试":"换一批";
      B("StickerNext").IsEnabled=!view.Local||view.Items.Length==StickerSearch.PageSize;
      Show("StickerEmpty",view.Items.Length==0);
      Label("StickerEmpty").Text=view.Items.Length==0?failure??view.Status:"";
      tiles.Children.Clear();
      for(int i=0;i<view.Items.Length;i++)tiles.Children.Add(StickerTile(view,i));
      if(Window.IsActive)FocusKeys();
    }
    Grid StickerTile(StickerBrowser view,int index){
      var item=view.Items[index];
      bool saved=view.Starred(index);
      var tile=new Grid{Margin=new Thickness(4)};
      var picture=new Button{
        Content=new Image{Source=item.Preview,Stretch=Stretch.Uniform},
        Padding=new Thickness(6),Background=SkinUI.Card,BorderBrush=SkinUI.Border,
        ToolTip=item.Animated?"复制 GIF 原图，预览显示首帧":"复制图片"
      };
      AutomationProperties.SetName(picture,"复制表情 "+(index+1));
      picture.Click+=(s,e)=>StickerClick("copy"+index);
      var star=new Button{
        Content=saved?"★":"☆",FontSize=18,Width=32,Height=30,Padding=new Thickness(0),
        Foreground=SkinUI.Accent,Background=SkinUI.Soft,Margin=new Thickness(4),
        HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,
        ToolTip=saved?"取消收藏":"收藏到本机"
      };
      AutomationProperties.SetName(star,(saved?"取消收藏":"收藏")+"表情 "+(index+1));
      star.Click+=(s,e)=>StickerClick("star"+index);
      tile.Children.Add(picture);
      tile.Children.Add(new Border{
        IsHitTestVisible=false,Background=SkinUI.Soft,CornerRadius=new CornerRadius(5),
        Padding=new Thickness(5,2,5,2),Margin=new Thickness(5),HorizontalAlignment=HorizontalAlignment.Left,
        VerticalAlignment=VerticalAlignment.Bottom,
        Child=new TextBlock{Text=(index+1)+(item.Animated?"  GIF":""),FontSize=12,Foreground=SkinUI.Accent}
      });
      tile.Children.Add(star);
      return tile;
    }
  }
}
