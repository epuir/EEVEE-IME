using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed class PartnerRow {
      internal ModelRole Role;
      internal ComboBox Menu;
      internal CheckBox Allow;
      internal TextBox Model;
      internal TextBlock Note;
      internal ProviderSettings.VisionChoice Choice=>Menu.SelectedItem as ProviderSettings.VisionChoice;
    }
    readonly List<PartnerRow> partnerRows=new List<PartnerRow>();
    TextBox visionVariant;
    ComboBox imageMode;
    StackPanel optionalRoles;
    CheckBox separateSpace,imageDraftApproval;
    TextBlock imageLabel;
    static TextBox VariantBox(string name){
      var box=new TextBox{Height=34,VerticalContentAlignment=VerticalAlignment.Center,MaxLength=128,
        Margin=new Thickness(0,0,0,5),ToolTip="可选，指定本连接中的具体模型 ID。留空使用上方选择。"};
      AutomationProperties.SetName(box,name+"模型 ID（可选）");
      return box;
    }
    TextBlock RoleLabel(string title)=>new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,8,0,5)};
    readonly Dictionary<TextBox,ComboBox> roleLists=new Dictionary<TextBox,ComboBox>();
    void MakeRoleList(TextBox box,string label){
      var parent=(StackPanel)box.Parent;
      var list=new ComboBox{Height=34,MaxDropDownHeight=218,Margin=new Thickness(0,0,0,5),Visibility=Visibility.Collapsed};
      roleLists.Add(box,list);
      System.Windows.Automation.AutomationProperties.SetName(list,label+"目录");
      parent.Children.Insert(parent.Children.IndexOf(box),list);
      list.SelectionChanged+=(s,e)=>{
        if(!editingSettings&&!refreshing&&list.SelectedItem is ModelEntry m)box.Text=m.Id??"";
      };
      box.TextChanged+=(s,e)=>{
        if(!editingSettings&&!refreshing)InternalUpdate(()=>list.SelectedItem=list.Items.OfType<ModelEntry>().FirstOrDefault(x=>(x.Id??"")==box.Text.Trim()));
      };
    }
    void DisplayRoleList(TextBox box,ProviderSettings.VisionChoice choice){
      if(!roleLists.TryGetValue(box,out var list))return;
      bool show=choice?.Id>=0&&choice.Models?.Length>0&&ModelProviders.Get(choice.Id).SelectableModel;
      list.Visibility=show?Visibility.Visible:Visibility.Collapsed;
      if(!show){list.Tag=null;list.ItemsSource=null;return;}
      if(list.Tag==choice.Models){
        InternalUpdate(()=>list.SelectedItem=list.Items.OfType<ModelEntry>().FirstOrDefault(x=>(x.Id??"")==box.Text.Trim()));
        return;
      }
      list.Tag=choice.Models;
      InternalUpdate(()=>{
        list.ItemsSource=new[]{new ModelEntry{Name="使用连接中的原模型"}}.Concat(choice.Models).ToArray();
        list.SelectedItem=list.Items.OfType<ModelEntry>().FirstOrDefault(x=>(x.Id??"")==box.Text.Trim());
      });
    }
    void UpdateRoleCatalog(ModelProfile p,ModelEntry[] entries){
      if(credentialsChanged)return;
      foreach(var menu in partnerRows.Select(row=>row.Menu).Concat(new[]{ReaderMenu}))
        foreach(var item in menu.Items.OfType<ProviderSettings.VisionChoice>().Where(x=>x.Id==p.Provider&&x.Slot==p.Slot))item.Models=entries;
      DescribeVision();foreach(var row in partnerRows)DescribePartner(row);
    }
    void InitRolePanel(){
      var host=Get<StackPanel>("ModelRoles");
      var parent=(StackPanel)ReaderMenu.Parent;
      visionVariant=VariantBox("识图");
      parent.Children.Insert(parent.Children.IndexOf(ReaderMenu)+1,visionVariant);
      MakeRoleList(visionVariant,"识图");
      visionVariant.TextChanged+=(s,e)=>{
        if(editingSettings)return;
        ReaderApproval.IsChecked=false;DescribeVision();SettingsEdited();
      };
      imageLabel=RoleLabel("当前子模型的识图能力");
      imageMode=new ComboBox{Height=35,ItemsSource=new[]{"自动判断 · 图片被拒绝时用文字继续","仅文字 · 识图请选助手","支持图片 · 可直接接收图片"},Margin=new Thickness(0,0,0,5)};
      AutomationProperties.SetName(imageMode,"当前子模型的识图能力");
      imageMode.SelectionChanged+=(s,e)=>{
        if(!EditingDirectory)return;
        SettingsEdited();RefreshCapabilities(false,updatePicker:false);
      };
      host.Children.Add(imageLabel);host.Children.Add(imageMode);
      var toggle=new Button{Content="模型协作   ▾",Height=34,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,7,0,1),Padding=new Thickness(13,2,13,2)};
      toggle.SetResourceReference(Control.BackgroundProperty,"Soft");
      host.Children.Add(toggle);
      optionalRoles=new StackPanel();
      host.Children.Add(optionalRoles);
      toggle.Click+=(s,e)=>optionalRoles.Visibility=optionalRoles.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
      void Add(ModelRole role,string title,string fallback){
        var row=new PartnerRow{Role=role,Menu=new ComboBox{Height=36,MaxDropDownHeight=220,Margin=new Thickness(0,0,0,5)},
          Allow=new CheckBox{Content="允许将上述内容发送给这个协作模型",Margin=new Thickness(0,4,0,6)},
          Model=VariantBox(title),Note=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12,LineHeight=18}};
        row.Note.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        AutomationProperties.SetName(row.Menu,title);
        partnerRows.Add(row);
        optionalRoles.Children.Add(RoleLabel(title));optionalRoles.Children.Add(row.Menu);
        optionalRoles.Children.Add(row.Model);MakeRoleList(row.Model,title);optionalRoles.Children.Add(row.Note);optionalRoles.Children.Add(row.Allow);
        if(role==ModelRole.Review){
          imageDraftApproval=new CheckBox{Content=new TextBlock{Text="也允许复核带图指令的文字草稿。草稿可能含图片中的信息，不转发原图或识图记录。",TextWrapping=TextWrapping.Wrap},
            VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,2,0,6)};
          imageDraftApproval.Click+=(s,e)=>{row.Allow.IsChecked=false;SettingsEdited();};
          optionalRoles.Children.Add(imageDraftApproval);
        }
        row.Menu.Tag=fallback;
        row.Menu.SelectionChanged+=(s,e)=>{
          if(editingSettings)return;
          if(row.Role==ModelRole.Review)imageDraftApproval.IsChecked=false;
          row.Allow.IsChecked=false;row.Model.Text="";DescribePartner(row);SettingsEdited();
        };
        row.Model.TextChanged+=(s,e)=>{if(!editingSettings){if(row.Role==ModelRole.Review)imageDraftApproval.IsChecked=false;row.Allow.IsChecked=false;DescribePartner(row);SettingsEdited();}};
        row.Allow.Click+=(s,e)=>SettingsEdited();
      }
      Add(ModelRole.Review,"回答复核","关闭 · 仅由主模型回答");
      Add(ModelRole.Team,"桌面与终端团队开发","跟随主模型");
      separateSpace=new CheckBox{Content="我已更换登录账号，创建独立工作空间并清除旧授权",Margin=new Thickness(0,8,0,6)};
      separateSpace.Click+=(s,e)=>{if(separateSpace.IsChecked==true){ResetSharing();SettingsEdited();}};
      host.Children.Add(separateSpace);
    }
    void DescribePartner(PartnerRow row){
      var item=row.Choice;
      DisplayRoleList(row.Model,item);
      bool active=item!=null&&item.Id>=0;
      row.Allow.Visibility=active?Visibility.Visible:Visibility.Collapsed;
      if(row.Role==ModelRole.Review)imageDraftApproval.Visibility=row.Allow.Visibility;
      row.Model.Visibility=active&&ModelProviders.Get(item.Id).SelectableModel?Visibility.Visible:Visibility.Collapsed;
      if(!active){
        row.Note.Text=item?.Id==-2?"原协作配置已失效，请重新选择。":
          row.Role==ModelRole.Review?"开启后由协作模型审查普通指令草稿，主模型保留最终回答权。":"可将独立模块交给另一模型。主模型负责规划，复核使用上方设置。";
        return;
      }
      string id=row.Model.Text.Trim();
      row.Note.Text=(id==""?"模型 ID 可留空使用上方模型。":"使用 "+id+"。")+
        (row.Role==ModelRole.Review?"发送单轮问题和生成草稿，团队任务会发送计划和模块代码":"发送团队任务的开发计划、接口和模块代码")+
        "至 "+item.Destination+"。仅限无附加私有资料的请求，可能产生额外费用。";
    }
    static IEnumerable<ProviderSettings.VisionChoice> RoleChoices(ModelProfile current,ModelRole role,string saved,string model){
      var list=ProviderSettings.Choices(current,role).ToArray();
      if(!string.IsNullOrEmpty(saved)&&saved!="self"&&!string.IsNullOrEmpty(model)){
        try{
          var actual=ProviderSettings.Resolve(current,role);
          var row=list.FirstOrDefault(o=>o.Id==actual?.Provider&&o.Slot==actual.Slot);
          if(row!=null)row.Route=saved;
        }catch(Exception ex)when(ex is ArgumentException||ex is InvalidOperationException){}
      }
      return list;
    }
    void LoadRolePanel(ModelProfile p){
      Get<StackPanel>("ModelRoles").Visibility=Visibility.Visible;
      imageLabel.Visibility=imageMode.Visibility=p.Adapter.SelectableImages?Visibility.Visible:Visibility.Collapsed;
      imageMode.SelectedIndex=p.PictureInput==false?1:p.PictureInput==true?2:0;
      optionalRoles.Visibility=string.IsNullOrEmpty(p.ReviewRoute)&&string.IsNullOrEmpty(p.TeamRoute)?Visibility.Collapsed:Visibility.Visible;
      separateSpace.Visibility=p.Codex()?Visibility.Visible:Visibility.Collapsed;
      separateSpace.IsChecked=false;
      imageDraftApproval.IsChecked=p.ReviewImageDrafts;
      foreach(var row in partnerRows){
        string route=row.Role==ModelRole.Team?p.TeamRoute:p.ReviewRoute;
        string variant=row.Role==ModelRole.Team?p.TeamModel:p.ReviewModel;
        var items=new List<ProviderSettings.VisionChoice>{new ProviderSettings.VisionChoice{Title=(string)row.Menu.Tag,Id=-1}};
        items.AddRange(RoleChoices(p,row.Role,route,variant));
        if(!string.IsNullOrEmpty(route)&&!items.Any(x=>x.Route==route))
          items.Add(new ProviderSettings.VisionChoice{Id=-2,Route=route,Title="原授权已失效 · 请重新选择"});
        row.Menu.ItemsSource=items;
        row.Menu.SelectedItem=items.First(x=>x.Route==route);
        row.Model.Text=variant??"";
        row.Allow.IsChecked=row.Choice.Id>=0;
        DescribePartner(row);
      }
    }
    void ResetRolePanel(){
      imageMode.SelectedIndex=0;visionVariant.Text="";imageDraftApproval.IsChecked=false;
      foreach(var row in partnerRows){row.Menu.SelectedIndex=0;row.Model.Text="";row.Allow.IsChecked=false;DescribePartner(row);}
    }
    void SaveRolePanel(ModelProfile p){
      p.ReviewImageDrafts=imageDraftApproval.IsChecked==true&&partnerRows.Any(r=>r.Role==ModelRole.Review&&r.Choice?.Id>=0);
      p.NewAccount=p.Codex()&&separateSpace.IsChecked==true;
      void Save(ModelRole role,ProviderSettings.VisionChoice choice,TextBox variant,CheckBox approval){
        if(choice==null||choice.Id==-2)throw new InvalidOperationException("请重新选择图片处理方式或协作模型。");
        if(choice.Id<0){ProviderSettings.SetRole(p,role,choice.Route,null);return;}
        if(p.NewAccount)throw new InvalidOperationException("请先保存新的登录账号，再设置模型协作。");
        if(approval.IsChecked!=true)throw new InvalidOperationException("请确认所选模型的协作授权，或关闭相应角色。");
        string id=variant.Text.Trim();
        if(id=="")id=null;
        ProviderSettings.SetRole(p,role,ProviderSettings.Authorize(p,choice,role,id),id);
      }
      Save(ModelRole.Vision,ReaderSelection,visionVariant,ReaderApproval);
      foreach(var row in partnerRows)Save(row.Role,row.Choice,row.Model,row.Allow);
    }
  }
}
