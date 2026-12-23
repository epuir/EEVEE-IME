using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace EeveeIme {
  // A foreground browser document only. No browser database, clipboard,
  // screenshots, network requests or keystrokes are involved.
  internal static class LenovoPage {
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr hwnd,out uint affinity);
    static readonly Condition document=new AndCondition(
      new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document),
      new PropertyCondition(AutomationElement.IsOffscreenProperty,false));
    static string Value(AutomationElement node){
      return node!=null&&node.TryGetCurrentPattern(ValuePattern.Pattern,out var pattern)?
        ((ValuePattern)pattern).Current.Value:null;
    }
    internal static string Clean(string text,int length){
      if(string.IsNullOrWhiteSpace(text))return "";
      var s=Regex.Replace(text,@"[\s\p{Cc}\p{Cf}]+"," ").Trim();
      s=Regex.Replace(s,@"(?:https?://|www\.)\S+","",RegexOptions.IgnoreCase).Trim();
      if(s.Length>length)s=s.Substring(0,char.IsHighSurrogate(s[length-1])?length-1:length);
      return s;
    }
    // Read names of visible static text nodes only. Skip controls, embedded
    // documents and editable subtrees, even when they contain text children.
    static string Excerpt(AutomationElement doc,Func<bool> current){
      var timer=Stopwatch.StartNew();
      var walker=TreeWalker.ControlViewWalker;
      var text=new StringBuilder();
      int left=120;
      bool More()=>left>0&&text.Length<420&&timer.ElapsedMilliseconds<380&&current();
      void Visit(AutomationElement container,int depth){
        if(depth>12||!More())return;
        var child=walker.GetFirstChild(container);
        while(child!=null&&More()){
          left--;
          var c=child.Current;
          var type=c.ControlType;
          if(!c.IsOffscreen&&!c.IsPassword){
            if(type==ControlType.Text){
              var line=Clean(c.Name,260);
              if(line.Length>=6&&!DialogueBook.IsSensitive(line)&&!text.ToString().Contains(line))
                text.Append(line).Append(" ");
            }else if(type==ControlType.Group||type==ControlType.Pane||type==ControlType.List||
                type==ControlType.ListItem||type==ControlType.Custom||type==ControlType.DataItem){
              Visit(child,depth+1);
            }
          }
          if(!More())break;
          child=walker.GetNextSibling(child);
        }
      }
      try{Visit(doc,0);}catch(ElementNotAvailableException){}
      return Clean(text.ToString(),420);
    }
    internal static RecentPage Read(IntPtr window,uint pid,string excluded,Func<bool> current,RecentPage reuse=null){
      try{
        if(!current()||GetWindowDisplayAffinity(window,out var affinity)&&affinity!=0)return null;
        var root=AutomationElement.FromHandle(window);
        if(root==null||root.Current.ProcessId!=pid||root.Current.IsOffscreen)return null;
        string caption=root.Current.Name;
        if(RecentPagePolicy.PrivateWindow(caption)||!current())return null;
        // Lenovo also marks private windows on the top-level pane. The
        // ordinary toolbar always has a button named "无痕模式".
        var pane=root.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Pane));
        if(pane!=null&&!string.IsNullOrWhiteSpace(pane.Current.Name)&&RecentPagePolicy.PrivateWindow(pane.Current.Name))return null;
        var doc=root.FindFirst(TreeScope.Descendants,document);
        if(doc==null||!current())return null;
        var title=Clean(doc.Current.Name,160);
        if(title.Length==0||DialogueBook.IsSensitive(title)||RecentPagePolicy.PrivateWindow(title)||
           !Clean(caption,300).Contains(title))return null;
        // The loaded document exposes its full URL even if the omnibox
        // shows a shortened host or a new string is being typed into it.
        var url=RecentPagePolicy.PublicUrl(Value(doc),excluded);
        if(url==null||!current())return null;
        if(reuse?.Url==url&&reuse.Title==title&&reuse.Excerpt.Length>0)return reuse;
        var extract=Excerpt(doc,current);
        // A tab switch or a navigation during the probe must not join text
        // from one document to a URL belonging to a different document.
        if(!current()||doc.Current.IsOffscreen||root.Current.Name!=caption||
           Clean(doc.Current.Name,160)!=title||RecentPagePolicy.PublicUrl(Value(doc),excluded)!=url)return null;
        return new RecentPage(title,url,extract);
      }catch{return null;}
    }
  }
}
