using System;
using System.Globalization;
using System.Linq;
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
    ScriptPanel currentPanel,recordPanel;
    TaskIllustration illustration;
    Action readParameters,readRecordParameters;
    bool readingParameters;

    void ScrollPastChoice(object sender,MouseWheelEventArgs e){
      if(((ComboBox)sender).IsDropDownOpen)return;
      e.Handled=true;
      var scroll=Get<ScrollViewer>(page==Page.Current?"Detail":"RecordDetail");
      scroll.ScrollToVerticalOffset(scroll.VerticalOffset-e.Delta*.4);
    }
    bool AcceptParameter(ScriptPanel panel){
      if(closed||updating||readingParameters||panel==null||panel.Closed||examples||!CanNavigate)return false;
      if(panel==recordPanel)return !loadingRecords&&!libraryBusy&&(page==Page.Recent||page==Page.Favorites);
      return page==Page.Current&&panel==currentPanel&&hub.PanelFor(selected)==panel;
    }
    void SetParameter(ScriptPanel panel,int index,double value){
      if(panel==recordPanel){
        panel.Set(index,value);
        illustration?.Update(panel);
      }else hub.SetParameter(selected,panel,index,value);
    }

    void ResetParameters(ScriptPanel panel){
      if(!AcceptParameter(panel))return;
      if(panel==recordPanel){
        panel.Reset();
        illustration?.Update(panel);
      }else hub.ResetParameters(selected,panel);
      ReadParameters(panel);
    }
    internal void RefreshValues(){
      if(closed)return;
      if(currentPanel!=null&&!currentPanel.Closed)ReadParameters(currentPanel);
      if(Visible&&page==Page.Current&&!examples)UpdateStatus();
    }
    void BindParameter(ScriptPanel panel,Action read){
      if(panel==recordPanel)readRecordParameters+=read;
      else readParameters+=read;
    }
    void ReadParameters(ScriptPanel panel){
      readingParameters=true;
      try{(panel==recordPanel?readRecordParameters:readParameters)?.Invoke();}
      finally{readingParameters=false;}
    }
    // The draft only reads the parameter declaration. It never opens a
    // shared mapping, starts a job, or mutates a saved record.
    void LoadRecordPanel(EffectRecord row){
      recordPanel?.Dispose();
      recordPanel=null;
      readRecordParameters=null;
      if(row?.Script==true&&row.Origin!="CMD"){
        try{recordPanel=ScriptPanel.Parse(row.SavedBody??row.Command);}
        catch(InvalidOperationException){ /* Keep older commands available for inspection. */ }
      }
      illustration=TaskIllustration.Create(row,recordPanel);
      FitIllustration();
      Get<Border>("Illustration").Child=illustration;
      Get<Grid>("RecordArtwork").Visibility=illustration==null?Visibility.Collapsed:Visibility.Visible;
      BuildParameters(recordPanel,"Record");
    }
    void FitIllustration(){
      if(illustration==null)return;
      double height=Get<ScrollViewer>("RecordDetail").ActualHeight;
      illustration.Height=Math.Max(92,Math.Min(recordPanel?.Items.Length>4?106:176,height*.44));
    }
    double[] RecordValues(EffectRecord item){
      if(recordPanel==null||recordPanel.Closed||item==null||record?.Id!=item.Id||!record.Same(item))return null;
      var values=Enumerable.Range(0,recordPanel.Items.Length).Select(recordPanel.Value).ToArray();
      return values.Where((v,i)=>v!=recordPanel.Items[i].Default).Any()?values:null;
    }
    void ShowParameters(ScriptPanel panel){
      if(panel?.Closed==true)panel=null;
      if(currentPanel==panel)return;
      currentPanel=panel;
      readParameters=null;
      BuildParameters(panel,"Script");
    }
    void BuildParameters(ScriptPanel panel,string prefix){
      var grid=Get<Grid>(prefix+"Rows");
      grid.Children.Clear();
      grid.RowDefinitions.Clear();
      Get<StackPanel>(prefix+"Tuning").Visibility=panel==null?Visibility.Collapsed:Visibility.Visible;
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
      ReadParameters(panel);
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
      BindParameter(panel,()=>{slider.Value=panel.Value(i);DescribeValue();});
      slider.ValueChanged+=(s,e)=>{
        if(!slider.IsVisible||!AcceptParameter(panel))return;
        SetParameter(panel,i,slider.Value);
        DescribeValue();
      };
    }
    CheckBox MakeToggle(ScriptPanel panel,int i){
      string name=panel.Items[i].Label;
      var check=new CheckBox{Content=new TextBlock{Text=name,TextTrimming=TextTrimming.CharacterEllipsis},
        Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center,ToolTip=name};
      AutomationProperties.SetName(check,name);
      BindParameter(panel,()=>check.IsChecked=panel.Value(i)!=0);
      check.Click+=(s,e)=>{
        if(check.IsVisible&&AcceptParameter(panel))SetParameter(panel,i,check.IsChecked==true?1:0);
      };
      return check;
    }
    ComboBox MakeChoice(ScriptPanel panel,int i){
      var item=panel.Items[i];
      var combo=new ComboBox{ItemsSource=item.Options,MaxDropDownHeight=200,IsSynchronizedWithCurrentItem=false,
        VerticalAlignment=VerticalAlignment.Center};
      AutomationProperties.SetName(combo,item.Label);
      combo.PreviewMouseWheel+=ScrollPastChoice;
      BindParameter(panel,()=>combo.SelectedIndex=(int)panel.Value(i));
      combo.SelectionChanged+=(s,e)=>{
        combo.ToolTip=combo.SelectedItem;
        if(combo.SelectedIndex>=0&&combo.IsVisible&&AcceptParameter(panel))SetParameter(panel,i,combo.SelectedIndex);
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
      BindParameter(panel,ReadTint);
      button.Click+=(s,e)=>{
        if(!AcceptParameter(panel))return;
        var color=ChooseColor(text.Text);
        // The job may have ended while the system picker was open.
        if(color==null||!button.IsVisible||!AcceptParameter(panel))return;
        SetParameter(panel,i,Convert.ToInt32(color.Substring(1),16));
        ReadTint();
      };
      return button;
    }
  }
}
