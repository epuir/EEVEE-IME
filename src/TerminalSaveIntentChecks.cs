#if CHECK
namespace EeveeIme {
  internal static partial class Checks {
    static void CheckTerminalSaveIntent(){
      foreach(var prompt in new[]{
        "帮我保存脚本","保存为 .ps1","另存为文件","生成一个 ps1 文件","把这条命令保存到文件",
        "保存这个脚本到桌面","请把这段代码保存成一个 PowerShell 脚本文件","保存文件",
        "做个倒计时，顺便帮我保存为 demo.ps1","生成飘雪特效并保存为脚本",
        "帮我写一个倒计时保存为ps1","给我做个3D圣诞特效 保存为文件","把刚才的脚本保存下来",
        "帮我生成一个PS脚本文件","把这条终端命令保存到文件","save a .ps1 file",
        "save the script","Please save this as a .ps1 file.","Show the time and save as clock.ps1",
        "create a PowerShell script file","save this command to a file"})
        Assert(TerminalSaveIntent.Requested(prompt),"Script save opt-in: "+prompt);
      foreach(var prompt in new[]{
        null,"","做个倒计时","给我一个 PowerShell 脚本","生成一段脚本","输出一行文字",
        "不要保存脚本","帮我生成一个 ps1 文件，但不要保存","不保存，直接给我选项","只输出命令，并保存脚本",
        "请问怎么保存脚本","如果要保存文件我自己会说","举个示例，保存脚本","保存脚本吗？",
        "保存图片","保存桌面图标排布","保存这个脚本的输出结果","把日志保存到文件","保存脚本运行日志",
        "帮我保存一张图片","生成一个不用保存文件的倒计时","帮我生成一张图片保存为文件","帮我写个程序把日志保存为文件",
        "输出“保存脚本”","写一句话：请保存脚本","Write-Output '保存脚本'","echo 保存脚本",
        "[[EEVEE_PS1]]\n保存脚本","\u0060\u0060\u0060ps1\n# 保存脚本\n\u0060\u0060\u0060",
        "do not save the script","show an example, save the script","save script output to a file",
        "save the logs to a file","how to save this command","write a PowerShell script"})
        Assert(!TerminalSaveIntent.Requested(prompt),"No script save opt-in: "+prompt);
    }
  }
}
#endif
