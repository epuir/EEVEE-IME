#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTerminalSamples(){
      string dir=Path.Combine(folder,"terminal-samples");
      Directory.CreateDirectory(dir);
      using(var hub=new EffectHub(true,dir)){
        var center=OffscreenTasks(hub);
        try{
          center.Show();center.UpdateLayout();
          var list=(UniformGrid)center.FindName("SampleList");
          Assert(list.IsVisible&&list.Children.Count==6&&hub.Recent().Length==0&&hub.Favorites().Length==0,
            "Samples: six discoverable entries, no seeding of private storage");
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-samples"){
            var bmp=new RenderTargetBitmap((int)center.ActualWidth,(int)center.ActualHeight,96,96,PixelFormats.Pbgra32);
            bmp.Render(center);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create(Path.Combine(where,"terminal-samples.png")))png.Save(stream);
          }
          int[] counts={9,16,11,0,0,0};
          for(int i=0;i<6;i++){
            var sample=TerminalSample.All[i];
            var button=(Button)list.Children[i];
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for(int n=0;n<400&&!list.IsEnabled;n++)await Task.Delay(25);
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            var review=center.OwnedWindows.Cast<Window>().SingleOrDefault();
            Assert(review!=null&&review.Title.Contains(sample.Title),"Sample preview "+sample.Id+
              " "+((TextBlock)center.FindName("Notice")).Text);
            Button Action(string name)=>(Button)review.FindName(name);
            void Tap(string name)=>Action(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var text=(TextBox)review.FindName("PreviewText");
            Assert(text.IsReadOnly&&Action("RunScript").IsEnabled&&!Action("RunScript").IsDefault&&
              !Action("RepairScript").IsVisible&&!Action("RepairScript").IsEnabled&&
              !Action("NextPage").IsEnabled&&text.Text.Length>3000&&!hub.HasTasks&&
              hub.Recent().Length==0&&hub.Favorites().Length==i,"Samples: validated, local-only, inert "+sample.Id+
                " "+((TextBlock)review.FindName("ScriptStatus")).Text);
            using(var controls=ScriptPanel.Parse(text.Text)){
              Assert((controls?.Items.Length??0)==counts[i],"Samples: panel controls "+sample.Id);
            }
            Tap("FavoriteScript");
            var saved=hub.Favorites().Single(r=>r.Title==sample.Title);
            Assert(saved.Origin=="Windows PowerShell"&&saved.Command==text.Text&&saved.DirectoryPath==EffectRecord.DefaultDirectory&&
              !saved.Executed&&!hub.HasTasks&&hub.Recent().Length==0&&!Action("FavoriteScript").IsEnabled,
              "Samples: explicit favorite without execution "+sample.Id);
            Tap("TaskCenter");
            Assert(!review.IsVisible,"Samples: return to task center");
          }
          ((Button)list.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          for(int n=0;n<400&&!list.IsEnabled;n++)await Task.Delay(25);
          var again=center.OwnedWindows.Cast<Window>().Single();
          Assert(!((Button)again.FindName("FavoriteScript")).IsEnabled&&hub.Favorites().Length==6,
            "Samples: repeated selection recognizes existing favorite");
        }finally{center.Close();}
      }
      using(var again=new EffectHub(true,dir))
        Assert(again.Favorites().Length==6&&again.Recent().Length==0&&!again.HasTasks,
          "Samples: favorites survive restart without starting tasks");
    }
  }
}
#endif
