#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckProjectIndex(){
      var ct=CancellationToken.None;
      string store=Directory.CreateDirectory(Path.Combine(folder,"project-index-test")).FullName;
      string dir=Directory.CreateDirectory(Path.Combine(store,"Configs")).FullName;
      string first=Path.Combine(dir,"First.xlsx"),second=Path.Combine(dir,"Second.xlsx");
      SampleTable(first,"237");SampleTable(second,"453");
      File.WriteAllText(Path.Combine(dir,"Damaged.xlsx"),"invalid");
      ProjectContext.Agent NewAgent()=>new ProjectContext.Agent(new ProjectContext(new[]{new ProjectLink{Path=dir,Folder=true}},store));
      var index=ProjectIndex.Open(store);
      var a=NewAgent();
      var details=a.IndexTables("紫藤徽章",ct);
      Assert(ProjectRequest.TableKeyword("星河寻灯相关的表")=="星河寻灯"&&ProjectRequest.TableKeyword("帮我查一下「紫藤徽章」相关的配置表")=="紫藤徽章"&&
        ProjectRequest.TableKeyword("给新建的表起名")==null&&details.Contains("First.xlsx")&&details.Contains("Second.xlsx")&&
        details.Contains("活动商店!A2")&&!details.Contains("237")&&details.Contains("\"skipped\":1")&&index.Built==2,
        "Local index: literal term, bad archive isolated, send only filenames and coordinates");
      var names=a.VerifiedFiles(new[]{"奖励 | Second.xlsx","Imaginary.xlsx"},"紫藤徽章相关的表",ct);
      Assert(names.Length==2&&names[0].Value=="Second.xlsx"&&names[1].Value=="First.xlsx"&&index.Built==2&&index.Reused>=2,
        "Local index: keep ordering, retain verified files even when model omits a row");
      string cache=Path.Combine(store,"project-index-v1");
      var records=Directory.GetFiles(cache,"*.idx");
      Assert(records.Length==2&&records.All(p=>!p.Contains("First")&&!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(p)).Contains("紫藤徽章")),
        "Local index: opaque names and protected records");
      int reused=index.Reused;
      index.DropMemory();
      Assert(index.Read(first,"紫藤徽章",ct).Contains("237")&&index.Reused==reused+1&&index.Built==2,
        "Local index: encrypted worksheet reused after reopening");
      var previous=File.GetLastWriteTimeUtc(first);
      SampleTable(first,"654");File.SetLastWriteTimeUtc(first,previous);
      for(int tries=0;tries<50&&index.Built==2;tries++)await Task.Delay(100);
      Assert(index.Built==3&&NewAgent().IndexTables("654",ct).Contains("First.xlsx")&&
        !NewAgent().IndexTables("237",ct).Contains("First.xlsx")&&index.Built==3,
        "Local index: changed workbook updated automatically, untouched workbook reused");
      var moved=Path.Combine(dir,"Renamed.xlsx");
      File.Move(first,moved);File.Delete(second);
      var evidence=NewAgent().IndexTables("紫藤徽章",ct);
      Assert(evidence.Contains("Renamed.xlsx")&&!evidence.Contains("First.xlsx")&&!evidence.Contains("Second.xlsx")&&
        !a.VerifiedFiles(new[]{"Second.xlsx"},"紫藤徽章相关的表",ct).Any(),
        "Local index: no stale files after rename or deletion, including in-flight results");
      var big=Path.Combine(folder,"spreadsheet","全表.XLSM");
      var deep=new ProjectContext.Agent(new ProjectContext(new[]{new ProjectLink{Path=big}},store));
      var page=Invoke(deep,"search_text","text","可见尾部");
      Assert(page.Contains("XFD1048576")&&page.Contains("可见尾部")&&Invoke(deep,"read_file","file","f1","text","可见尾部").Contains("可见尾部")&&
        !Invoke(deep,"search_text","text","隐藏列").Contains("全表.XLSM"),
        "Local index: search and read a long cell at Excel's last row and column without hidden values");
      ProjectIndex.Invalidate(store);
      Assert(!Directory.GetFiles(cache,"*.idx").Any()&&index.Read(moved,null,ct)=="",
        "Local index: revocation invalidates running readers and clears records");
    }
  }
}
#endif
