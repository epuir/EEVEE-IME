using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace EeveeIme {
  /// <summary>
  /// Read-only Core Audio peak on the default multimedia playback device.
  /// No raw audio is captured.
  /// Dispose when the last linked effect pauses, stops or switches source.
  /// </summary>
  internal sealed class TaskAudio : IDisposable {
    readonly object gate=new object();
    volatile bool stopped;
    volatile float peak=-1;

    internal TaskAudio(){
      var worker=new Thread(Watch){IsBackground=true,Name="EEVEE playback meter"};
      worker.SetApartmentState(ApartmentState.MTA);
      worker.Start();
    }

    /// <summary>False during discovery, disconnection or after disposal. Silence is available.</summary>
    internal bool Available=>!stopped&&peak>=0;
    /// <summary>Most recent linear peak in [0,1], or zero if unavailable. No COM calls on the UI thread.</summary>
    internal double Read()=>stopped?0:Math.Max(0f,peak);
    public void Dispose(){
      lock(gate){stopped=true;Monitor.Pulse(gate);}
    }
    void Wait(int milliseconds){
      lock(gate){if(!stopped)Monitor.Wait(gate,milliseconds);}
    }

    // The worker alone owns the COM references. Reconnect periodically even
    // when the old endpoint still works, since the default device can change.
    void Watch(){
      int retry=250;
      while(!stopped){
        IAudioMeterInformation meter=null;
        try{
          meter=Connect();
          var age=Stopwatch.StartNew();
          while(!stopped&&age.ElapsedMilliseconds<2000){
            if(meter==null||meter.GetPeakValue(out var value)!=0||!(value>=0)){peak=-1;break;}
            peak=Math.Min(1f,value);
            retry=250;
            Wait(33);
          }
        }catch(Exception){peak=-1;}
        finally{Release(meter);}
        if(peak<0){Wait(retry);retry=Math.Min(4000,retry*2);}
      }
    }
    static void Release(object value){
      // Other components may share a wrapper. Release just our reference.
      if(value==null)return;
      try{Marshal.ReleaseComObject(value);}
      catch(InvalidComObjectException){} // Already disconnected.
    }

    static IAudioMeterInformation Connect(){
      const int eRender=0,eMultimedia=1,clsctxAll=23;
      var devices=(IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(enumeratorId));
      IMMDevice device=null;
      try{
        if(devices.GetDefaultAudioEndpoint(eRender,eMultimedia,out device)!=0)return null;
        var iid=typeof(IAudioMeterInformation).GUID;
        return device.Activate(ref iid,clsctxAll,IntPtr.Zero,out var service)==0?(IAudioMeterInformation)service:null;
      }finally{
        Release(device);
        Release(devices);
      }
    }
    // Vtable order from mmdeviceapi.h and endpointvolume.h.
    // Unused methods reserve inherited slots. Only peak and discovery calls are used.
    static readonly Guid enumeratorId=new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator {
      void EnumAudioEndpoints();
      [PreserveSig] int GetDefaultAudioEndpoint(int flow,int role,out IMMDevice device);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice {
      [PreserveSig] int Activate(ref Guid iid,int context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
    [ComImport,Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation {
      [PreserveSig] int GetPeakValue(out float value);
    }
  }
}
