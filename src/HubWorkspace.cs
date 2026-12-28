using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace EeveeIme {
  internal partial class PanelApp {
    System.Action OpenTaskMemory;
    void InitHubWorkspace(){
      var tabs=new[]{B("WorkspaceProjects"),B("WorkspaceTasks"),B("WorkspaceTopics"),B("WorkspaceExternal"),B("WorkspaceScope")};
      var panes=new[]{"WorkspaceProjectPane","WorkspaceTaskPane","WorkspaceTopicPane","WorkspaceExternalPane","WorkspaceScopePane"};
      var body=Get<ScrollViewer>("WorkspaceBody");
      int selected=-1;
      void Select(int next){
        if(next==selected)return;
        // Switching sections should keep drafts, but never leave a hidden
        // destructive action armed when the user comes back to the section.
        CancelProjectDelete();
        if(deleteId!=null){deleteId=null;B("WorkDelete").Content="删除任务";}
        if(forgetId!=null){forgetId=null;B("WorkForget").Content="清空对话";}
        if(topicDelete!=null){topicDelete=null;B("TopicDelete").Content="删除";}
        if(gitRemoving){
          gitRemoving=false;B("GitRemove").Content="删除";Label("GitNameNote").Text="";
        }
        selected=next;
        for(int i=0;i<tabs.Length;i++){
          bool active=i==next;
          tabs[i].Tag=active?"Selected":null;
          AutomationProperties.SetItemStatus(tabs[i],active?"已选择":"");
          Show(panes[i],active);
        }
        Show("WorkStatus",next!=0&&panes[next]!="WorkspaceExternalPane");
        Show("ExternalFooter",panes[next]=="WorkspaceExternalPane");
        body.ScrollToTop();
      }
      for(int i=0;i<tabs.Length;i++){
        int index=i;
        tabs[i].Click+=(s,e)=>Select(index);
        tabs[i].PreviewKeyDown+=(s,e)=>{
          if(Keyboard.Modifiers!=ModifierKeys.None||e.Key!=Key.Left&&e.Key!=Key.Right)return;
          int next=(index+(e.Key==Key.Right?1:-1)+tabs.Length)%tabs.Length;
          e.Handled=true;
          Select(next);
          tabs[next].Focus();
        };
      }
      Select(0);
      Get<ScrollViewer>("TasksPage").IsVisibleChanged+=(s,e)=>{
        if(!(bool)e.NewValue){CancelProjectDelete();return;}
        if(topicEdit==null){Select(0);body.ScrollToTop();}
      };
      OpenTaskMemory=()=>Select(1);
      On("WorkingManage",OpenTaskMemory);
      On("TopicCorrect",()=>{
        if(!Visible("WorkspaceTopicPane")||!Visible("TopicEditBox"))return;
        Get<TextBox>("TopicTitle").Focus();
        Get<StackPanel>("TopicEditBox").BringIntoView();
      });
    }
  }
}
