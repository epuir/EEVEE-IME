#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> SheetChatProbe(Discussion turn,string app)=>
      WriteFromPrompt("i\t给我几个可选的思路\t\ts",CancellationToken.None,appName:app,
        owner:"sheet-chat",chat:turn,nativeText:true);
    internal Task<Discussion> SheetChatFollow(Discussion first)=>
      Discuss(first,"再给我一种方案",CancellationToken.None);
  }
  internal static partial class Checks {
    static async Task CheckSheetChatChoices(ModelService model){
      string longOne="="+string.Join("+",Enumerable.Repeat("B2",920));
      string maximum="=12"+string.Concat(Enumerable.Repeat("+1",4094))+"%";
      string wrapped="第一款 | "+longOne+CommandChoice.InfoTag+"加总同一格",
        second="=SUM(B2:B99)";
      string[] lines={wrapped,second,second,"=WEBSERVICE(\"https://example.invalid\")",
        maximum,maximum+"%","=A1"+CommandChoice.Tag,"保留普通回复"};
      var formulas=CommandChoice.SheetFormulas(ref lines,out bool rejected);
      Assert(rejected&&formulas?.Length==3&&formulas[0].Value==longOne&&formulas[0].Label=="第一款"&&
        formulas[0].Intro=="加总同一格"&&formulas[2].Value.Length==8192&&lines.Single()=="保留普通回复",
        "Sheet chat: preserve 8192 units, discard duplicates, malformed, external and oversized formulas");
      Assert(CommandChoice.Parse(new[]{longOne},FieldKind.Text,"",null,true).Length==0,
        "Sheet chat: ordinary reply and wire limits are unchanged");
      var choices=Enumerable.Range(1,11).Select(i=>i+". =SUM(B1:B"+i+")").ToArray();
      Assert(CommandChoice.SheetFormulas(ref choices,out _).Length==11&&choices.Length==0,
        "Sheet chat: retain distinct verified formula alternatives beyond the first five");
      string answer=Discussion.Tag+"推荐第一款。\n"+CommandChoice.Tag+"\n"+wrapped+"\n"+second;
      var previous=model.TestCodex;
      string sent=null;
      model.TestCodex=(role,user,image,ct,progress)=>{sent=user;return Task.FromResult(answer);};
      try{
        var first=new Discussion{CanChoose=true};
        Assert(await panel.SheetChatProbe(first,"excel.exe")==Discussion.Opened&&first.Answer=="推荐第一款。"&&
          first.FormulaChoices?.Length==2&&first.Options==null&&first.Next().FormulaChoices==null&&first.ForSubmit().FormulaChoices==null,
          "Sheet chat: ordinary command routed to a chat retains complete formulas without reply or TSF options");
        string dir=Path.Combine(folder,"sheet-chat");
        Directory.CreateDirectory(dir);
        var view=new DiscussionWindow(first,null,false,0,new OwnerMemory(dir)).View;
        try{
          view.WindowStartupLocation=WindowStartupLocation.Manual;view.Left=-5000;view.Top=-2500;
          view.ShowInTaskbar=false;view.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;
          view.Show();view.UpdateLayout();
          IEnumerable<DependencyObject> Walk(DependencyObject root){
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
              var child=VisualTreeHelper.GetChild(root,i);
              yield return child;
              foreach(var nested in Walk(child))yield return nested;
            }
          }
          var widgets=Walk((StackPanel)view.FindName("Turns")).ToArray();
          Assert(widgets.OfType<Button>().Count(b=>b.Content as string=="复制公式")==2&&
            widgets.OfType<TextBox>().Any(box=>box.Text==longOne&&box.IsReadOnly)&&
            ((TextBox)view.FindName("Input")).Text=="",
            "Sheet chat: each candidate gets an independent copy button and the composer stays empty");
          ChatSnap(view,"-sheet-formulas");
        }finally{view.Close();}
        answer=CommandChoice.Tag+"\n"+maximum;
        var follow=await panel.SheetChatFollow(first);
        Assert(follow.FormulaChoices?.Single().Value==maximum&&follow.Options==null&&!sent.Contains(longOne),
          "Sheet chat: one formula retained in follow-up, no previous long formula attached");
        answer="[[EEVEE_FIELD:表格公式]]\n"+CommandChoice.Tag+"\n"+longOne+"\n"+Discussion.ExplainTag+"\n简短说明";
        var mixed=new Discussion{CanChoose=true};
        Assert(await panel.SheetChatProbe(mixed,"et.exe")==Discussion.Opened&&mixed.Answer=="简短说明"&&
          mixed.FormulaChoices?.Single().Value==longOne&&mixed.Explanation==null,
          "Sheet chat: WPS combined output stays in a single read-only chat");
        answer="这是备选。\n"+CommandChoice.Tag+"\n"+longOne;
        var other=new Discussion{CanChoose=true,Force=true};
        Assert(await panel.SheetChatProbe(other,"notepad.exe")==Discussion.Opened&&other.FormulaChoices==null&&other.Options==null,
          "Sheet chat: non-sheet apps keep the short-reply path");
      }finally{model.TestCodex=previous;}
    }
  }
}
#endif
