#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckMacDialog(){
      const string source="Write-Output 'Hello Mac'",zsh="#!/bin/zsh\nprint 'Hello Mac'\n";
      var previous=SkinUI.Current;
      using var service=new ModelService(new GenerationFixture());
      var model=ModelProfile.Preset(ModelProfile.CodexId);
      var owner=new Window{FontFamily=panel.Window.FontFamily};
      foreach(var key in new object[]{typeof(Button),"primary","field",typeof(CheckBox),typeof(ScrollBar)})
        if(panel.Window.TryFindResource(key) is Style style)owner.Resources[key]=style;
      MacScriptConversion.Attach(owner,service,()=>model);
      bool allow=false;
      int sent=0,asked=0;
      service.TestCodex=(rules,body,image,ct,lines)=>{sent++;return Task.FromResult(zsh);};
      TaskExportDialog.TestMacConsent=name=>{asked++;return allow;};
      Window dialog=null;
      IEnumerable<FrameworkElement> Elements(DependencyObject parent){
        if(parent is FrameworkElement element)yield return element;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
          foreach(var item in Elements(VisualTreeHelper.GetChild(parent,i)))yield return item;
      }
      T Find<T>(string name)where T:FrameworkElement=>Elements(dialog).OfType<T>().Single(e=>e.Name==name);
      Button Save()=>Find<Button>("Export");
      void Tap(string name){
        Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));dialog.UpdateLayout();
      }
      async Task Open(string code,string name){
        dialog=TaskExportDialog.Create(owner,new TaskExport(EffectRecord.Program("Windows PowerShell",code,name)));
        dialog.WindowStartupLocation=WindowStartupLocation.Manual;
        dialog.Left=-3550;dialog.Top=-1600;dialog.ShowActivated=false;
        dialog.Show();await Task.Delay(70);dialog.UpdateLayout();
        Tap("TargetMac");
      }
      void Snapshot(string name){
        var image=new RenderTargetBitmap((int)dialog.ActualWidth,(int)dialog.ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render(dialog);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        using(var file=File.Create(Path.Combine(where,"mac-export-"+name+".png")))png.Save(file);
      }
      try{
        owner.WindowStartupLocation=WindowStartupLocation.Manual;
        owner.Left=-3550;owner.Top=-1600;owner.ShowActivated=false;owner.Show();
        SkinUI.Apply(5,true);
        await Open(source,"在终端显示一句话");
        var text=Find<TextBox>("ExportSource");var check=Find<CheckBox>("MacReviewed");
        Assert(text.Text==source&&text.IsReadOnly&&Save().IsEnabled&&asked==0&&sent==0&&!check.IsVisible,
          "Mac UI: no implicit send or implicit review");
        Snapshot("source");
        Tap("Export");
        Assert(asked==1&&sent==0&&text.Text==source,"Mac UI: declining sends nothing");
        allow=true;
        async Task Convert(){
          Tap("Export");
          for(int i=0;i<80&&!check.IsVisible;i++)await Task.Delay(20);
          dialog.UpdateLayout();
        }
        await Convert();
        Assert(asked==2&&sent==1&&check.IsVisible&&!Save().IsEnabled&&text.Text==zsh&&text.IsReadOnly,
          "Mac UI: conversion displays the exact result and requires review");
        Snapshot("review");
        check.IsChecked=true;
        Assert(Save().IsEnabled,"Mac UI: review enables zip export");
        Tap("TargetWindows");
        Assert(!check.IsVisible&&text.Text==source&&Find<Button>("SaveApplication").IsVisible,
          "Mac UI: Windows formats retain their own original source");
        Tap("TargetMac");Tap("ReviewOriginal");
        Assert(text.Text==source&&!check.IsVisible&&sent==1,"Mac UI: original and result are separate");
        Tap("ReviewMac");
        Assert(text.Text==zsh&&check.IsVisible&&sent==1,"Mac UI: reviewing again does not send");
        Tap("ReviewOriginal");await Convert();
        Assert(!Save().IsEnabled&&check.IsChecked==false&&sent==2,"Mac UI: reconversion clears approval");
        dialog.Close();
        await Open("$password='offline-secret'","安全检查");
        Assert(!Save().IsEnabled&&sent==2,"Mac UI: sensitive script blocked before transmission");
        dialog.Close();
        var path=Environment.GetEnvironmentVariable("EEVEE_CHECK_EYE_SOURCE");
        if(!string.IsNullOrEmpty(path)){
          model=null;
          await Open(File.ReadAllText(path),"开启护眼模式");
          Assert(Find<Border>("MacEyePreview").IsVisible&&Save().IsEnabled&&!Find<TextBox>("ExportSource").IsVisible&&
            !Find<CheckBox>("MacReviewed").IsVisible&&sent==2,"Mac UI: local native export without model");
          Snapshot("native");
        }
      }finally{
        TaskExportDialog.TestMacConsent=null;
        if(dialog?.IsVisible==true)dialog.Close();
        owner.Close();SkinUI.Apply(previous.Id,previous.Dark);
      }
    }
  }
}
#endif
