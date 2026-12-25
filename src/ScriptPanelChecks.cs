#if CHECK
using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckScriptPanel(){
      const string header="<#EeveePanel:range|灵敏度|0|255|1|100;toggle|彩虹|1;color|描边色|#00CCFF;choice|模式|0|柔和|清晰#>";
      const string command=header+"Write-Output $env:EEVEE_PANEL";
      string Mark(string rows)=>ScriptPanel.Prefix+rows+"#>Write-Output 1";
      bool Invalid(string text){
        try{using(var p=ScriptPanel.Parse(text))return false;}
        catch(InvalidOperationException){return true;}
      }
      Assert(!ScriptPanel.Marked(null)&&ScriptPanel.Parse("  ")==null&&ScriptPanel.Parse("dir /b")==null&&
        ScriptPanel.Parse("Write-Output '"+header+"'")==null,"Script panel: old commands and quoted examples remain untouched");
      Assert(Invalid(header)&&Invalid(command+header)&&Invalid(ScriptPanel.Prefix+"toggle|测试|0")&&
        Invalid(Mark(""))&&Invalid(Mark("toggle|开关|0;"))&&Invalid(Mark("button|执行|1"))&&
        Invalid(Mark("toggle|开关|1;toggle|开关|0"))&&Invalid(Mark("toggle||1"))&&
        Invalid(Mark("toggle|A\u202EB|1"))&&Invalid(Mark("toggle|A\nB|1"))&&Invalid(Mark("toggle|"+new string('x',25)+"|1")),
        "Script panel: malformed, duplicate or misleading descriptors fail closed");
      Assert(new[]{"range|X|0|10|0|1","range|X|1|0|1|1","range|X|0|10|1|11","range|X|0|10|2|1",
        "range|X|0|NaN|1|1","range|X|0|Infinity|1|1","range|X|0|1|0.0000001|1","range|X|-1|1|0.000001|1",
        "toggle|X|2","color|Y|#00G000","color|Y|red","choice|Q|2|A|B","choice|Q|1|A|a","choice|Q|0|A",
        "choice|Q|0|A|","choice|Q|-1|A|B"}.All(row=>Invalid(Mark(row))),
        "Script panel: bounded numeric fields, RGB, toggles and unique zero-based choices");
      var many=string.Join(";",Enumerable.Range(0,16).Select(i=>"toggle|第"+i+"项|1"));
      using(var panel=ScriptPanel.Parse(Mark(many)))
        Assert(panel.Items.Length==16&&Invalid(Mark(many+";toggle|另一个|0")),"Script panel: at most sixteen controls");
      using(var scale=ScriptPanel.Parse("  "+Mark(" range | 增益 | -1.5 | 2 | 0.3 | -0.9 "))){
        scale.Set(0,0.299999999999);
        Assert(scale.Value(0)==0.3,"Script panel: invariant decimal steps absorb slider rounding");
        scale.Set(0,1.99);
        Assert(scale.Value(0)==2,"Script panel: maximum remains reachable across a short final step");
        scale.Reset();
        Assert(scale.Value(0)==-0.9&&!scale.Closed,"Script panel: reset before opening restores the declared defaults");
      }
      string name;
      using(var first=ScriptPanel.Parse(command))
      using(var second=ScriptPanel.Parse(command)){
        Assert(first.Items[0].Kind=="range"&&first.Items[0].Label=="灵敏度"&&first.Items[0].Max==255&&
          first.Items[3].Options.SequenceEqual(new[]{"柔和","清晰"}),"Script panel: Sobel-style settings preserve order and labels");
        name=first.Open();
        var other=second.Open();
        Assert(name.StartsWith(@"Local\",StringComparison.Ordinal)&&name==first.Open()&&name!=other,
          "Script panel: every launch owns a different session-local map");
        bool denied=false;
        try{using(var writable=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.ReadWrite)){}}
        catch(UnauthorizedAccessException){denied=true;}
        Assert(denied,"Script panel: child cannot open a writable view by name");
        using(var map=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read))
        using(var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read))
        using(var sibling=MemoryMappedFile.OpenExisting(other,MemoryMappedFileRights.Read))
        using(var otherView=sibling.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){
          bool Defaults()=>view.ReadDouble(0)==100&&view.ReadDouble(8)==1&&view.ReadDouble(16)==0x00ccff&&view.ReadDouble(24)==0;
          Assert(Defaults(),"Script panel: initial doubles are visible before the script starts");
          first.Set(0,42);first.Set(1,0);first.Set(2,0xffeecc);first.Set(3,1);
          Assert(view.ReadDouble(0)==42&&view.ReadDouble(8)==0&&view.ReadDouble(16)==0xffeecc&&view.ReadDouble(24)==1&&
            otherView.ReadDouble(0)==100,"Script panel: live controls update only the target launch");
          bool Reject(int index,double value){
            try{first.Set(index,value);return false;}catch(ArgumentOutOfRangeException){return true;}
          }
          Assert(Reject(0,double.NaN)&&Reject(0,double.PositiveInfinity)&&Reject(0,300)&&Reject(1,0.2)&&
            Reject(2,0x1000000)&&Reject(3,-1)&&view.ReadDouble(0)==42,"Script panel: invalid updates leave live values intact");
          first.Reset();
          Assert(Defaults(),"Script panel: reset propagates to the running reader");
        }
        first.Dispose();
        first.Set(0,42);
        bool gone=false;
        try{using(var late=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read)){}}
        catch(FileNotFoundException){gone=true;}
        Assert(gone&&first.Closed&&first.Value(0)==100&&!second.Closed,"Script panel: closing releases the mapping and ignores late UI updates");
      }
    }
  }
}
#endif
