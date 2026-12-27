using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace EeveeIme {
  internal static partial class TaskWebImages {
    // This is the size of the chooser, independent of the per-request attachment limit.
    internal const int PreviewLimit=16;
    const int Edge=1800,MaxEncoded=1300000,MaxPayload=8000000;
    sealed class Reply {public Values result {get;set;}}
    sealed class Values {public string[] value {get;set;}}

    // Called by the explicit Read button only. Use WebView2's promise support so
    // no bridge, global page variable, cookie access or extra HTTP client is needed.
    internal static async Task<AttachedPicture[]> Read(CoreWebView2 core,string url,Func<bool> current){
      var empty=Array.Empty<AttachedPicture>();
      bool SamePage()=>current()&&core.Source==url;
      try{
        if(TaskWebsite.Normalize(url)==null||!SamePage())return empty;
        var json=new JavaScriptSerializer{MaxJsonLength=MaxPayload+4096,RecursionLimit=8};
        var request=json.Serialize(new{
          expression=Script+"("+json.Serialize(url)+","+PreviewLimit+","+Edge+","+MaxEncoded+","+MaxPayload+")",
          awaitPromise=true,returnByValue=true,allowUnsafeEvalBlockedByCSP=false
        });
        var read=core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",request);
        if(await Task.WhenAny(read,Task.Delay(5200))!=read){
          _=read.ContinueWith(t=>t.Exception,TaskContinuationOptions.OnlyOnFaulted);
          return empty;
        }
        string reply=await read;
        if(!SamePage()||reply==null||reply.Length>json.MaxJsonLength)return empty;
        var pictures=await Task.Run(()=>Decode(json.Deserialize<Reply>(reply)?.result?.value));
        if(SamePage()&&pictures.Count<PreviewLimit)await AddRendered(core,url,SamePage,pictures);
        return SamePage()?pictures.ToArray():empty;
      }catch(Exception){return empty;} // Navigation or unavailable images must not discard the text preview.
    }
    static List<AttachedPicture> Decode(string[] encoded){
      var pictures=new List<AttachedPicture>();
      if(encoded==null||encoded.Length>PreviewLimit)return pictures;
      foreach(var data in encoded){
        if(string.IsNullOrEmpty(data)||data.Length>MaxEncoded)continue;
        try{
          using(var stream=new MemoryStream(Convert.FromBase64String(data),false)){
            var image=new JpegBitmapDecoder(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None).Frames[0];
            if(image.PixelWidth>Edge||image.PixelHeight>Edge)continue;
            pictures.Add(AttachedPicture.FromBitmap(image));
          }
        }catch(Exception){} // Skip a damaged image without losing the other choices.
      }
      return pictures;
    }

    // Only image pixels leave the page. No frame traversal, link following,
    // form values, source URLs, original image files or document markup.
    const string ImageGuard=@"
      const login='input[type=password],input[autocomplete~=username],input[autocomplete~=one-time-code],input[autocomplete~=current-password],input[autocomplete~=new-password]';
      let changed=false;
      const same=()=>!changed&&location.href===expected&&document.body&&!document.body.isContentEditable&&
        !Array.from(document.querySelectorAll(login)).some(e=>e.getClientRects().length);
      if(!same())return [];
      const excluded='[hidden],[aria-hidden=true],[contenteditable]:not([contenteditable=false i]),input,button,textarea,select,iframe,svg,template,nav,[role=textbox],[role=combobox],[role=searchbox],[role=navigation]';
      function visible(e){
        if(!e.isConnected||e.isContentEditable||e.closest(excluded))return false;
        const r=e.getBoundingClientRect();
        if(r.width<=0||r.height<=0)return false;
        let scrollableX=false,scrollableY=false;
        for(let a=e;a;a=a.parentElement){
          const c=getComputedStyle(a);
          if(c.visibility!=='visible'||c.opacity==='0'||c.display==='none'||c.contentVisibility==='hidden'||
             c.clip!=='auto'||c.clipPath!=='none')return false;
          if(a===e||a===document.body||a===document.documentElement)continue;
          const b=a.getBoundingClientRect();
          if((!b.width&&c.overflowX!=='visible')||(!b.height&&c.overflowY!=='visible'))return false;
          if(!scrollableX&&(r.left>=b.right||r.right<=b.left)&&c.overflowX!=='visible'){
            if(!/^(auto|scroll)$/.test(c.overflowX)||r.right-b.left+a.scrollLeft<=0||r.left-b.left+a.scrollLeft>=a.scrollWidth)return false;
            scrollableX=true;
          }
          if(!scrollableY&&(r.top>=b.bottom||r.bottom<=b.top)&&c.overflowY!=='visible'){
            if(!/^(auto|scroll)$/.test(c.overflowY)||r.bottom-b.top+a.scrollTop<=0||r.top-b.top+a.scrollTop>=a.scrollHeight)return false;
            scrollableY=true;
          }
        }
        return (scrollableX||r.right+scrollX>0&&r.left+scrollX<document.documentElement.scrollWidth)&&
               (scrollableY||r.bottom+scrollY>0&&r.top+scrollY<document.documentElement.scrollHeight);
      }
      const decoration=e=>/(^|[ _-])(avatar|emoji|badge|icon|logo)([ _-]|$)/i.test(e.className);
    ";
    const string Script=@"(async(expected,limit,edge,perImage,total)=>{"+ImageGuard+@"
      const pictures=[],seen=new Set(),output=new Set(),start=performance.now();
      // The destination canvas is always bounded, including for very wide
      // diagrams already decoded by the browser. Keep downloads bounded.
      const fits=(w,h)=>w>=32&&h>=20&&w*h>=4096;
      function capture(source,w,h){
        if(!fits(w,h)||output.size>=limit)return;
        const board=document.createElement('canvas');
        try{
          for(const size of [edge,1120]){
            const ratio=Math.min(1,size/Math.max(w,h));
            board.width=Math.max(1,Math.round(w*ratio));board.height=Math.max(1,Math.round(h*ratio));
            const g=board.getContext('2d',{alpha:false});
            g.fillStyle='white';g.fillRect(0,0,board.width,board.height);
            g.drawImage(source,0,0,board.width,board.height);
            const jpeg=board.toDataURL('image/jpeg',size===edge?0.91:0.82);
            if(!jpeg.startsWith('data:image/jpeg;base64,'))return;
            const data=jpeg.slice(23);
            if(data.length>perImage||data.length>total)continue;
            if(!output.has(data)){output.add(data);total-=data.length;}
            return;
          }
        }finally{board.width=board.height=0;}
      }
      for(let i=0;i<Math.min(document.images.length,512);i++){
        const img=document.images[i];
        if(!img.complete||!img.currentSrc||!fits(img.naturalWidth,img.naturalHeight)||!visible(img))continue;
        const r=img.getBoundingClientRect();
        if(r.width<32||r.height<16||decoration(img))continue;
        const priority=img.closest('figure,a[download],article,main,[role=main]')?2:img.closest('header,footer,aside')?0:1;
        pictures.push({img,priority});
      }
      for(const {img} of pictures.sort((a,b)=>b.priority-a.priority)){
        if(output.size>=limit||performance.now()-start>3000)break;
        if(seen.has(img.currentSrc))continue;
        seen.add(img.currentSrc);
        try{capture(img,img.naturalWidth,img.naturalHeight);}catch{} // e.g. a tainted canvas. Never refetch it.
      }
      for(const canvas of document.querySelectorAll('canvas')){
        if(output.size>=limit||performance.now()-start>3000)break;
        if(!visible(canvas)||decoration(canvas)||canvas.clientWidth<64||canvas.clientHeight<28)continue;
        try{capture(canvas,canvas.width,canvas.height);}catch{}
      }
      // A download attribute AND an explicit raster filename are required.
      // No ordinary anchors, no synthetic clicks, no redirects or other origins.
      let budget=8*1024*1024,attempts=0;
      for(const link of document.querySelectorAll('a[download][href]')){
        const remaining=3500-(performance.now()-start);
        if(remaining<=0||budget<=0||output.size>=limit||attempts>=limit)break;
        if(!same())return [];
        if(!visible(link)||link.type&&!/^image\/(png|jpeg|gif|webp|bmp)$/i.test(link.type))continue;
        let address;
        try{address=new URL(link.href);}catch{continue;}
        if(address.origin!==location.origin||!/^https?:$/.test(address.protocol)||address.username||address.password||
           !/\.(png|jpe?g|gif|webp|bmp)$/i.test(address.pathname))continue;
        address.hash='';
        if(seen.has(address.href))continue;
        seen.add(address.href);attempts++;
        const abort=new AbortController(),timer=setTimeout(()=>abort.abort(),Math.min(remaining,1600));
        const stop=()=>{changed=true;abort.abort();};
        const events=['pagehide','popstate','hashchange'];
        for(const name of events)addEventListener(name,stop);
        if(window.navigation)window.navigation.addEventListener('navigate',stop);
        let bitmap,reader;
        try{
          const response=await fetch(address.href,{mode:'same-origin',credentials:'same-origin',
            redirect:'error',referrerPolicy:'no-referrer',signal:abort.signal});
          const mime=(response.headers.get('Content-Type')||'').split(';')[0].trim().toLowerCase();
          if(!same()||!response.ok||response.redirected||response.url!==address.href||
             !/^image\/(png|jpeg|gif|webp|bmp)$/.test(mime)||!response.body)continue;
          const pieces=[],cap=Math.min(budget,4*1024*1024);
          if(Number(response.headers.get('Content-Length'))>cap)continue;
          reader=response.body.getReader();
          let length=0;
          while(true){
            const {value,done}=await reader.read();
            if(done)break;
            length+=value.byteLength;budget-=value.byteLength;
            if(length>cap||!same())break;
            pieces.push(value);
          }
          if(abort.signal.aborted||length>cap||!length||!same())continue;
          bitmap=await createImageBitmap(new Blob(pieces,{type:mime}));
          if(!abort.signal.aborted&&same()&&visible(link)&&bitmap.width<=16384&&bitmap.height<=16384&&
             bitmap.width*bitmap.height<=32000000)capture(bitmap,bitmap.width,bitmap.height);
        }catch{}finally{
          for(const name of events)removeEventListener(name,stop);
          if(window.navigation)window.navigation.removeEventListener('navigate',stop);
          clearTimeout(timer);abort.abort();
          if(reader)reader.releaseLock();
          if(bitmap)bitmap.close();
        }
      }
      return same()?Array.from(output):[];
    })";
  }
}
