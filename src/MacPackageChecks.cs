#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace EeveeIme {
  internal static partial class MacTaskPackage {
    // Exercise the native packaging path without checking a user's original
    // script into source control. This hook is absent from release builds.
    internal static byte[] TestEyeFixture(TaskExport fixture)=>PackageEye(fixture,CancellationToken.None);
  }

  internal static partial class Checks {
    static Dictionary<string,byte[]> MacArchive(byte[] bytes,string program){
      var entries=new Dictionary<string,byte[]>();
      using(var zip=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read)){
        foreach(var entry in zip.Entries){
          var name=entry.FullName;
          int mode=(entry.ExternalAttributes>>16)&0xffff;
          if(mode!=(name==program?0x81ed:0x81a4)||(entry.ExternalAttributes&0xffff)!=0)
            throw new Exception("Mac: wrong file mode in ZipArchive for "+name);
          if(name.StartsWith("/")||name.Contains("\\")||name.Contains(":")||name.Contains(".."))
            throw new Exception("Mac: unsafe archive path");
          using(var stream=entry.Open())
          using(var file=new MemoryStream()){
            stream.CopyTo(file);entries.Add(name,file.ToArray());
          }
        }
      }
      // ZipArchive on Windows does not report the Unix creator platform.
      int U16(int offset)=>BitConverter.ToUInt16(bytes,offset);
      int entryAt=BitConverter.ToInt32(bytes,bytes.Length-6);
      for(int i=0;i<entries.Count;i++){
        int p=entryAt,len=U16(p+28);
        string name=Encoding.UTF8.GetString(bytes,p+46,len);
        if(bytes[p+5]!=3||!entries.ContainsKey(name)||U16(p+40)!=(name==program?0x81ed:0x81a4)||
           (U16(p+8)&0x800)==0||(U16(BitConverter.ToInt32(bytes,p+42)+6)&0x800)==0)
          throw new Exception("Mac: missing UTF-8 flag or incorrect executable permissions on "+name);
        entryAt+=46+len+U16(p+30)+U16(p+32);
      }
      Assert(entryAt==bytes.Length-22&&entries.ContainsKey(program)&&
        Encoding.UTF8.GetString(entries["使用说明.txt"]).Contains("未经 Apple 公证"),
        "Mac: Finder paths, UTF-8, Unix modes and security notice");
      return entries;
    }
    static XmlNode MacPlist(byte[] bytes){
      var xml=new XmlDocument{XmlResolver=null};
      using(var reader=XmlReader.Create(new MemoryStream(bytes),new XmlReaderSettings{DtdProcessing=DtdProcessing.Ignore,XmlResolver=null}))
        xml.Load(reader);
      return xml.SelectSingleNode("/plist[@version='1.0']/dict");
    }
    static int MacBig(byte[] data,int at)=>System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(data,at));
    static void CheckMacBinary(byte[] data){
      bool x64=false,arm64=false;
      Assert(MacBig(data,0)==unchecked((int)0xcafebabe)&&MacBig(data,4)==2,"Mac: universal binary header");
      for(int p=8;p<=28;p+=20){
        int cpu=MacBig(data,p),offset=MacBig(data,p+8),size=MacBig(data,p+12);
        Assert(size>32&&offset>=48&&offset<=data.Length-size&&BitConverter.ToUInt32(data,offset)==0xfeedfacf&&
          BitConverter.ToInt32(data,offset+4)==cpu&&BitConverter.ToInt32(data,offset+12)==2,"Mac: valid Mach-O executable slice");
        x64|=cpu==0x01000007;arm64|=cpu==0x0100000c;
      }
      Assert(x64&&arm64,"Mac: Intel and Apple silicon");
    }
    static async Task CheckMacPackage(){
      const string header="<#EeveePanel:toggle|开启护眼|1;range|降低亮度|0|65|1|12;range|暖色强度|0|60|1|18;color|护眼色|#FFB568;"+
        "toggle|屏幕1|1;toggle|屏幕2|1;toggle|屏幕3|1;toggle|屏幕4|1;toggle|屏幕5|1;toggle|屏幕6|1;"+
        "range|屏1强度|0|150|1|100;range|屏2强度|0|150|1|100;range|屏3强度|0|150|1|100;"+
        "range|屏4强度|0|150|1|100;range|屏5强度|0|150|1|100;range|屏6强度|0|150|1|100#>";
      const string sample=header+"Write-Output 'private-sample'",title="测试 & 护眼";
      var none=CancellationToken.None;
      void Reject(Action action,string label){
        try{action();}catch(Exception e)when(e is OperationCanceledException||e is InvalidOperationException){
          Assert(true,"Mac: reject "+label);return;
        }
        throw new Exception("Mac: accepted "+label);
      }
      TaskExport Snapshot(string code,double[] state=null){
        var row=EffectRecord.Program("Windows PowerShell",code,title);
        row.DirectoryPath=@"C:\private-folder";
        return new TaskExport(row,state);
      }
      var other=Snapshot(sample);
      Assert(!MacTaskPackage.IsEye(other)&&!MacTaskPackage.IsEye(Snapshot("Write-Output '护眼模式'")),
        "Mac: neither a similar title nor an identical panel identifies the native port");
      Reject(()=>MacTaskPackage.Eye(other,none),"different script");
      const string zsh="#!/bin/zsh\nprintf '%s\\n' '你好，Mac'\n";
      Reject(()=>MacTaskPackage.Script(other,zsh.Replace("\n","\r\n"),none),"modified line endings");
      Reject(()=>MacTaskPackage.Script(other,"\uFEFF"+zsh,none),"unexpected BOM");
      Reject(()=>MacTaskPackage.Script(other,zsh,new CancellationToken(true)),"cancelled export");
      var badName=EffectRecord.Program("Windows PowerShell","Write-Output 'private-sample'","示例");
      badName.FavoriteName=@"..\..\private-folder";
      var script=MacTaskPackage.Script(new TaskExport(badName),zsh,none);
      var text=MacArchive(script,"Mac 任务.command");
      Assert(text.Count==2&&text["Mac 任务.command"].SequenceEqual(Encoding.UTF8.GetBytes(zsh))&&
        text.Values.All(v=>!Encoding.UTF8.GetString(v).Contains("private-")),"Mac: only the reviewed code and instructions, no Windows metadata");
      bool saveSamples=!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EEVEE_CHECK_DIR"));
      Assert(other.FileName(ExportFormat.MacScript).EndsWith(" - macOS.zip")&&
        TaskExport.Extension(ExportFormat.MacEye)==".zip","Mac: both targets use a zip archive");
      Reject(()=>other.Build(ExportFormat.MacScript,none),"unreviewed Windows source");
      Reject(()=>TaskExport.Save(Path.Combine(where,"bad.exe"),ExportFormat.MacScript,script,false,none),"wrong extension");
      if(saveSamples)TaskExport.Save(Path.Combine(where,"Script.zip"),ExportFormat.MacScript,script,false,none);

      var state=new double[]{0,14,30,0xab89ff,1,0,1,1,1,0,100,0,20,50,149,150};
      string source=Environment.GetEnvironmentVariable("EEVEE_CHECK_EYE_SOURCE");
      bool original=!string.IsNullOrEmpty(source);
      string code=original?File.ReadAllText(source,Encoding.UTF8).Trim():sample;
      if(original){
        Assert(MacTaskPackage.IsEye(Snapshot(code)),"Mac: recognize the original Windows task without invoking it");
        Assert(!MacTaskPackage.IsEye(Snapshot(code+";Write-Output 1"))&&
          !MacTaskPackage.IsEye(Snapshot(code.Replace("屏幕5","屏幕五")))&&
          !MacTaskPackage.IsEye(Snapshot(code.Replace("|65|","|66|"))),"Mac: reject changed logic, labels or ranges");
        code=header+code.Substring(code.IndexOf("#>",StringComparison.Ordinal)+2);
      }
      var task=Snapshot(code.Replace("|65|1|12","|65|1|11"),state);
      if(original)Assert(MacTaskPackage.IsEye(task),"Mac: allow custom initial settings for the same script");
      var archive=await Task.Run(()=>original?MacTaskPackage.Eye(task,none):MacTaskPackage.TestEyeFixture(task));
      const string app=title+".app/Contents/",res=app+"Resources/",exe=app+"MacOS/EyeComfort";
      var files=MacArchive(archive,exe);
      Assert(files.Count==14,"Mac: native executable, plists, nine portraits, icon and instructions only");
      CheckMacBinary(files[exe]);
      XmlNode Field(XmlNode dict,string key)=>dict.SelectSingleNode("key[.='"+key+"']/following-sibling::*[1]");
      var info=MacPlist(files[app+"Info.plist"]);
      Assert(Field(info,"CFBundleDisplayName").InnerText==title&&Field(info,"CFBundleExecutable").InnerText=="EyeComfort"&&
        Field(info,"LSMinimumSystemVersion").InnerText=="13.0"&&Field(info,"CFBundleIconFile").InnerText=="AppIcon.icns",
        "Mac: native Info.plist, escaped title and macOS minimum");
      var settings=MacPlist(files[res+"Task.plist"]);
      int[] Values(string key)=>Field(settings,key).ChildNodes.Cast<XmlNode>().Select(n=>XmlConvert.ToInt32(n.InnerText)).ToArray();
      var defaults=Values("Defaults");
      Assert(defaults.Length==16&&defaults[0]==1&&defaults[1]==11&&defaults[3]==0xffb568&&
        Values("Values").SequenceEqual(state.Select(v=>(int)v)),"Mac: retain live values and independent reset defaults");
      Assert(Field(settings,"Title").InnerText==title&&Field(settings,"Skin").InnerText==task.ExportSkin.Id.ToString()&&
        Field(settings,"Dark").Name==(task.ExportSkin.Dark?"true":"false")&&settings.SelectNodes("key").Count==6,
        "Mac: settings contain only the intended public values");
      var themes=Field(settings,"Themes").ChildNodes;
      Assert(themes.Count==18&&Enumerable.Range(0,18).All(i=>Field(themes[i],"Name").InnerText==SkinCatalog.Get(i%9).Name&&
        themes[i].SelectNodes("integer").Count==7&&XmlConvert.ToInt32(Field(themes[i],"Ink").InnerText)>>16==SkinCatalog.Get(i%9,i>=9).Ink.R),
        "Mac: nine themes in day and night order");
      Assert(Enumerable.Range(0,9).All(i=>{
        var image=files[res+"Skin"+i+".png"];
        return image.Length>512&&BitConverter.ToUInt32(image,0)==0x474e5089&&MacBig(image,16)==256&&MacBig(image,20)==256;
      }),"Mac: nine 256 px PNGs rendered offscreen");
      var icon=files[res+"AppIcon.icns"];
      Assert(Encoding.ASCII.GetString(icon,0,4)=="icns"&&MacBig(icon,4)==icon.Length,"Mac: icon family header");
      int at=8;
      for(int size=16;size<=1024;size*=2){
        if(MacBig(icon,at+24)!=size||MacBig(icon,at+28)!=size)throw new Exception("Mac: invalid icon size");
        at+=MacBig(icon,at+4);
      }
      Assert(at==icon.Length,"Mac: icon representations 16 to 1024 px");
      if(saveSamples)File.WriteAllBytes(Path.Combine(where,"Eye.zip"),archive);
    }
  }
}
#endif
