using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  internal sealed partial class ProjectContext {
    // Cache allowlisted IDs and animation names per binding and file version.
    // The raw JSON, skeleton and atlas never leave the local reader.
    sealed class ArtMeta {
      readonly long length;
      readonly DateTime updated;
      internal volatile string[] Ids;
      internal bool Spine;
      internal ArtMeta(FileInfo info){length=info.Length;updated=info.LastWriteTimeUtc;}
      internal bool Unchanged(FileInfo info)=>updated==info.LastWriteTimeUtc&&length==info.Length;
    }
    sealed class MotionNames {
      internal DateTime Updated;
      internal long Length;
      internal string[] Names;
    }
    readonly Dictionary<string,MotionNames> motions=new Dictionary<string,MotionNames>(StringComparer.OrdinalIgnoreCase);

    internal sealed partial class Agent {
      sealed partial class ProjectState {
        internal Dictionary<string,ArtMeta> Metadata;
        internal readonly Dictionary<string,Item> Artwork=new Dictionary<string,Item>();
        internal readonly Dictionary<Item,string> ArtIds=new Dictionary<Item,string>();
        internal readonly Dictionary<ProjectLink,Dictionary<string,Item>> AssetPaths=new Dictionary<ProjectLink,Dictionary<string,Item>>();
      }
      string ArtId(Item item){
        if(!item.NameOnly)return Id(item);
        if(!scope.ArtIds.TryGetValue(item,out string id)){
          id=Handle("a",scope.Artwork.Count+1);scope.Artwork[id]=item;scope.ArtIds[item]=id;
        }
        return id;
      }
      static string Ext(Item item)=>Path.GetExtension(item.Path).ToLowerInvariant();
      static bool Scene(Item item){
        string ext=Ext(item);
        return ext==".prefab"||ext==".scene"||ext==".fire";
      }
      static bool ArtFailure(Exception e)=>Expected(e)||e is InvalidOperationException||e is FormatException||e is OverflowException;
      static bool Clean(string value,int limit=120)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=limit&&
        !value.Any(char.IsControl)&&!ProjectDocuments.Sensitive(value)&&!DialogueBook.IsSensitive(value);
      static string Value(Map obj,string key)=>obj!=null&&obj.TryGetValue(key,out var raw)?raw as string:null;
      static object Field(Map obj,string key)=>obj!=null&&obj.TryGetValue(key,out var raw)?raw:null;

      // No tool argument, atlas entry or property is ever used as a local path.
      // Each open is on a catalogued file (or its catalogued sidecar).
      static byte[] ReadArt(string path,int limit,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        if(!ProjectDocuments.LocalEntry(path,false))throw new InvalidDataException();
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
          if(file.Length<1||file.Length>limit)throw new InvalidDataException();
          var data=new byte[(int)file.Length];
          for(int i=0;i<data.Length;){
            ct.ThrowIfCancellationRequested();
            int n=file.Read(data,i,Math.Min(data.Length-i,65536));
            if(n==0)throw new EndOfStreamException();
            i+=n;
          }
          return data;
        }
      }
      static string Decode(byte[] data)=>new UTF8Encoding(false,true).GetString(data).TrimStart('\uFEFF');
      static object ParseArt(byte[] data)=>new JavaScriptSerializer{RecursionLimit=80,MaxJsonLength=data.Length}.DeserializeObject(Decode(data));

      // Cocos can serialize a full GUID, 22/23-character compact UUID, or
      // a UUID with a sprite frame/texture suffix. Match sub-assets exactly.
      static string Uuid(string raw){
        if(string.IsNullOrWhiteSpace(raw)||raw.Length>80)return null;
        int at=raw.IndexOf('@');
        string id=at<0?raw:raw.Substring(0,at),suffix=at<0?"":raw.Substring(at);
        if(at>=0&&!Regex.IsMatch(suffix,@"\A@[A-Za-z0-9_-]{1,36}\z"))return null;
        if(id.Length==22||id.Length==23){
          const string alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
          int start=id.Length==22?2:5;
          var hex=new StringBuilder(id.Substring(0,start));
          for(int i=start;i<id.Length;i+=2){
            int a=alphabet.IndexOf(id[i]),b=alphabet.IndexOf(id[i+1]);
            if(a<0||b<0)return null;
            hex.Append(((a<<6)|b).ToString("x3"));
          }
          id=hex.ToString();
        }
        return Guid.TryParseExact(id,id.Length==32?"N":"D",out Guid guid)?guid.ToString("D")+suffix:null;
      }
      static string[] ReadMeta(Item item,ArtMeta stamp,CancellationToken ct,bool verify=false){
        if(!verify&&stamp.Ids!=null)return stamp.Ids;
        var meta=ParseArt(ReadArt(item.Path+".meta",512*1024,ct)) as Map;
        string id=Uuid(Value(meta,"uuid"));
        var valid=new HashSet<string>(StringComparer.Ordinal);
        if(id!=null){
          valid.Add(id);
          if(Field(meta,"subMetas") is Map sub){
            foreach(var entry in sub.Values){
              string key=Uuid(Value(entry as Map,"uuid"));
              if(key!=null)valid.Add(key);
            }
          }
        }
        stamp.Spine=Value(meta,"importer")=="spine-data";
        return stamp.Ids=valid.ToArray();
      }
      Dictionary<string,Item> Paths(ProjectLink root,CancellationToken ct){
        if(scope.AssetPaths.TryGetValue(root,out var paths))return paths;
        paths=new Dictionary<string,Item>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in Catalog(ct).Concat(scope.Assets))
          if(item.Root==root&&item.Root.Folder)paths[item.Path]=item;
        return scope.AssetPaths[root]=paths;
      }
      // Read the narrow family first. Unresolved IDs remain explicitly
      // unresolved instead of falling back to a similarly named resource.
      Dictionary<string,List<Item>> Lookup(ProjectLink root,IEnumerable<string> wanted,string kind,CancellationToken ct,out int unread){
        int failed=0;
        var result=wanted.Distinct().ToDictionary(id=>id,id=>new List<Item>());
        if(root.Folder&&result.Count>0){
          var options=new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=4};
          Parallel.ForEach(Paths(root,ct).Values,options,item=>{
            if(!scope.Metadata.TryGetValue(item.Path,out var meta))return;
            string ext=Ext(item);
            if(kind=="spine"&&ext!=".skel"&&ext!=".json"||kind=="image"&&!ImageFile(ext)&&ext!=".plist"&&ext!=".pac"&&ext!=".spriteatlas"||kind=="prefab"&&ext!=".prefab")return;
            try{
              var ids=ReadMeta(item,meta,ct);
              if(!ids.Any(result.ContainsKey)||RelativeName(item)==null)return;
              if(!ProjectDocuments.LocalEntry(item.Path,false))throw new InvalidDataException();
              foreach(string id in ReadMeta(item,meta,ct,true))if(result.TryGetValue(id,out var hits))
                lock(hits)hits.Add(item);
            }catch(Exception e)when(ArtFailure(e)){Interlocked.Increment(ref failed);}
          });
        }
        unread=failed;return result;
      }
      static bool ImageFile(string ext)=>ext==".png"||ext==".webp"||ext==".jpg"||ext==".jpeg"||ext==".bmp"||ext==".tga"||ext==".psd";
      string[] Animations(Item item,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        if(!ProjectDocuments.LocalEntry(item.Path,false))throw new InvalidDataException();
        var file=new FileInfo(item.Path);
        long length=file.Length;var updated=file.LastWriteTimeUtc;
        lock(project.motions){
          if(project.motions.TryGetValue(item.Path,out var known)&&known.Length==length&&known.Updated==updated)return known.Names;
        }
        var data=ReadArt(item.Path,12*1024*1024,ct);
        string[] names;
        if(Ext(item)==".skel")names=new SpineNames(data,ct).Read();
        else{
          var doc=ParseArt(data) as Map;
          if(!(Field(doc,"skeleton") is Map)||!(Field(doc,"animations") is Map clips))throw new InvalidDataException();
          names=clips.Where(kv=>kv.Value is Map).Select(kv=>kv.Key).ToArray();
        }
        names=names.Where(n=>Clean(n,80)).Distinct().ToArray();
        lock(project.motions){
          if(project.motions.Count>=12000)project.motions.Clear();
          project.motions[item.Path]=new MotionNames{Length=length,Updated=updated,Names=names};
        }
        return names;
      }
      object Location(Item item){
        toolHit=true;
        return new{source=Source(item.Root),label=item.Source,relative=RelativeName(item),name=Path.GetFileName(item.Path),file=ArtId(item)};
      }
      object Details(Item item,CancellationToken ct){
        if(!ProjectDocuments.LocalEntry(item.Path,false))throw new BadInput("资源状态已变化，请刷新项目。");
        string path=RelativeName(item);
        if(!item.Explicit&&path==null)throw new BadInput("资源路径受限。");
        string display=path??Path.GetFileName(item.Path);
        scope.ChoiceEvidence.Add(display);Note(item.Source,display);
        string ext=Ext(item);
        if(ext!=".skel"&&ext!=".json")return Location(item);
        string[] names=null;
        try{names=Animations(item,ct);}catch(Exception e)when(ArtFailure(e)){}
        string atlas=null;
        var textures=new List<string>();
        if(item.Root.Folder&&Paths(item.Root,ct).TryGetValue(Path.ChangeExtension(item.Path,".atlas"),out var sheet)&&RelativeName(sheet)!=null){
          try{
            string text=Decode(ReadArt(sheet.Path,2*1024*1024,ct));
            atlas=RelativeName(sheet);
            bool page=true;
            foreach(string line in text.Split('\n')){
              string entry=line.Trim();
              if(entry.Length==0){page=true;continue;}
              if(!page)continue;
              page=false;
              if(!Clean(entry)||entry.Contains(":")||entry.Contains("\\")||entry.StartsWith("/")||
                 entry.Split('/').Any(segment=>segment==""||segment==".."||segment=="."))continue;
              string pageKey=Path.GetDirectoryName(sheet.Path)+"\\"+entry.Replace('/','\\');
              if(Paths(item.Root,ct).TryGetValue(pageKey,out var image)&&ImageFile(Ext(image))&&RelativeName(image)!=null&&ProjectDocuments.LocalEntry(image.Path,false))
                textures.Add(RelativeName(image));
              if(textures.Count>=6)break;
            }
          }catch(Exception e)when(ArtFailure(e)){}
        }
        return new{asset=Location(item),animations=names?.Take(24),animationCount=names?.Length,
          status=names==null?"未解析动画表，不能据此断言没有动画":"从骨骼文件读取，名称区分大小写",sameNameAtlas=atlas,atlasPages=textures};
      }

      sealed class Binding {
        internal string Node,Component,Property,Uuid,Expected,Default;
        internal string Family=>Expected=="sp.SkeletonData"||Component=="sp.Skeleton"&&Property.EndsWith("skeletonData",StringComparison.OrdinalIgnoreCase)?"spine":
          Expected=="cc.Prefab"?"prefab":Expected=="cc.SpriteFrame"||Expected=="cc.Texture2D"?"image":"all";
      }
      static IEnumerable<KeyValuePair<string,Map>> Refs(object value,string prefix,int depth){
        if(depth>12)yield break;
        if(value is Map obj){
          if(obj.ContainsKey("__uuid__")){
            yield return new KeyValuePair<string,Map>(prefix,obj);yield break;
          }
          foreach(var field in obj){
            if(field.Key.StartsWith("__")||!Clean(field.Key,70))continue;
            foreach(var hit in Refs(field.Value,prefix==""?field.Key:prefix+"."+field.Key,depth+1))yield return hit;
          }
        }else if(value is object[] array){
          for(int i=0;i<array.Length;i++)
            foreach(var hit in Refs(array[i],prefix+"["+i+"]",depth+1))yield return hit;
        }
      }
      static List<Binding> Dependencies(Item item,string node,string component,CancellationToken ct){
        if(!(ParseArt(ReadArt(item.Path,12*1024*1024,ct)) is object[] rows))
          throw new BadInput("不是可解析的 Cocos 序列化节点数组。");
        Map Ref(object pointer){
          if(Field(pointer as Map,"__id__") is int n&&n>=0&&n<rows.Length)return rows[n] as Map;
          return null;
        }
        var result=new List<Binding>();
        foreach(var obj in rows.OfType<Map>()){
          ct.ThrowIfCancellationRequested();
          string kind=Value(obj,"__type__");
          if(!Clean(kind,80)||kind=="cc.Prefab")continue;
          var target=kind=="cc.Node"?obj:Ref(Field(obj,"node"))??Ref(Field(obj,"_node"))??Ref(Field(obj,"root"));
          var parts=new List<string>();
          var seen=new HashSet<Map>();
          while(target!=null&&seen.Add(target)&&parts.Count<40){
            string name=Value(target,"_name");
            if(!Clean(name,100))break;
            parts.Add(name);target=Ref(Field(target,"_parent"));
          }
          parts.Reverse();
          string path=string.Join("/",parts);
          if(!Has(node.Contains("/")?path:(parts.LastOrDefault()??""),node))continue;
          if(path.Length>220)path="…/"+path.Substring(path.Length-215);
          if(DialogueBook.IsSensitive(path))continue;
          foreach(var hit in Refs(obj,"",0)){
            if(!Clean(hit.Key,100)||!(Has(kind,component)||Has(hit.Key,component)))continue;
            string id=Uuid(Value(hit.Value,"__uuid__"));
            if(id==null)continue;
            string expected=Value(hit.Value,"__expectedType__");
            string anim=Value(obj,"defaultAnimation")??Value(obj,"_defaultAnimation");
            result.Add(new Binding{Node=path,Component=kind,Property=hit.Key,Uuid=id,Expected=Clean(expected,60)?expected:null,
              Default=Clean(anim,80)&&anim!="<None>"?anim:null});
          }
        }
        return result.OrderByDescending(b=>node!=""&&b.Node.Split('/').Last().Equals(node,StringComparison.OrdinalIgnoreCase))
          .ThenByDescending(b=>b.Family=="spine").ToList();
      }
      object CocosAssets(Args a,CancellationToken ct){
        string file=a.Get("file"),name=a.Get("name"),uuid=a.Get("uuid"),node=a.Get("node"),component=a.Get("component");
        if(new[]{file,name,uuid}.Count(s=>s!="")!=1)throw new BadInput("请只传 file、name 或 uuid 中的一项。");
        var root=Source(a);int offset=a.Number("offset");
        var catalogued=Catalog(ct);
        if(uuid!=""){
          string id=Uuid(uuid);
          if(id==null)throw new BadInput("UUID 格式不正确。");
          int missing=0;
          var found=new List<Item>();
          foreach(var link in project.links.Where(l=>root==null||root==l)){
            var match=Lookup(link,new[]{id},"all",ct,out int skipped);
            missing+=skipped;found.AddRange(match[id]);
          }
          return new{uuid=id,unread=missing,matches=found.OrderBy(x=>x.Name).Skip(offset).Take(3).Select(x=>Location(x)).ToArray(),
            next=offset+3<found.Count?(int?)(offset+3):null,scope="各绑定目录的已收录资源及对应 .meta，多个命中需按来源核对"};
        }
        Item item;
        if(file!=""){
          if((!scope.Files.TryGetValue(file,out item)&&!scope.Artwork.TryGetValue(file,out item))||(root!=null&&item.Root!=root))
            throw new BadInput("请选择本轮所选来源返回的文件编号。");
        }else{
          string leaf=Path.GetFileName(name);
          var matches=catalogued.Concat(scope.Assets).Where(f=>(root==null||root==f.Root)&&Has(f.Name,leaf)&&
            (Scene(f)||Ext(f)==".skel"||Ext(f)==".json")&&
            (Path.GetFileName(f.Path).Equals(name,StringComparison.OrdinalIgnoreCase)||
             Path.GetFileNameWithoutExtension(f.Path).Equals(name,StringComparison.OrdinalIgnoreCase)||
             f.Name.Replace('\\','/').Equals(name.Replace('\\','/'),StringComparison.OrdinalIgnoreCase)))
            .Where(f=>f.Explicit||RelativeName(f)!=null).ToList();
          if(matches.Count==0)throw new BadInput("没有精确文件名，请用 find_files 查片段后传编号。");
          if(matches.Count>1)return new{scope="多个同名资源，请按来源选择 file 后再核对",matches=matches.Skip(offset).Take(8).Select(Location).ToArray(),
            next=offset+8<matches.Count?(int?)(offset+8):null};
          item=matches[0];
        }
        if(!Scene(item)){
          if(!item.NameOnly&&Ext(item)!=".json")throw new BadInput("请提供预制体、场景或美术资源文件。代码可以使用 read_file。");
          return Details(item,ct);
        }
        var refs=Dependencies(item,node,component,ct);
        var page=refs.Skip(offset).Take(4).ToArray();
        string family=page.Select(b=>b.Family).Distinct().Count()==1?page[0].Family:"all";
        var targets=Lookup(item.Root,page.Select(b=>b.Uuid),family,ct,out int unread);
        var rows=new List<object>();int chars=0;
        foreach(var b in page){
          var hits=targets[b.Uuid];
          object resolved=hits.Count==1?Details(hits[0],ct):null;
          var row=new{node=b.Node,component=b.Component,field=b.Property,uuid=b.Uuid,expected=b.Expected,defaultAnimation=b.Default,
            matchCount=hits.Count,resource=resolved};
          int size=json.Serialize(row).Length;
          if(rows.Count>0&&chars+size>7450)break;
          rows.Add(row);chars+=size;
        }
        var doc=Location(item);
        Note(item.Source,Path.GetFileName(item.Path)+" 静态引用");
        return new{document=doc,dependencies=rows,total=refs.Count,unread,next=offset+rows.Count<refs.Count?(int?)(offset+rows.Count):null,
          scope="当前文件的静态引用，仅在同一绑定目录内核实 UUID。未唯一命中请用 uuid 另查。动态替换需另查代码。同名图集单列，atlasPages 来自图集页。"};
      }

      object SpineAnimations(Args a,CancellationToken ct){
        var root=Source(a);string name=a.Get("name").Replace('\\','/'),clip=a.Get("animation",true);
        int offset=a.Number("offset"),i=offset,skipped=0;
        var items=Catalog(ct).Concat(scope.Assets).Where(x=>(root==null||root==x.Root)&&
          (Ext(x)==".skel"||Ext(x)==".json"&&scope.Metadata.ContainsKey(x.Path))&&Has(x.Name.Replace('\\','/'),name))
          .OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToArray();
        var timer=Stopwatch.StartNew();var matches=new List<object>();
        while(i<items.Length&&i-offset<1500&&matches.Count<8&&timer.ElapsedMilliseconds<4500){
          ct.ThrowIfCancellationRequested();
          var item=items[i++];
          try{
            if(RelativeName(item)==null&&!item.Explicit)continue;
            if(Ext(item)==".json"){
              var stamp=scope.Metadata[item.Path];ReadMeta(item,stamp,ct);if(!stamp.Spine)continue;
            }
            var hits=Animations(item,ct).Where(n=>Has(n,clip)).OrderByDescending(n=>n==clip).ToArray();
            if(hits.Length>0)matches.Add(new{resource=Location(item),animations=hits.Take(5),count=hits.Length});
          }catch(Exception e)when(ArtFailure(e)){skipped++;}
        }
        return new{matches,skipped,scanned=i-offset,next=i<items.Length?(int?)i:null,scope="Spine 3.8 二进制和标为 spine-data 的 JSON。未完成或无法解析的部分不可推断。"};
      }
    }
  }
}
