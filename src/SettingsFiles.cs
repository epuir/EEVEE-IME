using System;
using System.IO;
namespace EeveeIme {
  internal static class SettingsFiles {
    // A recently closed encrypted file may still be open for indexing. Retry
    // transient sharing failures only, keeping the same edit lock and payload.
    internal static void Publish(string temp,string path){
      if(File.Exists(path))Retry(()=>File.Replace(temp,path,null));
      else Retry(()=>File.Move(temp,path));
    }
    internal static void Retry(Action action){
      for(int retry=0;;retry++){
        try{action();return;}
        catch(IOException ex)when(retry<4&&((ex.HResult&65535)==32||(ex.HResult&65535)==33||(ex.HResult&65535)==1175)){
          System.Threading.Thread.Sleep(12<<retry);
        }
      }
    }
  }
}
