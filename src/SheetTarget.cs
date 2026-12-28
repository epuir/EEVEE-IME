using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CSharp.RuntimeBinder;

namespace EeveeIme {
  // A single STA owns one bound application, book and worksheet for the
  // lifetime of a request. Never use the system-wide active workbook or
  // launch another Office process to find a target.
  internal sealed class SheetTarget:IDisposable {
    const string Changed="工作簿、工作表或选区已变化，请回到原位置重新生成";
    const string Edited="原单元格内容已变化，请重新生成，以免覆盖刚才的修改";
    const string Busy="表格暂时不可用，请结束单元格编辑或关闭对话框后重试";
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr window,uint flag);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder buffer,int count);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsChild(IntPtr parent,IntPtr child);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr window);
    delegate bool ChildWindow(IntPtr child,IntPtr arg);
    [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr root,ChildWindow each,IntPtr arg);
    [DllImport("oleacc.dll")]static extern int AccessibleObjectFromWindow(IntPtr hwnd,uint id,ref Guid iid,
      [MarshalAs(UnmanagedType.IDispatch)]out object window);
    static string ClassName(IntPtr hwnd){
      var name=new StringBuilder(128);
      GetClassName(hwnd,name,name.Capacity);
      return name.ToString();
    }
    static bool Frame(Native.Target t)=>
      t!=null&&t.Window!=IntPtr.Zero&&t.Process!=0&&SheetCommand.Host(t.App)&&
      Native.GetWindowThreadProcessId(t.Window,out uint pid)!=0&&pid==t.Process&&
      GetAncestor(t.Window,2)==t.Window&&ClassName(t.Window)=="XLMAIN"&&
      string.Equals(AppScope.FromProcess(pid),t.App,StringComparison.OrdinalIgnoreCase);
    // WPS can own XLMAIN in its shell and EXCEL7 in a different process.
    static bool InFrame(Native.Target t,IntPtr control)=>
      control!=IntPtr.Zero&&GetAncestor(control,2)==t.Window&&
      Native.GetWindowThreadProcessId(control,out uint pid)!=0&&
      (pid==t.Process||SheetCommand.Wps(t.App)&&SheetCommand.Wps(AppScope.FromProcess(pid))&&
        AppScope.SameOfficeFolder(t.Process,pid));
    // A sheet host permits generation. Only the focused grid can supply
    // an initial destination; never infer one from the formula bar.
    internal static bool IsSheetHost(Native.Target t)=>Frame(t)&&InFrame(t,t.Focus);
    static IntPtr Grid(Native.Target t){
      if(!IsSheetHost(t))return IntPtr.Zero;
      var h=t.Focus;
      for(int depth=0;depth<12&&h!=IntPtr.Zero&&h!=t.Window;depth++,h=GetAncestor(h,1)){
        if(ClassName(h)!="EXCEL7")continue;
        return h==t.Focus||InFrame(t,h)?h:IntPtr.Zero;
      }
      return IntPtr.Zero;
    }
    internal static bool IsGrid(Native.Target t)=>Grid(t)!=IntPtr.Zero;
    // The in-cell editor may temporarily take focus off EXCEL7. A request
    // there can still produce a copyable grid, never a guessed destination.
    internal static bool IsEditor(Native.Target t){
      if(!IsSheetHost(t))return false;
      var cls=ClassName(t.Focus);
      return cls=="EXCEL6"||cls=="XLDESK"||cls=="XLMAIN"||cls=="EXCEL<"||ClassName(GetAncestor(t.Focus,1))=="EXCEL<";
    }
    static bool Visible(IntPtr root,IntPtr grid){
#if CHECK
      // The isolated test workbooks are created in hidden Office processes.
      if(!IsWindowVisible(root))return true;
#endif
      return !IsIconic(root)&&IsWindowVisible(grid);
    }
    static bool Available(IntPtr root,IntPtr grid)=>Visible(root,grid)&&IsWindowEnabled(root)&&IsWindowEnabled(grid);
    // The preview owns focus at this point and the original editor may
    // have been destroyed. Only an explicit reselect may use the unique
    // visible grid under the original verified frame. Capture will still
    // validate the workbook, worksheet and selection before any write.
    internal static Native.Target Reselect(Native.Target original){
      if(!Frame(original))return null;
      var root=original.Window;
      var grid=IntPtr.Zero;
      EnumChildWindows(root,delegate(IntPtr child,IntPtr arg){
        if(ClassName(child)!="EXCEL7"||!Visible(root,child))return true;
        if(grid!=IntPtr.Zero||!InFrame(original,child)){grid=IntPtr.Zero;return false;}
        grid=child;
        return true;
      },IntPtr.Zero);
      if(grid==IntPtr.Zero)return null;
      var next=new Native.Target{Window=root,Process=original.Process,App=original.App,Focus=grid};
      return Grid(next)==grid&&Available(root,grid)?next:null;
    }
    sealed class References:IDisposable {
      readonly List<object> all=new List<object>();
      internal dynamic Keep(object value){
        if(value==null||!Marshal.IsComObject(value))throw new InvalidOperationException(Changed);
        all.Add(value);
        return value;
      }
      public void Dispose(){
        for(int i=all.Count-1;i>=0;i--){
          try{Marshal.ReleaseComObject(all[i]);}
          catch(InvalidComObjectException){}
        }
        all.Clear();
      }
    }
    readonly References held=new References();
    readonly Native.Target target;
    readonly IntPtr grid;
    dynamic app,book,sheet;
    string bookName;
    bool disposed;
    Snapshot original;
    internal int Row{get;private set;}
    internal int Column{get;private set;}
    internal int Rows{get;private set;}
    internal int Columns{get;private set;}
    internal string Name{get;private set;}
    internal string Title=>bookName+" · "+Name;
    internal string[,] Cells{get;private set;}
    SheetTarget(Native.Target t,IntPtr grid){
      target=new Native.Target{Window=t.Window,Focus=t.Focus,Process=t.Process,App=t.App};
      this.grid=grid;
    }
    public void Dispose(){
      if(disposed)return;
      disposed=true;
      original=null;Cells=null;app=book=sheet=null;
      held.Dispose();
    }
    static bool AutomationFailure(Exception e)=>e is COMException||e is InvalidComObjectException||
      e is RuntimeBinderException||e is InvalidCastException||e is NotSupportedException;
    internal static SheetTarget Capture(Native.Target t,bool readValues){
      var grid=Grid(t);
      if(grid==IntPtr.Zero)return null;
      var result=new SheetTarget(t,grid);
      bool keep=false;
      try{
        var dispatch=new Guid("00020400-0000-0000-C000-000000000046");
        if(AccessibleObjectFromWindow(grid,0xfffffff0,ref dispatch,out var native)!=0||native==null)return null;
        dynamic window=result.held.Keep(native);
        result.app=result.held.Keep((object)window.Application);
        result.CheckHandles((object)window);
        result.book=result.held.Keep((object)result.app.ActiveWorkbook);
        result.sheet=result.held.Keep((object)result.app.ActiveSheet);
        result.Name=(string)result.sheet.Name;
        result.bookName=(string)result.book.Name;
        using(var refs=new References()){
          dynamic range=result.Selection(refs,true);
          if(readValues){
            result.original=Snapshot.Read((object)range,result.Rows,result.Columns);
            result.Cells=result.original.Text();
            result.Selection(refs,false);
          }
        }
        keep=true;
        return result;
      }catch(Exception e)when(AutomationFailure(e)){return null;}
      finally{if(!keep)result.Dispose();}
    }
    void CheckHandles(object source){
      dynamic window=source;
      var active=new IntPtr((int)window.Hwnd);
      var root=new IntPtr((int)app.Hwnd);
      if(active!=target.Window&&active!=grid||GetAncestor(root,2)!=target.Window||
         root!=target.Window&&!IsChild(root,grid))
        throw new InvalidOperationException(Changed);
    }
    static void Dimensions(int rows,int columns){
      if(rows<1||columns<1||rows>500||columns>64||rows*columns>8000)
        throw new InvalidOperationException("请选一个更小的矩形区域，最多 500 行、64 列、合计 8000 格");
    }
    // WPS can return DBNull for a wholly empty rectangle while every cell
    // reports false. Split only inconclusive ranges, with a strict COM budget.
    // A true, unsupported subrange or still ambiguous cell always blocks.
    static bool VerifiedNoSpill(object source,int rows,int columns,ref int budget){
      if(--budget<0)return false;
      dynamic range=source;
      object state=range.HasSpill;
      if(false.Equals(state))return true;
      if(!(state is DBNull)||rows*columns==1)return false;
      int h=rows>=columns?rows/2:rows,w=rows>=columns?columns:columns/2;
      using(var refs=new References()){
        object first=refs.Keep((object)range.Resize[h,w]);
        if(!VerifiedNoSpill(first,h,w,ref budget))return false;
        dynamic cells=refs.Keep((object)range.Cells);
        dynamic anchor=refs.Keep((object)cells[rows==h?1:h+1,columns==w?1:w+1]);
        int below=rows==h?h:rows-h,across=columns==w?w:columns-w;
        object second=refs.Keep((object)anchor.Resize[below,across]);
        return VerifiedNoSpill(second,below,across,ref budget);
      }
    }
    const uint ExcelGeneralError=0x800A03ECu;
    // Some editions expose the newer COM members even though their Excel
    // engine has no dynamic arrays. A failed HasSpill alone is ambiguous.
    // Probe only metadata on this range and built-ins with literal arguments.
    internal static bool LegacyArrayApi(object source,object functions){
      bool Unavailable(Func<object> probe){
        try{probe();return false;}
        catch(COMException e)when((uint)e.HResult==ExcelGeneralError){return true;}
      }
      dynamic range=source,fn=functions;
      return Unavailable(()=>range.SavedAsArray)&&Unavailable(()=>fn.Sequence(1,1,1,1))&&
        3d.Equals((object)fn.Sum(1,2));
    }
    void Writable(References refs,object source,int height,int width){
      dynamic range=source;
      if(!false.Equals((object)range.MergeCells)||!false.Equals((object)range.HasArray))
        throw new InvalidOperationException("范围包含合并单元格或数组公式，请换一个普通矩形区域");
      object spill=false;
      try{
        spill=range.HasSpill;
      }catch(RuntimeBinderException){} // Older Excel releases have no dynamic arrays.
      catch(COMException e)when((uint)e.HResult==0x80020003u||(uint)e.HResult==0x80020006u){}
      catch(COMException e)when((uint)e.HResult==ExcelGeneralError&&
          string.Equals(target.App,"excel.exe",StringComparison.OrdinalIgnoreCase)){
        if(!LegacyArrayApi(source,(object)refs.Keep((object)app.WorksheetFunction)))
          throw new InvalidOperationException("无法核实选区是否包含溢出公式，请更换区域",e);
      }
      if(!false.Equals(spill)){
        int budget=128;
        if(!(spill is DBNull)||!SheetCommand.Wps(target.App)||!VerifiedNoSpill(source,height,width,ref budget))
          throw new InvalidOperationException("范围包含溢出公式或无法核实，请更换区域");
      }
      dynamic rows=refs.Keep((object)range.EntireRow),columns=refs.Keep((object)range.EntireColumn);
      if(!false.Equals((object)rows.Hidden)||!false.Equals((object)columns.Hidden))
        throw new InvalidOperationException("范围包含隐藏行列，请先检查筛选和隐藏状态");
    }
    dynamic Selection(References refs,bool first){
      if(disposed||Grid(target)!=grid||!Available(target.Window,grid))throw new InvalidOperationException(Changed);
      dynamic window=refs.Keep((object)app.ActiveWindow);
      CheckHandles((object)window);
      if(!ReferenceEquals((object)book,refs.Keep((object)app.ActiveWorkbook))||
         !ReferenceEquals((object)sheet,refs.Keep((object)app.ActiveSheet))||
         (string)book.Name!=bookName||(string)sheet.Name!=Name)
        throw new InvalidOperationException(Changed);
      if((bool)book.ReadOnly||(bool)sheet.ProtectContents)
        throw new InvalidOperationException("工作簿只读或工作表受保护，未读取或写入单元格");
      dynamic range=refs.Keep((object)window.Selection);
      if(!ReferenceEquals((object)sheet,refs.Keep((object)range.Parent)))throw new InvalidOperationException(Changed);
      dynamic areas=refs.Keep((object)range.Areas);
      if((int)areas.Count!=1)throw new InvalidOperationException("请选择一个连续的矩形区域");
      dynamic across=refs.Keep((object)range.Columns),down=refs.Keep((object)range.Rows);
      int row=(int)range.Row,column=(int)range.Column,rows=(int)down.Count,columns=(int)across.Count;
      Dimensions(rows,columns);
      if(first){Row=row;Column=column;Rows=rows;Columns=columns;}
      else if(Row!=row||Column!=column||Rows!=rows||Columns!=columns)throw new InvalidOperationException(Changed);
      Writable(refs,(object)range,rows,columns);
      return range;
    }
    dynamic Destination(References refs,int rows,int columns){
      Dimensions(rows,columns);
      if((Rows!=1||Columns!=1)&&(rows>Rows||columns>Columns))
        throw new InvalidOperationException("结果超出所选区域，请扩大选区或只选左上角起点");
      dynamic current=Selection(refs,false);
      if(original!=null)original.Verify((object)current);
      if(rows==Rows&&columns==Columns)return current;
      if(Row+rows-1>1048576||Column+columns-1>16384)throw new InvalidOperationException("结果超出工作表边界");
      dynamic cells=refs.Keep((object)sheet.Cells);
      dynamic anchor=refs.Keep((object)cells[Row,Column]);
      dynamic range=refs.Keep((object)anchor.Resize[rows,columns]);
      Writable(refs,(object)range,rows,columns);
      return range;
    }
    internal SheetWrite Prepare(int rows,int columns){
      try{
        using(var refs=new References()){
          var dest=(object)Destination(refs,rows,columns);
          return new SheetWrite(this,Snapshot.Read(dest,rows,columns));
        }
      }catch(Exception e)when(AutomationFailure(e)){throw new InvalidOperationException(Busy,e);}
    }
    // Batch horizontal runs of the same color. The addresses come only
    // from the verified local range, never from model-provided strings.
    void ColorCells(object destination,string[,] colors,bool square){
      var groups=new Dictionary<int,StringBuilder>();
      void Paint(int color,StringBuilder addresses){
        using(var refs=new References()){
          dynamic cells=refs.Keep((object)sheet.Range[addresses.ToString()]);
          dynamic fill=refs.Keep((object)cells.Interior);
          dynamic font=refs.Keep((object)cells.Font);
          fill.Color=color;
          font.Color=color;
          addresses.Clear();
        }
      }
      int h=colors.GetLength(0),w=colors.GetLength(1);
      for(int r=0;r<h;r++){
        for(int c=0;c<w;){
          int first=c;
          var hex=colors[r,c++];
          while(c<w&&hex==colors[r,c])c++;
          int rgb=int.Parse(hex.Substring(1),NumberStyles.HexNumber,Invariant);
          int color=((rgb&255)<<16)|(rgb&65280)|(rgb>>16);
          if(!groups.TryGetValue(color,out var addresses))groups.Add(color,addresses=new StringBuilder());
          if(addresses.Length>200)Paint(color,addresses);
          if(addresses.Length>0)addresses.Append(',');
          addresses.Append(SheetCommand.Column(Column+first)).Append(Row+r);
          if(c>first+1)addresses.Append(':').Append(SheetCommand.Column(Column+c-1)).Append(Row+r);
        }
      }
      foreach(var pair in groups)Paint(pair.Key,pair.Value);
      if(square){
        // This affects entire rows and columns, so it requires its own
        // unchecked-by-default opt-in on each new preview or destination.
        dynamic range=destination;
        range.ColumnWidth=2.5d;
        double width=Convert.ToDouble((object)range.Width,Invariant)/w;
        range.RowHeight=Math.Max(6d,Math.Min(width,60d));
      }
    }
    internal void Write(Snapshot before,object[,] values,string[,] colors=null,bool square=false){
      bool stored=false;
      try{
        using(var refs=new References()){
          dynamic range=Destination(refs,before.Rows,before.Columns);
          before.Verify((object)range);
          // One assignment to the already bound range, never Selection
          // again, and never simulate keys or use a clipboard paste.
          range.Formula=values;
          stored=true;
          if(colors!=null)ColorCells((object)range,colors,square);
        }
      }catch(Exception e)when(AutomationFailure(e)){
        if(stored)throw new InvalidOperationException("方块内容已写入，但部分颜色或尺寸设置失败，请先检查表格",e);
        throw new InvalidOperationException("表格拒绝写入，请检查选区、编辑状态和公式格式",e);
      }
    }
    internal object UnchangedCell(int row,int column,object value)=>
      original==null||row>=Rows||column>=Columns?null:original.UnchangedCell(row,column,value);
    internal sealed class Snapshot {
      readonly object[,] formulas,values;
      internal int Rows=>formulas.GetLength(0);
      internal int Columns=>formulas.GetLength(1);
      internal int Occupied{get;private set;}
      Snapshot(object[,] formulas,object[,] values){
        this.formulas=formulas;this.values=values;
        foreach(var value in formulas)if(!string.IsNullOrEmpty(Convert.ToString(value,Invariant)))Occupied++;
      }
      static object[,] Matrix(object value,int rows,int columns){
        if(rows==1&&columns==1&&!(value is Array))return new object[,]{{value}};
        var a=value as Array;
        if(a==null||a.Rank!=2||a.GetLength(0)!=rows||a.GetLength(1)!=columns)
          throw new InvalidOperationException(Busy);
        var result=new object[rows,columns];
        int top=a.GetLowerBound(0),left=a.GetLowerBound(1);
        for(int r=0;r<rows;r++)for(int c=0;c<columns;c++)result[r,c]=a.GetValue(r+top,c+left);
        return result;
      }
      internal static Snapshot Read(object source,int rows,int columns){
        dynamic range=source;
        return new Snapshot(Matrix((object)range.Formula,rows,columns),Matrix((object)range.Value2,rows,columns));
      }
      internal string[,] Text(){
        var text=new string[Rows,Columns];
        for(int r=0;r<Rows;r++)for(int c=0;c<Columns;c++)text[r,c]=TextAt(r,c);
        return text;
      }
      string TextAt(int r,int c){
        var f=Convert.ToString(formulas[r,c],Invariant)??"";
        return f.StartsWith("=",StringComparison.Ordinal)&&Equals(values[r,c],f)?"'"+f:f;
      }
      // TSV has no notion of a text number, Boolean or a literal beginning
      // with '='. Preserve the cell's type on an unchanged edit round-trip.
      internal object UnchangedCell(int row,int column,object incoming){
        var prior=values[row,column];
        if(incoming==null||prior==null)return null;
        string shown=TextAt(row,column);
        if(shown.StartsWith("=",StringComparison.Ordinal))return null;
        string text=incoming is double n?n.ToString("G15",Invariant):Convert.ToString(incoming,Invariant);
        if(text!=shown)return null;
        if(prior is string literal&&literal.Length<=32766)return "'"+literal;
        return prior is bool||prior is double?prior:null;
      }
      internal void Verify(object range){
        var next=Read(range,Rows,Columns);
        for(int r=0;r<Rows;r++)for(int c=0;c<Columns;c++)
          if(!Equals(formulas[r,c],next.formulas[r,c])||!Equals(values[r,c],next.values[r,c]))
            throw new InvalidOperationException(Edited);
      }
    }
  }
  internal sealed class SheetWrite {
    readonly SheetTarget target;
    readonly SheetTarget.Snapshot before;
    bool used;
    internal int Occupied=>before.Occupied;
    internal SheetWrite(SheetTarget target,SheetTarget.Snapshot before){this.target=target;this.before=before;}
    internal void Apply(object[,] data,string[,] colors=null,bool square=false){
      if(used||data==null||data.GetLength(0)!=before.Rows||data.GetLength(1)!=before.Columns)
        throw new InvalidOperationException("写入范围与预览不一致，请重新生成");
      if(colors!=null&&(colors.GetLength(0)!=before.Rows||colors.GetLength(1)!=before.Columns))
        throw new InvalidOperationException("像素画尺寸与目标范围不一致");
      var safe=new object[before.Rows,before.Columns];
      for(int r=0;r<before.Rows;r++)for(int c=0;c<before.Columns;c++){
        var v=data[r,c];
        var kept=target.UnchangedCell(r,c,v);
        if(kept!=null){safe[r,c]=kept;continue;}
        if(v is string text){
          bool formula=text.StartsWith("=",StringComparison.Ordinal);
          if(text.Length>(formula?SheetGrid.MaxFormula:32766)||text.IndexOf('\0')>=0)throw new InvalidOperationException("单元格文字过长或含无效字符");
          safe[r,c]=text.Length==0?null:formula?text:"'"+text;
        }else if(v==null||v is bool||v is double n&&!double.IsInfinity(n)&&!double.IsNaN(n))safe[r,c]=v;
        else throw new InvalidOperationException("单元格数据类型不支持");
      }
      used=true;
      target.Write(before,safe,colors,square);
    }
  }
}
