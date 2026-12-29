#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckWebsiteLibrary(string folder){
      string home=Path.Combine(folder,"websites-"+Guid.NewGuid().ToString("N"));
      var library=new WebsiteLibrary(home);
      var other=new WebsiteLibrary(home);
      bool Rejected(Action action){
        try{action();return false;}catch(InvalidOperationException){return true;}
      }
      Assert(!library.Load().Any()&&!library.Shares().Any()&&!Directory.Exists(home),
        "Websites: reading an empty library does not create a store");
      Assert(new[]{"","javascript:alert(1)","file:///demo.html","http://localhost/","https://user@example.org/",
        "https://example.org/a?%74oken=secret"}.All(url=>Rejected(()=>library.Add(url,""))),
        "Websites: reject local, credential-bearing and non-web addresses");
      var first=library.Add(" https://example.org ","");
      var same=other.Add("https://EXAMPLE.org/"," 示例首页 ");
      Assert(first.Favorite&&first.Title=="example.org"&&first.Sources.Length==0&&first.Url=="https://example.org"&&
        same.Id==first.Id&&library.Load().Single().Title=="示例首页"&&library.Verify(same)==null,
        "Websites: deduplicate public homepages, favorite and persist a display name");
      same.Url="https://example.org/other";
      Assert(Rejected(()=>library.Verify(same))&&Rejected(()=>library.Rename(first," "))&&
        Rejected(()=>library.Rename(first,"a\nb"))&&Rejected(()=>library.Rename(first,new string('a',101))),
        "Websites: detached rows cannot substitute a URL or save invalid names");
      var second=library.Add("https://example.org/guide#steps","指南");
      other.Add("https://example.org/guide#more","更多");
      library.Favorite(first,false);
      other.Rename(first,"主页");
      library.Opened(first);
      var current=other.Load();
      Assert(current.Length==3&&current[0].Id==first.Id&&!current[0].Favorite&&current[0].Title=="主页"&&
        current[0].LastUtc.Kind==DateTimeKind.Utc&&current[0].LastUtc>current[1].LastUtc,
        "Websites: retain fragments and merge edits from separate windows in recency order");

      var a=new PageCandidate("甲","https://example.org/a?x=1&y=2");
      var b=new PageCandidate("乙","https://example.net/b");
      var html=StitchDocument.Render(new[]{a,b});
      string file=new LocalWebFile(home,html).FileName;
      Directory.CreateDirectory(Path.GetDirectoryName(file));
      var utf8=new UTF8Encoding(false);
      File.WriteAllText(file,html,utf8);
      File.WriteAllText(new LocalWebFile(home,"").FileName,"<html>other</html>",utf8);
      var local=library.Load().Single(e=>e.Name!="");
      Assert(local.Stitched&&local.Url==""&&local.Name==Path.GetFileName(file)&&
        local.Sources.Select(s=>s.Url).SequenceEqual(new[]{a.Url,b.Url})&&other.Verify(local).Hash==local.Hash,
        "Websites: import only recognized documents with stable source order and file identity");
      other.Track(file);
      library.Rename(local,"合成页");
      library.Favorite(local,true);
      var renamed=other.Load().First();
      Assert(renamed.Id==local.Id&&renamed.Favorite&&renamed.Title=="合成页"&&
        Rejected(()=>library.Track(Path.Combine(home,local.Name))),"Websites: track only the expected WebPages file");
      File.WriteAllText(file,StitchDocument.Render(new[]{b,a}),utf8);
      Assert(Rejected(()=>library.Verify(local))&&Rejected(()=>other.Track(file))&&
        other.Load().Single(e=>e.Id==local.Id).Hash==local.Hash,
        "Websites: a different valid document cannot replace the pinned file hash");
      File.WriteAllText(file,html,utf8);
      library.Shared(local);
      other.Shared(second);
      other.Shared(local);
      var history=library.Shares();
      Assert(history.Select(s=>s.Entry.Id).SequenceEqual(new[]{local.Id,second.Id,local.Id})&&
        history[0].WhenUtc>=history[2].WhenUtc&&history[0].Entry.Title=="合成页",
        "Websites: record repeated shares with the latest transfer first");
      other.Forget(local);
      library.Track(file);
      Assert(File.Exists(file)&&library.Load().All(e=>e.Id!=local.Id&&e.Name=="")&&
        library.Shares().Single().Entry.Id==second.Id&&Rejected(()=>library.Verify(local)),
        "Websites: removing a record preserves its HTML, suppresses re-import and removes only its transfers");
      var generated=new LocalWebFile(home,html);
      File.WriteAllText(generated.FileName,html,utf8);
      library.Track(generated.FileName);
      File.Delete(generated.FileName);
      var missing=other.Load().First();
      Assert(missing.Name==Path.GetFileName(generated.FileName)&&Rejected(()=>other.Verify(missing)),
        "Websites: track a new page before the first scan and keep a removable record if it disappears");
      other.Forget(missing);
      library.ClearShares();
      Assert(!other.Shares().Any()&&other.Load().Length==3,"Websites: clearing transfers keeps site records");
      Parallel.For(0,4,i=>new WebsiteLibrary(home).Add("https://example.org/item"+i,""));
      Assert(library.Load().Length==7&&!new WebsiteLibrary(Path.Combine(home,"isolated")).Load().Any(),
        "Websites: independent writers merge without leaking records across stores");
      var path=Path.Combine(home,"websites-v1.dat");
      using(var reader=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
        var rename=Task.Run(()=>other.Rename(second,"修改后的指南"));
        var started=System.Threading.SpinWait.SpinUntil(()=>Directory.EnumerateFiles(home,"*.tmp").Any()||rename.IsCompleted,2000);
        reader.Close();
        rename.GetAwaiter().GetResult();
        Assert(started&&library.Load().Single(x=>x.Id==second.Id).Title=="修改后的指南",
          "Websites: retry an atomic update when a short-lived reader releases the file");
      }
      var bytes=File.ReadAllBytes(path);
      Assert(!Encoding.UTF8.GetString(bytes).Contains("example.org"),"Websites: no cleartext URLs in the index");
      bytes[bytes.Length/2]^=1;
      File.WriteAllBytes(path,bytes);
      Assert(Rejected(()=>library.Load())&&Rejected(()=>other.Add("https://example.net/",""))&&
        File.ReadAllBytes(path).SequenceEqual(bytes),"Websites: preserve unreadable encrypted records on disk");
    }
  }
}
#endif
