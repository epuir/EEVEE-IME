using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal sealed class DirectoryPreferences {
    internal string Expert;
    internal string[] Connectors=Array.Empty<string>();
    internal bool Stream=true,Summary;
  }

  internal partial class PanelApp {
    ComboBox DirectoryExperts=>Get<ComboBox>("DirectoryExpert");
    WrapPanel DirectoryConnectors=>Get<WrapPanel>("DirectoryConnectors");
    string[] CheckedConnectors()=>DirectoryConnectors.Children.OfType<CheckBox>()
      .Where(c=>c.IsChecked==true).Select(c=>(string)c.Tag).ToArray();
    static string SelectedId(ComboBox menu)=>(menu.SelectedItem as ModelEntry)?.Id;
    static void Populate(ComboBox menu,string title,string selected,ModelEntry[] items,bool missing){
      var options=new List<ModelEntry>();
      if(title!=null||string.IsNullOrEmpty(selected))options.Add(new ModelEntry{Name=title??"请选择模型"});
      if(items!=null)options.AddRange(items);
      if(!string.IsNullOrEmpty(selected)&&!options.Any(o=>o.Id==selected))
        options.Add(new ModelEntry{Id=selected,Name=(missing?"不可用 · ":"")+selected});
      menu.ItemsSource=options;
      menu.SelectedItem=options.FirstOrDefault(o=>o.Id==selected)??options.FirstOrDefault();
    }
    static readonly string[] NoIds=Array.Empty<string>();
    readonly HashSet<string> unavailableConnectors=new HashSet<string>(StringComparer.Ordinal);
    string unavailableModel,unavailableExpert;
    void ConnectorChoices(ModelEntry[] items,string[] selected){
      DirectoryConnectors.Children.Clear();unavailableConnectors.Clear();
      var options=(items??Array.Empty<ModelEntry>()).ToList();
      foreach(var id in selected){
        if(options.Any(o=>o.Id==id))continue;
        if(items!=null)unavailableConnectors.Add(id);
        options.Add(new ModelEntry{Id=id,Name=id});
      }
      foreach(var option in options){
        bool missing=unavailableConnectors.Contains(option.Id);
        var box=new CheckBox{
          Content=new TextBlock{Text=(missing?"不可用 · ":"")+option.Name,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=290},
          Tag=option.Id,IsChecked=selected.Contains(option.Id),Margin=new Thickness(0,3,18,5),
          VerticalContentAlignment=VerticalAlignment.Center,Foreground=missing?SkinUI.Danger:SkinUI.Ink,
          ToolTip=(option.Id+"\n"+option.Description).Trim()
        };
        box.Click+=(s,e)=>SettingsEdited();
        DirectoryConnectors.Children.Add(box);
      }
      Label("DirectoryConnectorLabel").Text=options.Count==0&&items!=null?"连接器 · 账号暂无可用连接器":"连接器 · 仅独立聊天中使用，可多选";
    }

    void ShowDirectoryTools(ModelProfile source){
      bool visible=source.Adapter.DirectoryTools;
      Show("DirectoryExtras",visible);
      var options=source.Adapter.ReadDirectory(source);
      unavailableExpert=null;
      Populate(DirectoryExperts,"不使用专家",options.Expert,null,false);
      ConnectorChoices(null,options.Connectors);
      Get<CheckBox>("DirectoryStream").IsChecked=options.Stream;
      Get<CheckBox>("DirectorySummary").IsChecked=options.Summary;
      Show("DirectorySummary",source.Has(ModelFeatures.Summary));
    }
    void ReadDirectoryTools(ModelProfile p){
      if(!p.Adapter.DirectoryTools)return;
      var options=new DirectoryPreferences{Expert=SelectedId(DirectoryExperts),Connectors=CheckedConnectors(),
        Summary=Get<CheckBox>("DirectorySummary").IsChecked==true,Stream=Get<CheckBox>("DirectoryStream").IsChecked==true};
      if(unavailableExpert!=null&&options.Expert==unavailableExpert||options.Connectors.Any(unavailableConnectors.Contains))
        throw new InvalidOperationException("所选项目已不可用，请重新选择或取消勾选。");
      p.Adapter.SaveDirectory(p,options);
    }
  }
}
