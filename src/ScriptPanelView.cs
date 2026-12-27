using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace EeveeIme {
  internal sealed partial class TerminalCenterView {
    // The running job owns the values. Refreshes of the task list must not
    // re-create a slider under the cursor or reset a different task's state.
    ScriptPanel currentPanel;
    Action readParameters;
    bool readingParameters;

    void ScrollPastChoice(object sender,MouseWheelEventArgs e){
      if(((ComboBox)sender).IsDropDownOpen)return;
      e.Handled=true;
      var scroll=Get<ScrollViewer>("Detail");
      scroll.ScrollToVerticalOffset(scroll.VerticalOffset-e.Delta*.4);
    }
    void ExpandCommand(bool expand){
      Get<Button>("ToggleCommand").Content=expand?"收起":"展开";
      Label("CurrentDirectory").Visibility=Get<TextBox>("CurrentCommand").Visibility=
        expand?Visibility.Visible:Visibility.Collapsed;
    }
    bool AcceptParameter(ScriptPanel panel)=>!closed&&!updating&&!readingParameters&&
      panel!=null&&panel==currentPanel&&!panel.Closed&&hub.PanelFor(selected)==panel&&
      page==Page.Current&&!examples&&renaming==null;

    void ResetParameters(){
      if(!AcceptParameter(currentPanel))return;
      hub.ResetParameters(selected,currentPanel);
      ReadParameters();
    }
    internal void RefreshValues(){
      if(closed)return;
      if(currentPanel!=null&&!currentPanel.Closed)ReadParameters();
      if(Visible&&page==Page.Current&&!examples)UpdateStatus();
    }
    void ReadParameters(){
      readingParameters=true;
      try{readParameters?.Invoke();}
      finally{readingParameters=false;}
    }
    void ShowParameters(ScriptPanel panel){
      if(panel?.Closed==true)panel=null;
      if(currentPanel==panel)return;
      currentPanel=panel;
      readParameters=null;
      var grid=Get<Grid>("ScriptRows");
      grid.Children.Clear();
      grid.RowDefinitions.Clear();
      Get<StackPanel>("ScriptTuning").Visibility=Get<Button>("ToggleCommand").Visibility=
        panel==null?Visibility.Collapsed:Visibility.Visible;
      ExpandCommand(panel==null);
      if(panel==null)return;

      UniformGrid pair=null;
      for(int i=0;i<panel.Items.Length;i++){
        var item=panel.Items[i];
        if(item.Kind=="toggle"&&pair!=null){
          pair.Children.Add(MakeToggle(panel,i));
          pair=null;
          continue;
        }
        pair=null;
        var row=new RowDefinition{Height=GridLength.Auto,MinHeight=item.Kind=="choice"||item.Kind=="color"?37:31};
        grid.RowDefinitions.Add(row);
        if(item.Kind=="toggle"){
          pair=new UniformGrid{Columns=2,Rows=1};
          pair.Children.Add(MakeToggle(panel,i));
          AddParameter(grid,pair,0,3);
          continue;
        }
        var label=new TextBlock{Text=item.Label,ToolTip=item.Label,TextTrimming=TextTrimming.CharacterEllipsis,
          Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center};
        AddParameter(grid,label,0);
        if(item.Kind=="range")MakeRange(grid,panel,i);
        else if(item.Kind=="choice")AddParameter(grid,MakeChoice(panel,i),1,2);
        else if(item.Kind=="color")AddParameter(grid,MakeTint(panel,i),1,2);
      }
      ReadParameters();
    }
    static void AddParameter(Grid grid,FrameworkElement control,int column,int span=1){
      Grid.SetColumn(control,column);
      Grid.SetColumnSpan(control,span);
      Grid.SetRow(control,grid.RowDefinitions.Count-1);
      grid.Children.Add(control);
    }
    void MakeRange(Grid grid,ScriptPanel panel,int i){
      var item=panel.Items[i];
      var slider=new Slider{Minimum=item.Min,Maximum=item.Max,TickFrequency=item.Step,
        SmallChange=item.Step,LargeChange=Math.Min(item.Step*10,item.Max-item.Min),
        VerticalAlignment=VerticalAlignment.Center,ToolTip=item.Label};
      AutomationProperties.SetName(slider,item.Label);
      var value=new TextBlock{Margin=new Thickness(8,0,0,0)};
      value.SetResourceReference(FrameworkElement.StyleProperty,"Value");
      AddParameter(grid,slider,1);
      AddParameter(grid,value,2);
      void DescribeValue()=>value.Text=panel.Value(i).ToString("0.######",CultureInfo.InvariantCulture);
      readParameters+=()=>{slider.Value=panel.Value(i);DescribeValue();};
      slider.ValueChanged+=(s,e)=>{
        if(!slider.IsVisible||!AcceptParameter(panel))return;
        hub.SetParameter(selected,panel,i,slider.Value);
        DescribeValue();
      };
    }
    CheckBox MakeToggle(ScriptPanel panel,int i){
      string name=panel.Items[i].Label;
      var check=new CheckBox{Content=new TextBlock{Text=name,TextTrimming=TextTrimming.CharacterEllipsis},
        Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center,ToolTip=name};
      AutomationProperties.SetName(check,name);
      readParameters+=()=>check.IsChecked=panel.Value(i)!=0;
      check.Click+=(s,e)=>{
        if(check.IsVisible&&AcceptParameter(panel))hub.SetParameter(selected,panel,i,check.IsChecked==true?1:0);
      };
      return check;
    }
    ComboBox MakeChoice(ScriptPanel panel,int i){
      var item=panel.Items[i];
      var combo=new ComboBox{ItemsSource=item.Options,MaxDropDownHeight=200,IsSynchronizedWithCurrentItem=false,
        VerticalAlignment=VerticalAlignment.Center};
      AutomationProperties.SetName(combo,item.Label);
      combo.PreviewMouseWheel+=ScrollPastChoice;
      readParameters+=()=>combo.SelectedIndex=(int)panel.Value(i);
      combo.SelectionChanged+=(s,e)=>{
        combo.ToolTip=combo.SelectedItem;
        if(combo.SelectedIndex>=0&&combo.IsVisible&&AcceptParameter(panel))hub.SetParameter(selected,panel,i,combo.SelectedIndex);
      };
      return combo;
    }
    Button MakeTint(ScriptPanel panel,int i){
      var swatch=new Rectangle{RadiusX=4,RadiusY=4,Width=16,Height=16,Margin=new Thickness(0,0,8,0)};
      swatch.SetResourceReference(Shape.StrokeProperty,"HubRule");
      var text=new TextBlock{VerticalAlignment=VerticalAlignment.Center};
      var button=new Button{Content=new StackPanel{Orientation=Orientation.Horizontal,Children={swatch,text}},
        Padding=new Thickness(10,5,10,5),ToolTip="选择颜色",HorizontalAlignment=HorizontalAlignment.Left,
        VerticalAlignment=VerticalAlignment.Center};
      button.SetResourceReference(Control.BackgroundProperty,"Wash");
      void ReadTint(){
        int rgb=(int)panel.Value(i);
        text.Text="#"+rgb.ToString("X6");
        swatch.Fill=new SolidColorBrush(Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
        AutomationProperties.SetName(button,panel.Items[i].Label+" "+text.Text);
      }
      readParameters+=ReadTint;
      button.Click+=(s,e)=>{
        if(!AcceptParameter(panel))return;
        var color=ChooseColor(text.Text);
        // The job may have ended while the system picker was open.
        if(color==null||!button.IsVisible||!AcceptParameter(panel))return;
        hub.SetParameter(selected,panel,i,Convert.ToInt32(color.Substring(1),16));
        ReadTint();
      };
      return button;
    }
  }
}
