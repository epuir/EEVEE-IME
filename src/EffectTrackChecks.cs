#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace EeveeIme {
  internal static partial class Checks {
    // Optional integration probe. Uses a temporary silent PCM file and its own
    // encrypted directory. The normal suite does not require an audio device.
    static int EffectTrackProbe(Application app){
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int code=1;
        try{
          Directory.CreateDirectory(folder);
          string file=Path.Combine(folder,"silent test.wav");
          using(var w=new BinaryWriter(File.Create(file))){
            const int n=44100*3;
            w.Write(Encoding.ASCII.GetBytes("RIFF"));w.Write(36+n);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);
            w.Write((short)1);w.Write((short)1);w.Write(44100);w.Write(88200);w.Write((short)2);w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data"));w.Write(n);w.Write(new byte[n]);
          }
          var path=Path.Combine(folder,"terminal-effects-v1.dat");
          string Inspect()=>Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),
            Encoding.UTF8.GetBytes("EEVEE.Terminal.Effects.v1"),DataProtectionScope.CurrentUser));
          async Task Ready(EffectHub owner){
            for(int i=0;i<100;i++){
              var player=owner.Snapshot().FirstOrDefault(s=>s.Music);
              if(player!=null&&owner.Status(player)=="播放中")return;
              await Task.Delay(30);
            }
            throw new Exception("Silent test source did not start");
          }
          using(var host=new EffectHub(true,folder)){
            var player=EffectPlan.Parse("start music","CMD",host.Snapshot());
            host.RecordGenerated(player);
            Assert(host.ToggleStar(host.Recent()[0])!=null&&!host.Favorites().Any(),
              "Cancelling file selection never creates an unusable favorite");
            host.TestFile=file;
            host.Apply(player);
            await Ready(host);
            var snow=EffectPlan.Parse("start snow pile=on source="+player.After.Id,"Windows PowerShell",host.Snapshot());
            host.RecordGenerated(snow);host.Apply(snow);
            Assert(!Inspect().Contains("silent test")&&!Inspect().Contains(player.After.Id)&&host.Recent().All(r=>r.Executed),
              "Recent launches persist neither file paths nor transient player IDs");
            Assert(host.ToggleStar(host.Recent()[0])==null&&host.ToggleStar(host.Recent()[1])==null&&
              host.Favorites().Length==2&&Inspect().Contains("silent test")&&
              !Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("silent test"),
              "Explicit star seals both track and linked visual using current-user encryption");
          }
          using(var host=new EffectHub(true,folder)){
            var star=host.Favorites().Single(r=>r.Kind=="snow");
            Assert(!host.Snapshot().Any()&&!star.NeedsFile&&star.TrackName==Path.GetFileName(file)&&
              host.Replay(star)==null,"Restarted host can launch the saved pair without a file picker");
            await Ready(host);
            var states=host.Snapshot();
            var song=states.Single(s=>s.Music);var snow=states.Single(s=>!s.Music);
            Assert(snow.Pile&&snow.Source==song.Id&&host.Control(song,"pause")==null&&
              host.Replay(host.Favorites().Single(r=>r.Music))==null&&host.Snapshot().Length==2&&
              !host.Snapshot().Single(s=>s.Music).Paused,"Favorite links the fresh IDs, reuses and resumes its player");
            for(int i=0;i<200&&!host.Snapshot().Any(s=>s.Music&&s.Paused);i++)await Task.Delay(50);
            var finished=host.Snapshot().Single(s=>s.Music);
            Assert(finished.Id==song.Id&&finished.Paused&&finished.PlaybackStatus=="已播完"&&
              host.Snapshot().Single(s=>!s.Music).Source==song.Id,
              "Track completion retains both the player and its live linked effect");
            Assert(host.Replay(host.Favorites().Single(r=>r.Music))==null,
              "One click on a favorite restarts the finished track");
            await Ready(host);
            Assert(host.Snapshot().Single(s=>s.Music).Id==song.Id&&host.Snapshot().Length==2,
              "Restart reuses the original player and preserves the linked visual");
            host.CloseTask(song.Id);
            Assert(host.Snapshot().Single().Id==snow.Id&&host.Snapshot().Single().Source=="",
              "Only manual player closure detaches the surviving visual from its audio source");
            Assert(host.Replay(star)==null&&host.Snapshot().Length==3,
              "The saved pair can start another player and effect after manual player closure");
            host.CloseAllTasks();
            await Task.Delay(250);
            Assert(!host.Snapshot().Any()&&host.Favorites().Length==2,
              "Close-all releases even a loading player without late callbacks reviving closed tasks");
            foreach(var item in host.Favorites())host.ToggleStar(item);
            Assert(!Inspect().Contains("silent test"),"Removing all linked favorites forgets the file on disk");
            string broken=Path.Combine(folder,"invalid input.wav");
            File.WriteAllBytes(broken,new byte[]{1,2,3});
            var trial=EffectPlan.Parse("start music","CMD",host.Snapshot());
            Assert(host.Apply(trial,broken)==null,"Invalid audio fixture accepted for decoding");
            for(int i=0;i<200&&!host.Snapshot().Any(s=>s.Paused);i++)await Task.Delay(50);
            var failed=host.Snapshot().Single();
            Assert(failed.Id==trial.After.Id&&failed.Paused&&host.Status(failed)=="播放失败",
              "Playback failure leaves a retryable task in the center");
            File.Copy(file,broken,true);
            Assert(host.Control(failed,"resume")==null,"The retained entry can retry a repaired audio file");
            await Ready(host);
            Assert(host.Snapshot().Single().Id==failed.Id,"Retry plays the repaired track under the original ID");
            host.CloseTask(failed.Id);
          }
          var damaged=new byte[]{1,2,3};
          File.WriteAllBytes(path,damaged);
          using(var host=new EffectHub(true,folder)){
            host.RecordGenerated(EffectPlan.Parse("start rain","CMD",host.Snapshot()));
            Assert(host.LibraryError!=null&&host.ClearRecent()!=null&&File.ReadAllBytes(path).SequenceEqual(damaged),
              "Unreadable encrypted history is never overwritten");
          }
          code=0;
        }catch(Exception ex){Console.WriteLine(ex);}
        finally{app.Shutdown(code);}
      }));
      return app.Run();
    }
  }
}
#endif
