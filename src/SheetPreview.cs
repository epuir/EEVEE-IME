using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  // The view holds the proposed cells, never a workbook or COM object. The
  // capture owner must verify the destination again when applying the edit.
  internal static class SheetPreview {
    internal sealed class Destination {
      internal SheetGrid Grid;
      internal string Sheet,Reason;
      internal int Row,Column,Occupied;
      internal Func<Task> Apply;
      internal Func<bool,Task> ApplyArt;
      internal bool Writable=>Grid!=null&&(Apply!=null||Grid.IsArt&&ApplyArt!=null)&&Row>0&&Column>0&&Occupied>=0;
      internal string Cell(int r,int c)=>SheetCommand.Column(Math.Max(Column,1)+c)+(Math.Max(Row,1)+r);
    }
    static TextBlock Label(string text,double size,Brush color)=>new TextBlock{
      Text=text,FontSize=size,Foreground=color,VerticalAlignment=VerticalAlignment.Center,
      TextTrimming=TextTrimming.CharacterEllipsis
    };
    internal static Window Create(SheetGrid grid,string sheet,int row,int column,int occupied,Func<Task> apply,Action release,
      Func<Task<Destination>> reselect=null,string reason=null,Action<string> copyText=null,
      string[] labels=null,Func<int,Task<Destination>> select=null,Func<bool,Task> applyArt=null){
      if(copyText==null)copyText=Clipboard.SetText;
      var current=new Destination{Grid=grid,Sheet=sheet,Row=row,Column=column,Occupied=occupied,Apply=apply,ApplyArt=applyArt};
      int count=select!=null&&labels?.Length>1?Math.Min(5,labels.Length):0,index=0;
      var work=SystemParameters.WorkArea;
      double width=Math.Min(work.Width-20,grid.IsArt?760:Math.Max(700,(grid.Formulas>0?146:122)*grid.Columns+112));
      double height=Math.Min(work.Height-20,grid.IsArt?700:Math.Max(460,36*grid.Rows+304)+(count>0?48:0));
      var window=new Window{
        Title="EEVEE · 表格预览",WindowStartupLocation=WindowStartupLocation.CenterScreen,
        Width=Math.Min(1000,width),Height=Math.Min(700,height),MinWidth=Math.Min(550,width),MinHeight=Math.Min(count>0?460:406,height),
        ShowActivated=false,UseLayoutRounding=true,Background=SkinUI.Paper,Foreground=SkinUI.Ink,
        FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14
      };
      window.SetResourceReference(Window.IconProperty,"SkinIcon");
      NameScope.SetNameScope(window,new NameScope());
      InputMethod.SetIsInputMethodEnabled(window,false);
      void Register(string name,FrameworkElement element){
        element.Name=name;window.RegisterName(name,element);
      }
      var main=new DockPanel{Margin=new Thickness(18,14,18,15)};
      window.Content=main;
      void Place(UIElement element,Dock dock){
        DockPanel.SetDock(element,dock);
        main.Children.Add(element);
      }
      var head=new DockPanel{Margin=new Thickness(0,0,0,14)};
      Place(head,Dock.Top);
      head.Children.Add(SkinUI.Mascot(46,11));
      var summary=Label("",13,SkinUI.Accent);
      Register("SheetSummary",summary);
      var stats=new Border{Background=SkinUI.Soft,CornerRadius=new CornerRadius(9),
        VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(12,7,12,7),Child=summary};
      DockPanel.SetDock(stats,System.Windows.Controls.Dock.Right);
      head.Children.Add(stats);
      var heading=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)};
      head.Children.Add(heading);
      var title=Label("表格预览",19,SkinUI.Ink);
      title.FontWeight=FontWeights.SemiBold;
      heading.Children.Add(title);
      var location=Label("",13,SkinUI.Muted);
      Register("Destination",location);heading.Children.Add(location);

      var buttonStyle=Application.Current?.MainWindow?.TryFindResource(typeof(Button)) as Style;
      var options=new Button[count];
      if(count>0){
        var strip=new UniformGrid{Rows=1,Columns=count,Margin=new Thickness(-3,0,-3,10)};
        Place(strip,Dock.Top);
        for(int i=0;i<count;i++){
          var label=string.IsNullOrWhiteSpace(labels[i])?"方案 "+(i+1):labels[i].Trim();
          var content=new DockPanel();
          var badge=Label((i+1).ToString(),12,SkinUI.Accent);badge.TextAlignment=TextAlignment.Center;
          content.Children.Add(new Border{Background=Brushes.White,Width=21,Height=21,CornerRadius=new CornerRadius(6),
            Margin=new Thickness(0,0,7,0),Child=badge});
          content.Children.Add(Label(label,13,SkinUI.Ink));
          var option=new Button{Style=buttonStyle,Content=content,Padding=new Thickness(8,6,8,6),
            Margin=new Thickness(3,0,3,0),Cursor=Cursors.Hand,ToolTip=label+"  ·  按 "+(i+1)+" 切换"};
          AutomationProperties.SetName(option,"方案 "+(i+1)+" "+label);
          Register("SheetOption"+(i+1),option);strip.Children.Add(option);options[i]=option;
        }
      }
      var address=Label("",13,SkinUI.Accent);
      Register("CellAddress",address);
      address.TextAlignment=TextAlignment.Center;address.FontWeight=FontWeights.SemiBold;
      var bar=new DockPanel();
      bar.Children.Add(new Border{Width=100,Background=SkinUI.Soft,Child=address});
      var fx=Label("ƒx",15,SkinUI.Muted);fx.Margin=new Thickness(12,0,10,0);
      bar.Children.Add(fx);
      Button BarAction(string name,string text){
        var button=new Button{Style=buttonStyle,Content=text,Foreground=SkinUI.Accent,FontSize=12,Cursor=Cursors.Hand,
          VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,3,4,0),Padding=new Thickness(7,4,7,4)};
        Register(name,button);DockPanel.SetDock(button,Dock.Right);bar.Children.Add(button);
        return button;
      }
      var copyFormula=BarAction("CopyFormula","复制公式");
      var expand=BarAction("ExpandCell","展开");
      var detail=new TextBox{
        IsReadOnly=true,IsUndoEnabled=false,IsReadOnlyCaretVisible=true,
        VerticalContentAlignment=VerticalAlignment.Center,FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),
        BorderThickness=new Thickness(0),Foreground=SkinUI.Ink,Background=Brushes.Transparent,Padding=new Thickness(0,4,7,4)
      };
      Register("CellText",detail);
      AutomationProperties.SetName(detail,"选中单元格原文或公式");
      bar.Children.Add(detail);
      var display=new Border{Background=Brushes.White,BorderThickness=new Thickness(1),Child=bar,
        Height=36,Margin=new Thickness(0,0,0,9)};
      display.SetResourceReference(Border.BorderBrushProperty,"HubRule");
      Place(display,Dock.Top);
      bool expanded=false;
      void ResizeDetail(){
        detail.TextWrapping=expanded?TextWrapping.Wrap:TextWrapping.NoWrap;
        detail.VerticalContentAlignment=expanded?VerticalAlignment.Top:VerticalAlignment.Center;
        detail.VerticalScrollBarVisibility=expanded?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden;
        display.Height=expanded?Math.Max(68,Math.Min(148,window.ActualHeight-345)):36;
        expand.Content=expanded?"收起":"展开";
      }
      window.SizeChanged+=(_,e)=>{if(expanded&&e.HeightChanged)ResizeDetail();};
      expand.Click+=(_,e)=>{expanded=!expanded;ResizeDetail();detail.ScrollToHome();};
      var footer=new StackPanel();
      Place(footer,Dock.Bottom);
      var notice=Label("",13,SkinUI.Muted);
      notice.TextWrapping=TextWrapping.Wrap;notice.MaxHeight=46;notice.Margin=new Thickness(0,10,0,9);
      AutomationProperties.SetLiveSetting(notice,AutomationLiveSetting.Polite);
      Register("SheetStatus",notice);footer.Children.Add(notice);
      var check=new CheckBox{
        Foreground=SkinUI.Accent,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,0,11),
        Style=Application.Current?.MainWindow?.TryFindResource(typeof(CheckBox)) as Style};
      Register("AllowOverwrite",check);footer.Children.Add(check);
      var square=new CheckBox{Content="调整为方格（影响所在整行和整列）",Foreground=SkinUI.Ink,
        VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,0,11),Style=check.Style};
      Register("SquareCells",square);footer.Children.Add(square);
      var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
      footer.Children.Add(actions);
      Button Add(string name,string text,bool primary=false){
        var button=new Button{Content=text,MinWidth=80,Padding=new Thickness(14,8,14,8),
          Margin=new Thickness(8,0,0,0),Cursor=Cursors.Hand,
          Style=Application.Current?.MainWindow?.TryFindResource(primary?(object)"primary":typeof(Button)) as Style};
        if(!primary)button.Background=SkinUI.Soft;
        Register(name,button);actions.Children.Add(button);
        return button;
      }
      var cancel=Add("CancelSheet","关闭");
      var copy=Add("CopySheet","复制表格",!current.Writable&&reselect==null);
      var choose=Add("ReselectSheet","重新选择位置");
      const string instructions="先在原表格窗口单击起始单元格，再回到这里点「重新选择位置」。";
      choose.ToolTip=instructions+"只更新预览，不会写入。";
      choose.Visibility=reselect==null?Visibility.Collapsed:Visibility.Visible;
      choose.MinWidth=120;
      var write=Add("WriteSheet","写入表格",true);
      // Do not shift the write button into the path of a double-click on reselect.
      write.Visibility=current.Writable||reselect!=null||count>0?Visibility.Visible:Visibility.Collapsed;
      bool busy=false,closed=false;
      FrameworkElement view=null;
      bool Allowed()=>current.Writable&&!busy&&!closed&&(current.Occupied==0||check.IsChecked==true);
      void Update(){
        check.IsEnabled=square.IsEnabled=!busy&&current.Writable;
        for(int i=0;i<options.Length;i++){
          var option=options[i];
          option.IsEnabled=!busy;
          option.FontWeight=i==index?FontWeights.SemiBold:FontWeights.Normal;
          option.BorderBrush=i==index?SkinUI.Accent:Brushes.Transparent;
          option.Background=i==index?SkinUI.Selected:SkinUI.Soft;
          AutomationProperties.SetItemStatus(option,i==index?"已选中":"");
        }
        copyFormula.IsEnabled=expand.IsEnabled=!busy;
        copy.IsEnabled=cancel.IsEnabled=choose.IsEnabled=!busy;
        write.IsEnabled=Allowed();
      }
      void Status(string text,bool error=false){
        notice.Text=text;notice.ToolTip=text;notice.Foreground=error?SkinUI.Accent:SkinUI.Muted;
      }
      void Describe(string message=null){
        string start=current.Cell(0,0),range=start;
        var data=current.Grid;
        if(data.Rows*data.Columns>1)range+=":"+current.Cell(data.Rows-1,data.Columns-1);
        title.Text=data.IsArt?"像素画预览":"表格预览";
        summary.Text=data.Rows+" 行 × "+data.Columns+" 列"+(data.IsArt?"":"   ·   "+data.Formulas+" 个公式");
        location.Text=current.Writable?range+"   ·   "+current.Sheet:"未定位选区   ·   从 "+start+" 开始预览";
        location.ToolTip=location.Text;
        check.IsChecked=false;
        square.IsChecked=false;
        square.Visibility=data.IsArt&&current.Writable&&current.ApplyArt!=null?Visibility.Visible:Visibility.Collapsed;
        bool overwrite=current.Writable&&current.Occupied>0;
        check.Visibility=overwrite?Visibility.Visible:Visibility.Collapsed;
        check.Content=overwrite?"确认覆盖范围内已有内容的 "+current.Occupied+" 个单元格":"";
        if(current.Writable)Status((message??"")+(data.IsArt?"将写入颜色和方块，默认保留行高和列宽。":
          overwrite?"请核对写入范围和公式。":"确认后写入所示范围，不自动保存工作簿。"));
        else if(reselect!=null)Status((string.IsNullOrWhiteSpace(message)?"":message+"\n")+instructions);
        else Status(message??"无法直接写入。复制后单击起始单元格，再按 Ctrl + V 粘贴。");
        Update();
      }
      void Unbind(string message){
        current=new Destination{Grid=current.Grid,Row=current.Row,Column=current.Column};
        Describe(message);
      }
      check.Checked+=(_,e)=>Update();check.Unchecked+=(_,e)=>Update();
      window.Closing+=(_,e)=>{if(busy)e.Cancel=true;};
      window.Closed+=(_,e)=>{closed=true;release?.Invoke();};
      window.PreviewKeyDown+=async (_,e)=>{
        if(e.Key==Key.Escape&&!busy){e.Handled=true;window.Close();}
        if(e.Key==Key.Enter&&write.IsKeyboardFocusWithin)e.Handled=true;
        int key=CommandChoice.Index(e.Key);
        if(key>=0&&key<count&&Keyboard.Modifiers==ModifierKeys.None){
          e.Handled=true;
          if(!e.IsRepeat)await Switch(key);
        }
      };
      cancel.Click+=(_,e)=>{if(!busy&&!closed)window.Close();};
      copyFormula.Click+=(_,e)=>{
        if(busy||closed||current.Grid.IsArt||!detail.Text.StartsWith("=",StringComparison.Ordinal))return;
        try{
          copyText(detail.Text);
          Status("已复制 "+address.Text+" 的完整公式，共 "+detail.Text.Length+" 个字符。");
        }catch(System.Runtime.InteropServices.ExternalException){Status("剪贴板正忙，请重试。",true);}
      };
      copy.Click+=(_,e)=>{
        if(busy||closed)return;
        try{
          copyText(current.Grid.Tsv);
          Status(current.Grid.IsArt?"已复制整幅方块图。要写入单元格底色，请使用「写入表格」。":
            current.Grid.Formulas>0?"已复制。公式按 "+current.Cell(0,0)+" 起算，粘贴到其他位置前请核对引用。":
            "已复制。单击目标起始单元格，再按 Ctrl + V 粘贴。");
        }catch(System.Runtime.InteropServices.ExternalException){Status("剪贴板正忙，请重试。",true);}
      };
      write.Click+=async (_,e)=>{
        if(!Allowed())return;
        busy=true;write.Content="正在写入…";Update();
        try{
          if(current.Grid.IsArt&&current.ApplyArt!=null)await current.ApplyArt(square.IsChecked==true);
          else await current.Apply();
        }
        catch(Exception ex){
          Unbind(ex.Message);return;
        }finally{busy=false;write.Content="写入表格";Update();}
        if(!closed)window.Close();
      };
      void ShowGrid(Destination next){
        var data=next.Grid;
        var table=data.IsArt?null:BuildTable(data,Math.Max(1,next.Row),Math.Max(1,next.Column));
        FrameworkElement shown=table;
        if(data.IsArt)shown=BuildArt(data);
        if(view!=null){
          main.Children.Remove(view);
          window.UnregisterName(view.Name);
        }
        current=next;view=shown;
        Register(data.IsArt?"SheetArtImage":"SheetTable",view);main.Children.Add(view);
        display.Visibility=data.IsArt?Visibility.Collapsed:Visibility.Visible;
        expanded=false;ResizeDetail();
        if(data.IsArt){detail.Clear();return;}
        void Select(int r,int c){
          address.Text=current.Cell(r,c);
          detail.Text=Convert.ToString(current.Grid.Data[r,c],CultureInfo.InvariantCulture);
          bool formula=detail.Text.StartsWith("=",StringComparison.Ordinal);
          copyFormula.Visibility=formula?Visibility.Visible:Visibility.Collapsed;
          expand.Visibility=detail.Text.Length>24?Visibility.Visible:Visibility.Collapsed;
          if(expanded&&expand.Visibility!=Visibility.Visible){expanded=false;ResizeDetail();}
          detail.ScrollToHome();
        }
        table.CurrentCellChanged+=(_,e)=>{
          var cell=table.CurrentCell;
          if(table!=view||!cell.IsValid)return;
          int r=table.Items.IndexOf(cell.Item),c=table.Columns.IndexOf(cell.Column);
          if(r>=0&&c>=0)Select(r,c);
        };
        Select(0,0);
        table.CurrentCell=new DataGridCellInfo(table.Items[0],table.Columns[0]);
        table.SelectedCells.Add(table.CurrentCell);
      }
      async Task Switch(int at){
        if(busy||closed||index==at)return;
        busy=true;Update();
        try{
          var next=await select(at);
          if(next?.Grid==null){Unbind(next?.Reason??"方案暂时不可用，请重新选择。");return;}
          ShowGrid(next);index=at;Describe(next.Reason);
        }catch(Exception ex){Unbind(ex.Message);}
        finally{busy=false;Update();}
      }
      for(int i=0;i<count;i++){
        int at=i;
        options[i].Click+=async (_,e)=>await Switch(at);
      }
      choose.Click+=async (_,e)=>{
        if(reselect==null||busy||closed)return;
        busy=true;choose.Content="正在定位…";Update();
        try{
          var next=await reselect();
          if(next?.Writable!=true){Unbind(next?.Reason??"未找到可写入的选区。");return;}
          ShowGrid(next);Describe(next.Reason);
        }catch(Exception ex){
          Unbind(ex.Message);
        }finally{busy=false;choose.Content="重新选择位置";Update();}
      };
      ShowGrid(current);Describe(reason);
      return window;
    }

    // One source pixel per cell avoids thousands of WPF controls. Uniform
    // scaling fits the whole sheet without diluting the palette at edges.
    static Image BuildArt(SheetGrid grid){
      int w=grid.Columns,h=grid.Rows;
      var pixels=new int[w*h];
      for(int r=0;r<h;r++)for(int c=0;c<w;c++)
        pixels[r*w+c]=int.Parse(grid.ArtColors[r,c].Substring(1),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
      var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,pixels,4*w);
      bitmap.Freeze();
      var image=new Image{Source=bitmap,Stretch=Stretch.Uniform,SnapsToDevicePixels=true,Margin=new Thickness(0,4,0,4)};
      RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.NearestNeighbor);
      AutomationProperties.SetName(image,h+" 行 "+w+" 列的像素画");
      return image;
    }

    static DataGrid BuildTable(SheetGrid grid,int row,int column){
      var table=new DataGrid{
        IsReadOnly=true,CanUserAddRows=false,CanUserDeleteRows=false,AutoGenerateColumns=false,
        CanUserReorderColumns=false,CanUserSortColumns=false,CanUserResizeRows=false,RowHeight=34,
        RowHeaderWidth=grid.Rows+row>9999?70:50,ColumnHeaderHeight=32,Background=Brushes.White,Foreground=SkinUI.Ink,
        BorderThickness=new Thickness(1),EnableColumnVirtualization=true,EnableRowVirtualization=true,
        SelectionUnit=DataGridSelectionUnit.Cell,SelectionMode=DataGridSelectionMode.Single,
        RowBackground=Brushes.White,AlternatingRowBackground=SkinUI.Wash,ClipboardCopyMode=DataGridClipboardCopyMode.None
      };
      AutomationProperties.SetName(table,"待写入的表格");
      table.SetResourceReference(Control.BorderBrushProperty,"HubRule");
      table.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty,"HubRule");
      table.SetResourceReference(DataGrid.VerticalGridLinesBrushProperty,"HubRule");
      Style Header(Type type){
        var style=new Style(type);
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Center));
        style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(0)));
        style.Setters.Add(new Setter(Control.FontWeightProperty,FontWeights.SemiBold));
        style.Setters.Add(new Setter(Control.FontSizeProperty,13d));
        style.Setters.Add(new Setter(Control.BackgroundProperty,new DynamicResourceExtension("Soft")));
        style.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Muted")));
        style.Setters.Add(new Setter(Control.BorderBrushProperty,new DynamicResourceExtension("HubRule")));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(0,0,1,1)));
        return style;
      }
      table.ColumnHeaderStyle=Header(typeof(DataGridColumnHeader));
      table.RowHeaderStyle=Header(typeof(DataGridRowHeader));
      table.LoadingRow+=(_,e)=>e.Row.Header=new TextBlock{Width=table.RowHeaderWidth-2,
        TextAlignment=TextAlignment.Center,Text=(row+e.Row.GetIndex()).ToString(CultureInfo.InvariantCulture)};
      var cells=new Style(typeof(DataGridCell));
      var selected=new Trigger{Property=DataGridCell.IsSelectedProperty,Value=true};
      selected.Setters.Add(new Setter(Control.BackgroundProperty,new DynamicResourceExtension("Soft")));
      selected.Setters.Add(new Setter(Control.BorderBrushProperty,new DynamicResourceExtension("Accent")));
      selected.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Ink")));
      cells.Triggers.Add(selected);table.CellStyle=cells;
      var rows=new string[grid.Rows][];
      for(int r=0;r<grid.Rows;r++){
        rows[r]=new string[grid.Columns];
        for(int c=0;c<grid.Columns;c++)rows[r][c]=Convert.ToString(grid.Data[r,c],CultureInfo.InvariantCulture);
      }
      for(int c=0;c<grid.Columns;c++){
        var text=new Style(typeof(TextBlock));
        text.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(9,0,9,0)));
        text.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center));
        text.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
        int numeric=0;
        for(int r=0;r<grid.Rows;r++)if(grid.Data[r,c] is double||rows[r][c].StartsWith("=",StringComparison.Ordinal))numeric++;
        if(numeric>0&&numeric*2>=grid.Rows)text.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,TextAlignment.Right));
        table.Columns.Add(new DataGridTextColumn{
          Header=SheetCommand.Column(column+c),ElementStyle=text,Binding=new Binding("["+c+"]"){Mode=BindingMode.OneWay},
          Width=new DataGridLength(1,DataGridLengthUnitType.Star),MinWidth=110
        });
      }
      table.ItemsSource=rows;
      return table;
    }
  }
}
