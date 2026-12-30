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
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task CheckLearning(Action<bool,string> check)=>learning.CheckAsync(check);
    sealed partial class LearningCenter {
      static IEnumerable<FrameworkElement> Tree(DependencyObject parent){
        foreach(object item in LogicalTreeHelper.GetChildren(parent)){
          if(!(item is FrameworkElement child))continue;
          yield return child;
          foreach(var nested in Tree(child))yield return nested;
        }
      }
      internal async Task CheckAsync(Action<bool,string> check){
        if(app.system)throw new InvalidOperationException();
        GuideCatalogChecks.Run(check);
        var data=new Dictionary<string,object>{{"GuidePending",1}};
        GuideProgress Load()=>new GuideProgress(k=>data.TryGetValue(k,out var x)?x:null,(k,v)=>data[k]=v);
        var copy=Load();
        check(copy.Pending&&!copy.Started,"Guide new installation");
        copy.Step("command");copy.Complete("input");copy.Saw("Compose");copy.SetHints(false);
        copy=Load();
        check(!copy.Pending&&copy.Resume=="command"&&copy.Started&&copy.Done.SetEquals(new[]{"input"})&&
          copy.Seen.Contains("Compose")&&copy.TipsOff&&!copy.Finished,"Guide restores progress, skip state and preferences");
        copy.ResetHints();copy.Finish();copy.Review(Version);copy=Load();
        check(!copy.TipsOff&&copy.Seen.Count==0&&(int)data["GuidePinSeen"]==0&&copy.Finished&&copy.Reviewed==Version&&
          copy.Done.Count==1&&string.IsNullOrEmpty(copy.Resume),"Guide reset includes native hints and preserves completed lessons");
        copy=new GuideProgress(k=>null,(k,v)=>throw new UnauthorizedAccessException());
        copy.Complete("input");
        check(copy.Unavailable&&copy.Done.Count==1,"Guide runs in memory if settings are unavailable");
        var w=app.Window;
        var skin=SkinUI.Current;
        var previous=app.profile;
        var old=app.service.TestCodex;
        void Layout()=>w.UpdateLayout();
        async Task Settled(){Layout();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Layout();}
        T Find<T>(string name)where T:FrameworkElement=>Tree(root).Concat(Tree(layer)).OfType<T>().FirstOrDefault(c=>c.Name==name);
        void Click(string name){
          var b=Find<Button>(name);
          if(b==null||!b.IsVisible||!b.IsEnabled)throw new Exception("Guide button unavailable "+page+" / "+name);
          b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Layout();
        }
        void Shot(string name){
          Layout();
          var dir=Environment.GetEnvironmentVariable("EEVEE_CHECK_DIR");
          if(string.IsNullOrWhiteSpace(dir))return;
          var view=(FrameworkElement)w.Content;
          var bitmap=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);
          bitmap.Render(view);
          var encoder=new PngBitmapEncoder();
          encoder.Frames.Add(BitmapFrame.Create(bitmap));
          using(var stream=File.Create(Path.Combine(dir,"guide-"+name+".png")))encoder.Save(stream);
        }
        try{
          int sent=0;string question=null,manual=null;bool picture=false;
          app.service.TestCodex=(rules,text,image,ct,lines)=>{
            sent++;manual=rules;question=text;picture=image!=null;
            return Task.FromResult("离线测试答案");
          };
          State.Pending=true;app.Welcome();await Settled();
          check(page=="welcome"&&app.currentPage=="LearningPage"&&!State.Pending,"Guide first interactive welcome");
          Shot("welcome");Click("WelcomeLater");app.Welcome();
          check(app.currentPage=="HomePage"&&State.Done.Count==0,"Guide skip without recording completion or welcome loop");
          app.GoHub("LearningPage");await Settled();
          for(int i=0;i<SkinCatalog.Count;i++)foreach(bool dark in new[]{false,true}){
            SkinUI.Apply(i,dark);Layout();
            var icon=Tree(root).OfType<Image>().First();
            check(ReferenceEquals(icon.Source,SkinUI.Current.Buddy)&&SkinUI.Accent.Color==SkinUI.Current.Accent&&
              GuideCatalog.Lessons.All(l=>Find<Button>("Lesson_"+l.Id)?.ActualWidth>=152)&&
              scroller.ScrollableWidth==0&&scroller.ScrollableHeight==0,"Guide library follows skin "+i+" dark="+dark);
            if(i==0&&!dark||SkinUI.Current.Name.Contains("月亮")&&dark)Shot(dark?"night":"library");
          }
          SkinUI.Apply(skin.Id,skin.Dark);
          Click("GuideStart");Click("GuideSkip");Click("GuideBack");
          check(page=="lessons"&&State.Done.Count==0&&State.Resume=="command","Guide skip is not a completion");
          Click("GuideStart");check(lessonId=="command","Guide resume skipped step");Click("GuidePrev");
          foreach(var id in starter){
            await Settled();
            check(lessonId==id&&!Find<Button>("GuideNext").IsEnabled,"Guide guarded step "+id);
            Shot(id);
            await practice.CheckAsync(check);Layout();
            check(State.Done.Contains(id)&&Find<Button>("GuideNext").IsEnabled,"Guide completion "+id);
            Click("GuideNext");
          }
          check(page=="complete"&&State.Finished&&State.Done.Count==3&&sent==0,"Guide three offline exercises with no provider requests");
          Shot("complete");Click("SetupModel");
          check(app.currentPage=="SettingsPage"&&app.settingsOrigin=="LearningPage","Guide opens settings and retains return route");
          app.GoHub("LearningPage");Library();Layout();
          foreach(var lesson in GuideCatalog.Lessons){
            Click("Lesson_"+lesson.Id);
            check(lessonId==lesson.Id&&Find<Button>("LessonGo").ActualWidth>0&&scroller.ScrollableWidth==0,"Guide lesson opens "+lesson.Id);
            bool before=State.Done.Contains(lesson.Id);
            Click("GuideAlternative");check(State.Done.Contains(lesson.Id)==before,"Guide wrong answer "+lesson.Id);
            Click("GuideCorrect");check(State.Done.Contains(lesson.Id),"Guide correct answer "+lesson.Id);
            if(lesson.Id=="models")Shot("lesson");
            Click("GuideBack");
          }
          Click("Guide_news");check(State.Reviewed==Version&&dot.Visibility==Visibility.Collapsed,"Guide update badge acknowledged");
          Shot("news");Click("Guide_ask");
          var box=Find<TextBox>("GuideQuestion");
          box.Text="怎么让桌面下雨";Click("GuideLookup");
          check(Find<Button>("AnswerGo")!=null&&sent==0,"Guide local question and routes");Shot("answer");
          app.profile=ModelProfile.Preset(ModelProfile.CodexId);
          Click("GuideExplain");check(sent==0&&Find<Button>("GuideSend")!=null,"Guide requires consent to ask selected provider");
          Click("GuideSend");await Settled();
          check(sent==1&&manual.Contains("桌面助手")&&question.Contains(box.Text)&&!picture&&
            Tree(root).OfType<TextBlock>().Any(t=>t.Text.Contains("离线测试答案")),"Guide explicit single text-only request to fake provider");
          box.Text="我的密码是 password=123456789";Click("GuideLookup");Click("GuideExplain");
          check(sent==1&&Find<Button>("GuideSend")==null,"Guide blocks sensitive questions");
          box.Text="桌面助手";Click("GuideLookup");Click("GuideExplain");
          app.profile=ModelProfile.Preset(ModelProfile.CodexId);Click("GuideSend");
          check(sent==1,"Guide switch before confirmation never reuses consent");
          CancellationToken cancellation=default;
          app.service.TestCodex=async(rules,text,image,ct,lines)=>{
            cancellation=ct;await Task.Delay(2000,ct);return "延迟";
          };
          Click("GuideLookup");Click("GuideExplain");Click("GuideSend");await Settled();
          Click("Guide_lessons");await Settled();
          check(cancellation.IsCancellationRequested&&explanation==null,"Guide navigation cancels pending AI response");
          app.profile=previous;
          tipsLive=true;
          app.GoHub("InputPage");await Settled();
          check(layer.IsVisible&&State.Seen.Contains("InputPage"),"Guide contextual tip on visible control");Shot("tip");
          Click("HintDismiss");
          app.GoHub("HomePage");app.GoHub("InputPage");await Settled();
          check(!layer.IsVisible,"Guide shows hint only once");
          app.GoHub("LearningPage");Click("GuideReset");app.GoHub("InputPage");await Settled();
          Click("HintOff");app.GoHub("Compose");await Settled();
          check(!layer.IsVisible&&State.TipsOff,"Guide disable all hints");
          app.GoHub("LearningPage");Click("GuideReset");app.GoHub("Compose");await Settled();
          Click("HintLearn");
          check(app.currentPage=="LearningPage"&&lessonId=="command"&&page=="lesson"&&!layer.IsVisible,
            "Guide reset and deep link to matching lesson");
          app.GoHub("InputPage");app.GoHub("HomePage");await Settled();
          check(!layer.IsVisible&&!State.Seen.Contains("InputPage"),"Guide deferred hint discarded on fast navigation");
          State.ResetHints();
          foreach(var h in hints){
            if(h.Page=="TerminalPage")Navigate("Desktop");else Navigate(h.Page);
            await Settled();
            check(app.currentPage==h.Page&&layer.IsVisible&&State.Seen.Contains(h.Page),"Guide real tip anchor "+h.Page);
            if(h.Page=="TerminalPage")Shot("terminal");
            Click("HintLearn");
            check(page=="lesson"&&lessonId==h.Id&&app.currentPage=="LearningPage","Guide tip destination "+h.Id);
          }
          foreach(string id in new[]{"creative","office"}){
            var preview=new Window{Width=720,Height=520,ShowInTaskbar=false,ShowActivated=false,Left=-4500,Top=-2300,
              WindowStartupLocation=WindowStartupLocation.Manual,Content=new DockPanel()};
            try{
              HintPreview(preview,id,"测试提示");preview.Show();await Settled();
              check(State.Seen.Contains(id)&&((DockPanel)preview.Content).Children.Count==1,"Guide companion banner "+id);
            }finally{preview.Close();}
          }
        }finally{
          tipsLive=false;CancelAsk();app.profile=previous;app.service.TestCodex=old;
          SkinUI.Apply(skin.Id,skin.Dark);app.GoHub("HomePage");
        }
      }
    }
  }
}
#endif
