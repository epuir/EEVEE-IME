using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace EeveeIme {
  // Store only stable lesson IDs, the last page and presentation preferences.
  // Practice text, user questions, AI replies and account details stay out of this store.
  internal sealed class GuideProgress {
    readonly Action<string,object> write;
    internal readonly HashSet<string> Done=new HashSet<string>(),Seen=new HashSet<string>();
    internal bool Pending,Started,Finished,TipsOff,Unavailable;
    internal string Reviewed,Resume;
    internal GuideProgress(Func<string,object> read,Action<string,object> save){
      write=save;
      try{
        bool Flag(string name)=>read("Guide"+name) is int value&&value==1;
        void Load(HashSet<string> ids,string key){
          var values=read(key) as string;
          if(values==null||values.Length>4096)return;
          foreach(var id in values.Split(','))if(id.Length>0&&id.Length<=64)ids.Add(id);
        }
        Pending=Flag("Pending");Started=Flag("Started");Finished=Flag("Finished");
        TipsOff=Flag("TipsOff");
        Reviewed=read("GuideReviewed") as string;
        Resume=read("GuideResume") as string;
        Load(Done,"GuideCompleted");Load(Seen,"GuideShown");
      }catch(Exception e)when(StorageError(e)){Unavailable=true;}
    }
    static bool StorageError(Exception e)=>e is IOException||e is UnauthorizedAccessException||
      e is System.Security.SecurityException||e is ArgumentException||e is InvalidOperationException;
    void Put(string name,object value){
      try{write("Guide"+name,value);}
      catch(Exception e)when(StorageError(e)){Unavailable=true;}
    }
    internal void Dismiss(){if(Pending){Pending=false;Put("Pending",0);}}
    internal void Step(string id){
      Dismiss();
      if(!Started){Started=true;Put("Started",1);}
      Resume=id;Put("Resume",id??"");
    }
    internal void Finish(){
      Step(null);Finished=true;Put("Finished",1);
    }
    internal void Complete(string id){
      if(Done.Add(id))Put("Completed",string.Join(",",Done.OrderBy(x=>x)));
    }
    internal void Saw(string id){
      if(Seen.Add(id))Put("Shown",string.Join(",",Seen.OrderBy(x=>x)));
    }
    internal void Review(string version){Reviewed=version;Put("Reviewed",version);}
    internal void SetHints(bool enabled){TipsOff=!enabled;Put("TipsOff",enabled?0:1);}
    internal void ResetHints(){
      Seen.Clear();Put("Shown","");Put("PinSeen",0);SetHints(true);
    }
    internal static GuideProgress Local(string path){
      return new GuideProgress(key=>{
        using(var options=Registry.CurrentUser.OpenSubKey(path))return options?.GetValue(key,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
      },(key,value)=>{
        using(var options=Registry.CurrentUser.CreateSubKey(path))options.SetValue(key,value);
      });
    }
  }
}
