#if CHECK
using System;
using System.Windows;
using System.Windows.Automation;

namespace EeveeIme {
  internal partial class PanelApp {
    internal async System.Threading.Tasks.Task CheckEmbeddedPanel(){
      var client=TestPictureService();
      int calls=0;
      bool clean=false;
      client.TestCodex=(rules,text,preview,ct,progress)=>{
        calls++;clean=text=="给我三个花名"&&rules==EmbeddedRules&&preview==null&&
          client.TestPictures==null&&client.TestAgent==null&&client.TestSearch==null&&client.TestDocuments==null;
        return System.Threading.Tasks.Task.FromResult("百合\n茉莉\n海棠");
      };
      var editor=EmbeddedEditor.Fixture();
      target=commandTarget=editor.Target;target.Embedded=editor;
      Page("Compose");
      async System.Threading.Tasks.Task Wait(){
        for(int i=0;i<200&&busy;i++)await System.Threading.Tasks.Task.Delay(15);
      }
      keys.Text="nihao";await Wait();
      if(Selected()!="你好"||Visible("Expand")||calls!=0)throw new Exception("Embedded local word: "+Selected());
      keys.Clear();InsertPanelText("<");InsertPanelText("nihao");await Wait();
      if(!embeddedDraft||Selected()!="你好")throw new Exception("Embedded draft: "+Selected());
      Confirm(false);
      if(keys.Text!="<你好"||calls!=0)throw new Exception("Embedded word escaped the draft");
      keys.Text="<给我三个花名";
      if(CanAttachPictures||Visible("PanelAddPicture")||calls!=0)throw new Exception("Embedded attachments");
      panelSubmitting=true;
      keys.CaretIndex=keys.Text.Length;
      try{InsertPanelText(">");}finally{panelSubmitting=false;}
      await Wait();
      if(calls!=1||!clean||choices.Items.Count!=3||Selected()!="百合"||target!=editor.Target)
        throw new Exception("Embedded submission: "+Label("ModelTip").Text);
      Console.WriteLine("OK Embedded panel: local pinyin, in-draft composition and one isolated text-only request");
    }
  }
  internal static partial class Checks {
    internal static void CheckEmbeddedEditor(){
      Assert(PanelApp.SpellingStart("<给我hua")==3&&PanelApp.SpellingStart("<nihao")==1&&
        PanelApp.SpellingStart("<nihao>")==-1&&PanelApp.SpellingStart("word")==-1,
        "Embedded editor: pinyin in draft never consumes the submitted prompt");
      var window=new Rect(-530,5,485,881);
      var box=new Rect(-435,412,288,48);
      int[] id={42,11,1};
      bool Safe(object password,object readOnly,bool focused=true,bool enabled=true,bool hidden=false,int hwnd=0)=>
        EmbeddedEditor.Eligible(focused,enabled,hidden,password,readOnly,hwnd,id,box,window);
      Assert(Safe(false,false),"Embedded editor: focused virtual edit on a secondary monitor");
      Assert(!Safe(true,false)&&!Safe(false,true)&&!Safe(null,false)&&
        !Safe(AutomationElement.NotSupported,false)&&!Safe(false,AutomationElement.NotSupported),
        "Embedded editor: require explicit non-password and writable metadata");
      Assert(!Safe(false,false,focused:false)&&!Safe(false,false,enabled:false)&&
        !Safe(false,false,hidden:true)&&!Safe(false,false,hwnd:45),
        "Embedded editor: skip inactive, hidden, disabled and native edits");
      bool Located(int[] runtime,Rect rect)=>EmbeddedEditor.Eligible(true,true,false,false,false,0,runtime,rect,window);
      Assert(!Located(null,box)&&!Located(new int[0],box)&&!Located(new int[65],box)&&
        !Located(id,Rect.Empty)&&!Located(id,new Rect(0,0,288,48)),
        "Embedded editor: reject missing identity or invalid bounds");
      Assert(EmbeddedEditor.Matches(id,new[]{42,11,1})&&!EmbeddedEditor.Matches(id,new[]{42,11,2})&&
        !EmbeddedEditor.Matches(id,new[]{42,11})&&!EmbeddedEditor.Matches(null,null),
        "Embedded editor: same HWND cannot substitute a different UIA editor");
      Assert(EmbeddedEditor.Find(null).GetAwaiter().GetResult()==null&&
        EmbeddedEditor.Find(new Native.Target{Process=1,Window=(IntPtr)2,Focus=(IntPtr)2,
          Field=FieldKind.Protected}).GetAwaiter().GetResult()==null,
        "Embedded editor: reject protected contexts before UIA lookup");
    }
  }
}
#endif
