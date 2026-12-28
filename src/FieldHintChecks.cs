#if CHECK
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using UI=System.Windows.Automation;
using Pixel=System.Drawing.Point;
using Area=System.Drawing.Rectangle;
namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckFieldHints(){
      CheckEmbeddedEditor();
      CheckEmbeddedWriting();
      FieldHint Hint(string name,string app="demo.exe",string label=null,string id=null,bool page=false,bool password=false,bool locked=false,bool number=false)=>
        FieldHint.Describe(app,id,"",name,label,page,number,password,locked);
      var formula=FieldHint.ExcelBar("EXCEL<","XLMAIN");
      Assert(formula?.Title=="公式栏"&&formula.Detail.Contains("=")&&Hint("编辑栏","excel.exe").Title==formula.Title,
        "Hint: Excel formula bar explains the selected cell even when the grid owns focus");
      Assert(FieldHint.ExcelBar("Edit","EXCEL;")?.Title=="名称框"&&FieldHint.ExcelBar("EXCEL;","XLMAIN")==null&&
        FieldHint.ExcelBar("EXCEL7","XLDESK")==null,"Hint: separate Excel name box and toolbar whitespace");
      Assert(FieldHint.Cell(21,0)?.Title=="单元格 A22"&&FieldHint.Cell(7,26)?.Title=="单元格 AA8"&&
        FieldHint.Cell(1048575,16383)?.Title=="单元格 XFD1048576"&&FieldHint.Cell(0,16384)==null,"Hint: Excel grid addresses");
      Assert(Hint("地址和搜索栏","msedge.exe")?.Title=="地址栏"&&Hint("地址和搜索栏","msedge.exe",page:true)?.Title!="地址栏",
        "Hint: browser toolbar and web page are distinct");
      Assert(Hint("搜索名称或 UUID")?.Title=="名称或 UUID"&&Hint("邮件主题")?.Title=="邮件主题"&&
        Hint("请输入消息")?.Title=="消息框"&&Hint("Width")?.Title=="宽度","Hint: search, subject, chat and size");
      Assert(Hint("","demo.exe","物品数量",number:true)?.Title=="物品数量"&&Hint("","demo.exe","活动名称：")?.Detail=="填写活动名称。",
        "Hint: distinct short associated captions");
      Assert(Hint("搜索",password:true)==null&&Hint("搜索",locked:true)==null&&Hint("搜索",id:"passwordInput")==null&&
        Hint("密码",label:"邮箱地址")==null&&Hint("搜索",label:"短信验证码")==null,"Hint: suppress protected and read-only fields");
      Assert(Hint("user@example.com")==null&&Hint("unknown text")==null&&Hint("",label:"many\nlines")==null&&
        Hint("someone@example.com",label:"活动名称")?.Detail=="填写活动名称。","Hint: no raw editor names in bubble");
      var area=new Area(-1920,0,1920,1080);
      var pt=FieldHintWindow.Place(area,new Rect(-630,1000,630,40),new Pixel(-15,1020),390,85,1.5);
      Assert(pt.X+390<=0&&pt.Y+85<1000&&pt.X>=area.Left,"Hint: above field at lower right of a scaled secondary monitor");
      pt=FieldHintWindow.Place(area,new Rect(-1920,0,1900,1050),new Pixel(-1800,130),325,65,1);
      Assert(pt.X>=area.Left&&pt.Y>130&&pt.Y<190,"Hint: large editors anchor near click");
      Assert(FieldHintMonitor.IsClick(new Pixel(11,12),new Pixel(11,12))&&
        !FieldHintMonitor.IsClick(new Pixel(11,12),new Pixel(200,300)),"Hint: skip drag selections");
      var option=panel.Get<CheckBox>("ImeHints");
      Assert(option.IsChecked==true,"Hint: local-only setting defaults on");
      option.IsChecked=false;option.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      Assert(panel.Get<TextBlock>("ProfileStatus").Text.Contains("关闭输入框"),"Hint: stop without modifying any AI option");
      option.IsChecked=true;option.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      var h=new WindowInteropHelper(panel.Window).Handle;
      using(var monitor=new FieldHintMonitor(h)){
        Assert(monitor.Listening,"Hint: Windows mouse input registered on broker handle");
        monitor.Dispose();
        Assert(!monitor.Listening,"Hint: disabling detaches listener");
      }
      // Real UIA metadata from an isolated editor, never the user's active field.
      using(var input=new System.Windows.Forms.TextBox{AccessibleName="搜索",Text="unrelated example"}){
        var edit=input.Handle;
        var hint=await Task.Run(()=>FieldHint.Editor(UI.AutomationElement.FromHandle(edit),"sample.exe"));
        Assert(hint?.Title=="搜索框","Hint: Windows accessibility provider supplies search purpose");
        input.ReadOnly=true;
        var locked=await Task.Run(()=>FieldHint.Editor(UI.AutomationElement.FromHandle(edit),"sample.exe"));
        Assert(locked==null,"Hint: real read-only edit suppressed");
      }
      var before=Native.GetForegroundWindow();
      var bubble=new FieldHintWindow();
      try{
        bubble.Present(formula,new Rect(260,170,900,27),new Pixel(315,183));
        Assert(!bubble.IsActive&&Native.GetForegroundWindow()==before&&bubble.IsVisible&&bubble.ClickThrough&&!bubble.IsHitTestVisible,
          "Hint: transparent to mouse and keyboard, keeps foreground");
        Assert(bubble.ActualHeight<=62&&bubble.ActualWidth<=310,"Hint: title and formula tip fit in two compact lines");
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(bubble.ActualWidth),(int)Math.Ceiling(bubble.ActualHeight),96,96,PixelFormats.Pbgra32);
        bmp.Render(bubble);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var file=File.Create(Path.Combine(where,"field-hint.png")))enc.Save(file);
        bubble.Clear();
        Assert(!bubble.IsVisible,"Hint: hide and clear");
        bubble.Offer(new Rect(260,170,288,48),"Ctrl+Alt+J",()=>{});
        Assert(!bubble.IsActive&&Native.GetForegroundWindow()==before&&bubble.IsVisible&&
          !bubble.ClickThrough&&bubble.IsHitTestVisible,"Embedded editor: offer is clickable without stealing focus");
        bubble.Clear();
        bubble.Present(FieldHint.ExcelBar("Edit","EXCEL;"),new Rect(5,170,100,27),new Pixel(42,182));
        Assert(bubble.IsVisible&&!bubble.IsActive&&bubble.ClickThrough&&bubble.ActualHeight<=62,
          "Hint: reused for the adjacent name box without activation");
        bubble.Clear();
      }finally{bubble.Close();}
    }
  }
}
#endif
