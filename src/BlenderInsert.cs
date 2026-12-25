using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Pixel=System.Drawing.Point;

namespace EeveeIme {
  // Blender routes shortcuts to the area under the pointer. The user picks
  // the Text Editor. Never click, select all, press Return or run a script.
  internal static class BlenderInsert {
    [DllImport("user32.dll")]static extern bool GetCursorPos(out Pixel point);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Pixel point);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]static extern uint SendInput(uint count,Stroke[] data,int size);
    [StructLayout(LayoutKind.Explicit,Size=40)]struct Stroke {
      [FieldOffset(0)]public uint type;
      [FieldOffset(8)]public ushort key;
      [FieldOffset(12)]public uint flags;
      internal Stroke(ushort vk,bool up=false){type=1;key=vk;flags=up?2u:0;}
    }
    static readonly Stroke[] paste={new Stroke(17),new Stroke(86),new Stroke(86,true),new Stroke(17,true)};
    static readonly int[] held={1,2,4,16,17,18,27,86,91,92};
    static readonly SemaphoreSlim pending=new SemaphoreSlim(1,1);
    internal static bool Source(Native.Target t,uint process,string app)=>
      t!=null&&t.Window!=IntPtr.Zero&&t.Focus==t.Window&&t.Process!=0&&t.Process==process&&
      t.Field==FieldKind.Text&&string.Equals(t.App,"blender.exe",StringComparison.OrdinalIgnoreCase)&&
      string.Equals(t.App,app,StringComparison.OrdinalIgnoreCase);
    static bool Original(Native.Target t)=>t!=null&&Native.GetWindowThreadProcessId(t.Window,out var pid)!=0&&
      Source(t,pid,AppScope.FromProcess(pid));
    internal static bool Ready(Native.Target t,IntPtr front,IntPtr hit,bool sameFocus,bool keyDown)=>
      t!=null&&front!=IntPtr.Zero&&front==t.Window&&hit==front&&sameFocus&&!keyDown;
    internal static bool Moved(Pixel from,Pixel to)=>Math.Abs((long)to.X-from.X)>=4||Math.Abs((long)to.Y-from.Y)>=4;
    static bool Ready(Native.Target t,Pixel chosen)=>Original(t)&&GetCursorPos(out var point)&&!Moved(chosen,point)&&
      Ready(t,Native.GetForegroundWindow(),WindowFromPoint(point),Native.SameTarget(t),
        Array.Exists(held,k=>GetAsyncKeyState(k)<0));
    internal static bool Valid(string code)=>!string.IsNullOrWhiteSpace(code)&&
      code.Length<=Writing.Limit&&code.IndexOf('\0')<0;
    internal static byte[] Payload(string code)=>System.Text.Encoding.Unicode.GetBytes(code+"\0");

    internal static async Task<string> Paste(Native.Target original,string code){
      if(!Valid(code))return "脚本为空、过长或含有空字符，请先检查脚本。";
      if(!Original(original))return "原 Blender 编辑窗口已变化，请复制全文到文本编辑器。";
      if(!pending.Wait(0))return "另一份脚本正在上屏，请稍后再试。";
      try{
        var owner=new WindowInteropHelper(Application.Current.MainWindow).Handle;
        if(!GetCursorPos(out var start))return "未能确认鼠标位置，请复制全文。";
        GetAsyncKeyState(27); // discard a press before the user clicked
        Native.SetForegroundWindow(original.Window);
        var clock=System.Diagnostics.Stopwatch.StartNew();
        Pixel chosen=start;
        while(clock.ElapsedMilliseconds<3000){
          await Task.Delay(12);
          if(GetAsyncKeyState(27)!=0)return "已取消上屏。";
          if(clock.ElapsedMilliseconds>350&&Native.GetForegroundWindow()!=original.Window)
            return "原 Blender 窗口不在前台，未发送粘贴。";
          if(clock.ElapsedMilliseconds<2850&&!GetCursorPos(out chosen))return "未能确认鼠标位置，请复制全文。";
        }
        if(!Moved(start,chosen))return "请移动鼠标到 Blender 文本编辑区后停稳。";
        if(!Ready(original,chosen))return "请在 3 秒内将鼠标移入原 Blender 文本编辑区，松开按键后保持窗口在前台。";
        using(var clip=new PasteBuffer(owner)){
          if(!clip.Stage(code))return "剪贴板忙或无法暂存原内容，请稍后重试或复制全文。";
          try{
            if(GetAsyncKeyState(27)!=0||!Ready(original,chosen)||!clip.Current||Native.GetForegroundWindow()!=original.Window)
              return "窗口、鼠标或剪贴板已变化，未发送粘贴。";
            uint sent=SendInput(4,paste,40);
            if(sent!=4){
              if(sent==1||sent==3)SendInput(1,new[]{paste[3]},40);
              if(sent==2)SendInput(2,new[]{paste[2],paste[3]},40);
              return "系统未能完整发送粘贴，请核对编辑区后复制全文。";
            }
            // SendInput queues events. Let Blender process the paste before
            // restoring the clipboard. Do not retry and risk a duplicate.
            await Task.Delay(1100);
            return null;
          }finally{await clip.Restore();}
        }
      }catch{return "暂时无法上屏，请核对编辑区后复制全文。";}
      finally{pending.Release();}
    }

    // Preserve ordinary clipboard payloads as opaque movable memory. Never
    // deserialize app-specific objects or read clipboard data into a prompt.
    sealed class PasteBuffer:IDisposable {
      [DllImport("user32.dll")]static extern bool OpenClipboard(IntPtr window);
      [DllImport("user32.dll")]static extern bool CloseClipboard();
      [DllImport("user32.dll")]static extern bool EmptyClipboard();
      [DllImport("user32.dll")]static extern uint GetClipboardSequenceNumber();
      [DllImport("user32.dll")]static extern IntPtr GetClipboardOwner();
      [DllImport("user32.dll")]static extern int CountClipboardFormats();
      [DllImport("user32.dll")]static extern bool IsClipboardFormatAvailable(uint format);
      [DllImport("user32.dll")]static extern IntPtr GetClipboardData(uint format);
      [DllImport("user32.dll")]static extern IntPtr SetClipboardData(uint format,IntPtr handle);
      [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern uint RegisterClipboardFormat(string name);
      [DllImport("ole32.dll")]static extern IntPtr OleDuplicateData(IntPtr data,ushort format,uint flags);
      [DllImport("kernel32.dll")]static extern IntPtr GlobalFree(IntPtr handle);
      [DllImport("kernel32.dll")]static extern IntPtr GlobalAlloc(uint flags,UIntPtr size);
      [DllImport("kernel32.dll")]static extern IntPtr GlobalLock(IntPtr handle);
      [DllImport("kernel32.dll")]static extern bool GlobalUnlock(IntPtr handle);
      const uint Text=13,Dib=8,DibV5=17,Files=15;
      readonly IntPtr owner;
      readonly Dictionary<uint,IntPtr> saved=new Dictionary<uint,IntPtr>();
      uint sequence;
      internal PasteBuffer(IntPtr hwnd){owner=hwnd;}
      internal bool Current=>Unchanged(sequence,GetClipboardSequenceNumber(),owner,GetClipboardOwner());
      bool Save(uint format){
        if(format==0||!IsClipboardFormatAvailable(format))return true;
        var source=GetClipboardData(format);
        if(source==IntPtr.Zero)return false;
        var copy=OleDuplicateData(source,(ushort)format,2);
        if(copy==IntPtr.Zero)return false;
        saved.Add(format,copy);
        return true;
      }
      static bool Set(uint format,string value){
        if(format==0)return false;
        var bytes=Payload(value);
        var data=GlobalAlloc(2,(UIntPtr)(uint)bytes.Length);
        if(data==IntPtr.Zero)return false;
        try{
          var address=GlobalLock(data);
          if(address==IntPtr.Zero)return false;
          try{Marshal.Copy(bytes,0,address,bytes.Length);}finally{GlobalUnlock(data);}
          if(SetClipboardData(format,data)==IntPtr.Zero)return false;
          data=IntPtr.Zero;
          return true;
        }finally{if(data!=IntPtr.Zero)GlobalFree(data);}
      }
      internal bool Stage(string code){
        if(owner==IntPtr.Zero||!OpenClipboard(owner))return false;
        bool staged=false;
        try{
          uint exclude=RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
          if(!Save(Text)||!Save(Files)||!Save(IsClipboardFormatAvailable(DibV5)?DibV5:Dib)||
             !Save(RegisterClipboardFormat("PNG"))||!Save(RegisterClipboardFormat("HTML Format"))||
             !Save(RegisterClipboardFormat("Rich Text Format"))||!Save(RegisterClipboardFormat("Preferred DropEffect"))||
             (saved.Count==0&&CountClipboardFormats()!=0)||!Save(exclude)||
             !Save(RegisterClipboardFormat("CanIncludeInClipboardHistory"))||
             !Save(RegisterClipboardFormat("CanUploadToCloudClipboard"))||GetClipboardSequenceNumber()==0||
             !EmptyClipboard())return false;
          try{
            staged=Set(exclude,"\0")&&Set(Text,code);
          }finally{if(!staged)Replace();}
        }finally{CloseClipboard();}
        // Windows can synthesize text formats on close. Sample only after
        // that, on this same UI thread, and reject a competing copy by owner.
        if(!staged||GetClipboardOwner()!=owner)return false;
        sequence=GetClipboardSequenceNumber();
        return Current;
      }
      void Replace(){
        if(!EmptyClipboard())return;
        foreach(var format in new List<uint>(saved.Keys))
          if(SetClipboardData(format,saved[format])!=IntPtr.Zero)saved.Remove(format);
      }
      internal async Task Restore(){
        for(int i=0;i<8&&Current;i++){
          if(OpenClipboard(owner)){
            // Hold the clipboard lock across both check and restore. A later
            // user copy always wins, even when its text matches the script.
            try{if(Current)Replace();}finally{CloseClipboard();}
            return;
          }
          await Task.Delay(40);
        }
      }
      public void Dispose(){foreach(var data in saved.Values)GlobalFree(data);}
    }
    internal static bool Unchanged(uint staged,uint now,IntPtr owner,IntPtr actual)=>
      staged!=0&&now==staged&&owner!=IntPtr.Zero&&actual==owner;
  }
}
