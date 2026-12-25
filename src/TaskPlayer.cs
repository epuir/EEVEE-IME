using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.Render;
using Windows.Storage;

namespace EeveeIme {
  // This meter belongs to the selected file's graph, never to a shared audio
  // session. A paused player cannot inherit another application's peak.
  internal sealed class TaskPlayer : IDisposable {
    [ComImport,Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IBufferBytes {void GetBuffer(out IntPtr data,out uint size);}
    readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
    readonly Action<bool> stopped;
    AudioGraph graph;
    AudioFileInputNode track;
    AudioFrameOutputNode meter;
    bool closed,paused;
    volatile bool follow;
    volatile float peak;
    float[] samples=new float[2048];
    internal double Level=>paused?0:peak;
    internal bool Ready=>track!=null;
    internal TaskPlayer(Action<bool> stopped){this.stopped=stopped;}
    internal async Task Open(string file){
      var source=await StorageFile.GetFileFromPathAsync(file);
      if(closed)return;
      var result=await AudioGraph.CreateAsync(new AudioGraphSettings(AudioRenderCategory.Media));
      if(closed){result.Graph?.Dispose();return;}
      graph=result.Graph??throw new InvalidOperationException();
      var output=await graph.CreateDeviceOutputNodeAsync();
      if(closed)return;
      if(output.DeviceOutputNode==null)throw new InvalidOperationException();
      var input=await graph.CreateFileInputNodeAsync(source);
      if(closed)return;
      track=input.FileInputNode??throw new InvalidOperationException();
      track.AddOutgoingConnection(output.DeviceOutputNode);
#if CHECK
      output.DeviceOutputNode.OutgoingGain=.05;
#endif
      meter=graph.CreateFrameOutputNode();
      track.AddOutgoingConnection(meter);
      graph.QuantumStarted+=Measure;
      graph.UnrecoverableErrorOccurred+=(s,e)=>Complete(false);
      track.FileCompleted+=(s,e)=>Complete(true);
      if(!paused)graph.Start();
    }
    internal void Pause(bool value){
      paused=value;
      if(Ready){if(paused)graph.Stop();else graph.Start();}
      if(paused)peak=0;
    }
    internal void Follow(bool enabled){
      follow=enabled;
      if(!enabled)peak=0;
    }
    void Complete(bool success){
      dispatcher.BeginInvoke(new Action(()=>{if(!closed)stopped(success);}));
    }
    void Measure(AudioGraph sender,object args){
      try{
        using(var frame=meter.GetFrame()){
          if(!follow)return;
          using(var buffer=frame.LockBuffer(AudioBufferAccessMode.Read))
          using(var reference=buffer.CreateReference()){
            ((IBufferBytes)reference).GetBuffer(out IntPtr ptr,out uint capacity);
            int n=(int)Math.Min(65536u,Math.Min(capacity,buffer.Length)/4);
            if(samples.Length<n)samples=new float[n];
            Marshal.Copy(ptr,samples,0,n);
            float high=0;
            for(int i=0;i<n;i++)high=Math.Max(high,Math.Abs(samples[i]));
            peak=follow?Math.Min(1,high):0;
            Array.Clear(samples,0,n);
          }
        }
      }catch(Exception){peak=0;}
    }
    public void Dispose(){
      if(closed)return;
      closed=true;
      if(graph!=null){
        graph.QuantumStarted-=Measure;
        graph.Dispose();
      }
    }
  }
}
