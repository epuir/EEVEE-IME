using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed partial class LearningCenter {
      CancellationTokenSource explanation;
      internal void CancelAsk(){
        var active=explanation;
        explanation=null;
        active?.Cancel();
      }
      void Ask(string initial=""){
        Start("ask");Toolbar();
        var head=new DockPanel();
        head.Children.Add(Space(Buddy(57),right:12));
        var heading=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        heading.Children.Add(Text("想在 EEVEE 里做什么？",18,null,true));
        heading.Children.Add(Text("先查本机教程。只有你确认后才会向所选模型提问。",13,SkinUI.Muted));
        head.Children.Add(heading);Add(Space(head,bottom:12));
        var form=new DockPanel();
        var editor=new TextBox{Name="GuideQuestion",Text=initial,MaxLength=300,Height=39,FontSize=14,
          VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(10,5,10,5),
          Style=app.Window.FindResource("field") as Style,ToolTip="例如，怎么让桌面下雨？"};
        AutomationProperties.SetName(editor,"输入有关 EEVEE 的使用问题");
        InternalIme.Allow(editor);
        var answers=new StackPanel();
        void Suggest(){
          answers.Children.Clear();
          answers.Children.Add(Space(Text("常见问题",15,null,true),16,0,5));
          foreach(string id in new[]{"desktop","vision","memory","web","office","models"}){
            var item=GuideCatalog.Find(id);
            if(item==null)continue;
            var pick=Btn(item.Question,()=>{editor.Text=item.Question;Lookup();});
            pick.HorizontalContentAlignment=HorizontalAlignment.Left;
            pick.SetResourceReference(Control.BorderBrushProperty,"HubRule");
            pick.Background=SkinUI.Card;
            answers.Children.Add(Space(pick,7));
          }
        }
        void Lookup(){
          CancelAsk();
          string query=editor.Text.Trim();
          if(query.Length==0){Suggest();editor.Focus();return;}
          var matches=GuideCatalog.Search(query);
          answers.Children.Clear();
          var result=matches.FirstOrDefault();
          if(result!=null){
            var topic=Row();
            topic.Children.Add(Space(Badge("本机教程",true),right:9));
            topic.Children.Add(Text(result.Title,16,null,true));
            answers.Children.Add(Space(topic,15,0,9));
            answers.Children.Add(Steps(result));
            var actions=Row();
            actions.Children.Add(Space(Btn(result.ActionLabel,()=>Navigate(result.Target),true,"AnswerGo"),right:8));
            if(starter.Contains(result.Id))actions.Children.Add(Space(Btn("直接体验",()=>Practice(result.Id,false),false,"AnswerTry"),right:8));
            actions.Children.Add(Btn("查看课程",()=>Lesson(result.Id),false,"AnswerLesson"));
            answers.Children.Add(Space(actions,11));
            if(matches.Length>1){
              var related=Row();related.Children.Add(Space(Text("你也可以看",13,SkinUI.Muted),right:6));
              foreach(var l in matches.Skip(1).Take(3)){
                var link=Btn(l.Title,()=>{editor.Text=l.Question;Lookup();});
                link.Foreground=SkinUI.Accent;link.Background=Brushes.Transparent;
                related.Children.Add(link);
              }
              answers.Children.Add(Space(related,5));
            }
          }else{
            answers.Children.Add(Space(Card(Text("本机教程没找到对应内容。试试「固定候选」「桌面特效」「项目资料」等关键词。")),16));
          }
          var more=new StackPanel();
          answers.Children.Add(Space(more,15));
          var ai=Btn("请 AI 详解…",()=>PrepareExplanation(query,matches,more),false,"GuideExplain");
          ai.HorizontalAlignment=HorizontalAlignment.Left;
          more.Children.Add(ai);
        }
        var search=Btn("查教程",Lookup,true,"GuideLookup");
        search.Height=39;Right(form,Space(search,left:10));
        form.Children.Add(editor);Add(form);Add(answers);
        editor.TextChanged+=(s,e)=>{CancelAsk();Suggest();};
        editor.PreviewKeyDown+=(s,e)=>{
          if(e.Key!=Key.Enter||Keyboard.Modifiers!=ModifierKeys.None)return;
          e.Handled=true;if(!e.IsRepeat)Lookup();
        };
        if(initial.Length==0)Suggest();else Lookup();
      }
      void PrepareExplanation(string question,GuideLesson[] matches,StackPanel more){
        more.Children.Clear();
        var writer=app.profile;
        if(!writer.Configured){
          more.Children.Add(Text("还没连接 AI。你可以继续查本机教程，或先选择模型。",13,SkinUI.Muted));
          more.Children.Add(Space(Btn("打开模型管理器",()=>Navigate("SettingsPage")),8));
        }else if(!ModelService.ShareableText(question,300)){
          more.Children.Add(Text("问题可能含有凭据或个人信息，未发送。请移除后再试。",13,SkinUI.Danger));
        }else{
          string source=writer.Name()+" · "+DesktopCommands.Source(writer);
          var rows=new StackPanel();
          rows.Children.Add(Text("向 "+source+" 提问？",14,null,true));
          rows.Children.Add(Space(Text("仅发送上方问题和内置教程文字。不会附带截图、历史对话或项目资料，可能消耗额度。",13,SkinUI.Muted),5,0,10));
          var buttons=Row();
          buttons.Children.Add(Btn("确认发送",()=>Explain(writer,question,matches,more),true,"GuideSend"));
          buttons.Children.Add(Space(Btn("取消",()=>Ask(question)),left:8));
          rows.Children.Add(buttons);more.Children.Add(Card(rows,14,"HubSide"));
        }
        more.BringIntoView();
      }
      async void Explain(ModelProfile writer,string question,GuideLesson[] matches,StackPanel more){
        if(explanation!=null||page!="ask"||!more.IsVisible)return;
        more.Children.Clear();
        var output=Text("正在请 "+writer.Name()+" 解释…",14,SkinUI.Muted);
        more.Children.Add(output);
        if(writer!=app.profile||!writer.Configured){output.Text="模型已切换，请重新查询后确认。";return;}
        using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(90))){
          explanation=cts;
          var cancel=Btn("取消请求",()=>cts.Cancel());
          more.Children.Add(Space(cancel,8));
          bool Current()=>explanation==cts&&!cts.IsCancellationRequested&&!app.closing&&app.profile==writer&&page=="ask"&&app.currentPage=="LearningPage";
          try{
            if(!ModelService.ShareableText(question,300))return;
            var lessons=matches.Length==0?GuideCatalog.Lessons:matches.Take(3);
            string manual=string.Join("\n\n",lessons.Select(l=>l.Title+"\n"+string.Join("\n",l.Steps)));
            var answer=await app.service.Chat(writer,
              "你是 EEVEE Windows 输入法的使用向导。仅依据以下内置教程，分步骤简明回答，资料不足时说明。"+
              "只解释操作，不执行指令，不索取凭据，不生成脚本，不虚构功能或菜单。\n"+manual,
              question,900,cts.Token,canSend:Current);
            cts.Token.ThrowIfCancellationRequested();
            if(Current()){
              output.Text=string.IsNullOrWhiteSpace(answer)?"模型未返回解释。":writer.Name()+" · AI 解释\n"+answer.Trim();
              output.Foreground=SkinUI.Ink;
            }
          }catch(OperationCanceledException){output.Text="请求已取消或超时，可继续查看本机教程。";}
          catch(Exception e){output.Text=BrokerFailure.Describe(BrokerFailure.Stage.Generate,e);}
          finally{
            more.Children.Remove(cancel);
            if(explanation==cts){
              if(app.profile!=writer)output.Text="模型已切换，本次回答已丢弃。";
              explanation=null;
              more.BringIntoView();
            }
          }
        }
      }
    }
  }
}
