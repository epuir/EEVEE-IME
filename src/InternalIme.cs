using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace EeveeIme {
  // TSF sees one HWND for the entire WPF window. Opt in individual text
  // boxes, never the whole panel (which has its own raw pinyin editor).
  internal sealed class InternalIme {
    const string Marker="EEVEE.Discussion.Input.v1";
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool SetProp(IntPtr hwnd,string name,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr RemoveProp(IntPtr hwnd,string name);
    static readonly DependencyProperty Allowed=DependencyProperty.RegisterAttached(
      "Allowed",typeof(bool),typeof(InternalIme),new PropertyMetadata(false));
    static readonly DependencyPropertyDescriptor ReadOnly=DependencyPropertyDescriptor.FromProperty(
      TextBox.IsReadOnlyProperty,typeof(TextBox));
    static readonly DependencyPropertyDescriptor ImeEnabled=DependencyPropertyDescriptor.FromProperty(
      InputMethod.IsInputMethodEnabledProperty,typeof(TextBox));
    internal static void Allow(TextBox box)=>box.SetValue(Allowed,true);
    internal static bool Eligible(Window window,TextBox box)=>box!=null&&(bool)box.GetValue(Allowed)&&
      Window.GetWindow(box)==window&&box.IsVisible&&box.IsEnabled&&!box.IsReadOnly&&InputMethod.GetIsInputMethodEnabled(box);

    readonly Window window;
    TextBox editor;
    IntPtr marked;
    internal InternalIme(Window window){
      this.window=window;
      window.AddHandler(Keyboard.GotKeyboardFocusEvent,new KeyboardFocusChangedEventHandler((s,e)=>Focus()),true);
      window.AddHandler(Keyboard.LostKeyboardFocusEvent,new KeyboardFocusChangedEventHandler((s,e)=>Track(null)),true);
      window.Activated+=(s,e)=>Focus();
      window.Deactivated+=(s,e)=>Track(null);
      window.Closed+=(s,e)=>Track(null);
    }
    void Focus(){
      var box=Keyboard.FocusedElement as TextBox;
      Track(window.IsActive&&box!=null&&box.IsKeyboardFocused&&(bool)box.GetValue(Allowed)&&
        Window.GetWindow(box)==window?box:null);
    }
    void Track(TextBox next){
      if(next!=editor){
        if(editor!=null){
          editor.IsVisibleChanged-=Changed;
          editor.IsEnabledChanged-=Changed;
          editor.Unloaded-=Unloaded;
          ReadOnly.RemoveValueChanged(editor,Refresh);
          ImeEnabled.RemoveValueChanged(editor,Refresh);
        }
        editor=next;
        if(editor!=null){
          editor.IsVisibleChanged+=Changed;
          editor.IsEnabledChanged+=Changed;
          editor.Unloaded+=Unloaded;
          ReadOnly.AddValueChanged(editor,Refresh);
          ImeEnabled.AddValueChanged(editor,Refresh);
        }
      }
      Refresh(null,EventArgs.Empty);
    }
    void Changed(object sender,DependencyPropertyChangedEventArgs e)=>Refresh(sender,EventArgs.Empty);
    void Unloaded(object sender,RoutedEventArgs e)=>Track(null);
    void Refresh(object sender,EventArgs e){
      if(Eligible(window,editor)){
        if(marked!=IntPtr.Zero)return;
        var hwnd=new WindowInteropHelper(window).Handle;
        if(hwnd!=IntPtr.Zero&&SetProp(hwnd,Marker,hwnd))marked=hwnd;
      }else if(marked!=IntPtr.Zero){
        RemoveProp(marked,Marker);
        marked=IntPtr.Zero;
      }
    }
  }
}
