#if CHECK
using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace EeveeIme {
  internal static partial class Checks {
    delegate bool SheetEnum(IntPtr w,IntPtr arg);
    [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr root,SheetEnum cb,IntPtr arg);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr w,uint id);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr w,StringBuilder buffer,int length);
    internal sealed class ArrayApiProbe {
      internal bool Metadata,DynamicArrays,Broken;
      static COMException Unavailable()=>new COMException("Unavailable",unchecked((int)0x800A03EC));
      public bool SavedAsArray=>Metadata?false:throw Unavailable();
      public double Sequence(int rows,int columns,int start,int step)=>DynamicArrays?1d:throw Unavailable();
      public double Sum(int a,int b)=>Broken?0d:a+b;
    }
    // Opt-in fixtures only. The new process must be hidden, own no
    // documents and have a PID which did not exist before activation.
    static async System.Threading.Tasks.Task CheckSheetTarget(){
      var probe=new ArrayApiProbe();
      Assert(SheetTarget.LegacyArrayApi(probe,probe),"Sheets: legacy Excel needs two unavailable dynamic array probes and a healthy control");
      probe.Metadata=true;
      Assert(!SheetTarget.LegacyArrayApi(probe,probe),"Sheets: supported range metadata blocks the legacy fallback");
      probe.Metadata=false;probe.DynamicArrays=true;
      Assert(!SheetTarget.LegacyArrayApi(probe,probe),"Sheets: a working SEQUENCE blocks the legacy fallback");
      probe.DynamicArrays=false;probe.Broken=true;
      Assert(!SheetTarget.LegacyArrayApi(probe,probe),"Sheets: an unreliable calculation engine cannot authorize a write");
      foreach(string prog in new[]{"Excel.Application","KET.Application"}){
        var type=Type.GetTypeFromProgID(prog);
        if(type==null){Console.WriteLine("SKIP "+prog+" not installed");continue;}
        var pids=Process.GetProcesses().Select(p=>{using(p)return p.Id;}).ToArray();
        dynamic app=null,books=null,book=null,sheet=null;
        bool own=false;
        try{
          app=Activator.CreateInstance(type);
          var hwnd=new IntPtr((int)app.Hwnd);
          Native.GetWindowThreadProcessId(hwnd,out uint pid);
          if(pid==0||pids.Contains((int)pid)||(bool)app.Visible){
            Console.WriteLine("SKIP "+prog+" no isolated application");continue;
          }
          books=app.Workbooks;
          if((int)books.Count!=0){Console.WriteLine("SKIP "+prog+" not empty");continue;}
          own=true;
          book=books.Add();
          sheet=app.ActiveSheet;
          var root=GetAncestor(new IntPtr((int)app.Hwnd),2);
          Native.GetWindowThreadProcessId(root,out uint owner);
          var t=new Native.Target{Window=root,Process=owner,App=AppScope.FromProcess(owner)};
          var formula=IntPtr.Zero;
          EnumChildWindows(root,delegate(IntPtr child,IntPtr _){
            var name=new StringBuilder(128);
            GetClassName(child,name,name.Capacity);
            Native.GetWindowThreadProcessId(child,out uint childPid);
            if(childPid==pid&&name.ToString()=="EXCEL7"&&t.Focus==IntPtr.Zero)t.Focus=child;
            if((childPid==pid||childPid==owner)&&name.ToString()=="EXCEL<")formula=child;
            return true;
          },IntPtr.Zero);
          bool Blocked(Action action){
            try{action();return false;}catch(InvalidOperationException){return true;}
          }
          Assert(SheetTarget.IsGrid(t),prog+" bound its own grid only");
          var editor=new Native.Target{Window=root,Focus=formula!=IntPtr.Zero?formula:root,Process=owner,App=t.App};
          Assert(SheetTarget.IsSheetHost(editor)&&SheetTarget.IsEditor(editor)&&!SheetTarget.IsGrid(editor)&&
            SheetTarget.Capture(editor,false)==null,prog+" non-grid editor can generate but has no implicit write target");
          await CheckSheetRebind(prog,editor,t,(object)sheet);
          var wrong=new Native.Target{Window=root,Focus=t.Focus,Process=owner+1,App=t.App};
          Assert(!SheetTarget.IsSheetHost(wrong)&&SheetTarget.Reselect(wrong)==null,prog+" reject a stale frame PID");
          wrong.Process=owner;wrong.App=t.App=="excel.exe"?"et.exe":"excel.exe";
          Assert(!SheetTarget.IsSheetHost(wrong)&&SheetTarget.Reselect(wrong)==null,prog+" reject a mismatched Office host");
          wrong.App=t.App;wrong.Window=t.Focus;
          Assert(!SheetTarget.IsSheetHost(wrong)&&SheetTarget.Reselect(wrong)==null,prog+" never search an unrelated root");
          sheet.Range["H2:I3"].Select();
          var rebound=SheetTarget.Reselect(editor);
          Assert(rebound!=null&&rebound.Window==root&&rebound.Process==owner&&rebound.Focus==t.Focus&&
            !SheetTarget.IsGrid(editor),prog+" explicit reselect returns only the original frame's grid without mutating the editor");
          using(var session=new SheetSession()){
            Assert(Blocked(()=>session.Capture(editor,true,true).GetAwaiter().GetResult()),prog+" edits cannot move to another selection");
            var selection=session.Capture(editor,false,true).GetAwaiter().GetResult();
            var data=SheetGrid.Parse("=B2+$C$2",2,8,2,2,true,false);
            Assert(selection!=null&&selection.Row==2&&selection.Column==8&&session.Prepare(data).GetAwaiter().GetResult()==0,
              prog+" background STA captures and prepares the same rectangle");
            session.Apply(data).GetAwaiter().GetResult();
            Assert((string)sheet.Range["I3"].Formula=="=C3+$C$2",prog+" real two-dimensional formula fill through the background STA");
          }
          sheet.Range["F10"].Select();
          using(var session=new SheetSession()){
            var selection=session.Capture(editor,false,true).GetAwaiter().GetResult();
            var preview=SheetGrid.ParsePreview("收入\t支出\t净额\n500\t120\t=A2-B2");
            var data=preview.Relocate(1,1,selection.Row,selection.Column,selection.Rows,selection.Columns,false);
            Assert(session.Prepare(data).GetAwaiter().GetResult()==0&&(object)sheet.Range["H11"].Value2==null&&
              (string)data.Data[1,2]=="=F11-G11",prog+" choosing a new anchor rebases a financial table without writing");
            session.Apply(data).GetAwaiter().GetResult();
            Assert((string)sheet.Range["H11"].Formula=="=F11-G11"&&(double)sheet.Range["H11"].Value2==380,
              prog+" confirmed preview writes the rebased grid to the new selection");
          }
          sheet.Range["B2"].Select();
          using(var s=SheetTarget.Capture(t,false)){
            Assert(s!=null&&s.Cells==null&&s.Row==2&&s.Column==2&&s.Rows==1&&s.Columns==1,prog+" single-cell anchor");
            var w=s.Prepare(3,3);
            Assert(w.Occupied==0,prog+" empty destination");
            w.Apply(new object[,]{{"科目","数量","合计"},{"001234",12d,"=C3*2"},{"2026-12-31",true,"+12"}});
            Assert((string)sheet.Range["B3"].Value2=="001234"&&(double)sheet.Range["D3"].Value2==24&&
              (string)sheet.Range["B4"].Value2=="2026-12-31"&&(bool)sheet.Range["C4"].Value2&&
              (string)sheet.Range["D4"].Value2=="+12",prog+" text, date, bool, number, formula and escaped prefix");
          }
          sheet.Range["B3:D4"].Select();
          using(var s=SheetTarget.Capture(t,true)){
            Assert(s!=null&&s.Rows==2&&s.Columns==3&&s.Cells[0,0]=="001234"&&s.Cells[0,2]=="=C3*2",prog+" selected formulas and text");
            Assert(Blocked(()=>s.Prepare(2,4)),prog+" bounds enforced");
            var w=s.Prepare(2,3);
            Assert(w.Occupied==6,prog+" occupied count");
            w.Apply(new object[,]{{"甲",15d,"=C3*3"},{"乙",20d,"=C4*3"}});
            Assert((double)sheet.Range["D4"].Value2==60&&(string)sheet.Range["B2"].Value2=="科目",prog+" edit only the selected rectangle");
          }
          sheet.Range["C4"].Select();
          using(var s=SheetTarget.Capture(t,true)){
            sheet.Range["C4"].Value2=22;
            Assert(Blocked(()=>s.Prepare(1,1)),prog+" reject changes during generation");
          }
          using(var s=SheetTarget.Capture(t,false)){
            var w=s.Prepare(1,1);
            sheet.Range["C4"].Value2=23;
            Assert(Blocked(()=>w.Apply(new object[,]{{"stale"}}))&&(double)sheet.Range["C4"].Value2==23,prog+" reject changes after preview");
          }
          using(var s=SheetTarget.Capture(t,false)){
            s.Prepare(1,1).Apply(new object[,]{{"=C3+1"}});
            Assert((double)sheet.Range["C4"].Value2==16,prog+" single formula");
          }
          using(var s=SheetTarget.Capture(t,false)){
            var w=s.Prepare(1,1);
            sheet.Range["B4"].Select();
            Assert(Blocked(()=>w.Apply(new object[,]{{"stale"}})),prog+" reject moved target");
          }
          using(var s=SheetTarget.Capture(t,false)){
            var w=s.Prepare(1,1);
            dynamic other=book.Worksheets.Add();
            try{Assert(Blocked(()=>w.Apply(new object[,]{{"stale"}})),prog+" reject switched sheet");}
            finally{sheet.Activate();Marshal.ReleaseComObject((object)other);}
          }
          sheet.Range["F2:H2"].Formula=new object[,]{{"'42",true,"'=TODAY()"}};
          sheet.Range["F2:H2"].Select();
          using(var s=SheetTarget.Capture(t,true)){
            s.Prepare(1,3).Apply(new object[,]{{42d,s.Cells[0,1],s.Cells[0,2]}});
            Assert((string)sheet.Range["F2"].Value2=="42"&&(bool)sheet.Range["G2"].Value2&&
              (string)sheet.Range["H2"].Value2=="=TODAY()"&&!(bool)sheet.Range["H2"].HasFormula,
              prog+" preserve unchanged text, Boolean and quoted formula types");
          }
          sheet.Range["A1:A501"].Select();
          Assert(Blocked(()=>SheetTarget.Capture(t,true)?.Dispose()),prog+" oversized selection refused before reading");
          sheet.Range["A1"].Select();
          using(var s=SheetTarget.Capture(t,false)){
            Assert(Blocked(()=>s.Prepare(500,64)),prog+" cell budget");
            var w=s.Prepare(1,1);
            s.Dispose();
            Assert(Blocked(()=>w.Apply(new object[,]{{"stale"}})),prog+" disposed target");
          }
          sheet.Range["B6:C6"].Merge();sheet.Range["B6"].Select();
          Assert(Blocked(()=>SheetTarget.Capture(t,true)?.Dispose()),prog+" reject merged range");
          sheet.Range["A1"].Select();sheet.Protect();
          Assert(Blocked(()=>SheetTarget.Capture(t,true)?.Dispose()),prog+" reject protected worksheet");
        }finally{
          if(own){
            // Release the fixture's short-lived Range/Worksheets wrappers
            // before asking this isolated automation server to shut down.
            GC.Collect();GC.WaitForPendingFinalizers();
            if(book!=null)book.Close(false);
            if((int)books.Count==0&&!(bool)app.Visible)app.Quit();
          }
          foreach(var obj in new object[]{sheet,book,books,app})if(obj!=null&&Marshal.IsComObject(obj))Marshal.ReleaseComObject(obj);
          GC.Collect();GC.WaitForPendingFinalizers();
        }
      }
    }
  }
}
#endif
