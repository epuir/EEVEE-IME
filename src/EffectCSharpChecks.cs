#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckEffectCSharp(){
      var ct=CancellationToken.None;
      string Check(string code,bool transparent=true,bool countdown=false){
        var error=EffectCSharp.Check(code,transparent,countdown,ct,out var surface);
        Assert(surface,"Visual C# identifies the display surface");
        return error??"";
      }
      string Form(string body)=>"class FX: System.Windows.Forms.Form { public FX(){"+body+"} }";
      const string key="BackColor=Color.Magenta; TransparencyKey=BackColor;";
      const string label="var number=new Label(); number.Text=\"10\";";
      const string add="Controls.Add(number);";
      const string timer="var t=new Timer(); t.Tick+=delegate{Close();};";
      const string draw="protected override void OnPaint(PaintEventArgs e){e.Graphics.DrawString(\"10\",Font,Brushes.Black,0,0);}";
      Assert(EffectCSharp.Check("class Helper { string text=\"new Window()\"; /* new Form() */ }",true,false,ct,out var any)==null&&
        !any,"Visual C# comments, string literals and helper types do not declare windows");
      Assert(Check(Form(key+label+add)).Length==0&&
        Check(Form("BackColor=TransparencyKey=Color.Lime;"+label+add)).Length==0,
        "Visual C# transparent label and chained color assignment");
      Assert(Check(Form("BackColor=Color.Black;"+label+add)).Contains("透明色")&&
        Check(Form("BackColor=Color.Black;"+label+add),false).Length==0,
        "Visual C# explicit opaque background can override the transparent default");
      Assert(Check(Form("TransparencyKey=BackColor; BackColor=Color.Black;"+label+add)).Contains("不一致")&&
        Check(Form("TransparencyKey=BackColor; BackColor=Color.FromArgb(1,2,3);"+label+add)).Contains("不一致")&&
        Check(Form("TransparencyKey=Color.Lime; BackColor=Color.Black;"+label+add)).Contains("不一致"),
        "Visual C# stale transparency key and different key color");
      Assert(Check(Form(key+label+"/* Controls.Add(number); */")).Contains("控件")&&
        Check(Form(key+label+add+"Opacity=0;")).Contains("不可见"),
        "Visual C# detached label and invisible whole window");
      var custom="class FX:Form{public FX(){this.BackColor=Color.Magenta;this.TransparencyKey=Color.Fuchsia;}"+draw+"}";
      Assert(Check(custom).Length==0&&Check(custom.Replace("e.Graphics.DrawString","e.Graphics.Clear(Color.Black);e.Graphics.DrawString")).Contains("清屏"),
        "Visual C# accepts visible black text but detects an opaque paint clear");
      var app="class Demo{void Run(){var f=new Form(); f.BackColor=Color.Lime; f.TransparencyKey=f.BackColor;"+
        "var l=new Label{BackColor=Color.Transparent}; f.Controls.Add(l);f.ShowDialog();}}";
      Assert(Check(app).Length==0,"Visual C# form and label properties are independent");
      Assert(Check(app.Replace("BackColor=Color.Transparent","BackColor=Color.Black,Dock=DockStyle.Fill")).Contains("底色")&&
        Check(app.Replace("BackColor=Color.Transparent","ForeColor=Color.Lime")).Contains("文字颜色"),
        "Visual C# detects opaque full-size controls and transparent text");
      var wpf="class Demo{void Run(){var w=new Window{WindowStyle=WindowStyle.None,AllowsTransparency=true,"+
        "Background=Brushes.Transparent,Content=new TextBlock{Text=\"10\"}}; w.ShowDialog();}}";
      Assert(Check(wpf).Length==0&&Check(wpf.Replace("Brushes.Transparent","Brushes.Black")).Contains("WPF")&&
        Check(wpf.Replace("AllowsTransparency=true","AllowsTransparency=false")).Contains("WPF"),
        "Visual C# WPF transparent window initializer");
      Assert(Check(Form(key+label+add+timer),countdown:true).Contains("启动")&&
        Check(Form(key+label+add+timer.Replace("Close()","Invalidate()")+"t.Start();"),countdown:true).Contains("结束")&&
        Check(Form(key+label+add+timer+"t.Start();"),countdown:true).Length==0,
        "Visual C# countdown timer must run and close the window");
      foreach(var sample in TerminalSample.All){
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Samples."+sample.Id+".txt"))
        using(var reader=new StreamReader(stream)){
          var sources=new List<string>();
          var syntax=TerminalShell.Check("Windows PowerShell",reader.ReadToEnd(),sources.Add);
          bool displayed=false;
          foreach(var source in sources){
            var issue=EffectCSharp.Check(source,true,false,ct,out var surface);
            Assert(issue==null,"Visual C# sample "+sample.Id+" "+issue);
            displayed|=surface;
          }
          Assert(syntax==null&&displayed,"Visual C# embedded surface in "+sample.Id);
        }
      }
      bool stopped=false;
      try{EffectCSharp.Check(custom,true,false,new CancellationToken(true),out _);}
      catch(OperationCanceledException){stopped=true;}
      Assert(stopped,"Visual C# honours cancellation");
    }
  }
}
#endif
