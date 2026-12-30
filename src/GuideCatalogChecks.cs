#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;

namespace EeveeIme {
  internal static class GuideCatalogChecks {
    internal static void Run(Action<bool,string> check){
      var items=GuideCatalog.Lessons;
      string[] ids={"input","command","desktop","vision","web","office","creative","memory","models"};
      var routes=new[]{"Compose","TerminalPage","WebsitesPage","MemoryPage","TasksPage","SettingsPage",
        "InputPage","ChatPage","ShortcutPage","Desktop"};
      check(ids.All(id=>items.Count(i=>i.Id==id)==1)&&items.Select(i=>i.Id).Distinct().Count()==items.Length,
        "Guide catalog: required topics and unique progress identifiers");
      foreach(var lesson in items){
        var copy=new[]{lesson.Id,lesson.Title,lesson.Summary,lesson.Question,lesson.Tip,lesson.ActionLabel,
          lesson.Quiz,lesson.Correct,lesson.Alternative};
        check(copy.All(s=>!string.IsNullOrWhiteSpace(s))&&lesson.Summary.Length<=30&&
          lesson.Correct.Length<=18&&lesson.Alternative.Length<=18&&lesson.Correct!=lesson.Alternative&&
          lesson.Steps.Length>=3&&lesson.Steps.Length<=5&&lesson.Steps.All(s=>!string.IsNullOrWhiteSpace(s))&&
          routes.Contains(lesson.Target),"Guide catalog: complete lesson, quiz and route for "+lesson.Id);
        check(GuideCatalog.Find(lesson.Id)?.Title==lesson.Title&&
          GuideCatalog.Search(lesson.Question).FirstOrDefault()?.Id==lesson.Id&&
          GuideCatalog.Search(lesson.Title).FirstOrDefault()?.Id==lesson.Id,
          "Guide catalog: discoverable by title and sample question for "+lesson.Id);
      }
      foreach(var example in new[]{
        ("如何切换中英文","input"),("如何连续填入两个选项","command"),("屏幕上怎么出现星星","desktop"),
        ("怎么让桌面下雨","desktop"),("怎么让你认识我的项目","memory"),("用 DEEPSEEK 看图","vision"),
        ("Codex 如何关闭自动截图？","vision"),("怎么生成一个网站","web"),("Excel 求和","office"),
        ("cocos 改颜色","creative"),("怎么配置 API Key","models"),("切换模型","models")
      }){
        var hits=GuideCatalog.Search(example.Item1);
        check(hits.FirstOrDefault()?.Id==example.Item2&&hits.Select(x=>x.Id).Distinct().Count()==hits.Length,
          "Guide catalog: offline answer for "+example.Item1);
      }
      check(GuideCatalog.Find(null)==null&&GuideCatalog.Find("missing")==null&&
        new[]{null,"","  ","？？？","沙漠里有多少粒沙子"}.All(s=>GuideCatalog.Search(s).Length==0),
        "Guide catalog: no fabricated matches for missing or unrelated topics");
      var original=Shortcuts.Current;
      try{
        Shortcuts.Current=new Dictionary<string,int>(original){
          ["Command"]=0x24b,["Generate"]=0x247,["DesktopCommand"]=0x74b,["Terminal"]=0,["Tasks"]=0
        };
        var command=string.Join(" ",GuideCatalog.Find("command").Steps);
        var desktop=string.Join(" ",GuideCatalog.Find("desktop").Steps);
        check(command.Contains(Shortcuts.Label("Command"))&&command.Contains(Shortcuts.Label("Generate"))&&
          desktop.Contains(Shortcuts.Label("DesktopCommand"))&&
          GuideCatalog.Search(Shortcuts.Label("DesktopCommand")).FirstOrDefault()?.Id=="desktop"&&
          !desktop.Contains("未设置")&&!string.Join(" ",GuideCatalog.Find("memory").Steps).Contains("未设置"),
          "Guide catalog: remapped shortcuts and unassigned keys use the current navigation labels");
      }finally{Shortcuts.Current=original;}
    }
  }
}
#endif
