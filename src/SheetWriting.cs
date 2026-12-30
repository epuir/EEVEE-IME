using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace EeveeIme {
  internal partial class PanelApp {
#if CHECK
    internal Func<bool,SheetSession.Selection> TestSheetSelection;
    internal Action<SheetGrid> TestSheetResult;
    internal Action<Window> TestSheetPreview;
    internal bool TestShareSheet;
#endif
    async Task<bool> ShareCells(SheetSession.Selection area,ModelProfile writer,CancellationToken token){
      return await Window.Dispatcher.InvokeAsync(()=>{
        token.ThrowIfCancellationRequested();
        if(closing||profile!=writer||!writer.ContextEnabled)return false;
#if CHECK
        if(TestSheetSelection!=null)return TestShareSheet;
#endif
        string range=SheetCommand.Column(area.Column)+area.Row+":"+
          SheetCommand.Column(area.Column+area.Columns-1)+(area.Row+area.Rows-1);
        return MessageBox.Show("将「"+area.Name+"」的 "+range+"（"+area.Rows*area.Columns+
          " 个单元格）的内容和公式发给 "+writer.Name()+"，用于修改选区？\n\n本次不附整窗截图。请先确认选区没有私人或保密数据。生成后还需预览确认才会写入。",
          "伊布 · 确认选区",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
      },System.Windows.Threading.DispatcherPriority.Normal,token);
    }
    static async Task<T> SheetWork<T>(Task<T> work,CancellationToken token){
      if(await Task.WhenAny(work,Task.Delay(7000,token)).ConfigureAwait(false)!=work){
        _=work.ContinueWith(t=>{_ = t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
        token.ThrowIfCancellationRequested();
        throw new InvalidOperationException("表格软件响应超时，请退出单元格编辑状态再试");
      }
      token.ThrowIfCancellationRequested();
      return await work.ConfigureAwait(false);
    }
    // A preview may outlive its first COM binding. Keep only the verified
    // origin and the original typed cells for subsequent local relocations.
    sealed class SheetPlacement:IDisposable {
      readonly WindowShot origin;
      SheetSession session;
      SheetSession.Selection area;
      SheetVariants choices;
      int index,sourceRow,sourceColumn;
      bool fill,moved;
      internal SheetPlacement(WindowShot origin){this.origin=origin;}
      public void Dispose(){session?.Dispose();session=null;area=null;}
      internal void SetChoices(SheetVariants variants,int row,int column,bool replicate){
        choices=variants;sourceRow=row;sourceColumn=column;fill=replicate;
      }
      internal async Task<SheetSession.Selection> Select(bool edit,bool reselect,CancellationToken ct){
        Dispose();
        if(!origin.OriginAlive())throw new InvalidOperationException("原表格窗口已关闭，请复制表格");
        session=new SheetSession();
        try{
          area=await SheetWork(origin.SheetSelection(session,edit,reselect),ct).ConfigureAwait(false);
          if(area==null)Dispose();
          return area;
        }catch{Dispose();throw;}
      }
      internal async Task<SheetPreview.Destination> Bind(SheetGrid grid,SheetSession.Selection selection,CancellationToken ct){
        var bound=session;
        int occupied=await SheetWork(bound.Prepare(grid),ct).ConfigureAwait(false);
        Task Write(bool square){
          if(session!=bound||!origin.OriginAlive())throw new InvalidOperationException("原写入位置已失效，请重新选择");
          return bound.Apply(grid,square);
        }
        var destination=new SheetPreview.Destination{Grid=grid,Sheet=selection.Name,Row=selection.Row,
          Column=selection.Column,Occupied=occupied,Apply=()=>Write(false)};
        if(grid.IsArt)destination.ApplyArt=Write;
        return destination;
      }
      internal async Task<SheetPreview.Destination> Pick(){
        // A fresh read-only lookup, never a second model request.
        if(await Select(false,true,CancellationToken.None).ConfigureAwait(false)==null)
          throw new InvalidOperationException("未找到可用选区，请先结束单元格编辑。");
        moved=true;
        return await Switch(index).ConfigureAwait(false);
      }
      internal async Task<SheetPreview.Destination> Switch(int option){
        var source=choices.Grids[option];
        string reason=null;
        if(area!=null){
          try{
            // Rebase each alternative from its own original cells, never
            // from the previously displayed or already translated formula.
            var grid=moved?source.Relocate(sourceRow==0?area.Row:sourceRow,sourceColumn==0?area.Column:sourceColumn,
              area.Row,area.Column,area.Rows,area.Columns,fill):source;
            var next=await Bind(grid,area,CancellationToken.None).ConfigureAwait(false);
            index=option;
            return next;
          }catch(InvalidOperationException ex){Dispose();reason=ex.Message;}
        }
        index=option;
        return new SheetPreview.Destination{Grid=source,Row=sourceRow,Column=sourceColumn,Occupied=-1,Reason=reason};
      }
    }
    async Task<string> WriteSheet(SheetCommand request,WindowShot origin,bool attach,AttachedPicture[] pictures,
      string prompt,ModelProfile writer,int level,CancellationToken ct,Thinking? thinking=null){
      var direct=pictures?.Length>0?null:request.Literal(prompt);
      bool capture=attach&&!request.Edit&&direct==null;
      if(!writer.ContextEnabled)return "!\t处理表格需先允许当前模型使用应用上下文";
      byte[] jpeg=null;
      bool Valid()=>!closing&&profile==writer&&writer.ContextEnabled&&(jpeg==null||ShotEnabled(writer))&&origin.OriginAlive();
      bool Current()=>Valid()&&origin.Current();
      if(!Current())return "!\t原表格已切换，未发送";
      var placement=new SheetPlacement(origin);
      bool handedOff=false;
      try{
        SheetSession.Selection selected=null;
        string reason=null;
        try{
#if CHECK
          if(TestSheetSelection!=null)selected=TestSheetSelection(request.Edit);
          else
#endif
          selected=await placement.Select(request.Edit,false,ct).ConfigureAwait(false);
        }catch(InvalidOperationException ex)when(!request.Edit){reason=ex.Message;}
        if(!Current())return "!\t原表格已切换，未发送";
        if(selected==null&&request.Edit)
          return "!\t修改已有内容需要明确选区，请先结束编辑、选择区域后再试";
        int row=selected?.Row??1,column=selected?.Column??1,rows=selected?.Rows??1,columns=selected?.Columns??1;
        string input=request.Content(prompt,row,column,rows,columns,selected?.Cells);
        if(request.Edit&&!await ShareCells(selected,writer,ct).ConfigureAwait(false))
          return "!\t已取消，未发送选区";
        if(capture){
          if(ShotEnabled(writer))jpeg=await origin.Capture(ct).ConfigureAwait(false);
          if(!ShotEnabled(writer))jpeg=null;
          if(!Current())return "!\t表格窗口已变化，未发送";
          if(jpeg==null){
            input="未获取到整窗截图。仅使用本轮文字和用户主动添加的材料。"+
              (request.SampleOnly(prompt)&&!(pictures?.Length>0)?"仅生成示例内容。":"不要编造原表数据，缺少依据的单元格留空。")+"\n"+input;
          }
        }
        if(!Valid())return "!\t表格或模型已切换，未发送";
        // No task history, project tools, automatic searches or text-field
        // replacement. Only the explicit request and its permitted evidence.
        string rules=request.Art?SheetCommand.Boundaries+SheetArt.Rules:SheetCommand.Rules;
        var answer=direct??await service.Chat(writer,rules,input,8192,ct,jpeg,canSend:Valid,
          longCommand:true,effort:thinking,reasoningLevel:level,pictures:pictures,
          automaticScreenshot:jpeg!=null,visionPrompt:prompt).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(!Valid())return "!\t原表格或设置已变化，未写入";
        int wanted=direct==null?request.Count(prompt):1;
        var variants=await Task.Run(()=>SheetVariants.Parse(request,answer,wanted,
          row,column,rows,columns),ct).ConfigureAwait(false);
        var grid=variants.Grids[0];
#if CHECK
        if(TestSheetResult!=null){TestSheetResult(grid);return SheetCommand.Previewed;}
#endif
        SheetPreview.Destination destination=null;
        if(selected!=null){
          try{
            destination=await placement.Bind(grid,selected,ct).ConfigureAwait(false);
          }catch(InvalidOperationException ex){
            // The selection no longer fits, moved, or became unavailable.
            // Keep the validated result. A stale binding must never write.
            placement.Dispose();
            reason=ex.Message;
          }
        }
        bool literalWithoutAnchor=selected==null&&direct!=null;
        placement.SetChoices(variants,literalWithoutAnchor?0:row,literalWithoutAnchor?0:column,request.Fill);
        Func<Task<SheetPreview.Destination>> picker=null;
        if(!request.Edit)picker=placement.Pick;
        if(capture&&jpeg==null)reason="本次未附窗口截图，请在写入前核对预览。";
        if(reason==null&&variants.Grids.Count<wanted)reason="本次有 "+variants.Grids.Count+" 个通过校验的不同方案。";
        return await Window.Dispatcher.InvokeAsync(()=>{
          ct.ThrowIfCancellationRequested();
          if(!Valid())return "!\t表格已关闭或设置已改变，未写入";
          var preview=SheetPreview.Create(grid,destination?.Sheet??"",row,column,
            destination?.Occupied??-1,destination?.Apply,placement.Dispose,picker,reason,
            labels:variants.Labels.ToArray(),select:placement.Switch,applyArt:destination?.ApplyArt);
          learning?.HintPreview(preview,"office","核对表名和选区，点击单元格查看公式。确认写入后请保存工作簿。");
#if CHECK
          if(TestSheetPreview!=null)TestSheetPreview(preview);
          else
#endif
          LongResultWindow.Show(preview);
          handedOff=true;
          return SheetCommand.Previewed;
        },System.Windows.Threading.DispatcherPriority.Normal,ct);
      }finally{if(!handedOff)placement.Dispose();}
    }
  }
}
