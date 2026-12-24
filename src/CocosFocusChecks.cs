#if CHECK
namespace EeveeIme {
  internal static partial class Checks {
    static void CheckCocosFocus(){
      Assert(CocosFocus.IsApp("cocoscreator.exe")&&CocosFocus.IsApp("Cocos Creator.EXE")&&
        !CocosFocus.IsApp("MyCocosCreator.exe")&&!CocosFocus.IsApp("cocoscreator.exe.bak")&&
        !CocosFocus.IsApp("chrome.exe")&&!CocosFocus.IsApp(null),"Cocos focus: exact host process only");
      Assert(CocosFocus.Identify("console-prompt","cm-content","")==true&&
        CocosFocus.Identify("","source-code console-prompt","")==true&&
        CocosFocus.Identify("","","Console prompt")==true&&
        CocosFocus.Identify("","","JavaScript Console input")==true&&
        CocosFocus.Identify("","","控制台提示符")==true,
        "Cocos focus: explicit localized prompt metadata or prompt container");
      foreach(string name in new[]{"DevTools","Console","控制台","DevTools - Cocos Creator","CodeMirror","Text",""})
        Assert(CocosFocus.Identify("","cm-content",name)==null,"Cocos focus: preserve unknown for generic metadata "+name);
      Assert(CocosFocus.Identify("prefab-name","","")==false&&
        CocosFocus.Identify("","property-inspector","")==false&&
        CocosFocus.Identify("console-filter","","Console prompt")==false&&
        CocosFocus.Identify("","","搜索名称或 UUID...")==false&&
        CocosFocus.Identify("","console-prompt","Filter messages")==false,
        "Cocos focus: exclude inspector, prefab name, asset search and the console log filter");
      Assert(CommandField.Identify("cocoscreator.exe",FieldKind.Text,"console-prompt","","",false,true)==FieldKind.Protected&&
        CommandField.Identify("cocoscreator.exe",FieldKind.Number,"console-prompt","","",false,false)==FieldKind.Number&&
        CommandField.Identify("cocoscreator.exe",FieldKind.Text,"searchbox","","Console prompt",false,false)==FieldKind.Search,
        "Cocos focus: existing protected, numeric and search scopes take precedence");
    }
  }
}
#endif
