#if CHECK
using System;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTerminalRevision(){
      const string privateTitle="私人任务名",folder=@"C:\local-only\workspace",track=@"C:\local-only\track.wav";
      const string shell="Windows PowerShell",brief="只调整了输出内容。";
      string saved="$label=@'\r\n\t"+new string('雪',32000)+"原稿末尾🌟\r\n'@\r\nWrite-Output $label\r\n";
      var basis=EffectRecord.Program(shell,"powershell.exe -NoProfile -File \"C:\\local-only\\first.ps1\"",privateTitle,saved);
      basis.DirectoryPath=folder;
      basis.IsFavorite=basis.Starred=basis.AtLogin=basis.Executed=true;
      basis.FavoriteName="本地别名";
      var role=TerminalRevision.Rules(basis,TerminalCommand.Limit);
      Assert(TerminalRevision.Material(basis)==shell+"\n"+saved&&role.Contains(ScriptPanelPolicy.RevisionRules)&&
        !role.Contains("local-only")&&!role.Contains(basis.Id)&&!role.Contains(privateTitle)&&!role.Contains(basis.FavoriteName),
        "Task discussion: full PS1 body including final CRLF, never its launcher, alias, ID or directory");
      string Reply(string type,string body)=>brief+"\n"+TerminalRevision.Begin+"\n"+type+"\n"+body+"\n"+TerminalRevision.End;
      Task<EffectRecord> Parse(string response,EffectRecord source=null,int limit=TerminalCommand.Limit)=>
        TerminalRevision.Parse(response,source??basis,limit,()=>true,null,null,CancellationToken.None);
      async Task Rejected(string response,EffectRecord source=null,int limit=TerminalCommand.Limit){
        try{await Parse(response,source,limit);}
        catch(InvalidOperationException){return;}
        throw new Exception("An invalid task revision was accepted");
      }
      const string explain="这条命令将文本写入标准输出。\nWrite-Output 只是一个示例。";
      Assert(await Parse(explain)==null&&TerminalRevision.Explanation(explain)==explain&&
        await Parse("Write-Output 12")==null,"Task discussion: explanations and bare examples are never runnable proposals");
      string command="Write-Output '"+new string('风',32000)+"修订末尾🌟'";
      string reply=Reply("ps 新版输出",command).Replace("\n","\r\n");
      var revised=await Parse(reply);
      Assert(TerminalRevision.Explanation(reply)==brief&&TerminalRevision.Preview(revised)==command&&
        revised.ValidProgram()&&revised.ScriptName=="新版输出"&&revised.Origin==shell&&revised.Command==command&&
        revised.SavedBody==null&&revised.DirectoryPath==folder&&revised.Id!=basis.Id&&!revised.Starred&&!revised.AtLogin&&
        !revised.Executed&&!revised.IsFavorite&&revised.FavoriteName==null&&basis.Executed&&basis.AtLogin&&basis.SavedBody==saved,
        "Task discussion: long revision has fresh identity, keeps only local working directory and leaves original intact");
      var cmd=await Parse(Reply("cmd","echo hello"));
      var quoted=await Parse(Reply("cmd","echo \"hello world\""));
      Assert(quoted.Command=="echo \"hello world\"","Task discussion: preserve quoted CMD arguments");
      Assert(cmd.Origin=="CMD"&&TerminalRevision.Material(cmd)=="CMD\necho hello"&&cmd.ScriptName.Contains(privateTitle),
        "Task discussion: direct script retains full shell and command, local fallback title stays off wire");

      string one=Reply("ps","Write-Output 1");
      foreach(string bad in new[]{"",one+one,one+"\n"+one,one+"\n尾注",one.Replace(TerminalRevision.End,""),
          one.Replace(TerminalRevision.Begin,""),one.Replace(TerminalRevision.End,TerminalRevision.Begin),
          Reply("sh","echo test"),Reply("ps","Write-Output 1\nWrite-Output 2"),Reply("ps","NONE"),
          Reply("ps","Write-Output 'x'\u202e"),Reply("ps","Write-Output (1 + )"),Reply("cmd","Write-Output 1"),
          Reply("cmd","echo "+new string('x',TerminalCommand.CmdLine)),Reply("ps","[[EEVEE_PS1]]Write-Output 1")})
        await Rejected(bad);
      await Rejected(reply,limit:512);
      await Rejected(Reply("cmd",cmd.Command),cmd);
      Assert(true,"Task discussion: reject missing, duplicated or mixed frames, stale code, malformed and oversized scripts");
      int fixes=0;
      var repaired=await TerminalRevision.Parse(Reply("ps","Write-Output (1 + )"),basis,512,()=>true,(rules,query,token)=>{
        fixes++;
        Assert(rules==TerminalValidation.RepairRules&&query.EndsWith("Write-Output (1 + )",StringComparison.Ordinal)&&
          !query.Contains("local-only")&&!query.Contains("原稿末尾"),"Task discussion: repair gets only proposed script and static diagnostic");
        return Task.FromResult(TerminalValidation.Patch+"\n1 + )\n1 + 2)");
      },null,CancellationToken.None);
      Assert(fixes==1&&repaired.Command=="Write-Output (1 + 2)","Task discussion: repair must pass static recheck");
      const string controls="<#EeveePanel:toggle|彩虹|1#>";
      const string reader="$m=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($env:EEVEE_PANEL,[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read);"+
        "$v=$m.CreateViewAccessor(0,0,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read);$x=$v.ReadDouble(0)";
      var visual=EffectRecord.Program(shell,controls+reader,"调色");
      await Rejected(one,visual);
      await Rejected(Reply("ps",controls+"Write-Output 1"),visual);
      var changed=await Parse(Reply("ps",controls.Replace("|1","|0")+reader),visual);
      Assert(ScriptPanel.Marked(changed.Command)&&changed.Command.Contains("|0#>"),
        "Task discussion: preserve task center controls and validate live bindings");

      var snow=EffectRecord.Capture(new EffectState{Kind="snow",Source="private-player-id",Origin="private-origin"},track);
      snow.Track=track;
      snow.IsFavorite=true;
      const string settings="snow color=auto speed=1 wind=0 density=1 pile=off sensitivity=1 source=player";
      Assert(TerminalRevision.Material(snow)=="effect\n"+settings,
        "Task discussion: only typed settings and symbolic audio source leave the machine");
      string faster=settings.Replace("speed=1","speed=1.5");
      var fast=await Parse(Reply("effect",faster),snow);
      var system=await Parse(Reply("effect",faster.Replace("player","output")),fast);
      var music=await Parse(Reply("effect","music"),fast);
      var custom=await Parse(Reply("pwsh","Write-Output 'custom'"),fast);
      Assert(fast.Speed==1.5&&snow.Speed==1&&fast.Id!=snow.Id&&fast.SessionFile==track&&fast.Track==null&&
        TerminalRevision.Preview(fast).Contains("1.5")&&system.Source=="output"&&system.SessionFile==null&&
        music.Music&&music.SessionFile==track&&TerminalRevision.Material(music)=="effect\nmusic"&&
        custom.Script&&custom.Origin=="PowerShell 7"&&custom.SessionFile==null&&custom.DirectoryPath==null,
        "Task discussion: local player survives compatible revisions only, built-ins can become scripts");
      foreach(string bad in new[]{settings,"snow speed=2","music file="+track,"stop snow",
          faster.Replace("player","t12345678"),faster.Replace("speed=1.5","speed=99"),faster.Replace("wind=0","density=2")})
        await Rejected(Reply("effect",bad),snow);
      try{
        await TerminalRevision.Parse(one,basis,512,()=>false,null,null,CancellationToken.None);
        throw new Exception("Stale discussion became a proposal");
      }catch(InvalidOperationException e){Assert(e.Message==CodexText.Changed,"Task discussion: ignore stale responses");}
      try{
        await TerminalRevision.Parse(one,basis,512,()=>true,null,null,new CancellationToken(true));
        throw new Exception("Cancelled discussion became a proposal");
      }catch(OperationCanceledException){Assert(true,"Task discussion: cancellation prevents validation and repair");}
    }
  }
}
#endif
