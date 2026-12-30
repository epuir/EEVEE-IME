#if CHECK
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;

namespace EeveeIme {
  internal static partial class Checks {
    const string WinterExample="<#EeveePanel:range|时长|1|60|1|10;toggle|飘雪|1;range|雪花速度|0|240|0.5|56.5;"+
      "color|文字颜色|#FFF0B4;range|雪花数量|1|500|1|160;toggle|显示文字|1#>EeveeScene/1;duration|@1;"+
      "stars|#FFD788|45|35|7|90;snow|#E6F5FF|@5|@3|7|90|@2;countdown|@4|162|50|50|100|@6";
    static async Task CheckSceneEngine(){
      var none=CancellationToken.None;
      var directory=Directory.CreateDirectory(Path.Combine(where,"scenes")).FullName;
      const string head="<#EeveePanel:toggle|可见|1#>EeveeScene/1;duration|3;";
      var inputs=new[]{"snow|#ffffff|200|55|7|96","rain|#B3D7FF|100|70|4|88","stars|#ffffff|90|100|6|87",
        "bubbles|#ffcccc|60|60|24|90","tint|#ffeedd|12","text|你好 & <Mac>|#ff0099|53|50|60|100",
        "clock|#ffffff|35|50|50|100","countdown|#FFFF00|65|50|50|99","buddy|5|62|50|50|70|80",
        "circle|#ff99aa|120|90|50|50|85","rect|#88ff99|90|30|50|50|70"};
      foreach(var op in inputs){
        var parsed=SceneProgram.Parse(head+op+"|@1");
        byte[] Frame(double enabled,double seconds){
          var visual=SceneRenderer.Draw(parsed,new[]{enabled},seconds,380,200);
          var target=new RenderTargetBitmap(380,200,96,96,PixelFormats.Pbgra32);target.Render(visual);
          var bytes=new byte[380*200*4];target.CopyPixels(bytes,380*4,0);
          return bytes;
        }
        var pixels=Frame(1,.25);
        Assert(pixels.Any(p=>p!=0)&&Frame(0,.25).All(p=>p==0)&&Frame(1,3).All(p=>p==0),
          "Scene: visible, hidden, ended "+parsed.Layers[0].Op);
        if(new[]{"snow","rain","bubbles","stars","buddy"}.Contains(parsed.Layers[0].Op))
          Assert(!pixels.SequenceEqual(Frame(1,.75)),"Scene: time advances "+parsed.Layers[0].Op);
      }
      var sample=SceneGeneration.Example;
      foreach(var invalid in new[]{null,"",sample+";Write-Output 1",sample+";"+sample,sample.Replace("@1","@0"),
        sample.Replace("@1","@2"),sample.Replace("@2","@1"),sample.Replace("@2","@3"),sample.Replace("1|120","0|120"),
        sample.Replace("144","241"),sample.Replace("|50|","|-1|"),sample.Replace("|50|","|NaN|"),sample.Replace("/1;","/2;"),
        sample.Replace("#FFD966","red"),sample.Replace("countdown","powershell"),head+"tint|#FFFFFF|10",head+"tint|#FFFFFF|91|@1",
        head+string.Join(";",Enumerable.Repeat("tint|#FFFFFF|1|@1",9)),WinterExample.Replace("@5","501"),
        WinterExample.Replace("0.5|56.5","0.5|56.7"),WinterExample.Replace("240|0.5","240|0")})
        Assert(!SceneProgram.Valid(invalid),"Scene: reject invalid syntax, unsafe data or disconnected controls");
      const string title="冬夜倒计时";
      var record=EffectRecord.Program(SceneProgram.Host,WinterExample,title);
      var rev=TerminalRevision.Begin+"\nscene 晨间倒计时\n"+WinterExample.Replace("FFF0B4","80ABCD")+"\n"+TerminalRevision.End;
      var updated=await TerminalRevision.Parse(rev,record,8192,()=>true,null,null,none);
      Assert(updated.Origin==SceneProgram.Host&&updated.Command.Contains("80ABCD")&&record.Command==WinterExample,
        "Scene: discussion makes a separate, typed revision");
      try{await TerminalRevision.Parse(rev.Replace("scene ","ps "),record,8192,()=>true,null,null,none);throw new Exception("bad revision");}
      catch(InvalidOperationException){Assert(true,"Scene: discussion cannot switch to PowerShell");}
      await CheckSceneJobs(directory);
      var previous=SkinUI.Current;
      try{
        SkinUI.Apply(5,true);
        var task=new TaskExport(record);
        await CheckSceneDialog(task,directory);
        var custom=EffectRecord.Program(SceneProgram.Host,
          "<#EeveePanel:choice|外观|0|清晨|晚霞;range|透明度|0|90|0.5|10;color|颜色|#E88822;toggle|启用|1#>"+
          "EeveeScene/1;duration|0;tint|@3|@2|@4;buddy|@1|80|55|65|0|90;text|a & <b>|#ffffff|32|45|59|100","参数检查");
        var state=new double[]{1,16.5,0x123456,0};
        var live=new TaskExport(custom,state);
        state[1]=89;
        var mac=await Task.Run(()=>live.Build(ExportFormat.MacScene,none));
        var folder=live.Title+".app/Contents/";
        var entries=MacArchive(mac,folder+"MacOS/Scene");
        CheckMacBinary(entries[folder+"MacOS/Scene"]);
        XmlNode Field(XmlNode dict,string key)=>dict.SelectSingleNode("key[.='"+key+"']/following-sibling::*[1]");
        var settings=MacPlist(entries[folder+"Resources/Task.plist"]);
        var controls=Field(settings,"Controls").ChildNodes;
        var layers=Field(settings,"Layers").ChildNodes;
        Assert(controls.Count==4&&Field(controls[0],"Options").ChildNodes[1].InnerText=="晚霞"&&
          Field(controls[1],"Step").InnerText=="0.5"&&Field(settings,"Values").ChildNodes[1].InnerText=="16.5"&&
          Field(settings,"Defaults").ChildNodes[1].InnerText=="10"&&Field(settings,"Themes").ChildNodes.Count==18,
          "Scene: current settings, four control kinds, fractional defaults and themes");
        Assert(layers.Count==3&&Field(layers[0],"Enabled").InnerText=="-4"&&
          Field(layers[0],"Args").ChildNodes[0].InnerText=="-3"&&Field(layers[2],"Text").InnerText=="a & <b>"&&
          Field(settings,"Version").InnerText=="1","Scene: compiled layer bindings and XML-safe text");
        foreach(var fmt in new[]{ExportFormat.Panel,ExportFormat.MacScene}){
          var data=await Task.Run(()=>task.Build(fmt,none));
          string output=Path.Combine(directory,task.FileName(fmt));
          TaskExport.Save(output,fmt,data,false,none);
          Assert(File.ReadAllBytes(output).SequenceEqual(data),"Scene: save reviewed "+fmt);
          if(fmt==ExportFormat.MacScene){
            string root=title+".app/Contents/";
            var files=MacArchive(data,root+"MacOS/Scene");
            var info=MacPlist(files[root+"Info.plist"]);
            var props=MacPlist(files[root+"Resources/Task.plist"]);
            Assert(files.Count==15&&files.ContainsKey(root+"Resources/QuickJS-LICENSE.txt")&&Field(info,"CFBundleExecutable").InnerText=="Scene"&&
              Field(props,"Skin").InnerText=="5"&&Field(props,"Duration").InnerText=="-1"&&
              Field(props,"Layers").ChildNodes.Count==3&&Field(props,"Values").ChildNodes[2].InnerText=="56.5",
              "Scene: native Mac app includes only the reviewed portable data and assets");
          }else Assert(Encoding.UTF8.GetString(data).Contains(WinterExample),"Scene: the Windows player embeds the identical scene");
        }
        try{task.Build(ExportFormat.Script,none);throw new Exception("invalid PS1");}
        catch(InvalidOperationException){Assert(true,"Scene: no PowerShell wrapper");}
        await CheckScenePlayer(directory);
      }finally{SkinUI.Apply(previous.Id,previous.Dark);}
    }

    static async Task CheckSceneJobs(string directory,bool free=false){
      string root=Directory.CreateDirectory(Path.Combine(directory,"hub")).FullName;
      string script="<#EeveePanel:range|时长|1|30|1|20#>"+(free?
        "EeveeJS/1;duration|@1;function draw(g,t,dt,w,h,p,s){s.n=(s.n||0)+1;g.circle(0,0,3,0,0);}":
        "EeveeScene/1;duration|@1;tint|#000000|0");
      using(var hub=new EffectHub(folder:root)){
        var a=hub.StartDesktop(EffectRecord.Program(SceneProgram.Host,script,"场景 A"));
        var b=hub.StartDesktop(EffectRecord.Program(SceneProgram.Host,script,"场景 B"));
        Assert(a.Running&&b.Running&&a.TaskId!=b.TaskId,"Scene: concurrent jobs have isolated receipts");
        await Task.Delay(700);
        var pa=hub.PanelFor(hub.Snapshot().Single(s=>s.Id==a.TaskId));
        var pb=hub.PanelFor(hub.Snapshot().Single(s=>s.Id==b.TaskId));
        if(pa==null||pb==null)throw new Exception("Scene child failed: "+hub.ReadDesktop(a.Id,false).Stderr);
        pa.Set(0,1);
        Assert(pb.Value(0)==20,"Scene: independent parameter maps");
        var timer=Stopwatch.StartNew();
        while(hub.ReadDesktop(a.Id,false).Running&&timer.ElapsedMilliseconds<10000)await Task.Delay(100);
        var result=hub.ReadDesktop(a.Id,false);
        Assert(!result.Running&&!result.Stopped&&result.ExitCode==0&&hub.ReadDesktop(b.Id,false).Running,
          "Scene: live duration ends only the selected renderer, code="+result.ExitCode+" stderr="+result.Stderr);
        Assert(hub.ReadDesktop(b.Id,true).Stopped,"Scene: manual stop reaches the other renderer");
        Assert(hub.ToggleStar(hub.Recent().First())==null,"Scene: save a portable favorite");
      }
      using(var hub=new EffectHub(folder:root)){
        var saved=hub.Favorites().Single();
        Assert(saved.Command==script&&saved.Origin==SceneProgram.Host&&hub.Replay(saved)==null,
          "Scene: reopen and replay a favorite with no model");
        hub.CloseAllTasks();
      }
    }

    static async Task CheckScenePlayer(string directory,bool free=false){
      const string title="透明测试场景";
      string source="<#EeveePanel:toggle|显示|0;range|运行秒数|1|120|1|20;choice|样式|0|默认|其他;color|颜色|#AB1234#>"+
        (free?"EeveeJS/1;duration|@2;function draw(g,t,dt,w,h,p,s){g.rect(0,0,p[0]+1,p[2]+1,p[3],0);}":
          "EeveeScene/1;duration|@2;tint|@4|@3|@1");
      var task=new TaskExport(EffectRecord.Program(SceneProgram.Host,source,title));
      var bytes=await Task.Run(()=>task.Build(ExportFormat.Panel,CancellationToken.None));
      string path=Path.Combine(directory,task.FileName(ExportFormat.Panel));
      TaskExport.Save(path,ExportFormat.Panel,bytes,false,CancellationToken.None);
      using(var standalone=new ExportPlayerProbe(path,title)){
        await standalone.Open();
        Assert(standalone.Text("Script").Contains(source),"Scene: standalone reviews complete data before Run");
        await standalone.Click("Run");
        await standalone.Until(()=>standalone.Visible("Parameter0")&&standalone.Visible("Parameter3")&&standalone.Visible("Stop"),
          "scene runs and exposes controls");
        await standalone.Click("Parameter0");
        await standalone.Click("ThemeMenu");
        await standalone.Click("Theme2");
        await standalone.Until(()=>standalone.ItemStatus("ThemeMenu")==SkinCatalog.Get(2).Name&&standalone.Checked("Parameter0"),
          "scene controls survive a theme change");
        await standalone.Click("ThemeMenu");
        await standalone.Snapshot(Path.Combine(directory,"scene-player.png"));
        await standalone.Click("Reset");
        await standalone.Until(()=>!standalone.Checked("Parameter0"),"scene reset");
        await standalone.Click("Stop");
        await standalone.Until(()=>standalone.Text("Status").Contains("已停止"),"scene explicit stop");
        await standalone.Close();
      }
      var quick=new TaskExport(EffectRecord.Program(SceneProgram.Host,source.Replace("1|20;","1|1;"),"限时测试场景"));
      var executable=Path.Combine(directory,quick.FileName(ExportFormat.Panel));
      TaskExport.Save(executable,ExportFormat.Panel,await Task.Run(()=>quick.Build(ExportFormat.Panel,CancellationToken.None)),false,CancellationToken.None);
      using(var standalone=new ExportPlayerProbe(executable,quick.Title)){
        await standalone.Open();await standalone.Click("Run");
        await standalone.Until(()=>standalone.Text("Status").Contains("退出码 0"),"scene clean automatic completion");
        await standalone.Close();
      }
    }

    static async Task CheckSceneDialog(TaskExport task,string directory){
      var w=TaskExportDialog.Create(panel.Window,task);
      w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-3500;w.Top=-1500;w.ShowActivated=false;
      IEnumerable<FrameworkElement> All(DependencyObject parent){
        if(parent is FrameworkElement f)yield return f;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
          foreach(var c in All(VisualTreeHelper.GetChild(parent,i)))yield return c;
      }
      T Get<T>(string name)where T:FrameworkElement=>All(w).OfType<T>().Single(e=>e.Name==name);
      void Tap(string name){Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));w.UpdateLayout();}
      TaskExportDialog.TestMacConsent=_=>throw new Exception("Unexpected conversion");
      try{
        w.Show();await Task.Delay(90);w.UpdateLayout();
        Assert(Get<Border>("ScenePreview").IsVisible&&!Get<Button>("SaveScript").IsVisible&&
          Get<Button>("Export").Content.ToString().Contains("EXE"),"Scene: Windows preview with no PS1 option");
        Tap("TargetMac");
        Assert(Get<Button>("Export").Content.ToString().Contains("ZIP")&&Get<Button>("Export").IsEnabled&&
          !Get<CheckBox>("MacReviewed").IsVisible,"Scene: Mac ZIP without conversion");
        var bmp=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
        bmp.Render(w);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
        using(var file=File.Create(Path.Combine(directory,"scene-mac.png")))png.Save(file);
        Tap("ReviewMac");
        Assert(Get<TextBox>("ExportSource").Text==task.Code&&Get<TextBox>("ExportSource").IsReadOnly,
          "Scene: both platforms use the same read-only source");
      }finally{TaskExportDialog.TestMacConsent=null;w.Close();}
    }
  }
}
#endif
