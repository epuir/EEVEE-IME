using System;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace EeveeIme {
  // This is a local hint about the *focused editor*, not the whole Cocos
  // window. Electron sometimes exposes only a Document or unnamed editor.
  // In that case leave it unknown for the normal visual focus analysis.
  internal static class CocosFocus {
    internal static bool IsApp(string app)=>
      string.Equals(app,"CocosCreator.exe",StringComparison.OrdinalIgnoreCase)||
      string.Equals(app,"Cocos Creator.exe",StringComparison.OrdinalIgnoreCase);

    static string Key(string value)=>string.IsNullOrEmpty(value)||value.Length>96?"":
      Regex.Replace(value,@"[\s_\-:：]","").ToLowerInvariant();
    static bool Prompt(string value)=>Regex.IsMatch(Key(value),
      @"\A(?:(?:devtools|javascript|js)?console(?:prompt|input|commandline)|(?:javascript|js)?(?:控制台|主控台)(?:提示符|提示字元|命令行|命令列|输入框|輸入框))\z");
    static bool Other(string value)=>Regex.IsMatch(Key(value),
      @"\A(?:(?:console|devtools|asset|node|prefab|resource)?(?:search|filter|find|rename)(?:box|field|input|text|bar|what|messages)?|(?:node|asset|prefab)?name(?:input|field)?|inspector|propertyinspector|position|rotation|scale|width|height|(?:控制台|主控台)?(?:过滤|篩選|筛选|查找|搜索|搜尋)(?:框|消息|名称或uuid|名稱或uuid)?(?:\.{3}|…)?|(?:预制体|节点|资源)?名称|属性检查器)\z");

    // Do not match loose 'Console', 'DevTools', CodeMirror or an application
    // title. The log filter and the Sources editor can share those labels.
    internal static bool? Identify(string id,string cls,string label){
      if(Other(id)||Other(label))return false;
      bool match=Prompt(id)||Prompt(label);
      if(!string.IsNullOrEmpty(cls)&&cls.Length<=256){
        foreach(var token in cls.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries)){
          if(Other(token))return false;
          if(Prompt(token))match=true;
        }
      }
      return match?true:(bool?)null;
    }

    internal static bool? Read(Native.Target target,AutomationElement editor,string id,string cls,string label){
      try{
        if(!editor.Current.HasKeyboardFocus||editor.Current.IsOffscreen)return null;
        if(!editor.Current.IsEnabled||true.Equals(editor.GetCurrentPropertyValue(ValuePattern.IsReadOnlyProperty,true))||
           true.Equals(editor.GetCurrentPropertyValue(AutomationElement.IsRangeValuePatternAvailableProperty,true)))return false;
        var result=Identify(id,cls,label);
        // A CodeMirror editor can expose its console-prompt id on the
        // immediate container. Read only its id and class, never titles,
        // neighbouring log text, the editor value, or any child contents.
        var parent=editor;
        for(int i=0;i<4&&!result.HasValue;i++){
          parent=TreeWalker.RawViewWalker.GetParent(parent);
          if(parent==null||parent.Current.ProcessId!=target.Process)break;
          var kind=parent.Current.ControlType;
          if(kind==ControlType.Document||kind==ControlType.Window||kind==ControlType.ToolBar)break;
          if(kind==ControlType.ComboBox||kind==ControlType.Spinner)return false;
          result=Identify(parent.Current.AutomationId,parent.Current.ClassName,null);
        }
        return editor.Current.HasKeyboardFocus&&CommandField.Current(target)?result:null;
      }catch{return null;}
    }
  }
}
