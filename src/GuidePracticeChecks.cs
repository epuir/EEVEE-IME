#if CHECK
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal sealed partial class GuidePractice {
    internal async Task CheckAsync(Action<bool,string> check){
      void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      void Pick(int index)=>Press((Button)candidates.Children[index]);
      int finishes=0;
      var done=completed;
      completed=message=>{finishes++;done?.Invoke(message);};
      UpdateLayout();
      check(IsVisible&&Window.GetWindow(this)!=null,"Guide "+id+" mounted in the hub");
      if(id=="desktop"){
        void Effect(int index)=>Press((Button)effects.Children[index]);
        check(!playback.IsEnabled&&!stop.IsEnabled,"Guide preview remains idle until selected");
        Effect(0);await Task.Delay(70);
        check(sky.Mode==0&&playback.IsEnabled&&stop.IsEnabled&&finishes==0,"Guide snow stays in the preview");
        Effect(1);
        check(sky.Mode==1&&playback.IsEnabled,"Guide stars replace snow in the same stage");
        Effect(2);
        check(digits.Text=="10"&&sky.Mode==2,"Guide countdown starts at ten");
        Frame(9.75);
        check(digits.Text=="1"&&playback.IsEnabled,"Guide countdown has one final second");
        Frame(10);
        check(finishes==1&&!playback.IsEnabled&&!stop.IsEnabled&&digits.Text=="","Guide preview ends by itself");
        Effect(0);Press(stop);
        check(finishes==1&&!playback.IsEnabled&&sky.Mode<0,"Guide stop is local and completion is idempotent");
        Effect(1);Visibility=Visibility.Collapsed;
        check(!playback.IsEnabled&&!stop.IsEnabled,"Guide preview stops when hidden");
        Visibility=Visibility.Visible;
        return;
      }
      check(!InternalIme.Eligible(Window.GetWindow(this),edit),"Guide "+id+" never opens a live IME command");
      if(id=="input"){
        edit.Text="woxiang";
        check(!candidates.IsVisible&&finishes==0,"Guide partial spelling does not advance");
        edit.AppendText("quly");
        check(candidates.IsVisible&&finishes==0,"Guide mixed spelling enables selection");
        Pick(0);
        check(edit.Text==Phrase&&!candidates.IsVisible&&finishes==1,"Guide pinyin click writes only to the practice pad");
        Press(sample);
        check(edit.Text==Spelling&&TryKey(Shortcuts.Code("Confirm"))&&edit.Text==Phrase&&finishes==1,
          "Guide confirm key uses the active mapping");
        edit.Clear();edit.Text=Phrase;
        check(candidates.IsVisible,"Guide also accepts the Chinese phrase");
        return;
      }
      edit.Text="<未收录的问题>";
      Press(submit);
      check(!candidates.IsVisible&&finishes==0,"Guide unknown questions stay offline");
      edit.Clear();
      check(TryKey(Shortcuts.Code("Command"))&&edit.Text=="<","Guide honors the configured command key");
      edit.AppendText(Question);
      check(TryKey(Shortcuts.Code("Generate"))&&candidates.IsVisible&&candidates.Children.Count==5,
        "Guide submit key displays the five preset answers");
      pin.IsChecked=true;
      Pick(0);
      edit.AppendText("、");edit.CaretIndex=edit.Text.Length;
      check(TryKey(Shortcuts.Code("Pick2"))&&edit.Text=="橘子、年糕"&&candidates.IsVisible&&finishes==1,
        "Guide pinned answers preserve typing and support repeated selections");
      edit.Select(3,2);
      Pick(4);
      check(edit.Text=="橘子、布丁","Guide pinned selection replaces only selected text");
      pin.IsChecked=false;
      check(!candidates.IsVisible,"Guide unpin releases the answer list");
      Press(sample);Press(submit);Pick(2);
      check(edit.Text=="奶糖"&&!candidates.IsVisible&&finishes==1,"Guide unpinned single insertion closes the list");
      edit.Text="<"+Question+">";
      check(candidates.IsVisible,"Guide pasted bracketed instructions work offline");
    }
  }
}
#endif
