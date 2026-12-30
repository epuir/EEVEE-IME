using System;
using System.Drawing;
using Forms=System.Windows.Forms;
#if CHECK
using System.Linq;
#endif

namespace EeveeIme {
  internal partial class PanelApp {
    void ExitFromTray(){
      if(LongResultWindow.InUse){
        desktopNotice=null;
        tray.ShowBalloonTip(3500,"EEVEE 仍在运行","长结果仅保留在预览窗口中，请先复制所需内容并关闭预览。",Forms.ToolTipIcon.Info);
        return;
      }
      QuitPanel();
    }

    // The six right-click entries expose the two command views directly.
    // Left click still follows the user's chosen landing page.
    sealed class TrayMenu:Forms.ContextMenuStrip {
      readonly PanelApp app;
      readonly Forms.ToolStripMenuItem command,current,input,workspace;
      readonly Forms.ToolStripDropDownMenu tools,settings;
      internal TrayMenu(PanelApp owner){
        app=owner;
        ShowImageMargin=false;
        command=Add(this,"指令中心",app.OpenDesktopCommand);
        current=Add(this,"当前任务",app.RevealTerminal);
        Add(this,"新建 AI 对话",app.NewDiscussion);
        Items.Add(new Forms.ToolStripSeparator());
        tools=Group("更多工具");
        input=Add(tools,"输入面板",()=>{
          if(!app.Window.IsVisible)app.target=app.commandTarget=null;
          app.compactInput=true;
          app.Display();
        });
        Add(tools,"伊布小屋",()=>app.OpenCenter("HomePage"));
        workspace=Add(tools,"工作空间",app.OpenTasks);
        Add(tools,"继续最近的任务问答",app.ResumeLatest);
        Add(tools,"伊布记忆",()=>app.OpenCenter("MemoryPage"));
        Add(tools,"网站管理",app.OpenWebsites);
        settings=Group("设置与帮助");
        Add(settings,"输入设置",()=>app.OpenCenter("InputPage"));
        Add(settings,"AI 能力",app.OpenSettings);
        Add(settings,"外观",()=>app.OpenCenter("SkinPage"));
        Add(settings,"通用设置",()=>app.OpenCenter("GeneralPage"));
        Add(settings,"个人词库",()=>app.OpenCenter("DictionaryPage"));
        settings.Items.Add(new Forms.ToolStripSeparator());
        Add(settings,"学习中心",()=>app.OpenCenter("LearningPage"));
        Add(settings,"使用帮助",()=>app.OpenCenter("HelpPage"));
        Items.Add(new Forms.ToolStripSeparator());
        Add(this,"退出",app.ExitFromTray);
        Opening+=(s,e)=>Prepare(app.effects.RunningCount,SkinUI.Current,Forms.SystemInformation.HighContrast);
      }
      static Forms.ToolStripMenuItem Add(Forms.ToolStripDropDownMenu menu,string title,Action open){
        var item=new Forms.ToolStripMenuItem(title,null,(s,e)=>open());
        menu.Items.Add(item);
        return item;
      }
      Forms.ToolStripDropDownMenu Group(string title){
        var group=new Forms.ToolStripMenuItem(title);
        Items.Add(group);
        var menu=(Forms.ToolStripDropDownMenu)group.DropDown;
        menu.ShowImageMargin=false;
        return menu;
      }
      internal void Prepare(int count,SkinCatalog skin,bool highContrast){
        // Display bindings only. RegisterHotKey still owns the global actions.
        current.Text=count>0?"当前任务  ·  "+count+" 项运行中":"当前任务";
        command.ShortcutKeyDisplayString=app.GlobalHint("DesktopCommand");
        current.ShortcutKeyDisplayString=app.GlobalHint("Terminal");
        input.ShortcutKeyDisplayString=app.GlobalHint("Panel");
        workspace.ShortcutKeyDisplayString=app.GlobalHint("Tasks");
        Forms.ToolStripRenderer renderer=highContrast?(Forms.ToolStripRenderer)new Forms.ToolStripSystemRenderer():new TrayRenderer(skin);
        foreach(var menu in new Forms.ToolStripDropDownMenu[]{this,tools,settings}){
          menu.BackColor=highContrast?SystemColors.Menu:Rgb(skin.Paper);
          menu.ForeColor=highContrast?SystemColors.MenuText:Rgb(skin.Ink);
          menu.Renderer=renderer;
        }
      }
      internal static Color Rgb(System.Windows.Media.Color c)=>Color.FromArgb(c.R,c.G,c.B);
      sealed class TrayRenderer:Forms.ToolStripRenderer {
        readonly SkinCatalog skin;
        internal TrayRenderer(SkinCatalog skin){this.skin=skin;}
        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e){
          using(var brush=new SolidBrush(Rgb(skin.Paper)))e.Graphics.FillRectangle(brush,e.AffectedBounds);
        }
        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e){
          using(var pen=new Pen(Rgb(skin.Border)))e.Graphics.DrawRectangle(pen,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
        }
        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e){
          using(var brush=new SolidBrush(Rgb(e.Item.Selected||e.Item.Pressed?skin.Selected:skin.Paper)))
            e.Graphics.FillRectangle(brush,0,0,e.Item.Width,e.Item.Height);
        }
        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e){
          if(e.Item.Enabled)e.TextColor=Rgb(skin.Ink);
          base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e){
          e.ArrowColor=Rgb(skin.Ink);
          base.OnRenderArrow(e);
        }
        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e){
          int y=e.Item.Height/2;
          using(var pen=new Pen(Rgb(skin.Soft)))e.Graphics.DrawLine(pen,6,y,e.Item.Width-6,y);
        }
      }
    }

#if CHECK
    internal void CheckTrayMenu(Action<bool,string> check){
      using(var menu=new TrayMenu(this)){
        var root=menu.Items.OfType<Forms.ToolStripMenuItem>().ToArray();
        var groups=root.Where(x=>x.HasDropDownItems).Select(x=>x.DropDown).ToArray();
        var leaves=root.Where(x=>!x.HasDropDownItems).Concat(groups.SelectMany(g=>g.Items.OfType<Forms.ToolStripMenuItem>())).ToArray();
        check(root.Length==6&&groups.Length==2&&leaves.All(i=>!i.HasDropDownItems)&&
          new[]{"指令中心","当前任务","新建 AI 对话","输入面板","伊布小屋","工作空间","继续最近的任务问答","伊布记忆","网站管理",
            "输入设置","AI 能力","外观","通用设置","个人词库","学习中心","使用帮助","退出"}.OrderBy(s=>s).SequenceEqual(leaves.Select(x=>x.Text).OrderBy(s=>s)),
          "Tray: six primary entries and all shortcuts at most one level deep");
        menu.Prepare(3,SkinCatalog.Get(5,true),false);
        check(root[1].Text.Contains("3 项运行中")&&root[0].ShortcutKeyDisplayString==GlobalHint("DesktopCommand")&&
          root[1].ShortcutKeyDisplayString==GlobalHint("Terminal")&&leaves.Single(x=>x.Text=="工作空间").ShortcutKeyDisplayString==GlobalHint("Tasks")&&
          leaves.Single(x=>x.Text=="输入面板").ShortcutKeyDisplayString==GlobalHint("Panel"),
          "Tray: live task count and custom bindings follow the original actions");
        foreach(var skin in new[]{SkinCatalog.Get(5,true),SkinCatalog.Get(0)}){
          menu.Prepare(0,skin,false);
          check(root[1].Text=="当前任务"&&groups.Concat(new Forms.ToolStripDropDown[]{menu}).All(g=>
            g.BackColor==TrayMenu.Rgb(skin.Paper)&&g.ForeColor==TrayMenu.Rgb(skin.Ink)),
            "Tray: current skin reaches both submenus and clears stale running count");
        }
        menu.Prepare(0,SkinUI.Current,true);
        check(menu.Renderer is Forms.ToolStripSystemRenderer&&groups.All(g=>g.Renderer is Forms.ToolStripSystemRenderer),
          "Tray: system high contrast overrides custom colors");
      }
    }
#endif
  }
}
