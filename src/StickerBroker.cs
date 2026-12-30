using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  // Only fixed-size pixels cross the pipe into the application using TSF.
  // URLs, compressed images, local paths and clipboard work stay in the broker.
  internal static class StickerWire {
    const int Side=96,Stride=Side*4,Size=Side*Stride;
    static void Paint(BitmapSource preview,byte[] packet,int start){
      var ratio=Side/(double)Math.Max(preview.PixelWidth,preview.PixelHeight);
      var source=new TransformedBitmap(preview,new ScaleTransform(
        Math.Max(1,Math.Round(preview.PixelWidth*ratio))/preview.PixelWidth,
        Math.Max(1,Math.Round(preview.PixelHeight*ratio))/preview.PixelHeight));
      int width=source.PixelWidth,height=source.PixelHeight;
      int offset=start+(Side-height)/2*Stride+(Side-width)/2*4;
      source.CopyPixels(System.Windows.Int32Rect.Empty,packet,Stride,offset);
      // Pbgra32 has premultiplied colour. Flatten transparency on white for GDI.
      for(int i=start;i<start+Size;i+=4){
        int white=255-packet[i+3];
        packet[i]+=(byte)white;packet[i+1]+=(byte)white;packet[i+2]+=(byte)white;packet[i+3]=255;
      }
    }
    internal static byte[] Frame(StickerBrowser view,string ticket){
      var items=view.Items;
      var flags=new string(items.Select((im,i)=>(char)('0'+(im.Animated?2:0)+(view.Starred(i)?1:0))).ToArray());
      var header=Encoding.Unicode.GetBytes("~B\t"+ticket+"\t"+(view.Local?"f":"s")+"\t"+
        view.Page.ToString(CultureInfo.InvariantCulture)+"\t"+view.Keyword+"\t"+view.Status+"\t"+flags+"\t");
      var frame=new byte[header.Length+items.Length*Size];
      header.CopyTo(frame,0);
      for(int i=0;i<items.Length;i++)Paint(items[i].Preview,frame,header.Length+i*Size);
      return frame;
    }
    internal static byte[] Error(string message)=>Encoding.Unicode.GetBytes("!\t"+message);
  }

  internal partial class PanelApp {
    sealed class StickerCard {
      internal string Owner;
      internal DateTime Until;
      internal StickerBrowser Browser;
      internal bool Busy;
    }
    readonly Dictionary<string,StickerCard> stickerCards=new Dictionary<string,StickerCard>();
    Timer stickerExpiry;
    void ExpireStickers(object state){
      lock(stickerCards){
        var now=DateTime.UtcNow;
        foreach(var key in stickerCards.Where(p=>!p.Value.Busy&&p.Value.Until<=now).Select(p=>p.Key).ToArray())
          stickerCards.Remove(key);
        if(stickerCards.Count!=0)return;
        stickerExpiry?.Dispose();stickerExpiry=null;
      }
    }
    // A click is valid only for the exact page rendered in the original field.
    // Rotate tickets even after a successful favourite/clipboard action.
    async Task<byte[]> StickerRequest(uint pid,string message,ModelProfile recipient,CancellationToken ct){
      const string invalid="表情候选已失效，请重新搜索";
      if(pid==0||message.Length>180||message.Any(c=>char.IsControl(c)&&c!='\t'))return StickerWire.Error(invalid);
      var parts=message.Split('\t');
      if(parts.Length!=5||parts[0]!="iB")return StickerWire.Error(invalid);
      var action=parts[3];var arg=parts[4];
      bool suggest=action=="suggest",find=action=="find"||suggest;
      if(suggest!=(recipient!=null))return StickerWire.Error(invalid);
      if(!find&&(!StickerBrowser.ValidAction(action)||!Guid.TryParseExact(arg,"N",out _)))return StickerWire.Error(invalid);
      string word=null;
      if(find&&(!StickerCommand.TryParse(arg,out word)||word?.Length>0&&!StickerCommand.Safe(word)))
        return StickerWire.Error(StickerCommand.Hint);
      if(suggest&&word!=null)return StickerWire.Error(invalid);
      WindowShot origin;
      FieldKind field;
#if CHECK
      if(pid==System.Diagnostics.Process.GetCurrentProcess().Id&&TestPipeOrigin!=null){
        origin=TestPipeOrigin;field=FieldKind.Chat;
      }else
#endif
      {
        origin=WindowShot.BindWriting(pid,parts[1],parts[2]);
        field=origin==null?FieldKind.Protected:await origin.Field(FieldKind.Text,ct).ConfigureAwait(false);
      }
      bool Current()=>!closing&&(!suggest||profile==recipient)&&origin.CurrentForWriting();
      if(origin==null||!CommandToolSession.Allowed(origin.EditorTarget.App,field)||!Current())
        return StickerWire.Error("请在普通文字框或聊天框中使用表情");
      var initial=find?OpenStickers(word):null;
      if(suggest)initial.SelectReaction(await ChooseStickerReaction(recipient,origin,Current,ct).ConfigureAwait(false));
      return await StickerAction(pid+"/"+parts[1]+"/"+parts[2],find?"find":action,arg,initial,Current,ct).ConfigureAwait(false);
    }
    async Task<byte[]> StickerAction(string owner,string action,string arg,StickerBrowser initial,Func<bool> current,CancellationToken ct){
      StickerCard card;
      bool find=initial!=null;
      lock(stickerCards){
        if(find)card=new StickerCard{Owner=owner};
        else if(!stickerCards.TryGetValue(arg,out card)||card.Busy||card.Owner!=owner||card.Until<=DateTime.UtcNow)
          return StickerWire.Error("表情候选已过期，请重新搜索");
        card.Busy=true;
      }
      try{
        var view=initial??card.Browser.Snapshot();
        await view.Apply(action,image=>CopySticker(image,current,ct),current,ct).ConfigureAwait(false);
        string ticket=Guid.NewGuid().ToString("N");
        var frame=StickerWire.Frame(view,ticket);
        ct.ThrowIfCancellationRequested();
        if(!current())return StickerWire.Error("原输入框已变化，请重新搜索");
        lock(stickerCards){
          if(!find)stickerCards.Remove(arg);
          else foreach(var key in stickerCards.Where(p=>!p.Value.Busy&&p.Value.Owner==owner).Select(p=>p.Key).ToArray())
            stickerCards.Remove(key);
          while(stickerCards.Count>=4){
            var oldest=stickerCards.Where(p=>!p.Value.Busy).OrderBy(p=>p.Value.Until).FirstOrDefault();
            if(oldest.Key==null)break;
            stickerCards.Remove(oldest.Key);
          }
          card.Browser=view;
          card.Until=DateTime.UtcNow.AddMinutes(5);
          stickerCards[ticket]=card;
          if(stickerExpiry==null)stickerExpiry=new Timer(ExpireStickers,null,60000,60000);
        }
        return frame;
      }catch(OperationCanceledException){throw;}
       catch(Exception error){return StickerWire.Error(StickerError(error,action));}
      finally{lock(stickerCards)card.Busy=false;}
    }
  }
}
