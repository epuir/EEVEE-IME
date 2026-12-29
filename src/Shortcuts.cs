using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Input;
using Microsoft.Win32;

namespace EeveeIme{
  internal sealed class ShortcutSpec{
    internal string Id,Group,Title;
    internal int Scope,Default;
  }

  internal static class Shortcuts{
    const string RegistryPath=@"Software\EEVEE-IME",ValueName="ShortcutsV1";
    internal static readonly ShortcutSpec[] All=ReadManifest().ToArray();
    internal static Dictionary<string,int> Current=Load();
    internal static int Code(string id)=>Current[id];
    internal static string Label(string id)=>Display(Code(id));
    internal static Dictionary<string,int> Defaults()=>All.ToDictionary(a=>a.Id,a=>a.Default);
    static IEnumerable<ShortcutSpec> ReadManifest(){
      using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Shortcuts.inc"))){
        string line;
        while((line=reader.ReadLine())!=null){
          if(!line.StartsWith("EEVEE_KEY(",StringComparison.Ordinal))continue;
          int end=line.IndexOf(')');
          var fields=line.Substring(10,end-10).Split(',');
          var labels=line.Substring(line.IndexOf("//",StringComparison.Ordinal)+2).Trim().Split('|');
          yield return new ShortcutSpec{Id=fields[0],Scope=Convert.ToInt32(fields[1].Trim(),16),
            Default=Convert.ToInt32(fields[3].Trim(),16),Group=labels[0],Title=labels[1]};
        }
      }
    }
    static Dictionary<string,int> Load(){
#if !CHECK
      try{
        using(var key=Registry.CurrentUser.OpenSubKey(RegistryPath))
          return Decode(key?.GetValue(ValueName) as string);
      }catch(Exception){return Defaults();}
#else
      return Defaults();
#endif
    }
    internal static Dictionary<string,int> Decode(string data){
      var map=Defaults();
      var saved=new HashSet<string>();
      foreach(var pair in (data??"").Split(';')){
        var parts=pair.Split('=');int code;
        if(parts.Length==2&&map.ContainsKey(parts[0])&&int.TryParse(parts[1],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out code)){
          map[parts[0]]=code;
          saved.Add(parts[0]);
        }
      }
      // Preserve older custom shortcuts. Do not claim the default for a
      // newly added action if some other action is already using it.
      foreach(string id in new[]{"Terminal","DesktopCommand"})
        if(!saved.Contains(id)&&map.Any(p=>p.Key!=id&&p.Value==map[id]))map[id]=0;
      return Validate(map)==null?map:Defaults();
    }
    internal static string Encode(Dictionary<string,int> map)=>string.Concat(All.Where(a=>map[a.Id]!=a.Default)
      .Select(a=>a.Id+"="+map[a.Id].ToString("X",CultureInfo.InvariantCulture)+";"));
    internal static void Store(Dictionary<string,int> map){
#if !CHECK
      using(var key=Registry.CurrentUser.CreateSubKey(RegistryPath))
        key.SetValue(ValueName,Encode(map),RegistryValueKind.String);
#endif
      Current=new Dictionary<string,int>(map);
    }

    internal static int ReadKey(KeyEventArgs e){
      var key=e.Key==Key.System?e.SystemKey:e.Key==Key.ImeProcessed?e.ImeProcessedKey:e.Key;
      int vk=KeyInterop.VirtualKeyFromKey(key);
      if(vk==0||vk==0x5b||vk==0x5c||vk>=0xa0&&vk<=0xa5||vk>=16&&vk<=18)return 0;
      // The keypad and top row are aliases throughout the WPF interface.
      if(vk>=0x60&&vk<=0x69)vk=vk-0x60+0x30;
      return vk|((int)Keyboard.Modifiers<<8);
    }
    internal static bool Match(string id,KeyEventArgs e)=>ReadKey(e)==Code(id);

    internal static string Display(int code){
      if(code==0)return "未设置";
      if(code==0x4bc)return "<";
      if(code==0x4be)return ">";
      string text=((code&0x200)!=0?"Ctrl+":"")+((code&0x100)!=0?"Alt+":"")+((code&0x400)!=0?"Shift+":"")+((code&0x800)!=0?"Win+":"");
      int vk=code&255;
      switch(vk){
        case 8:return text+"退格";case 9:return text+"Tab";case 13:return text+"回车";
        case 27:return text+"Esc";case 32:return text+"空格";case 33:return text+"PgUp";case 34:return text+"PgDn";
        case 37:return text+"←";case 38:return text+"↑";case 39:return text+"→";case 40:return text+"↓";
        case 0xba:return text+";";case 0xbb:return text+"=";case 0xbc:return text+",";
        case 0xbd:return text+"-";case 0xbe:return text+".";case 0xbf:return text+"/";case 0xc0:return text+"`";
        case 0xdb:return text+"[";case 0xdc:return text+"\\";case 0xdd:return text+"]";case 0xde:return text+"'";
      }
      if(vk>=48&&vk<=57)return text+(char)vk;
      return text+KeyInterop.KeyFromVirtualKey(vk);
    }

    internal static string Invalid(ShortcutSpec spec,int code){
      int vk=code&255,mods=code>>8;
      bool global=spec.Scope==0x1fff;
      if(code<=0||code>0xfff||vk<8||vk>=16&&vk<=18||vk>=0xa0&&vk<=0xa5||vk==0x5b||vk==0x5c||
        vk==0xe5||vk==0xe7||vk>=0x60&&vk<=0x69||KeyInterop.KeyFromVirtualKey(vk)==Key.None)
        return "请选择其他按键";
      if((mods&8)!=0&&!global)return "仅全局快捷键可使用 Win 组合";
      if(code==0x173||code==0x109||code==0x21b||code==0x32e||code==0x61b||code==0x820||code==0x84c)
        return "这个组合由系统使用，请换一个";
      if((mods&11)==0){
        if(global)return "全局快捷键需要搭配 Ctrl、Alt 或 Win";
        if(vk>=65&&vk<=90)return "字母键请搭配 Ctrl 或 Alt，避免影响打字";
        if((spec.Scope&1)!=0&&(vk>=48&&vk<=57||mods==0&&(vk==8||vk==9||vk==13||vk==27||vk==32||vk>=33&&vk<=46)))
          return "这个按键会影响正常输入，请搭配修饰键";
      }
      return null;
    }
    internal static string Validate(Dictionary<string,int> map){
      var seen=new Dictionary<int,List<ShortcutSpec>>();
      foreach(var spec in All){
        int code=map[spec.Id];
        if(code==0&&(spec.Id=="Terminal"||spec.Id=="DesktopCommand"))continue;
        var reason=Invalid(spec,code);
        if(reason!=null)return spec.Title+" · "+reason;
        List<ShortcutSpec> entries;
        if(!seen.TryGetValue(code,out entries))seen[code]=entries=new List<ShortcutSpec>();
        foreach(var prev in entries)
          if((spec.Scope&prev.Scope)!=0)return Display(code)+" 冲突  ·  "+prev.Title+" / "+spec.Title;
        entries.Add(spec);
      }
      return null;
    }
  }
}
