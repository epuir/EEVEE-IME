using System;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Input;

namespace EeveeIme {
  internal partial class PanelApp {
    internal const int MinCommandLimit=512,MaxCommandLimit=TerminalCommand.Limit,DefaultCommandLimit=MaxCommandLimit;
    internal const int DirectCommandLimit=32000;
    volatile int commandLimit=DefaultCommandLimit;
    internal int CommandLimit=>commandLimit;
    static bool ValidCommandLimit(int n)=>n>=MinCommandLimit&&n<=MaxCommandLimit;
    internal static int ReadCommandLimit(object value)=>value is int n&&ValidCommandLimit(n)?n:DefaultCommandLimit;

    void InitCommandLength(){
      var input=Get<TextBox>("CommandLength");
      var hint=Label("CommandLengthHint");
      string Current()=>commandLimit.ToString(CultureInfo.InvariantCulture);
      void Describe(){
        hint.Text="终端任务 "+Current()+" 字符"+(commandLimit>DirectCommandLimit?"，Cocos 最多 32000":"")+
          (commandLimit>TerminalCommand.CmdLine?"，CMD 单行最多 8191":"");
      }
      void Save(int next){
        try{
          if(next!=commandLimit){
#if !CHECK
            using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
              options.SetValue("CommandLimit",next);
#endif
            commandLimit=next;
          }
          input.Text=Current();
          Describe();
        }catch(Exception ex)when(ex is UnauthorizedAccessException||ex is System.IO.IOException||
                                 ex is System.Security.SecurityException||ex is InvalidOperationException){
          input.Text=Current();
          hint.Text="保存失败，仍使用 "+Current()+" 字符";
        }
      }
      // Commit a completed value. Typing 12000 should never transiently set
      // the cap to 1200 while a command is being prepared on another thread.
      void Commit(){
        if(input.Text==Current())return;
        if(int.TryParse(input.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out var next)&&ValidCommandLimit(next)){
          Save(next);return;
        }
        input.Text=Current();
        hint.Text="请输入 512 至 200000 的整数，已保留原值";
      }
      input.Text=Current();
      Describe();
      input.TextChanged+=(s,e)=>hint.Text="512 至 200000，按回车或移开焦点保存";
      input.LostKeyboardFocus+=(s,e)=>Commit();
      input.PreviewKeyDown+=(s,e)=>{
        if(e.Key!=Key.Return)return;
        e.Handled=true;
        Commit();
        input.SelectAll();
      };
      On("ResetCommandLength",()=>Save(DefaultCommandLimit));
    }
  }
}
