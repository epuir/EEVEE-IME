#if CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal sealed partial class WindowShot {
    internal static WindowShot TestSheetSource(Native.Target target,Func<bool> valid,bool missing)=>
      new WindowShot(target){testActive=valid,testFrame=()=>missing?null:new byte[]{1,2,3}};
  }
  internal partial class PanelApp {
    internal async Task<string> SheetProbe(string app,string request,bool screenshot=false,bool valid=true,
      FieldKind field=FieldKind.Text,Native.Target live=null,bool missing=false){
      bool saved=writingShot;
      try{
        writingShot=screenshot;
        var source=WindowShot.TestSheetSource(live??new Native.Target{App=app},()=>valid,missing);
        var chat=new Discussion{CanChoose=true,StreamChoices=true};
        string result=await WriteFromPrompt("i\t"+request+"\t\ts",CancellationToken.None,
          screenshot?source:null,appName:app,owner:"sheet-owner",fieldKey:"sheet-field",chat:chat,nativeText:true,
          sheetOrigin:source,field:field);
        return await DeliverChat(chat,result,CancellationToken.None);
      }finally{writingShot=saved;}
    }
  }
  internal static partial class Checks {
    static async Task CheckSheetRouting(ModelService model){
      SheetCommand Command(string prompt,string host="excel.exe",FieldKind field=FieldKind.Text)=>SheetCommand.Intent(host,field,prompt);
      const string request="生成一张财务表随便填数据我测试用";
      Assert(Command(request)!=null&&Command("生成带求和公式的销售表格")?.Fill==false&&
        Command("给我做个收支表","wps.exe")!=null&&Command("填充测试数据","et.exe")!=null,
        "Sheets: financial test data, mixed formulas and WPS");
      Assert(Command("在选区填入公式，每行B列减C列")?.Fill==true&&Command("把选中区域的金额乘以二")?.Edit==true&&
        Command("选区文字全部转大写")?.Edit==true,"Sheets: distinguish formulas and edits");
      Assert(Command("解释这个公式")==null&&Command("总结这个表格")==null&&Command("你好")==null&&
        Command(request,"notepad.exe")==null&&Command("查找数据","excel.exe",FieldKind.Search)==null&&
        Command(request,"excel.exe",FieldKind.Address)==null&&
        Command(request,"wps.exe",FieldKind.Protected)==null,"Sheets: keep discussion, ordinary input, non-sheets and protected fields separate");
      const string exact="给我随便生成一张财务表";
      const string portrait="帮我画一个美少女";
      foreach(var app in new[]{"excel.exe","et.exe","wps.exe"}){
        Assert(Command(portrait,app)?.Art==true&&Command("在单元格里画一个头像",app,FieldKind.Search)?.Art==true&&
          Command("画一幅像素画",app)?.Art==true&&Command("帮我画个爱心",app)?.Art==true,
          "Sheets: direct drawing requests enter pixel preview in "+app);
        Assert(Command("帮我画一个柱状图",app)?.Art!=true&&Command("解释这幅像素画",app)==null&&
          Command("给我写一段绘画提示词",app)?.Art!=true&&Command("帮我画一个财务表",app)?.Art!=true&&
          Command(portrait,app,FieldKind.Protected)==null&&Command(portrait,app,FieldKind.Address)==null,
          "Sheets: ordinary charts, explanations and protected input stay out of artwork "+app);
      }
      Assert(Command(portrait,"notepad.exe")==null&&Command("帮我写一个函数计算平均值")?.Fill==true&&
        Command(portrait).Count(portrait)==3&&Command(exact).Count(exact)==2&&
        Command(exact).Count("给我五套候选财务表")==5&&Command(exact).Count("只生成一张表格")==1&&
        Command(exact).Count("生成200行测试数据")==1,"Sheets: context and requested variant counts are respected");
      var samples=SheetVariants.Parse(Command(exact),"[[EEVEE_SHEET:简表]]\n项目\t数值\n甲\t1\n"+
        "[[EEVEE_SHEET:重复]]\n项目\t数值\n甲\t1\n[[EEVEE_SHEET:非法]]\n坏\t=WEBSERVICE(\"bad\")\n"+
        "[[EEVEE_SHEET:进阶]]\n项目\t数值\n乙\t2",3,1,1,1,1);
      Assert(samples.Grids.Count==2&&samples.Labels[1]=="进阶"&&(double)samples.Grids[1].Data[1,1]==2,
        "Sheets: separate valid grids survive duplicate or unsafe alternatives");
      var replies=SheetVariants.Parse(Command("给我三种公式"),CommandChoice.Tag+"\n=1+2\n=SUM(1,2)"+CommandChoice.InfoTag+"加总",
        3,1,1,1,1);
      Assert(replies.Grids.Count==2&&replies.Grids[1].Tsv=="=SUM(1,2)","Sheets: legacy formula alternatives bypass short reply filtering");
      Assert(Command(exact,"excel.exe",FieldKind.Search)!=null&&Command(exact,"et.exe",FieldKind.Chat)!=null&&
        Command(exact,"wps.exe",FieldKind.Subject)!=null&&Command("帮我查找收支表","excel.exe",FieldKind.Search)==null,
        "Sheets: explicit generation overrides toolbar field hints without changing normal search");
      var previous=model.TestCodex;
      string result="",role="",input="";
      byte[] image=null;
      SheetGrid preview=null;
      int calls=0;
      var selected=new SheetSession.Selection{Row=1,Column=1,Rows=1,Columns=1,Name="private sheet name"};
      try{
        panel.TestSheetSelection=edit=>selected;
        panel.TestSheetResult=grid=>preview=grid;
        model.TestCodex=(r,t,frame,ct,progress)=>{
          ++calls;role=r;image=frame;input=t;return Task.FromResult(result);
        };
        result="[[EEVEE_FIELD:财务表]]\n月份\t收入\t支出\t结余\n"+
          string.Join("\n",Enumerable.Range(2,42).Select(i=>"测试-"+i+"\t10000\t7900\t=B"+i+"-C"+i));
        string financial=result;
        foreach(string host in new[]{"EXCEL.EXE","wps.exe","et.exe"}){
          string ack=await panel.SheetProbe(host,request,true);
          Assert(ack==Discussion.Opened&&preview?.Rows==43&&preview.Columns==4&&preview.Formulas==42&&
            role==SheetCommand.Rules&&image!=null&&input.Contains(request)&&!input.Contains(selected.Name)&&
            model.TestAgent==null&&model.TestSearch==null,
            "Sheets: full-window screenshot stays attached without the 300-unit field limit, "+host+" "+ack);
        }
        selected=new SheetSession.Selection{Name="data",Row=2,Column=4,Rows=3,Columns=1};
        result="=B2-C2";
        Assert(await panel.SheetProbe("excel.exe","填充公式，每行收入减支出")==Discussion.Opened&&
          input.Contains("D2")&&image==null&&preview.Rows==3&&(string)preview.Data[2,0]=="=B4-C4",
          "Sheets: replicate from selected origin without screenshots");
        int before=calls;
        Assert(await panel.SheetProbe("excel.exe","填充公式 =B2*$C$1",true)==Discussion.Opened&&
          calls==before&&(string)preview.Data[2,0]=="=B4*$C$1",
          "Sheets: an explicit formula expands locally without a screenshot or a cloud request");
        selected.Cells=new string[,]{{"alpha"},{"beta"},{"gamma"}};
        const string modify="把选区改为大写";
        panel.TestShareSheet=false;
        Assert((await panel.SheetProbe("wps.exe",modify,true)).StartsWith("!\t")&&before==calls,
          "Sheets: decline sends neither selected values nor screenshot");
        panel.TestShareSheet=true;
        result="ALPHA\nBETA\nGAMMA";
        Assert(await panel.SheetProbe("wps.exe",modify,true)==Discussion.Opened&&input.Contains("beta")&&
          image==null&&preview.Columns==1&&preview.Rows==3,"Sheets: edit the selected cells only, with no extra screenshot");
        result="ALPHA";
        Assert((await panel.SheetProbe("wps.exe",modify)).StartsWith("!\t"),"Sheets: reject incomplete edit");
        selected.Cells[1,0]="password=synthetic";
        before=calls;
        Assert((await panel.SheetProbe("wps.exe",modify)).StartsWith("!\t")&&calls==before,"Sheets: sensitive selection blocked locally");
        Assert((await panel.SheetProbe("excel.exe",request,true,false)).StartsWith("!\t")&&calls==before,"Sheets: stale window never sent");
        selected=null;result=financial;
        foreach(var field in new[]{FieldKind.Text,FieldKind.Search,FieldKind.Subject,FieldKind.Chat}){
          preview=null;
          Assert(await panel.SheetProbe("excel.exe",exact,true,field:field)==Discussion.Opened&&
            role==SheetCommand.Rules&&image!=null&&preview?.Rows==43&&preview.Formulas==42&&input.Contains(exact),
            "Sheets: user prompt and screenshot reach full preview with no destination, "+field);
        }
        panel.TestSheetSelection=edit=>throw new InvalidOperationException("模拟选区不可用");
        Assert(await panel.SheetProbe("et.exe",exact,true)==Discussion.Opened&&preview?.Rows==43&&image!=null,
          "Sheets: failed spreadsheet lookup still generates and previews with the screenshot");
        panel.TestSheetSelection=edit=>null;
        Assert(await panel.SheetProbe("excel.exe",exact,true,missing:true)==Discussion.Opened&&
          image==null&&input.Contains("未获取到整窗截图")&&preview.Rows==43,"Sheets: explicitly synthetic sample survives capture failure");
        before=calls;
        Assert(await panel.SheetProbe("excel.exe","根据截图生成一张示例财务表",true,missing:true)==Discussion.Opened&&
          calls==before+1&&image==null&&input.Contains("不要编造原表数据"),"Sheets: missing screenshot still produces a preview without claiming source data");
        result="名称\t数量\n示例\t100";
        Assert(await panel.SheetProbe("excel.exe",request)==Discussion.Opened&&preview.Columns==2&&preview.Rows==2,
          "Sheets: copy-only generation when native object is unavailable");
        before=calls;
        Assert(await panel.SheetProbe("et.exe","填充公式 =B2-C2",true)==Discussion.Opened&&
          preview.Formulas==1&&calls==before,"Sheets: unbound formula previews locally");
        Assert((await panel.SheetProbe("excel.exe",modify)).StartsWith("!\t")&&calls==before,"Sheets: fail closed on inaccessible selection");
      }finally{panel.TestSheetSelection=null;panel.TestSheetResult=null;panel.TestShareSheet=false;model.TestCodex=previous;}
    }
    // Real, isolated Excel/KET HWNDs and COM ranges. Only the cloud reply
    // and the screenshot bytes are synthetic. Exercise the actual UI actions.
    static async Task CheckSheetRebind(string prog,Native.Target editor,Native.Target grid,object worksheet){
      dynamic sheet=worksheet;
      var model=panel.TestPictureService();
      var saved=model.TestCodex;
      int calls=0;
      Window preview=null;
      Button Action(string name)=>(Button)preview.FindName(name);
      void Press(string name)=>Action(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      async Task Wait(Func<bool> ready){
        for(int i=0;i<400&&!ready();i++)await Task.Delay(25);
        if(!ready())throw new Exception(prog+" sheet UI timed out");
      }
      try{
        panel.TestSheetPreview=w=>{
          preview=w;w.WindowStartupLocation=WindowStartupLocation.Manual;
          w.Left=-6500;w.Top=-3000;w.ShowInTaskbar=false;w.Show();w.UpdateLayout();
        };
        model.TestCodex=(rules,user,image,ct,progress)=>{
          calls++;
          if(image==null||rules!=SheetCommand.Rules)throw new Exception("Wrong route");
          return Task.FromResult("[[EEVEE_FIELD:财务表]]\n收入\t支出\t利润\n98\t52\t=A2-B2");
        };
        const string exact="给我随便生成一张财务表";
        var ack=await panel.SheetProbe(editor.App,exact,true,live:editor);
        Assert(ack==Discussion.Opened&&preview!=null&&!Action("WriteSheet").IsEnabled&&Action("CopySheet").IsEnabled&&
          Action("ReselectSheet").IsVisible,prog+" original prompt from non-grid editor with screenshot opens unbound preview");
        sheet.Range["M20"].Select();
        Press("ReselectSheet");
        await Wait(()=>Action("ReselectSheet").IsEnabled);
        Assert(Action("WriteSheet").IsEnabled&&((TextBlock)preview.FindName("Destination")).Text.Contains("M20:O21")&&
          (object)sheet.Range["O21"].Value2==null&&calls==1,prog+" reselect changes only the preview, without another request "+((TextBlock)preview.FindName("SheetStatus")).Text+" "+((TextBlock)preview.FindName("Destination")).Text+" calls="+calls);
        Press("WriteSheet");
        await Wait(()=>!preview.IsVisible||Action("ReselectSheet").IsEnabled);
        Assert(!preview.IsVisible&&(string)sheet.Range["O21"].Formula=="=M21-N21"&&
          (double)sheet.Range["O21"].Value2==46,prog+" explicit confirmation writes formula and data into reselected cells");
        sheet.Range["A1:B2"].Select();
        ack=await panel.SheetProbe(grid.App,exact,true,live:grid);
        Assert(ack==Discussion.Opened&&preview.IsVisible&&!Action("WriteSheet").IsEnabled&&Action("CopySheet").IsEnabled&&
          Action("ReselectSheet").IsEnabled&&calls==2,prog+" result exceeding selected rectangle survives in preview");
        preview.Close();
        const string portrait="帮我画一个美少女";
        model.TestCodex=(rules,user,image,ct,progress)=>{
          ++calls;
          if(image==null||!rules.Contains(SheetArt.Rules)||!user.Contains(portrait)||!user.Contains("方案数：3"))
            throw new Exception("Pixel request missed the drawing rules");
          return Task.FromResult("[[EEVEE_SHEET:粉色]]\n.RR.\nR..R\n.RR.\n"+
            "[[EEVEE_SHEET:蓝色]]\n.BB.\nB..B\n.BB.\n[[EEVEE_SHEET:绿色]]\n.GG.\nG..G\n.GG.");
        };
        ack=await panel.SheetProbe(editor.App,portrait,true,live:editor);
        Assert(ack==Discussion.Opened&&preview.FindName("SheetArtImage")!=null&&Action("SheetOption3").IsVisible&&
          !Action("WriteSheet").IsEnabled,prog+" drawing from editor with screenshot opens three selectable pixel images");
        Press("SheetOption3");
        sheet.Range["Q28"].Select();
        Press("ReselectSheet");await Wait(()=>Action("ReselectSheet").IsEnabled);
        Press("SheetOption2");await Wait(()=>Action("ReselectSheet").IsEnabled);
        var square=(CheckBox)preview.FindName("SquareCells");
        Assert(Action("WriteSheet").IsEnabled&&square.IsVisible&&square.IsChecked==false&&
          (object)sheet.Range["R28"].Value2==null&&calls==3,prog+" moving and switching a drawing never writes in advance");
        square.IsChecked=true;Press("WriteSheet");await Wait(()=>!preview.IsVisible||Action("ReselectSheet").IsEnabled);
        if(preview.IsVisible)throw new Exception(prog+" art write: "+((TextBlock)preview.FindName("SheetStatus")).Text);
        Assert((string)sheet.Range["R28"].Value2=="🟦"&&(string)sheet.Range["R29"].Value2=="⬜"&&
          Convert.ToInt32(sheet.Range["R28"].Interior.Color)==0xEB8330&&
          Convert.ToInt32(sheet.Range["R29"].Interior.Color)==0xFFFFFF&&
          Math.Abs((double)sheet.Range["R28"].Width-(double)sheet.Range["R28"].Height)<2&&
          (object)sheet.Range["U28"].Value2==null,prog+" only selected drawing written, including fill colors and optional square dimensions");
        string longFormula="=LEN("+string.Join("&",Enumerable.Repeat("\""+new string('a',120)+"\"",24))+")";
        model.TestCodex=(rules,user,image,ct,progress)=>{
          ++calls;
          return Task.FromResult("[[EEVEE_SHEET:短公式]]\n=SUM(1,2)\n[[EEVEE_SHEET:完整公式]]\n"+longFormula);
        };
        sheet.Range["M12"].Select();
        ack=await panel.SheetProbe(grid.App,"给我两种公式计算长度",true,live:grid);
        Press("SheetOption2");await Wait(()=>Action("ReselectSheet").IsEnabled);
        Assert(ack==Discussion.Opened&&((TextBox)preview.FindName("CellText")).Text==longFormula&&
          (object)sheet.Range["M12"].Value2==null&&calls==4,prog+" second long candidate survives full selection path");
        Press("WriteSheet");await Wait(()=>!preview.IsVisible||Action("ReselectSheet").IsEnabled);
        if(preview.IsVisible)throw new Exception(prog+" long formula write: "+((TextBlock)preview.FindName("SheetStatus")).Text);
        Assert((double)sheet.Range["M12"].Value2==2880&&((string)sheet.Range["M12"].Formula).Length>2048,
          prog+" formula exceeding the TSF packet writes intact and calculates correctly");
        sheet.Range["A50"].Select();
        using(var session=new SheetSession()){
          var pixels=SheetArt.Parse(string.Join("\n",Enumerable.Repeat(".RBG.BRG.PNO.RGO.BKP.YRK",24)));
          double width=(double)sheet.Range["A50"].Width;
          await session.Capture(grid,false);
          await session.Prepare(pixels);
          await session.Apply(pixels);
          Assert((double)sheet.Range["A50"].Width==width&&(string)sheet.Range["X73"].Value2=="⬛"&&
            Convert.ToInt32(sheet.Range["X73"].Interior.Color)==0x2B2122&&
            Convert.ToInt32(sheet.Range["B50"].Interior.Color)==0x4B39EB,
            prog+" 24 by 24 palette rendering covers disjoint regions and leaves column widths alone");
        }
      }finally{
        if(preview?.IsVisible==true)preview.Close();
        panel.TestSheetPreview=null;model.TestCodex=saved;
      }
    }
  }
}
#endif
