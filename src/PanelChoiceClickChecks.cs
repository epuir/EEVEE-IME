#if CHECK
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace EeveeIme {
  internal partial class PanelApp {
    // Use the rendered, off-screen row geometry. Stop at the decision to
    // confirm so the check never activates a real target or writes the clipboard.
    internal async Task TestPanelChoiceClick(Action<bool,string> check){
      var priorPage=currentPage;var priorModel=profile;
      var priorTarget=target;var priorOrigin=commandTarget;
      var priorCommand=panelCommand;
      Candidate Row(int i)=>new Candidate{Text="候选正文"+i,Number=i.ToString(),Intro="此处仅显示简介"};
      ObservableCollection<Candidate> Bind(int count=2,Native.Target destination=null){
        target=commandTarget=destination;
        var rows=new ObservableCollection<Candidate>(Enumerable.Range(1,count).Select(Row));
        choices.ItemsSource=rows;choices.SelectedIndex=0;choices.IsHitTestVisible=true;
        B("Confirm").IsEnabled=true;Window.UpdateLayout();
        return rows;
      }
      Point At(int index){
        var row=(ListBoxItem)choices.ItemContainerGenerator.ContainerFromIndex(index);
        return row.TranslatePoint(new Point(row.ActualWidth/2,row.ActualHeight/2),choices);
      }
      try{
        target=commandTarget=null;
        Page("Compose");
        keys.Text="<给出几个候选";
        await Window.Dispatcher.InvokeAsync(()=>Window.UpdateLayout(),DispatcherPriority.ContextIdle);
        foreach(var id in ModelProfile.Providers){
          profile=ModelProfile.Preset(id);
          var rows=Bind();
          EnablePanelChoiceClick();
          var point=At(1);
          check(!EndChoicePress(point,true)&&BeginChoicePress(point,1,true)&&choices.SelectedIndex==0&&
            EndChoicePress(point,true)&&Selected()==rows[1].Text&&PanelInsertion(target,rows[1])==null,
            "Panel choices: click the actual second row to copy its body with "+profile.Name());
          check(!BeginChoicePress(point,2,true)&&!EndChoicePress(point,true),
            "Panel choices: second half of double click cannot confirm again");
        }
        var origin=new Native.Target{App="notepad.exe"};
        var answers=Bind(1,origin);
        EnablePanelChoiceClick();
        check(!ClickList,"Panel choices: one answer keeps explicit confirmation");
        answers.Add(Row(2));Window.UpdateLayout();EnablePanelChoiceClick();
        var second=At(1);
        check(BeginChoicePress(second,1,true)&&EndChoicePress(second,true)&&
          PanelInsertion(target,choices.SelectedItem as Candidate)==answers[1].Text,
          "Panel choices: appended ordinary answer can fill the original target");
        check(!BeginChoicePress(new Point(-1,-1),1,true)&&!BeginChoicePress(second,1,false)&&
          BeginChoicePress(second,1,true)&&!EndChoicePress(second,false),
          "Panel choices: no empty-space or background commit");
        check(BeginChoicePress(second,1,true),"Panel choices: start drag over a live answer");
        TrackChoicePress(new Point(second.X+SystemParameters.MinimumHorizontalDragDistance+1,second.Y));
        check(!EndChoicePress(second,true)&&BeginChoicePress(second,1,true)&&!EndChoicePress(At(0),true),
          "Panel choices: dragging away and returning, or releasing over another candidate, cancels");
        Bind(30,origin);EnablePanelChoiceClick();
        var first=At(0);
        var scroll=FindScroll(choices);
        check(scroll.ScrollableHeight>0&&!BeginChoicePress(new Point(choices.ActualWidth-4,first.Y),1,true)&&
          BeginChoicePress(first,1,true),"Panel choices: scrollbar cannot select a candidate");
        scroll.ScrollToVerticalOffset(2);Window.UpdateLayout();
        check(!EndChoicePress(first,true),"Panel choices: scrolling cancels even if still over the same row");
        var current=Bind(2,origin);EnablePanelChoiceClick();
        first=At(0);
        BeginChoicePress(first,1,true);current[0]=Row(1);Window.UpdateLayout();
        check(!EndChoicePress(first,true),"Panel choices: a replacement row with identical text is stale");
        BeginChoicePress(first,1,true);commandTarget=null;
        check(!EndChoicePress(first,true),"Panel choices: losing the original target cancels");
        commandTarget=target;BeginChoicePress(first,1,true);pending.Cancel();
        check(!EndChoicePress(first,true),"Panel choices: cancelled requests cannot commit");
        Refresh();
        var editor=EmbeddedEditor.Fixture();editor.Target.Embedded=editor;
        Bind(2,editor.Target);embeddedDraft=true;EnablePanelChoiceClick();
        check(!ClickList,"Panel choices: embedded spelling stays inside the draft");
        embeddedDraft=false;EnablePanelChoiceClick();
        check(BeginChoicePress(At(1),1,true)&&EndChoicePress(At(1),true),
          "Panel choices: final embedded answers use the ordinary confirmation path");
        var address=new Native.Target{App="msedge.exe",Field=FieldKind.Address,DialogueField="original"};
        const string home="https://example.org/",article="https://example.org/topic?q=language#part2";
        Candidate Link(string url)=>new Candidate{Text=url,Kind="网址名称",Intro="这段简介不能填入地址栏"};
        var unverified=Bind(2,address);
        unverified[0]=Link(home);unverified[1]=Link(article);EnablePanelChoiceClick();
        check(!ClickList,"Panel links: URL syntax alone does not authorize address clicks");
        foreach(var id in ModelProfile.Providers){
          profile=ModelProfile.Preset(id);
          var links=Bind(1,address);links[0]=Link(home);Window.UpdateLayout();
          EnablePanelChoiceClick(verifiedLinks:true);
          check(BeginChoicePress(At(0),1,true)&&EndChoicePress(At(0),true)&&Selected()==home,
            "Panel links: verified first result is usable before other links arrive for "+profile.Name());
          links.Add(Link(article));Window.UpdateLayout();
          check(!BeginChoicePress(At(1),1,true),"Panel links: newly appended results await verification");
          EnablePanelChoiceClick(verifiedLinks:true);
          check(BeginChoicePress(At(1),1,true)&&EndChoicePress(At(1),true)&&choices.SelectedIndex==1&&
            PanelInsertion(target,choices.SelectedItem as Candidate)==article,
            "Panel links: only the full selected URL, including query and fragment, is inserted for "+profile.Name());
          bool held=BeginChoicePress(At(1),1,true);links[1].Text=home;
          check(held&&!EndChoicePress(At(1),true),"Panel links: stale text cannot redirect a click");
          held=BeginChoicePress(At(0),1,true);address.DialogueField="other";
          check(held&&!EndChoicePress(At(0),true),"Panel links: original address field must not change");
          address.DialogueField="original";
        }
        var longUrl=home+new string('a',336)+"?v=42#details";
        var longLinks=Bind(1,address);longLinks[0]=Link(longUrl);
        EnablePanelChoiceClick(verifiedLinks:true);Window.UpdateLayout();
        var top=((ListBoxItem)choices.ItemContainerGenerator.ContainerFromIndex(0)).TranslatePoint(new Point(20,12),choices);
        check(BeginChoicePress(top,1,true)&&EndChoicePress(top,true)&&PanelInsertion(address,longLinks[0])==longUrl&&
          PanelInsertion(origin,longLinks[0])==null,"Panel links: long verified URL stays whole without raising the ordinary text limit");
        foreach(string unsafeUrl in new[]{"javascript:alert(1)","https://localhost/","https://example.org/\r\n","https://example.org/%0d"}){
          Bind(1,address)[0]=Link(unsafeUrl);EnablePanelChoiceClick(verifiedLinks:true);
          check(!ClickList,"Panel links: reject non-web, private and control-character destinations");
        }
        Bind(1,new Native.Target{App="notepad.exe",Field=FieldKind.Address})[0]=Link(home);
        EnablePanelChoiceClick(verifiedLinks:true);
        check(!ClickList,"Panel links: an address scope alone does not identify a browser");
        Bind(1,origin)[0]=Link(home);EnablePanelChoiceClick(verifiedLinks:true);
        check(!ClickList,"Panel links: a link cannot authorize a normal text field");
        Bind(2,new Native.Target{App="pwsh.exe"});EnablePanelChoiceClick();
        check(!ClickList,"Panel choices: terminal previews require confirmation");
        // Local, unredeemed tickets only. Never contact the task host, open
        // a terminal, move focus or call Confirm/Insert in this fixture.
        var terminal=new Native.Target{App="pwsh.exe",Process=42,Window=(IntPtr)51,Focus=(IntPtr)52,DialogueField="terminal"};
        const string shell="PowerShell 7";
        var tickets=new[]{"雪花","繁星"}.Select(name=>new TaskTicket{
          Text=Guid.NewGuid().ToString("N")+" run",
          Program=EffectRecord.Program(shell,"Write-Output '"+name+"'",name)
        }).ToArray();
        Candidate Effect(TaskTicket ticket)=>new Candidate{Text=ticket.Program.Command,Kind=ticket.Program.ScriptName,
          Intro="特效简介不应填入",TaskLaunch=TaskLauncher(shell,ticket.Text)};
        ObservableCollection<Candidate> Effects(int count=2,Native.Target destination=null){
          var items=Bind(count,destination??terminal);
          for(int i=0;i<count;i++)items[i]=Effect(tickets[i]);
          Window.UpdateLayout();
          return items;
        }
        taskTickets.AddRange(tickets);
        try{
          Effects();EnablePanelChoiceClick();
          check(!ClickList,"Panel effects: tickets without explicit effect routing still require confirmation");
          Effects(1);EnablePanelChoiceClick(effectChoices:true);
          check(!ClickList,"Panel effects: a single program stays in preview");
          Effects(destination:origin);EnablePanelChoiceClick(effectChoices:true);
          check(!ClickList,"Panel effects: tickets are never filled into ordinary editors");
          var bad=Effects();bad[1].TaskLaunch=null;EnablePanelChoiceClick(effectChoices:true);
          check(!ClickList,"Panel effects: every choice needs its own ticket");
          bad[1].TaskLaunch=bad[0].TaskLaunch;EnablePanelChoiceClick(effectChoices:true);
          check(!ClickList,"Panel effects: never reuse a ticket for two choices");
          bad[1].TaskLaunch="not registered";EnablePanelChoiceClick(effectChoices:true);
          check(!ClickList,"Panel effects: arbitrary launch text cannot enable a click");
          bad=Effects();bad[1].Text=bad[0].Text;EnablePanelChoiceClick(effectChoices:true);
          check(!ClickList,"Panel effects: displayed commands must match their registered programs");
          bad=Effects();bad[1].ConsoleCode=true;EnablePanelChoiceClick(effectChoices:true);
          check(!ClickList,"Panel effects: console candidates cannot opt in");
          foreach(var id in ModelProfile.Providers){
            profile=ModelProfile.Preset(id);
            var items=Effects();EnablePanelChoiceClick(effectChoices:true);
            var point=At(1);
            check(BeginChoicePress(point,1,true)&&EndChoicePress(point,true)&&choices.SelectedItem==items[1]&&
              PanelInsertion(target,choices.SelectedItem as Candidate)==TaskLauncher(shell,tickets[1].Text)&&
              Selected()==items[1].Text&&tickets.All(t=>taskTickets.Contains(t))&&!BeginChoicePress(point,2,true),
              "Panel effects: click selects only its local launcher, without redeeming it for "+profile.Name());
          }
          void RejectChange(Action<ObservableCollection<Candidate>> change,string reason){
            var items=Effects();EnablePanelChoiceClick(effectChoices:true);
            var point=At(1);
            bool pressed=BeginChoicePress(point,1,true);
            change(items);
            check(pressed&&!EndChoicePress(point,true),"Panel effects: cancel after "+reason);
          }
          RejectChange(items=>items[1].TaskLaunch=items[0].TaskLaunch,"a launcher swap");
          RejectChange(items=>items[0].Text="changed","another displayed command changes");
          RejectChange(items=>items[1]=Effect(tickets[1]),"a row is replaced with an identical one");
          RejectChange(items=>items.Add(Row(3)),"an unverified row is appended");
          RejectChange(items=>commandTarget=null,"the original target loses focus");
          RejectChange(items=>terminal.Focus=(IntPtr)53,"the terminal control changes");
          terminal.Focus=(IntPtr)52;
          RejectChange(items=>profile=ModelProfile.Preset(ModelProfile.CodexId),"the model changes");
          RejectChange(items=>taskTickets.Remove(tickets[1]),"a ticket expires or is redeemed elsewhere");
        }finally{
          foreach(var ticket in tickets)taskTickets.Remove(ticket);
        }
        var special=Bind();special[1].TaskLaunch="ticket";EnablePanelChoiceClick();
        check(!ClickList,"Panel choices: task launchers require confirmation");
        special[1].TaskLaunch=null;special[1].ConsoleCode=true;EnablePanelChoiceClick();
        check(!ClickList,"Panel choices: console scripts require confirmation");
        special[1].ConsoleCode=false;panelAsking=true;EnablePanelChoiceClick();
        check(!ClickList,"Panel choices: clarification keeps its own action");
        panelAsking=false;keys.Clear();Bind();EnablePanelChoiceClick();
        check(!ClickList,"Panel choices: ordinary typing does not opt in");
      }finally{
        CancelChoicePress();clickList=null;panelAsking=embeddedDraft=false;
        profile=priorModel;target=priorTarget;commandTarget=priorOrigin;
        keys.Clear();panelCommand=priorCommand;Refresh();Page(priorPage);
      }
    }
  }
  internal static partial class Checks {
    static async Task CheckPanelChoiceClick()=>await panel.TestPanelChoiceClick(Assert);
  }
}
#endif
