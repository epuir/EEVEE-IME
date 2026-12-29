using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows;

namespace EeveeIme {
  internal partial class PanelApp {
    ComboBox ReaderMenu=>Get<ComboBox>("VisionRoute");
    CheckBox ReaderApproval=>Get<CheckBox>("VisionConsent");
    ProviderSettings.VisionChoice ReaderSelection=>ReaderMenu.SelectedItem as ProviderSettings.VisionChoice;
    void InitVisionSettings(){
      InitRolePanel();
      ReaderMenu.SelectionChanged+=(s,e)=>{
        if(editingSettings)return;
        ReaderApproval.IsChecked=false;
        visionVariant.Text="";
        DescribeVision();
        SettingsEdited();
      };
      ReaderApproval.Click+=(s,e)=>SettingsEdited();
    }
    void ResetVision(){
      ReaderApproval.IsChecked=false;
      ResetRolePanel();
      if(ReaderMenu.Items.Count>0)ReaderMenu.SelectedIndex=0;
      DescribeVision();
    }
    void LoadVisionSettings(ModelProfile current){
      Show("VisionSettings",true);
      LoadRolePanel(current);
      ReaderMenu.ItemsSource=null;
      ReaderApproval.IsChecked=false;
      var choices=new List<ProviderSettings.VisionChoice>{
        new ProviderSettings.VisionChoice{Id=-1,Title="自动 · 使用当前服务的默认方式"},
        new ProviderSettings.VisionChoice{Id=-1,Title="仅当前模型",Route="self"}
      };
      choices.AddRange(RoleChoices(current,ModelRole.Vision,current.VisionRoute,current.VisionModel));
      if(!string.IsNullOrEmpty(current.VisionRoute)&&!choices.Any(c=>c.Route==current.VisionRoute))
        choices.Add(new ProviderSettings.VisionChoice{Id=-2,Title="原辅助模型已失效 · 请重新选择",Route=current.VisionRoute});
      ReaderMenu.ItemsSource=choices;
      ReaderMenu.SelectedItem=choices.First(c=>c.Route==(string.IsNullOrEmpty(current.VisionRoute)?null:current.VisionRoute));
      visionVariant.Text=current.VisionModel??"";
      ReaderApproval.IsChecked=ReaderSelection.Id>=0;
      DescribeVision();
    }
    void DescribeVision(){
      var choice=ReaderSelection;
      DisplayRoleList(visionVariant,choice);
      Show("VisionConsent",choice!=null&&choice.Id>=0);
      Show("VisionWarning",choice!=null&&choice.Id>=0);
      if(choice==null)return;
      visionVariant.Visibility=choice.Id>=0&&ModelProviders.Get(choice.Id).SelectableModel?Visibility.Visible:Visibility.Collapsed;
      var custom=visionVariant.Text.Trim();
      var hint=providers.SelectedIndex<0?"":ModelProviders.All[providers.SelectedIndex].VisionHint;
      Label("VisionHint").Text=choice.Id==-2?"原模型、账号或接口已变更，请重新选择。":
        choice.Id>=0?"识图助手 · "+(custom==""?choice.Title:ModelProviders.Get(choice.Id).Label+" · "+custom)+"。留空使用上方模型，填 ID 可改用同服务的其他模型。":
        choice.Route=="self"?"仅使用主模型。纯文字模型将跳过自动截图，手动添加图片会提示不支持。":hint;
      if(choice.Id>=0)Label("VisionWarning").Text="截图或手动添加的图片和本轮问题会发送到 "+choice.Destination+
        "。图片可能含聊天、账号等隐私。两次调用可能分别计费。项目快照和工具返回的图片仅由主服务处理。";
    }
    void ReadVisionSettings(ModelProfile p){
      SaveRolePanel(p);
    }
  }
}
