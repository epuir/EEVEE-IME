using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal enum Thinking { Off, Low, High, Max }
  internal enum VisionMode { Cancel, ReaderOnly, Pair, Light, Deep, Selected, Max }

  // A legacy chooser offers a fixed reader and a text-only writer. The
  // actual automatic route must resolve to precisely the advertised pair.
  internal sealed class VisionPair {
    internal readonly ModelProfile Reader,Writer;
    internal readonly string ReaderId,WriterId;
    VisionPair(ModelProfile reader,ModelProfile writer){
      Reader=reader;Writer=writer;
      ReaderId=reader.Adapter.ModelId(reader);WriterId=writer.Adapter.ModelId(writer);
    }
    internal bool Matches(VisionPair other)=>other!=null&&ReaderId==other.ReaderId&&WriterId==other.WriterId&&
      ModelService.SameVisionConnection(Reader,other.Reader)&&ModelService.SameVisionConnection(Writer,other.Writer);
    internal static VisionPair For(ModelProfile model){
      if(model?.Configured!=true||!model.Has(ModelFeatures.VisionPicker)||!string.IsNullOrEmpty(model.VisionRoute))return null;
      try{
        var adapter=model.Adapter;
        var reader=adapter.VisionStage(model,true);
        var writer=adapter.VisionStage(model,false);
        if(!ModelService.SameVisionConnection(model,reader)||!ModelService.SameVisionConnection(model,writer)||
           !string.IsNullOrEmpty(reader.VisionRoute)||!string.IsNullOrEmpty(writer.VisionRoute)||
           !reader.Has(ModelFeatures.DirectPictures)||writer.Has(ModelFeatures.DirectPictures)||
           reader.EffortLevels!=null||writer.EffortLevels!=null||!writer.Has(ModelFeatures.TextThinking))return null;
        var pair=new VisionPair(reader,writer);
        if(!ModelEntry.ValidId(pair.ReaderId)||!ModelEntry.ValidId(pair.WriterId)||pair.ReaderId==pair.WriterId||
           adapter.ModelId(ModelService.PrivateReader(writer))!=pair.ReaderId)return null;
        return pair;
      }catch(Exception e)when(e is ArgumentException||e is InvalidOperationException){return null;}
    }
  }
  internal sealed partial class ModelService {
    // Only an explicit preview choice may override a provider's automatic
    // route. Every route goes through the same image dispatcher as commands.
    internal Task<List<string>> VisionExpand(VisionMode mode,ModelProfile model,byte[] jpeg,string raw,
                      string ctx,bool full,string pins,Func<bool> current,CancellationToken ct,Action<List<string>> first=null,
                      VisionPair shown=null){
      ct.ThrowIfCancellationRequested();
      if(mode==VisionMode.Cancel||!Enum.IsDefined(typeof(VisionMode),mode)||jpeg==null||current==null||!current()||
         !model.SupportsPictureCompletion)throw new InvalidOperationException("未确认发送截图");
      var answer=model;
      var effort=mode==VisionMode.Selected&&model.Has(ModelFeatures.TextThinking)&&!model.SupportsEffortPicker
        ?(Thinking)ReasoningPolicy.DefaultCode(model,true):Thinking.Off;
      if(mode!=VisionMode.Selected){
        var pair=VisionPair.For(model);
        if(pair==null||shown!=null&&!shown.Matches(pair))
          throw new InvalidOperationException("截图接收服务已切换，请重新确认");
        answer=mode==VisionMode.ReaderOnly?pair.Reader:pair.Writer;
        effort=mode==VisionMode.Max?Thinking.Max:mode==VisionMode.Deep?Thinking.High:mode==VisionMode.Light?Thinking.Low:Thinking.Off;
      }
      return Expand(answer,raw,ctx,Array.Empty<string>(),full,ct,inline:true,pins:pins,preview:jpeg,
        first:first,effort:effort,canSend:current);
    }
  }
}
