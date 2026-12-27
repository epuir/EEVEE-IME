using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  // A saved snapshot never reopens the site or initializes a web view.
  internal sealed class TaskWebPreview:Window {
    readonly TaskBriefView overview;
    internal TaskWebPreview(string title,string text,byte[][] pictures):this(title,text,pictures,null,0,false,null,null){}
    internal TaskWebPreview(string title,string text,byte[][] pictures,TaskBrief brief,long captured,bool auto,
                            Action generate,Func<bool,bool> setAuto){
      Title="EEVEE · 本机快照";
      Configure(this);
      var layout=new DockPanel{Margin=new Thickness(16,12,16,16)};
      Content=layout;
      var header=new DockPanel{Margin=new Thickness(0,0,0,12)};
      DockPanel.SetDock(header,Dock.Top);layout.Children.Add(header);
      header.Children.Add(SkinUI.Mascot(38,10));
      var close=StitchWindow.Chip("TaskWebClose","关闭","关闭本机快照",Close);
      DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
      var labels=new StackPanel();
      labels.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,FontSize=16,TextTrimming=TextTrimming.CharacterEllipsis});
      string date=captured>0?new DateTime(captured,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm")+"   ·   ":"";
      labels.Children.Add(new TextBlock{Text=date+"本机快照   ·   原文只读",Foreground=SkinUI.Muted,FontSize=12});
      header.Children.Add(labels);
      var content=new TaskWebContent();
      content.Text.Text=text??"";
      foreach(var bytes in pictures??Array.Empty<byte[]>())content.AddSaved(bytes);
      content.Refresh();
      if(generate==null&&setAuto==null&&brief==null)layout.Children.Add(content);
      else{
        overview=new TaskBriefView(content,generate,setAuto);
        layout.Children.Add(overview);
        UpdateBrief(brief,false,null,auto);
      }
    }
    internal void UpdateBrief(TaskBrief brief,bool working,string error,bool auto)=>
      overview?.Update(brief,working,error,auto);

    internal static void Configure(Window window){
      window.Icon=SkinUI.Current.Buddy;window.Background=SkinUI.Paper;window.Foreground=SkinUI.Ink;
      window.UseLayoutRounding=true;window.FontFamily=new FontFamily("Microsoft YaHei UI");window.FontSize=14;
      var work=SystemParameters.WorkArea;
      window.Width=Math.Min(1040,work.Width-16);window.Height=Math.Min(760,work.Height-16);
      window.MinWidth=Math.Min(620,window.Width);window.MinHeight=Math.Min(410,window.Height);
      window.WindowStartupLocation=WindowStartupLocation.CenterOwner;
#if CHECK
      window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-5000;window.Top=-2500;
      window.ShowInTaskbar=false;window.ShowActivated=false;
#endif
    }
  }

  internal sealed class TaskWebContent:Grid {
    internal readonly TextBox Text=new TextBox{IsReadOnly=true,IsUndoEnabled=false,IsInactiveSelectionHighlightEnabled=true,
      TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(14),
      Foreground=SkinUI.Ink,Background=SkinUI.Paper,BorderBrush=SkinUI.Border,VerticalContentAlignment=VerticalAlignment.Top};
    readonly Action changed;
    readonly DockPanel gallery=new DockPanel{LastChildFill=true};
    readonly WrapPanel tiles=new WrapPanel();
    readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    readonly TextBlock count=new TextBlock{FontWeight=FontWeights.SemiBold};
    readonly TextBlock hint=new TextBlock{Foreground=SkinUI.Muted,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,6)};
    readonly List<CheckBox> checks=new List<CheckBox>();
    readonly Button files,paste,webCrop;
    readonly DockPanel viewer=new DockPanel{Background=SkinUI.Paper,Visibility=Visibility.Collapsed};
    readonly Image large=new Image{Stretch=Stretch.Uniform};
    readonly ScrollViewer canvas=new ScrollViewer();
    readonly TextBlock caption=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    readonly Button zoom;
    int revision,manual,serial;
    bool original;
    internal bool Busy{get;private set;}
    internal byte[][] Selected=>checks.Where(c=>c.IsChecked==true).Select(c=>(byte[])c.Tag).ToArray();
#if CHECK
    internal IReadOnlyList<CheckBox> TestChecks=>checks;
    internal void TestPaste(IDataObject data)=>Paste(data);
#endif

    internal TaskWebContent(Action changed=null,Action selectOnPage=null){
      this.changed=changed;
      ColumnDefinitions.Add(new ColumnDefinition());
      ColumnDefinitions.Add(new ColumnDefinition());
      Children.Add(Text);
      var box=new Border{Background=SkinUI.Wash,BorderBrush=SkinUI.Border,BorderThickness=new Thickness(1),
        CornerRadius=new CornerRadius(8),Padding=new Thickness(10),Child=gallery};
      SetColumn(box,1);Children.Add(box);
      DockPanel.SetDock(count,Dock.Top);gallery.Children.Add(count);
      if(changed!=null){
        var add=new WrapPanel{Margin=new Thickness(-3,4,0,0)};
        files=StitchWindow.Chip("TaskWebFiles","从本地添加图片","选择图片文件，添加后请勾选需要保存的图片",ChooseFiles);
        paste=StitchWindow.Chip("TaskWebPaste","粘贴图片","只在点击时读取剪贴板图片",()=>{
          try{Paste(Clipboard.GetDataObject());}catch{hint.Text="无法读取剪贴板，请重新复制后再试。";}
        });
        if(selectOnPage!=null){
          webCrop=StitchWindow.Chip("TaskWebSelect","从网页框选","返回当前网页，滚动到图片后手动框选，保留本次预览",selectOnPage);
          add.Children.Add(webCrop);
        }
        add.Children.Add(files);add.Children.Add(paste);
        DockPanel.SetDock(add,Dock.Top);gallery.Children.Add(add);
      }
      DockPanel.SetDock(hint,Dock.Top);gallery.Children.Add(hint);
      scroll.Content=tiles;gallery.Children.Add(scroll);

      var row=new DockPanel{Margin=new Thickness(0,0,0,6)};
      var close=StitchWindow.Chip("TaskWebCloseImage","返回预览","返回图文内容",CloseImage);
      zoom=StitchWindow.Chip("TaskWebZoom","实际大小","切换实际大小和适应窗口",()=>Zoom(!original));
      DockPanel.SetDock(close,Dock.Right);row.Children.Add(close);
      DockPanel.SetDock(zoom,Dock.Right);row.Children.Add(zoom);
      row.Children.Add(caption);
      DockPanel.SetDock(row,Dock.Top);viewer.Children.Add(row);
      canvas.Content=large;viewer.Children.Add(canvas);
      SetColumnSpan(viewer,2);Children.Add(viewer);
    }

    internal void Reset(){
      revision++;manual=serial=0;Busy=false;
      CloseImage();checks.Clear();tiles.Children.Clear();Text.Clear();scroll.ScrollToTop();
    }
    internal void Refresh(){
      bool showText=!string.IsNullOrWhiteSpace(Text.Text);
      ColumnDefinitions[0].Width=showText?new GridLength(1,GridUnitType.Star):new GridLength(0);
      ColumnDefinitions[1].Width=changed!=null||tiles.Children.Count>0?new GridLength(1,GridUnitType.Star):new GridLength(0);
      Text.Margin=new Thickness(0,0,ColumnDefinitions[1].Width.Value>0?12:0,0);
      if(changed==null){
        count.Text="已保存图片  ·  "+tiles.Children.Count+" 张";hint.Text="点击缩略图查看大图。";
        return;
      }
      var chosen=Selected;
      foreach(var check in checks)check.IsEnabled=check.IsChecked==true||chosen.Length<TaskMaterial.MaxPictures;
      files.IsEnabled=paste.IsEnabled=!Busy&&manual<TaskMaterial.MaxPictures;
      if(webCrop!=null)webCrop.IsEnabled=files.IsEnabled;
      count.Text="图片  ·  共 "+checks.Count+" 张    已选 "+chosen.Length+" / "+TaskMaterial.MaxPictures+
        (chosen.Length==0?"":"   ·   "+Math.Ceiling(chosen.Sum(b=>b.Length)/1024d)+" KB");
      hint.Text=Busy?"正在处理图片…":checks.Count==0?"未自动识别到图片。点「从网页框选」，滚到图片所在位置后框选。":
        chosen.Length==TaskMaterial.MaxPictures?"已选满。取消勾选后可换图。":
        "点击图片可放大。"+(checks.Count-manual>=TaskWebImages.PreviewLimit?"自动预览已满。":"")+"若只截到局部，可从网页框选补充。";
      changed();
    }
    static BitmapSource Decode(byte[] bytes,bool small){
      var image=new BitmapImage();
      using(var stream=new MemoryStream(bytes,false)){
        image.BeginInit();image.StreamSource=stream;image.CacheOption=BitmapCacheOption.OnLoad;
        image.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
        if(small)image.DecodePixelWidth=144;
        image.EndInit();image.Freeze();
      }
      return image;
    }
    internal void AddSaved(byte[] jpeg){
      BitmapSource thumbnail=null;
      if(jpeg!=null){
        try{thumbnail=Decode(jpeg,true);}
        catch(Exception e)when(e is IOException||e is NotSupportedException||e is ArgumentException||e is FormatException){}
      }
      // Keep the original numbering even if one encrypted attachment is missing.
      if(thumbnail!=null){Add(jpeg,thumbnail,false);return;}
      tiles.Children.Add(new Border{Width=124,Height=110,CornerRadius=new CornerRadius(6),Background=SkinUI.Paper,
        Margin=new Thickness(0,0,6,6),Child=new TextBlock{Text="图片 "+(++serial)+" 不可用",Foreground=SkinUI.Muted,
        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,FontSize=12}});
    }
    internal void AddPage(AttachedPicture picture)=>Add(picture.Jpeg,picture.Thumbnail,false);
    internal void AddCrop(AttachedPicture picture){
      if(Busy||manual>=TaskMaterial.MaxPictures||picture==null)return;
      Add(picture.Jpeg,picture.Thumbnail,true,"框选图 ");
      Refresh();scroll.ScrollToBottom();
    }
    void Add(byte[] jpeg,BitmapSource thumb,bool local,string prefix=null){
      int index=++serial;
      string label=(prefix??(local?"本地图片 ":"图片 "))+index;
      var image=new Image{Width=110,Height=80,Stretch=Stretch.Uniform,Source=thumb};
      var open=new Button{Name="TaskWebImage"+index,Content=image,ToolTip="放大"+label,Padding=new Thickness(2),
        Background=SkinUI.Paper,BorderThickness=new Thickness(0)};
      AutomationProperties.SetName(open,"放大"+label);
      open.Click+=(s,e)=>{
        try{
          var full=Decode(jpeg,false);large.Source=full;
          caption.Text=label+"   ·   "+full.PixelWidth+" × "+full.PixelHeight;
          Zoom(false);viewer.Visibility=Visibility.Visible;gallery.IsEnabled=Text.IsEnabled=false;
        }catch{hint.Text="图片无法放大，请重新读取。";}
      };
      var card=new StackPanel();card.Children.Add(open);
      var tile=new Border{Child=card,CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1),
        BorderBrush=SkinUI.Border,Background=SkinUI.Paper,Padding=new Thickness(4),Margin=new Thickness(0,0,6,6)};
      if(changed!=null){
        var line=new DockPanel{Margin=new Thickness(2,5,0,0)};
        var pick=new CheckBox{Tag=jpeg,Content=label,FontSize=12,Foreground=SkinUI.Ink,VerticalAlignment=VerticalAlignment.Center};
        if(local){
          manual++;
          var drop=StitchWindow.Chip("TaskWebDrop"+index,"×","移除此图片",()=>{
            checks.Remove(pick);tiles.Children.Remove(tile);manual--;Refresh();
          });
          drop.Padding=new Thickness(4,0,4,0);drop.Margin=new Thickness(0);
          DockPanel.SetDock(drop,Dock.Right);line.Children.Add(drop);
        }
        line.Children.Add(pick);card.Children.Add(line);checks.Add(pick);
        RoutedEventHandler select=(s,e)=>{
          if(Selected.Length>TaskMaterial.MaxPictures){pick.IsChecked=false;return;}
          tile.Background=pick.IsChecked==true?SkinUI.Selected:SkinUI.Paper;Refresh();
        };
        pick.Checked+=select;pick.Unchecked+=select;
      }else card.Children.Add(new TextBlock{Text=label,FontSize=12,Foreground=SkinUI.Muted,Margin=new Thickness(3,3,0,0)});
      tiles.Children.Add(tile);
    }
    void CloseImage(){
      viewer.Visibility=Visibility.Collapsed;large.Source=null;gallery.IsEnabled=Text.IsEnabled=true;
    }
    void Zoom(bool actual){
      original=actual;zoom.Content=actual?"适应窗口":"实际大小";
      canvas.HorizontalScrollBarVisibility=canvas.VerticalScrollBarVisibility=actual?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
      large.Stretch=actual?Stretch.None:Stretch.Uniform;
      canvas.ScrollToHome();
    }
    void ChooseFiles(){
      int version=revision;
      var picker=new Microsoft.Win32.OpenFileDialog{Title="添加快照图片",Filter=AttachedPicture.Filter,Multiselect=true};
      if(picker.ShowDialog(Window.GetWindow(this))==true&&revision==version)ReadFiles(picker.FileNames);
    }
    void Paste(IDataObject data){
      if(Busy)return;
      if(!AttachedPicture.CanPaste(data)){hint.Text="剪贴板中没有可用的图片。";return;}
      if(data.GetDataPresent(DataFormats.FileDrop,false)&&data.GetData(DataFormats.FileDrop,false) is string[] paths&&paths.Any(AttachedPicture.IsImagePath)){
        ReadFiles(paths.Where(AttachedPicture.IsImagePath).ToArray());return;
      }
      try{AddLocal(AttachedPicture.Paste(data,TaskMaterial.MaxPictures-manual));}
      catch(InvalidOperationException ex){hint.Text=ex.Message;}
    }
    async void ReadFiles(string[] paths){
      if(Busy)return;
      if(paths.Length>TaskMaterial.MaxPictures-manual){hint.Text="最多添加 "+TaskMaterial.MaxPictures+" 张本地图片，请先移除部分图片。";return;}
      int version=revision;
      Busy=true;Refresh();
      try{
        var items=await Task.Run(()=>paths.Select(p=>AttachedPicture.Read(new[]{p},1).Single()).ToArray());
        if(revision==version){Busy=false;AddLocal(items);}
      }catch(Exception ex){
        if(revision!=version)return;
        Busy=false;Refresh();hint.Text=ex is InvalidOperationException?ex.Message:"无法读取图片，请检查文件。";
      }
    }
    void AddLocal(AttachedPicture[] items){
      foreach(var item in items)Add(item.Jpeg,item.Thumbnail,true);
      Refresh();scroll.ScrollToBottom();
    }
  }
}
