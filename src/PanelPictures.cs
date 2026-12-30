using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal partial class PanelApp {
    readonly List<AttachedPicture> panelPictures=new List<AttachedPicture>();
    int pictureSession;
    bool readingPictures,manualPictures;
    Native.Target pictureTarget;
    CheckBox PictureShot=>Get<CheckBox>("PanelPictureShot");
    StackPanel PictureList=>Get<StackPanel>("PanelPictures");
    bool VisualCommand=>!closing&&!transferring&&currentPage=="Compose"&&WritingMode&&panelStickers==null&&
      target?.Embedded==null&&target?.Field!=FieldKind.Address&&target?.Field!=FieldKind.Protected;
    bool CanAttachPictures=>VisualCommand&&profile.SupportsPictures;
    bool PanelWithShot=>target!=null&&VisualCommand&&ShotEnabled(profile)&&(!manualPictures||PictureShot.IsChecked==true);

    void InitPanelPictures(){
      Window.IsVisibleChanged+=(s,e)=>{
        if(Window.IsVisible)return;
        if(manualPictures)pending?.Cancel();
        ClearPanelPictures();
      };
      Window.PreviewKeyDown+=(s,e)=>{
        if(e.Key!=Key.V||Keyboard.Modifiers!=ModifierKeys.Control||!keys.IsKeyboardFocusWithin||!CanAttachPictures)return;
        try{if(PastePanelPictures(Clipboard.GetDataObject()))e.Handled=true;}
        catch(System.Runtime.InteropServices.ExternalException){e.Handled=true;Note("剪贴板正忙，请重试。");}
      };
      DataObject.AddPastingHandler(keys,(s,e)=>{if(PastePanelPictures(e.DataObject))e.CancelCommand();});
      var compose=Get<Grid>("Compose");
      compose.AllowDrop=true;compose.Background=Brushes.Transparent;
      compose.PreviewDragOver+=(s,e)=>{
        if(!CanAttachPictures||!AttachedPicture.CanPaste(e.Data))return;
        e.Handled=true;e.Effects=busy||readingPictures?DragDropEffects.None:DragDropEffects.Copy;
      };
      compose.PreviewDrop+=(s,e)=>{
        if(PastePanelPictures(e.Data)){e.Handled=true;e.Effects=DragDropEffects.Copy;}
      };
      On("PanelAddPicture",()=>{
        if(!CanAttachPictures||busy||readingPictures)return;
        int session=pictureSession;
        var picker=new Microsoft.Win32.OpenFileDialog{Title="给 AI 指令添加图片",Filter=AttachedPicture.Filter,
          Multiselect=true,CheckFileExists=true};
        try{
          if(picker.ShowDialog(Window)==true&&session==pictureSession&&CanAttachPictures)ReadPanelPictures(picker.FileNames);
        }catch(Exception){Note("图片选择失败，请重试或直接粘贴。");}
        FocusKeys();
      });
      PictureShot.Click+=(s,e)=>{
        // Picking a file deactivates the panel. Only an explicit opt-in
        // can re-arm a capture, and only for the initial input field.
        if(PictureShot.IsChecked==true){
          if(!PanelWithShot||target!=pictureTarget||WindowShot.ForPanel(target,hwnd)==null){
            PictureShot.IsChecked=false;
            Note("原窗口已变化，未开启截图。");FocusKeys();return;
          }
          commandTarget=target;
        }
        Refresh();FocusKeys();
      };
      On("PanelPictureSend",()=>{
        if(!CanAttachPictures||busy||readingPictures)return;
        FocusKeys();
        if(keys.Text.TrimEnd().EndsWith(">",StringComparison.Ordinal))Refresh(true,true);
        else{
          panelSubmitting=true;
          try{keys.AppendText(">");keys.CaretIndex=keys.Text.Length;}
          finally{panelSubmitting=false;}
        }
      });
    }
    void ClearPanelPictures(){
      ++pictureSession;
      readingPictures=manualPictures=false;pictureTarget=null;
      panelPictures.Clear();PictureList.Children.Clear();
      PictureShot.IsChecked=false;
      Show("PanelPictureBar",false);Show("PanelAddPicture",false);
    }
    void UpdatePanelPictures(){
      if(!CanAttachPictures||(pictureTarget!=target&&(readingPictures||manualPictures)))ClearPanelPictures();
      if(!CanAttachPictures)return;
      bool editable=!busy&&!readingPictures;
      Show("PanelAddPicture",true);
      B("PanelAddPicture").IsEnabled=editable&&panelPictures.Count<AttachedPicture.MaxCount;
      Label("PanelPictureCount").Text=readingPictures?"读取中…":panelPictures.Count==0?"图片":
        "图片 "+panelPictures.Count+"/"+AttachedPicture.MaxCount;
      bool allowShot=target!=null&&ShotEnabled(profile);
      Show("PanelPictureBar",panelPictures.Count>0||manualPictures&&allowShot);
      Show("PanelPictureShot",manualPictures&&allowShot);
      Get<Border>("PanelPictureBar").IsEnabled=editable;
    }
    bool PastePanelPictures(IDataObject data){
      if(!CanAttachPictures||!AttachedPicture.CanPaste(data))return false;
      if(busy||readingPictures){Note("请等待本次处理完成。");return true;}
      try{
        if(data.GetDataPresent(DataFormats.FileDrop,false)&&data.GetData(DataFormats.FileDrop,false) is string[] paths&&
           paths.Any(AttachedPicture.IsImagePath))ReadPanelPictures(paths);
        else AddPanelPictures(AttachedPicture.Paste(data,AttachedPicture.MaxCount-panelPictures.Count));
      }catch(InvalidOperationException ex){Note(ex.Message);}
       catch(Exception){Note("读取图片失败，请重试。");}
      return true;
    }
    async void ReadPanelPictures(string[] paths){
      int session=pictureSession,remaining=AttachedPicture.MaxCount-panelPictures.Count;
      pictureTarget=target;
      readingPictures=true;UpdatePanelPictures();
      AttachedPicture[] images=null;
      try{images=await Task.Run(()=>AttachedPicture.Read(paths,remaining));}
      catch(InvalidOperationException ex){if(session==pictureSession)Note(ex.Message);}
      catch(Exception){if(session==pictureSession)Note("读取图片失败，请重试。");}
      if(session!=pictureSession||closing)return;
      readingPictures=false;
      if(images!=null&&CanAttachPictures&&target==pictureTarget)AddPanelPictures(images);
      else UpdatePanelPictures();
    }
    void AddPanelPictures(AttachedPicture[] images){
      if(images.Length==0)return;
      manualPictures=true;pictureTarget=target;
      PictureShot.IsChecked=false;
      panelPictures.AddRange(images);
      RenderPanelPictures();
    }
    void RenderPanelPictures(){
      PictureList.Children.Clear();
      foreach(var picture in panelPictures){
        int index=PictureList.Children.Count+1;
        var preview=new ToolTip();
        var image=new Image{Source=picture.Thumbnail,Stretch=Stretch.Uniform,Width=57,Height=44,ToolTip=preview};
        AutomationProperties.SetName(image,"图片 "+index);
        preview.Opened+=(s,e)=>{
          using(var stream=new MemoryStream(picture.Jpeg,false)){
            var thumb=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            preview.Content=new Image{Source=thumb,MaxWidth=480,MaxHeight=350,StretchDirection=StretchDirection.DownOnly};
          }
        };
        preview.Closed+=(s,e)=>preview.Content=null;
        var remove=new Button{Content="×",FontSize=15,Width=21,Height=23,Padding=new Thickness(0),
          VerticalAlignment=VerticalAlignment.Top,ToolTip="移除图片 "+index};
        AutomationProperties.SetName(remove,(string)remove.ToolTip);
        remove.Click+=(s,e)=>{
          if(!busy&&!readingPictures&&panelPictures.Remove(picture)){
            if(panelPictures.Count==0)PictureShot.IsChecked=false;
            RenderPanelPictures();
          }
        };
        var tile=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,5,0)};
        tile.Children.Add(image);tile.Children.Add(remove);PictureList.Children.Add(tile);
      }
      Refresh();FocusKeys();
    }
  }
}
