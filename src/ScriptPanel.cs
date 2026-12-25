using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.AccessControl;
using System.Security.Principal;

namespace EeveeIme {
  // A plain PowerShell block comment is part of the preview and the saved
  // command. Only a confirmed launch creates a fresh set of shared values.
  internal sealed class ScriptPanel:IDisposable {
    internal const string Prefix="<#EeveePanel:";
    const int HeaderLimit=6144;
    internal sealed class Item {
      internal readonly string Kind,Label;
      internal readonly double Min,Max,Step,Default;
      internal readonly string[] Options;
      internal Item(string kind,string label,decimal min,decimal max,decimal step,decimal value,string[] options=null){
        Kind=kind;Label=label;Min=(double)min;Max=(double)max;Step=(double)step;
        Default=(double)value;Options=options??Array.Empty<string>();
      }
      internal double Snap(double value){
        if(double.IsNaN(value)||double.IsInfinity(value)||value<Min-1e-7||value>Max+1e-7)
          throw new ArgumentOutOfRangeException(nameof(value));
        if(Kind!="range"){
          if(value!=Math.Truncate(value))throw new ArgumentOutOfRangeException(nameof(value));
          return value;
        }
        // Decimal steps avoid cumulative drift from the WPF slider. The
        // maximum is a valid final tick even if the last interval is shorter.
        decimal min=(decimal)Min,max=(decimal)Max,step=(decimal)Step;
        decimal v=Math.Max(min,Math.Min(max,(decimal)value));
        decimal lower=min+decimal.Floor((v-min)/step)*step;
        decimal upper=Math.Min(max,lower+step);
        return (double)(v-lower<upper-v?lower:upper);
      }
    }

    static InvalidOperationException Invalid(string reason)=>
      new InvalidOperationException("任务中心参数面板无效，请检查"+reason);
    static int Start(string code){
      int i=0;
      while(i<code.Length&&(char.IsWhiteSpace(code[i])||code[i]=='\uFEFF'))i++;
      return i;
    }
    internal static bool Marked(string code)=>!string.IsNullOrEmpty(code)&&
      string.Compare(code,Start(code),Prefix,0,Prefix.Length,StringComparison.OrdinalIgnoreCase)==0;
    static decimal Number(string value){
      int dot=value.IndexOf('.');
      if(value.Length>24||value.Length==0||dot>=0&&value.Length-dot>7||
         !decimal.TryParse(value,NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,
           CultureInfo.InvariantCulture,out var number)||Math.Abs(number)>1000000000m)
        throw Invalid("数值范围和小数位数");
      return number;
    }
    static void Label(string text,HashSet<string> used){
      if(text.Length==0||text.Length>24||!used.Add(text))throw Invalid("名称长度或重复名称");
      for(int i=0;i<text.Length;i++){
        if(char.IsSurrogatePair(text,i)){i++;continue;}
        if(char.IsSurrogate(text[i])||char.GetUnicodeCategory(text,i)==UnicodeCategory.Format||
           text[i]=='#'||text[i]=='<'||text[i]=='>')throw Invalid("名称中的特殊字符");
      }
    }
    static Item ParseItem(string row,HashSet<string> names){
      var f=row.Split('|');
      if(f.Length<3)throw Invalid("控件字段");
      for(int i=0;i<f.Length;i++)f[i]=f[i].Trim();
      var kind=f[0].ToLowerInvariant();
      Label(f[1],names);
      switch(kind){
        case "range" when f.Length==6:
          decimal min=Number(f[2]),max=Number(f[3]),step=Number(f[4]),value=Number(f[5]);
          if(min>=max||step<=0||step>max-min||max-min>step*1000000m||
             value<min||value>max||value!=max&&(value-min)%step!=0)
            throw Invalid("滑块范围、步长或默认值");
          return new Item(kind,f[1],min,max,step,value);
        case "toggle" when f.Length==3&&(f[2]=="0"||f[2]=="1"):
          return new Item(kind,f[1],0,1,1,f[2]=="1"?1:0);
        case "color" when f.Length==3&&f[2].Length==7&&f[2][0]=='#':
          if(!int.TryParse(f[2].Substring(1),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out int color))
            throw Invalid("颜色格式 #RRGGBB");
          return new Item(kind,f[1],0,0xffffff,1,color);
        case "choice" when f.Length>=5&&f.Length<=15:
          var choices=new string[f.Length-3];
          var labels=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
          for(int i=0;i<choices.Length;i++){
            choices[i]=f[i+3];
            Label(choices[i],labels);
          }
          if(!int.TryParse(f[2],NumberStyles.None,CultureInfo.InvariantCulture,out int index)||index>=choices.Length)
            throw Invalid("选项默认序号（从 0 开始）");
          return new Item(kind,f[1],0,choices.Length-1,1,index,choices);
        default:throw Invalid("控件类型或字段数量");
      }
    }
    internal static ScriptPanel Parse(string code){
      if(!Marked(code))return null;
      int start=Start(code)+Prefix.Length;
      int end=code.IndexOf("#>",start,StringComparison.Ordinal);
      if(end<0||end-start>HeaderLimit||string.IsNullOrWhiteSpace(code.Substring(end+2))||
         code.IndexOf(Prefix,start,StringComparison.OrdinalIgnoreCase)>=0)
        throw Invalid("声明长度、重复声明、结束符或脚本正文");
      for(int i=start;i<end;i++){
        if(char.IsControl(code[i])||code[i]=='\u2028'||code[i]=='\u2029')throw Invalid("声明中的控制符");
      }
      var rows=code.Substring(start,end-start).Split(';');
      if(rows.Length>16)throw Invalid("控件数量（1 至 16 个）");
      var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var items=new Item[rows.Length];
      for(int i=0;i<rows.Length;i++)items[i]=ParseItem(rows[i],names);
      return new ScriptPanel(items);
    }

    internal readonly Item[] Items;
    readonly double[] values;
    readonly object gate=new object();
    MemoryMappedFile map;
    MemoryMappedViewAccessor writer;
    string name;
    bool closed;
    ScriptPanel(Item[] items){
      Items=items;
      values=Array.ConvertAll(items,item=>item.Default);
    }
    internal bool Closed{get{lock(gate)return closed;}}
    internal double Value(int index){lock(gate)return values[index];}
    void Write(int index,double value){
      writer?.Write(index*sizeof(double),value);
      values[index]=value;
    }
    internal void Set(int index,double value){
      lock(gate)if(!closed)Write(index,Items[index].Snap(value));
    }
    internal void Reset(){
      lock(gate)if(!closed)for(int i=0;i<Items.Length;i++)Write(i,Items[i].Default);
    }
    internal string Open(){
      lock(gate){
        if(closed)throw new ObjectDisposedException(nameof(ScriptPanel));
        if(map!=null)return name;
        // Only this initial, non-inheritable handle is writable. Subsequent
        // opens by name require the same user's SID and an explicit read view.
        var security=new MemoryMappedFileSecurity();
        security.SetAccessRuleProtection(true,false);
        using(var identity=WindowsIdentity.GetCurrent()){
          security.AddAccessRule(new AccessRule<MemoryMappedFileRights>(identity.User,
            MemoryMappedFileRights.Read,AccessControlType.Allow));
        }
        name=@"Local\EEVEE.Panel."+Guid.NewGuid().ToString("N");
        int bytes=Items.Length*sizeof(double);
        map=MemoryMappedFile.CreateNew(name,bytes,MemoryMappedFileAccess.ReadWrite,
          MemoryMappedFileOptions.None,security,HandleInheritability.None);
        try{
          writer=map.CreateViewAccessor(0,bytes,MemoryMappedFileAccess.ReadWrite);
          writer.WriteArray(0,values,0,values.Length);
          return name;
        }catch{Dispose();throw;}
      }
    }
    public void Dispose(){
      lock(gate){
        if(closed)return;
        closed=true;
        try{writer?.Dispose();}finally{map?.Dispose();}
      }
    }
  }
}
