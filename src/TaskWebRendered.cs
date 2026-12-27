using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace EeveeIme {
  internal static partial class TaskWebImages {
    // Only use the bound browser surface. Never sample the desktop, use a
    // download URL or expose captured pixels to scripts on the page.
    internal static async Task<BitmapSource> Viewport(CoreWebView2 core,Func<bool> current){
      if(!current())return null;
      using(var stream=new MemoryStream()){
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        if(!current()||stream.Length==0||stream.Length>64*1024*1024)return null;
        stream.Position=0;
        var image=new BitmapImage();
        image.BeginInit();
        image.StreamSource=stream;
        image.CacheOption=BitmapCacheOption.OnLoad;
        image.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
        image.EndInit();
        if((long)image.PixelWidth*image.PixelHeight>32000000)return null;
        image.Freeze();
        return image;
      }
    }

    // Restrict automatic screen-space fallbacks to unobstructed image
    // surfaces in this viewport. Recheck layout after capture: never reuse
    // coordinates from a prior navigation, zoom level or scroll position.
    static async Task AddRendered(CoreWebView2 core,string url,Func<bool> current,List<AttachedPicture> result){
      try{
        var json=new JavaScriptSerializer{MaxJsonLength=8192,RecursionLimit=6};
        var inspect=Regions+"("+json.Serialize(url)+","+PreviewLimit+")";
        var before=await core.ExecuteScriptAsync(inspect);
        if(!current()||string.IsNullOrEmpty(before)||before.Length>8192)return;
        var rows=json.Deserialize<int[][]>(before);
        if(rows==null||rows.Length==0||rows.Length>PreviewLimit)return;
        var bitmap=await Viewport(core,current);
        if(bitmap==null||!current()||await core.ExecuteScriptAsync(inspect)!=before||!current())return;
        await Task.Run(()=>{
          foreach(var row in rows){
            if(result.Count>=PreviewLimit)break;
            if(row==null||row.Length!=6||row[0]<0||row[1]<0||row[2]>row[4]||row[3]>row[5]||
              row[4]<=0||row[5]<=0||row[2]<=row[0]||row[3]<=row[1])continue;
            double sx=(double)bitmap.PixelWidth/row[4],sy=(double)bitmap.PixelHeight/row[5];
            if(Math.Abs(sx-sy)>.02*Math.Max(sx,sy))continue;
            int x=(int)Math.Ceiling(row[0]*sx),y=(int)Math.Ceiling(row[1]*sy);
            int w=(int)Math.Floor(row[2]*sx)-x,h=(int)Math.Floor(row[3]*sy)-y;
            if(w<32||h<16)continue;
            try{
              var image=AttachedPicture.FromBitmap(new CroppedBitmap(bitmap,new Int32Rect(x,y,w,h)));
              if(!result.Any(p=>p.Jpeg.SequenceEqual(image.Jpeg)))result.Add(image);
            }catch(Exception){} // Keep other valid images.
          }
        });
      }catch(Exception){} // A missing browser surface must not discard the DOM preview.
    }
    const string Regions=@"((expected,limit)=>{"+ImageGuard+@"
      const width=innerWidth,height=innerHeight,rows=[],seen=new Set();
      if(window.visualViewport&&visualViewport.scale!==1)return [];
      const fields=Array.from(document.querySelectorAll('input,select,textarea,iframe,object,embed,[contenteditable]:not([contenteditable=false i]),[role=textbox],[role=searchbox],[role=combobox]'))
        .map(e=>e.getBoundingClientRect()).filter(r=>r.width&&r.height&&r.bottom>0&&r.right>0&&r.top<height&&r.left<width);
      const items=document.querySelectorAll('img,canvas,div,span,a,figure,section,p,li,i');
      for(let i=0;i<Math.min(4000,items.length)&&rows.length<limit;i++){
        const e=items[i];
        if(e.childElementCount||decoration(e))continue;
        const r=e.getBoundingClientRect();
        const left=Math.max(0,Math.ceil(r.left)),top=Math.max(0,Math.ceil(r.top));
        const right=Math.min(width,Math.floor(r.right)),bottom=Math.min(height,Math.floor(r.bottom));
        if(right-left<48||bottom-top<16||(right-left)*(bottom-top)<4096)continue;
        let key;
        if(e.tagName==='IMG'||e.tagName==='CANVAS'){
          if(e.tagName==='IMG'&&(!e.complete||!e.naturalWidth||!e.currentSrc))continue;
          // Readable sources already have a full-resolution candidate.
          const board=document.createElement('canvas');board.width=board.height=1;
          try{
            const g=board.getContext('2d');g.drawImage(e,0,0,1,1);g.getImageData(0,0,1,1);
            continue;
          }catch(err){if(err.name!=='SecurityError')continue;}
          key=e.currentSrc||i;
        }else{
          if(e.textContent.trim())continue;
          key=getComputedStyle(e).backgroundImage;
          if(!key.startsWith('url('))continue;
        }
        if(seen.has(key)||!visible(e))continue;
        if(fields.some(b=>b.left<right&&b.right>left&&b.top<bottom&&b.bottom>top))continue;
        const exposed=[.12,.5,.88].every(x=>[.12,.5,.88].every(y=>
          document.elementFromPoint(left+x*(right-left),top+y*(bottom-top))===e));
        if(!exposed)continue;
        seen.add(key);rows.push([left,top,right,bottom,width,height]);
      }
      return same()?rows:[];
    })";
  }
}
