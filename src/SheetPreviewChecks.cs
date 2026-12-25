#if CHECK
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckSheetPreview(){
      var sample=SheetGrid.Parse("月份\t主营收入\t营业成本\t人工费用\t其他支出\t净收入\n"+
        "一月\t27100\t13500\t4300\t1200\t=B2-C2-D2-E2\n二月\t31800\t15500\t4600\t2600\t=B3-C3-D3-E3\n"+
        "三月\t36900\t14700\t4900\t2800\t=B4-C4-D4-E4\n四月\t35200\t15200\t4700\t2350\t=B5-C5-D5-E5\n"+
        "五月\t38800\t17400\t6200\t3100\t=B6-C6-D6-E6\n六月\t40200\t19200\t6500\t1070\t=B7-C7-D7-E7\n"+
        "半年合计\t=SUM(B2:B7)\t=SUM(C2:C7)\t=SUM(D2:D7)\t=SUM(E2:E7)\t=SUM(F2:F7)",1,1,1,1,false,false);
      int releases=0,calls=0;
      var done=new TaskCompletionSource<bool>();
      var window=SheetPreview.Create(sample,"上半年收支",1,1,3,()=>{calls++;return done.Task;},()=>releases++);
      T Get<T>(string name)where T:FrameworkElement=>(T)window.FindName(name);
      void ClickButton(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      void Show(){
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=-6000;window.Top=-3000;window.ShowInTaskbar=false;
        window.Show();window.UpdateLayout();
      }
      void Screenshot(string file){
        window.UpdateLayout();
        var frame=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
        frame.Render(window);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(frame));
        using(var output=File.Create(Path.Combine(where,file)))png.Save(output);
      }
      try{
        Show();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
        var write=Get<Button>("WriteSheet");
        var cells=Get<DataGrid>("SheetTable");
        Assert(!window.ShowActivated&&!write.IsEnabled&&!write.IsDefault&&cells.IsReadOnly&&
          cells.Items.Count==8&&cells.Columns.Count==6&&Get<TextBlock>("Destination").Text.Contains("A1:F8"),
          "Sheets: actual range and read-only cells precede explicit overwrite consent");
        ClickButton(write);
        Assert(calls==0&&releases==0,"Sheets: a disabled confirmation cannot replace data");
        cells.CurrentCell=new DataGridCellInfo(cells.Items[7],cells.Columns[5]);
        cells.SelectedCells.Clear();cells.SelectedCells.Add(cells.CurrentCell);
        Assert(Get<TextBox>("CellText").Text=="=SUM(F2:F7)","Sheets: complete formula available in selection bar");
        Screenshot("sheet-preview.png");
        Get<CheckBox>("AllowOverwrite").IsChecked=true;
        Assert(write.IsEnabled,"Sheets: overwrite opt-in enables one apply");
        ClickButton(write);ClickButton(write);window.Close();
        Assert(window.IsVisible&&calls==1&&releases==0&&!write.IsEnabled,"Sheets: busy preview prevents dismissal and duplicate writes");
        done.SetResult(true);
        await Task.Yield();
        Assert(!window.IsVisible&&releases==1,"Sheets: confirmed apply closes the preview and releases once");
      }finally{done.TrySetResult(true);if(window.IsVisible)window.Close();}
      window=SheetPreview.Create(sample,"测试",4,26,0,()=>Task.FromException(new InvalidOperationException("选区已变化")),()=>releases++);
      try{
        Show();var write=Get<Button>("WriteSheet");
        Assert(write.IsEnabled&&Get<TextBlock>("Destination").Text.Contains("Z4:AE11"),"Sheets: headings cross Z to AA");
        ClickButton(write);await Task.Yield();
        Assert(window.IsVisible&&!write.IsEnabled&&Get<Button>("CopySheet").IsEnabled&&Get<TextBlock>("SheetStatus").Text=="选区已变化",
          "Sheets: changed target retains preview and offers manual copy");
      }finally{window.Close();}
      window=SheetPreview.Create(sample,"",0,0,-1,null,()=>releases++);
      try{
        Show();
        Assert(!Get<Button>("WriteSheet").IsVisible&&Get<Button>("CopySheet").IsEnabled&&
          Get<TextBlock>("SheetStatus").Text.Contains("Ctrl + V"),"Sheets: unbound grid offers manual paste only");
      }finally{window.Close();}
      Assert(releases==3&&calls==1,"Sheets: preview cancellation releases the bound target");

      var pending=new TaskCompletionSource<SheetPreview.Destination>();
      var moved=sample.Relocate(1,1,4,26,1,1,false);
      int reads=0,writes=0;
      string copied=null;
      var destination=new SheetPreview.Destination{Grid=moved,Sheet="收支",Row=4,Column=26,Occupied=2,
        Apply=()=>{writes++;return Task.CompletedTask;}};
      Task<SheetPreview.Destination> Reselect(){
        ++reads;
        if(reads==1)return pending.Task;
        if(reads==3)throw new InvalidOperationException("原窗口已切换");
        return Task.FromResult(destination);
      }
      window=SheetPreview.Create(sample,"",0,0,-1,null,()=>releases++,Reselect,"未能确认写入位置，已保留生成的表格。",s=>copied=s);
      try{
        Show();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
        var choose=Get<Button>("ReselectSheet");
        var copy=Get<Button>("CopySheet");
        var write=Get<Button>("WriteSheet");
        var consent=Get<CheckBox>("AllowOverwrite");
        var status=Get<TextBlock>("SheetStatus");
        var target=Get<TextBlock>("Destination");
        Assert(choose.IsVisible&&choose.IsEnabled&&!write.IsEnabled&&copy.IsEnabled&&target.Text.Contains("A1")&&
          status.Text.Contains("未能确认")&&status.Text.Contains("重新选择位置"),"Sheets: no target explains how to reselect and keeps copy available");
        Screenshot("sheet-reselect.png");
        ClickButton(copy);
        Assert(copied==sample.Tsv,"Sheets: copy uses the complete initial preview");
        ClickButton(choose);ClickButton(choose);ClickButton(write);window.Close();
        Assert(reads==1&&!choose.IsEnabled&&!copy.IsEnabled&&window.IsVisible&&writes==0&&releases==3,
          "Sheets: repeated clicks cannot race reselection or release its session");
        pending.SetResult(destination);
        await Task.Yield();
        window.UpdateLayout();
        var cells=Get<DataGrid>("SheetTable");
        Assert(target.Text.Contains("Z4:AE11")&&target.Text.Contains("收支")&&consent.IsVisible&&consent.IsChecked==false&&
          !write.IsEnabled&&choose.IsEnabled&&writes==0&&Get<TextBlock>("CellAddress").Text=="Z4"&&
          (string)cells.Columns[5].Header=="AE","Sheets: new range needs fresh consent and reselect does not write");
        cells.CurrentCell=new DataGridCellInfo(cells.Items[7],cells.Columns[5]);
        ClickButton(copy);
        Assert(copied==moved.Tsv&&Get<TextBlock>("CellAddress").Text=="AE11"&&Get<TextBox>("CellText").Text=="=SUM(AE5:AE10)",
          "Sheets: reselected preview, formula bar and copied text all use the new reference");
        consent.IsChecked=true;
        ClickButton(choose);
        Assert(!write.IsEnabled&&consent.IsChecked==false&&writes==0,"Sheets: reselecting even the same range revokes consent");
        consent.IsChecked=true;
        ClickButton(choose);ClickButton(write);ClickButton(copy);
        Assert(target.Text.Contains("未定位")&&target.Text.Contains("Z4")&&copied==moved.Tsv&&choose.IsEnabled&&
          !write.IsEnabled&&!consent.IsVisible&&writes==0,"Sheets: failed reselection retains preview but discards the old write action");
        ClickButton(choose);
        consent.IsChecked=true;
        ClickButton(write);
        Assert(!window.IsVisible&&releases==4&&writes==1,"Sheets: successful retry writes once and releases once");
      }finally{pending.TrySetResult(null);if(window.IsVisible)window.Close();}

      var changing=new TaskCompletionSource<SheetPreview.Destination>();
      string Total(string category)=>"SUMIFS($M$2:$M$1000,$J$2:$J$1000,\""+category+"\",$K$2:$K$1000,\">=\"&$A2,"+
        "$K$2:$K$1000,\"<\"&EDATE($A2,1))";
      string formula="=IFERROR("+Total("主营收入")+"-"+Total("营业成本")+"-"+Total("人工费用")+"-"+Total("其他支出")+",0)";
      var longGrid=SheetGrid.Parse(formula,2,6,2,1,true,false);
      int switches=0,applied=-1;
      Task<SheetPreview.Destination> SelectOption(int index){
        switches++;
        if(index==1)return changing.Task;
        if(index==2)return Task.FromResult(new SheetPreview.Destination{Grid=moved,Reason="选区较小，请换位置。"});
        if(index==3)throw new InvalidOperationException("选区已失效");
        return Task.FromResult(new SheetPreview.Destination{Grid=sample,Sheet="账本",Row=1,Column=1,Occupied=1,
          Apply=()=>{applied=index;return Task.CompletedTask;}});
      }
      window=SheetPreview.Create(sample,"账本",1,1,2,()=>{applied=0;return Task.CompletedTask;},()=>releases++,
        copyText:s=>copied=s,labels:new[]{"月度收支","分类加总","现金流水","季度明细","半年总览"},select:SelectOption);
      try{
        Show();
        var consent=Get<CheckBox>("AllowOverwrite");
        var write=Get<Button>("WriteSheet");
        var first=Get<Button>("SheetOption1");
        var second=Get<Button>("SheetOption2");
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
        Screenshot("sheet-options.png");
        consent.IsChecked=true;
        ClickButton(first);ClickButton(second);ClickButton(second);ClickButton(write);window.Close();
        Assert(switches==1&&!first.IsEnabled&&!write.IsEnabled&&applied==-1&&window.IsVisible,
          "Sheet options: no stale write, duplicate selection or dismissal during a switch");
        changing.SetResult(new SheetPreview.Destination{Grid=longGrid,Sheet="账本",Row=2,Column=6,Occupied=1,
          Apply=()=>{applied=1;return Task.CompletedTask;}});
        await Task.Yield();window.UpdateLayout();
        var detail=Get<TextBox>("CellText");
        Assert(first.IsEnabled&&detail.Text==formula&&!write.IsEnabled&&consent.IsChecked==false&&
          Get<TextBlock>("Destination").Text.Contains("F2:F3"),"Sheet options: a changed candidate clears consent and refreshes range and formula");
        ClickButton(Get<Button>("ExpandCell"));ClickButton(Get<Button>("CopyFormula"));
        Assert(detail.TextWrapping==TextWrapping.Wrap&&copied==formula&&copied.Length>300,
          "Sheet options: selected long formula expands and copies without truncation");
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
        Screenshot("sheet-formula.png");
        ClickButton(Get<Button>("SheetOption3"));ClickButton(Get<Button>("CopySheet"));
        Assert(copied==moved.Tsv&&!write.IsEnabled&&!consent.IsVisible&&Get<TextBlock>("Destination").Text.Contains("未定位"),
          "Sheet options: an unbound candidate can be copied without applying any changes");
        ClickButton(first);consent.IsChecked=true;ClickButton(Get<Button>("SheetOption4"));ClickButton(write);
        Assert(applied==-1&&!write.IsEnabled&&Get<TextBlock>("SheetStatus").Text=="选区已失效",
          "Sheet options: failed switch invalidates previous write permission");
        var source=PresentationSource.FromVisual(window);
        void KeyDown(Key key)=>window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        KeyDown(Key.D2);KeyDown(Key.NumPad5);
        consent.IsChecked=true;ClickButton(write);
        Assert(applied==4&&releases==5&&switches==6,"Sheet options: numeric keys choose a candidate and write exactly the selected one");
      }finally{if(window.IsVisible)window.Close();}

      const string cat=".......................\n"+
        "....NN.........NN......\n"+
        "...NOON.......NOON.....\n"+
        "...NROONNNNNNNOORN.....\n"+
        "...NRROOOYOOYOORRN.....\n"+
        "...NOOOOYOYOYOOOON.....\n"+
        "..NOOOOOOOOOOOOOOON....\n"+
        "..NOO.KKOOOOOKK.OON....\n"+
        ".NOOO.KKOOOOOKK.OOON...\n"+
        ".NOORROOO...OOORROON...\n"+
        "NNNN.OO..NNN..OO.NNNN..\n"+
        ".NOOO...N.N.N...OOON...\n"+
        "NNNN.....N.N.....NNNN..\n"+
        "..N...............N....\n"+
        "...NN...........NN.....\n"+
        ".....NNNNNNNNNNN.......\n"+
        ".....NRRROYYORRN.......\n"+
        "......NNNYYYYNN........\n"+
        ".........NYYN..........\n"+
        "..........NN...........\n"+
        ".......................";
      var warm=SheetArt.Parse(cat);
      var cool=SheetArt.Parse(cat.Replace('O','B').Replace('N','K'));
      var violet=SheetArt.Parse(cat.Replace('O','P'));
      int drawing=-1;bool adjusted=false;
      Task Paint(int n,bool resize){drawing=n;adjusted=resize;return Task.CompletedTask;}
      Task<SheetPreview.Destination> ArtOption(int n)=>Task.FromResult(new SheetPreview.Destination{
        Grid=n==0?warm:n==1?cool:violet,Sheet="手账",Row=1,Column=1,Occupied=0,ApplyArt=b=>Paint(n,b)});
      int artIndex=0;
      window=SheetPreview.Create(warm,"手账",1,1,0,null,()=>releases++,()=>ArtOption(artIndex),copyText:s=>copied=s,
        labels:new[]{"橘猫铃铛","蓝色短毛","紫色小猫"},select:i=>ArtOption(artIndex=i),applyArt:b=>Paint(0,b));
      try{
        Show();
        var square=Get<CheckBox>("SquareCells");
        var image=Get<Image>("SheetArtImage");
        Assert(square.IsVisible&&square.IsChecked==false&&RenderOptions.GetBitmapScalingMode(image)==BitmapScalingMode.NearestNeighbor&&
          image.ActualHeight>100&&!Get<TextBox>("CellText").IsVisible,"Sheet art: fitted pixel preview and optional square cells");
        Screenshot("sheet-art.png");
        square.IsChecked=true;ClickButton(Get<Button>("SheetOption2"));ClickButton(Get<Button>("CopySheet"));
        Assert(copied==cool.Tsv&&square.IsChecked==false&&drawing==-1,"Sheet art: copy selected image and clear dimension opt-in");
        square.IsChecked=true;ClickButton(Get<Button>("ReselectSheet"));
        Assert(square.IsChecked==false,"Sheet art: reselection also clears dimension opt-in");
        square.IsChecked=true;ClickButton(Get<Button>("WriteSheet"));
        Assert(adjusted&&drawing==1&&releases==6,"Sheet art: only explicit confirmation forwards square-cell permission");
      }finally{if(window.IsVisible)window.Close();}
    }
  }
}
#endif
