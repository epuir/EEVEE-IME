#if CHECK
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckBlenderPreview(){
      var source=new StringBuilder("import bpy\n\n# 用圆柱体创建小型底座\n");
      source.Append("bpy.ops.mesh.primitive_cylinder_add(vertices=64, radius=1.6, depth=0.32, location=(0, 0, 0.16))\n");
      source.Append("base = bpy.context.object\nbase.name = '底座'\n");
      for(int i=0;i<1300;i++)source.Append("# 预览行 ").Append(i).Append('\n');
      string valid=source+"base.scale = (1, 1, 2)\n";
      var original=new BlenderPreview.Draft{
        Code=source+"base.scale = (1, 1, 2\n",Error="Python 语法错误 第 1307 行第 14 列 '(' was never closed"
      };
      var repaired=new BlenderPreview.Draft{Code=valid};
      string copied=null,written=null,report=null;
      int writes=0,repairs=0;
      var release=new TaskCompletionSource<string>();
      var pending=new TaskCompletionSource<BlenderPreview.Draft>();
      BlenderPreview.Draft changed=null,submitted=null;
      CancellationToken token=default(CancellationToken);
      var window=BlenderPreview.Create(original,text=>{
        writes++;written=text;
        return writes==1?release.Task:Task.FromResult<string>(null);
      },(current,issue,ct)=>{
        repairs++;submitted=current;report=issue;token=ct;
        if(repairs==1)return Task.FromResult(repaired);
        if(repairs==2)return Task.FromException<BlenderPreview.Draft>(new InvalidOperationException("校验超时"));
        return pending.Task;
      },d=>changed=d,text=>copied=text);
      T Get<T>(string name)where T:FrameworkElement=>(T)window.FindName(name);
      void Press(string name)=>Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      void Shot(string file){
        window.UpdateLayout();
        var frame=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
        frame.Render(window);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(frame));
        using(var fileStream=File.Create(Path.Combine(where,file)))png.Save(fileStream);
      }
      try{
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=-6000;window.Top=-3000;window.ShowInTaskbar=false;
        window.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;
        window.Show();window.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        var code=Get<TextBox>("BlenderCode");
        var insert=Get<Button>("InsertScript");
        var send=Get<Button>("SendRepair");
        var input=Get<TextBox>("BlenderFeedback");
        var status=Get<TextBlock>("BlenderStatus");
        Press("InsertScript");Press("CopyScript");
        Assert(!window.ShowActivated&&code.IsReadOnly&&code.TextWrapping==TextWrapping.NoWrap&&
          code.LineCount>=1307&&!insert.IsEnabled&&!insert.IsDefault&&writes==0&&copied==original.Code&&
          Get<Button>("SaveScript").IsEnabled&&Get<TextBlock>("BlenderError").Text==original.Error,
          "Blender: unvalidated source is scrollable and copied intact, never inserted");
        Press("LocateError");
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Assert(code.SelectedText.StartsWith("base.scale")&&code.VerticalOffset>0,
          "Blender: jump to the first failing line far below the visible page");
        Press("RepairScript");
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Assert(send.IsEnabled&&input.IsVisible&&repairs==0&&code.GetLastVisibleLineIndex()>=1306,
          "Blender: opening repair keeps the offending line visible and sends nothing");
        Shot("blender-repair.png");
        Press("SendRepair");await Task.Yield();window.UpdateLayout();
        Press("CopyScript");
        Assert(repairs==1&&submitted==original&&changed==repaired&&copied==valid&&insert.IsEnabled&&writes==0,
          "Blender: a checked revision is ready to copy or insert only on request");
        Shot("blender-preview.png");
        Press("PreviousDraft");Press("InsertScript");Press("CopyScript");
        Assert(changed==original&&copied==original.Code&&!insert.IsEnabled&&writes==0,
          "Blender: restoring an invalid draft also restores its write guard");
        Press("NextDraft");Press("RepairScript");Press("SendRepair");
        Assert(!send.IsEnabled&&repairs==1,"Blender: a runtime repair needs user supplied details");
        input.Text="Traceback (most recent call last):\n  File \"Text\", line 5\nAttributeError: missing";
        Press("SendRepair");await Task.Yield();
        Assert(repairs==2&&submitted==repaired&&report==input.Text&&status.Text.Contains("校验超时")&&
          changed==repaired&&send.IsEnabled,"Blender: repair errors retain the traceback and the last full script");
        Press("SendRepair");Press("SendRepair");Press("InsertScript");Press("PreviousDraft");
        Assert(repairs==3&&!send.IsEnabled&&!insert.IsEnabled&&changed==repaired&&writes==0,
          "Blender: a pending repair blocks duplicate requests and stale writes");
        Press("RepairScript");pending.SetResult(original);
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Assert(token.IsCancellationRequested&&changed==repaired&&input.Text==report&&send.IsEnabled,
          "Blender: late replies cannot replace the script after cancellation");
        Press("RepairScript");Press("InsertScript");Press("InsertScript");
        Assert(!window.IsVisible&&writes==1&&written==valid,"Blender: hide before a single full-length paste");
        release.SetResult("原 Blender 窗口已关闭");
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Assert(window.IsVisible&&status.Text.Contains("已关闭")&&Get<Button>("CopyScript").IsEnabled,
          "Blender: failed paste reopens the preview for manual copy");
        Press("InsertScript");
        Assert(writes==2&&!window.IsVisible,"Blender: a successful retry closes the preview");
      }finally{
        release.TrySetResult("取消");pending.TrySetResult(null);
        if(window.IsVisible)window.Close();
      }
      changed=null;
      window=BlenderPreview.Create(repaired,text=>{writes++;return Task.FromResult<string>(null);},
        null,d=>changed=d,text=>copied=text,initial:original);
      try{
        Press("CopyScript");
        Assert(copied==valid&&Get<Button>("InsertScript").IsEnabled&&changed==null,
          "Blender: automatic repair opens on the checked version without a spurious change");
        Press("PreviousDraft");Press("CopyScript");Press("InsertScript");
        Assert(changed==original&&copied==original.Code&&!Get<Button>("InsertScript").IsEnabled&&writes==2,
          "Blender: the original before automatic repair stays available but cannot be pasted");
      }finally{window.Close();}
    }
  }
}
#endif
