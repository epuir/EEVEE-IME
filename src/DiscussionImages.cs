using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal sealed partial class DiscussionWindow {
    readonly List<AttachedPicture> pictures=new List<AttachedPicture>();
    bool HasFiles=>pictures.Count>0||files.Count>0;
    bool ViewingPicture=>Find<Border>("PictureViewer").Visibility==Visibility.Visible;
    // Text and code share the paperclip with images. Keep them available
    // even when this draft has no authorized image recipient.
    const string TextOnly="当前模型仅支持文字。可在「AI 能力」选择识图助手。";
    const string NavigationOnly="网址导航只接受文字，请在独立聊天中添加图片。";
    string PictureIssue(Discussion turn,bool verifyGrant){
      if(turn.Navigation)return NavigationOnly;
      var model=turn.Recipient;
      if(model==null||model!=effortModel||recipientCurrent?.Invoke()==false)return "当前模型已切换，请重新打开聊天。";
      if(!model.SupportsPictures)return TextOnly;
      // Resolve only on an attachment action, never on each keystroke.
      // The dispatcher checks the grant again before sending the request.
      if(verifyGrant&&model.ExplicitReader){
        try{
          if(ProviderSettings.ResolveVision(model)?.Has(ModelFeatures.DirectPictures)==true)return null;
        }catch(Exception ex)when(ex is InvalidOperationException||ex is ArgumentException||
                                  ex is IOException||ex is UnauthorizedAccessException){}
        return "识图助手授权已失效，请在「AI 能力」重新选择并授权。";
      }
      return null;
    }
    bool CheckPictures(Discussion turn){
      var issue=PictureIssue(turn,true);
      if(issue==null)return true;
      notice.Text=issue;
      return false;
    }
    bool CanAddPictures(int count,Discussion turn=null){
      if(count==0)return true;
      if(!CheckPictures(turn??draftParent??last))return false;
      if(count<=AttachedPicture.MaxCount-pictures.Count)return true;
      notice.Text="每条消息最多添加 "+AttachedPicture.MaxCount+" 张图片，请分开发送。";return false;
    }
    static bool IsAttachment(IDataObject data){
      try{return data.GetDataPresent(DataFormats.FileDrop)||AttachedPicture.CanPaste(data);}
      catch{return false;}
    }
    bool PasteClipboardPictures(){
      if(input.IsReadOnly)return false;
      try{return PastePictures(Clipboard.GetDataObject());}
      catch{return false;} // Let the normal paste command retry a busy clipboard.
    }
    bool PastePictures(IDataObject data){
      try{
        if(data==null||!AttachedPicture.CanPaste(data))return false;
        // Some editors publish a bitmap alongside copied text. Preserve
        // ordinary text paste without turning file paths into messages.
        if(PictureIssue(draftParent??last,false)!=null&&data.GetDataPresent(DataFormats.UnicodeText)&&
           !data.GetDataPresent(DataFormats.FileDrop))return false;
        if(!attach.IsEnabled){
          if(last.Navigation)notice.Text=NavigationOnly;
          else if(reading)notice.Text="正在读取文件，请稍后再粘贴图片。";
          return true;
        }
        if(!CanAddPictures(1))return true;
        if(data.GetDataPresent(DataFormats.FileDrop,false)&&data.GetData(DataFormats.FileDrop,false) is string[] paths){
          // A paste is for images only. Other clipboard file formats may
          // refer to unrelated documents. Mixed drops are handled separately.
          var images=paths.Where(AttachedPicture.IsImagePath).ToArray();
          if(images.Length>0){_=AddFiles(images);return true;}
        }
        var added=AttachedPicture.Paste(data,AttachedPicture.MaxCount-pictures.Count);
        pictures.AddRange(added);
        RenderFiles();
      }catch(InvalidOperationException ex){notice.Text=ex.Message;}
       catch(Exception){notice.Text="无法读取图片，请重新复制或选择文件。";}
      return true;
    }
    void RenderPictures(WrapPanel strip,IList<AttachedPicture> items,bool draft){
      for(int i=0;i<items.Count;i++){
        var picture=items[i];
        string label="图片 "+(i+1);
        var thumb=new Image{Source=picture.Thumbnail,Width=56,Height=46,Stretch=Stretch.Uniform};
        var open=new Button{Content=thumb,ToolTip="预览"+label,Padding=new Thickness(4)};
        AutomationProperties.SetName(open,"预览"+label);
        open.Click+=(s,e)=>ShowPicture(picture,label);
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        row.Children.Add(open);
        if(draft){
          var remove=new Button{Content="×",ToolTip="移除"+label,FontSize=15,Padding=new Thickness(3,3,6,3)};
          AutomationProperties.SetName(remove,"移除"+label);
          remove.Click+=(s,e)=>{pictures.Remove(picture);RenderFiles();input.Focus();};
          row.Children.Add(remove);
        }
        strip.Children.Add(new Border{Child=row,Background=SkinUI.Soft,CornerRadius=new CornerRadius(7),Margin=new Thickness(0,0,5,4)});
      }
    }
    void ShowPicture(AttachedPicture picture,string label){
      if(closed||pending!=null||reading)return;
      using(var stream=new MemoryStream(picture.Jpeg,false)){
        var frame=BitmapFrame.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
        Find<Image>("FullPicture").Source=frame;
        Find<TextBlock>("PictureTitle").Text=label+"   ·   "+frame.PixelWidth+" × "+frame.PixelHeight;
      }
      Find<FrameworkElement>("Composer").IsEnabled=history.IsEnabled=false;
      Find<Border>("PictureViewer").Visibility=Visibility.Visible;
      Find<Button>("ClosePicture").Focus();
    }
    void ClosePicture(){
      Find<Border>("PictureViewer").Visibility=Visibility.Collapsed;
      Find<Image>("FullPicture").Source=null;
      Find<FrameworkElement>("Composer").IsEnabled=history.IsEnabled=true;
      input.Focus();
    }
    // Reuse is explicit. A later text-only question never resends a picture.
    void OfferPictures(DockPanel heading,Discussion turn){
      if(PictureIssue(turn,true)!=null)return;
      var use=new Button{Name="ReusePictures",Content="用图追问",ToolTip="将本轮图片放回输入框，确认发送后再交给当前模型",
        Background=SkinUI.Soft,Foreground=SkinUI.Accent,Padding=new Thickness(9,3,9,3),Margin=new Thickness(0,0,5,0)};
      DockPanel.SetDock(use,Dock.Right);heading.Children.Add(use);
      use.Click+=(s,e)=>{
        if(closed||!attach.IsEnabled)return;
        // A room can show answers from several apps within a single task.
        // Never redirect a populated draft to another answer or app.
        if((draftParent??last).Id!=turn.Id&&HasDraft){
          notice.Text="已保留当前草稿。清空后可用这组图追问原消息。";return;
        }
        var add=turn.Pictures.Where(p=>!pictures.Contains(p)).ToArray();
        if(!CanAddPictures(add.Length,turn))return;
        draftParent=last.Id==turn.Id?null:turn;
        pictures.AddRange(add);RenderFiles();
        input.Focus();
      };
    }
  }
}
