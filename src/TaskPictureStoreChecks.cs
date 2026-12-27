#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckTaskPictureStore(string dir){
      var file=Path.Combine(dir,TaskBook.FileName);
      string Blob(string id)=>Path.Combine(dir,"task-picture-"+id+".dat");
      string Plain()=>Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser));
      var jpeg=SnapshotTestJpeg(72);
      const string url="https://example.org/design";
      string a,b,task,first,second;
      using(var book=new TaskBook(dir,null)){
        a=book.CreateProject("活动甲");b=book.CreateProject("活动乙");
        book.CreateProjectTask(a,"任务说明");
        task=book.Snapshot().Items.Single().Id;
        book.SetCommandProject(task,b,true);
        book.BindTaskWebsite(a,task,null,url);
        book.BindTaskWebsite(b,task,null,url);
        var list=book.Snapshot().Items.Single().Materials;
        first=list.Single(m=>m.ProjectId==a).Id;
        second=list.Single(m=>m.ProjectId==b).Id;
        Assert(book.SaveTaskSnapshot(a,task,first,"原始正文"),"Page images: create text-only snapshot");
      }
      // Older v2 stores have no Pictures member at all.
      var legacy=Plain().Replace(",\"Pictures\":[]","");
      File.WriteAllBytes(file,ProtectedData.Protect(Encoding.UTF8.GetBytes(legacy),null,DataProtectionScope.CurrentUser));
      string[] ids;
      using(var book=new TaskBook(dir,null)){
        var old=book.Snapshot();
        Assert(old.LibraryVersion==2&&old.Items.Single().Materials.All(m=>m.Pictures.Length==0)&&
          book.SaveTaskSnapshot(a,task,first,"",Enumerable.Repeat(jpeg,TaskMaterial.MaxPictures).ToArray())&&
          book.SaveTaskSnapshot(b,task,second,"乙的正文",new[]{jpeg}),
          "Page images: legacy text-only data supports both image-only and mixed captures");
        var s=book.Snapshot();
        var page=s.Items.Single().Materials.Single(m=>m.Id==first);
        ids=page.Pictures;
        Assert(s.LibraryVersion==3&&page.Captured>0&&page.Snapshot==""&&ids.Distinct().Count()==8&&
          ids.All(id=>Guid.TryParseExact(id,"N",out _)&&File.Exists(Blob(id)))&&
          !File.ReadAllBytes(Blob(ids[0])).SequenceEqual(jpeg)&&!Plain().Contains(Convert.ToBase64String(jpeg)),
          "Page images: protected external blobs and only random picture IDs in task index");
      }
      using(var book=new TaskBook(dir,null)){
        TaskMaterial Page(string id)=>book.Snapshot().Items.Single().Materials.Single(m=>m.Id==id);
        var other=Page(second).Pictures.Single();
        Assert(book.LoadTaskPicture(a,task,first,ids[0]).SequenceEqual(jpeg)&&
          book.LoadTaskPicture(b,task,second,other).SequenceEqual(jpeg)&&
          book.LoadTaskPicture(b,task,first,ids[0])==null&&book.LoadTaskPicture(a,task,second,ids[0])==null&&
          book.LoadTaskPicture(a,task,first,other)==null&&book.LoadTaskPicture(a,a,first,ids[0])==null&&
          book.LoadTaskPicture(a,task,first,"../"+ids[0])==null,
          "Page images: reopen and require matching project, task, source and image");
        File.Copy(Blob(ids[0]),Blob(ids[1]),true);
        File.Copy(Blob(other),Blob(ids[2]),true);
        File.Delete(Blob(ids[3]));
        Assert(book.LoadTaskPicture(a,task,first,ids[1])==null&&book.LoadTaskPicture(a,task,first,ids[2])==null&&
          book.LoadTaskPicture(a,task,first,ids[3])==null&&book.LoadTaskPicture(a,task,first,ids[0]).SequenceEqual(jpeg),
          "Page images: swapped or missing files fail closed independently");
        Assert(!book.SaveTaskSnapshot(a,task,first,"",Enumerable.Repeat(jpeg,9).ToArray())&&
          !book.SaveTaskSnapshot(a,task,first,"",new byte[][]{null})&&
          !book.SaveTaskSnapshot(a,task,first,"",new[]{Array.Empty<byte>()})&&
          !book.SaveTaskSnapshot(a,task,first,"",new[]{new byte[AttachedPicture.MaxBytes+1]})&&
          !book.SaveTaskSnapshot(a,task,first,"",new[]{Encoding.UTF8.GetBytes("not an image")}),
          "Page images: reject excess count and invalid pictures before writing");
        var before=Directory.GetFiles(dir).OrderBy(p=>p).ToArray();
        using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None)){
          Assert(!book.SaveTaskSnapshot(a,task,first,"替换",new[]{jpeg,jpeg}),
            "Page images: locked index prevents replacing an existing snapshot");
          Assert(Page(first).Pictures.SequenceEqual(ids)&&book.LoadTaskPicture(a,task,first,ids[0]).SequenceEqual(jpeg),
            "Page images: failed commit leaves prior image IDs and bytes readable");
          Assert(Directory.GetFiles(dir).OrderBy(p=>p).SequenceEqual(before),
            "Page images: failed index commit rolls back new blobs and preserves previous capture");
        }
        Assert(book.SaveTaskSnapshot(a,task,first,"替换",new[]{jpeg})&&ids.All(id=>!File.Exists(Blob(id)))&&
          book.LoadTaskPicture(a,task,first,ids[0])==null&&File.Exists(Blob(other)),
          "Page images: replacement collects only outdated blobs");
        var id1=Page(first).Pictures.Single();
        using(var locked=new FileStream(Blob(id1),FileMode.Open,FileAccess.Read,FileShare.None)){
          Assert(book.SaveTaskSnapshot(a,task,first,"")&&Page(first).Captured==0&&book.LoadTaskPicture(a,task,first,id1)==null,
            "Page images: clearing revokes access even when a deleted picture is still held open");
        }
        Assert(book.RenameProject(a,"归档活动")&&!File.Exists(Blob(id1))&&
          book.SaveTaskSnapshot(a,task,first,"",new[]{jpeg})&&book.SetCommandProject(task,a,false)&&
          Directory.GetFiles(dir,"task-picture-*.dat").Single()==Blob(other),
          "Page images: clear and unlink leave other projects intact");
        Assert(book.RemoveTaskMaterial(b,task,second)&&!File.Exists(Blob(other))&&
          book.BindTaskWebsite(b,task,null,url)&&book.SaveTaskSnapshot(b,task,book.Snapshot().Items.Single().Materials.Single().Id,"",new[]{jpeg})&&
          book.DeleteProject(b)&&!Directory.GetFiles(dir,"task-picture-*.dat").Any(),
          "Page images: removing source or project collects files");
        Assert(book.SetCommandProject(task,a,true)&&book.BindTaskWebsite(a,task,null,url)&&
          book.SaveTaskSnapshot(a,task,book.Snapshot().Items.Single().Materials.Single().Id,"",new[]{jpeg})&&
          book.Delete(task)&&!Directory.GetFiles(dir,"task-picture-*.dat").Any(),
          "Page images: deleting task also collects its files");
      }
    }
  }
}
#endif
