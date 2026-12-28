using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace EeveeIme {
  // Inspect only syntax in literal Add-Type sources. A string, comment, or
  // P/Invoke declaration cannot stand in for actually setting a window property.
  internal static class EffectCSharp {
    sealed class Visual {
      internal bool Wpf,KeySet,Alpha,Borderless,Background,Invisible,Child,Fill;
      internal string Back="default",Key,Clear,Ink;

      // Track direct assignments in source order. Reading the current BackColor
      // copies its value; a later assignment does not update TransparencyKey.
      internal void Assign(string name,ExpressionSyntax value){
        switch(name){
          case "BackColor":Back=Color(value);break;
          case "TransparencyKey":KeySet=true;Key=Color(value);break;
          case "Dock":Fill=Last(value)=="Fill";break;
          case "ForeColor":Ink=Color(value);break;
          case "WindowStyle":Borderless=Last(value)=="None";break;
          case "AllowsTransparency":Alpha=!value.IsKind(SyntaxKind.FalseLiteralExpression);break;
          case "Background":
            Background=value.IsKind(SyntaxKind.NullLiteralExpression)||Last(value)=="Transparent"||
              !(value is MemberAccessExpressionSyntax brush&&Last(brush.Expression)=="Brushes");
            break;
          case "Opacity":Invisible=Zero(value);break;
        }
      }
      internal string Color(ExpressionSyntax value){
        if(Last(value)=="BackColor")return Child?null:Back;
        if(Last(value)=="TransparencyKey")return Child?null:Key;
        if(value is MemberAccessExpressionSyntax member&&Last(member.Expression)=="Color"){
          var color=System.Drawing.Color.FromName(Last(member));
          if(color.IsKnownColor)return color.ToArgb().ToString();
        }
        if(value is InvocationExpressionSyntax invocation&&invocation.Expression is MemberAccessExpressionSyntax method&&
           Last(method.Expression)=="Color"&&Last(method)=="FromArgb"){
          var args=invocation.ArgumentList.Arguments;
          if(args.Count==3||args.Count==4){
            int argb=args.Count==3?255:0;
            foreach(var arg in args){
              if(arg.NameColon!=null||!(arg.Expression is LiteralExpressionSyntax part)||
                 !(part.Token.Value is int channel)||channel<0||channel>255)return null;
              argb=(argb<<8)|channel;
            }
            return argb.ToString();
          }
        }
        // Dynamic expressions such as a user-selected color are not constants.
        return null;
      }
      internal string Problem(bool transparent,bool animated){
        if(Invisible&&!animated)return "C# 窗口透明度为零，整个特效不可见。请只让背景透明。";
        if(!transparent)return null;
        if(Wpf)return Alpha&&Background&&Borderless?null:
          "WPF 特效窗口需要 WindowStyle.None、AllowsTransparency=true 和透明 Background。";
        if(!KeySet)return "C# 特效窗体缺少透明色。请在显示前设置 BackColor 和相同的 TransparencyKey。";
        if(Key!=null&&Back!=null&&Key!=Back)
          return "C# 窗体的透明色和背景色不一致。请先设置 BackColor，再设置 TransparencyKey=BackColor。";
        if(Key!=null&&Clear!=null&&Key!=Clear)
          return "C# 绘制时用不透明颜色覆盖了窗体。请用与 TransparencyKey 相同的背景色清屏。";
        return null;
      }
    }
    static string Last(SyntaxNode node)=>node.GetLastToken().ValueText;
    static bool Zero(ExpressionSyntax value)=>value is LiteralExpressionSyntax literal&&
      literal.IsKind(SyntaxKind.NumericLiteralExpression)&&Convert.ToDouble(literal.Token.Value)==0;

    internal static string Check(string source,bool transparent,bool countdown,CancellationToken ct,out bool surface){
      ct.ThrowIfCancellationRequested();
      var root=CSharpSyntaxTree.ParseText(source,cancellationToken:ct).GetRoot(ct);
      var objects=new Dictionary<string,Visual>(StringComparer.Ordinal);
      var initializers=new Dictionary<SyntaxNode,Visual>();
      var classes=new Dictionary<ClassDeclarationSyntax,Visual>();
      bool controls=false,attached=false,draw=false,layered=false,tick=false,started=false,closed=false,animated=false;
      foreach(var node in root.DescendantNodes()){
        ct.ThrowIfCancellationRequested();
        if(node is ClassDeclarationSyntax cls&&cls.BaseList!=null){
          foreach(var parent in cls.BaseList.Types){
            var type=Last(parent.Type);
            if(type=="Form"||type=="Window")classes[cls]=new Visual{Wpf=type=="Window"};
          }
        }else if(node is ObjectCreationExpressionSyntax obj){
          string type=Last(obj.Type);
          bool child=type=="Label"||type=="TextBlock"||type=="PictureBox"||type=="Canvas"||type=="Panel";
          if(child)controls=true;
          if(type!="Form"&&type!="Window"&&!child)continue;
          var window=new Visual{Wpf=type=="Window",Child=child};
          if(obj.Initializer!=null)initializers[obj.Initializer]=window;
          var name=obj.Parent?.Parent is VariableDeclaratorSyntax variable?variable.Identifier.ValueText:
            obj.Parent is AssignmentExpressionSyntax set?Last(set.Left):"@"+obj.SpanStart;
          objects[name]=window;
        }else if(node is AssignmentExpressionSyntax assignment){
          var name=Last(assignment.Left);
          if(assignment.IsKind(SyntaxKind.AddAssignmentExpression)){
            if(name=="Tick")tick=true;
            if(name=="Paint"||name=="Rendering")draw=true;
            continue;
          }
          if(!assignment.IsKind(SyntaxKind.SimpleAssignmentExpression))continue;
          var value=assignment.Right;
          if((name=="Enabled"||name=="IsEnabled")&&!value.IsKind(SyntaxKind.FalseLiteralExpression))started=true;
          if(name=="DialogResult")closed=true;
          if((name=="Content"||name=="Child"||name=="Parent"||name=="BackgroundImage")&&
             !value.IsKind(SyntaxKind.NullLiteralExpression))attached=true;
          if(name!="BackColor"&&name!="TransparencyKey"&&name!="WindowStyle"&&name!="AllowsTransparency"&&
             name!="Background"&&name!="Opacity"&&name!="Dock"&&name!="ForeColor")continue;
          while(value is AssignmentExpressionSyntax chain){ct.ThrowIfCancellationRequested();value=chain.Right;}
          var target=(assignment.Left as MemberAccessExpressionSyntax)?.Expression;
          Visual w=null;
          if(target!=null&&!(target is ThisExpressionSyntax||target is BaseExpressionSyntax))
            objects.TryGetValue(Last(target),out w);
          else if(assignment.Parent is InitializerExpressionSyntax initializer)
            initializers.TryGetValue(initializer,out w);
          else if(assignment.FirstAncestorOrSelf<ClassDeclarationSyntax>() is ClassDeclarationSyntax owner)
            classes.TryGetValue(owner,out w);
          w?.Assign(name,value);
        }else if(node is InvocationExpressionSyntax call){
          var name=Last(call.Expression);
          var target=(call.Expression as MemberAccessExpressionSyntax)?.Expression;
          if(name=="UpdateLayeredWindow"||name=="UpdateLayeredWindowIndirect"||name=="SetLayeredWindowAttributes")layered=true;
          if(name=="Start")started=true;
          if(name=="BeginAnimation"||name=="BeginStoryboard")animated=true;
          if(name=="Close"||name=="Shutdown"||name=="Exit"||name=="ExitThread")closed=true;
          if(name=="InitializeComponent"||name=="AddChild"||(name=="Add"||name=="AddRange")&&target!=null&&
             (Last(target)=="Controls"||Last(target)=="Children"))attached=true;
          if(name.StartsWith("Draw",StringComparison.Ordinal)||name.StartsWith("Fill",StringComparison.Ordinal)||
             name=="BitBlt"||name=="StretchBlt"||name=="SetPixel")draw=true;
          if(name=="Clear"&&target!=null&&Last(target)=="Graphics"&&call.ArgumentList.Arguments.Count==1&&
             call.FirstAncestorOrSelf<ClassDeclarationSyntax>() is ClassDeclarationSyntax form&&classes.TryGetValue(form,out var window))
            window.Clear=window.Color(call.ArgumentList.Arguments[0].Expression);
        }
      }
      var windows=classes.Values.Concat(objects.Values.Where(o=>!o.Child)).ToArray();
      surface=layered||windows.Length!=0;
      if(!surface)return null;
      if(!layered){
        foreach(var w in windows){
          var problem=w.Problem(transparent,animated);
          if(problem!=null)return problem;
        }
        if(!draw&&!attached)return controls?
          "C# 已创建显示控件但未放入窗口。请用 Controls.Add 或 Content 挂载控件。":
          "C# 特效窗口没有可见内容，请挂载显示控件或实现实际绘制。";
        // Only compare literal colors with one unambiguous owner. A label
        // using the parent's BackColor or a dynamic brush is left alone.
        if(transparent&&windows.Length==1&&!windows[0].Wpf&&windows[0].Key!=null){
          foreach(var child in objects.Values.Where(o=>o.Child)){
            if(child.Fill&&child.Back!=null&&child.Back!="default"&&child.Back!=windows[0].Key&&
               child.Back!=System.Drawing.Color.Transparent.ToArgb().ToString())
              return "C# 铺满窗体的控件有不透明底色，请使用透明背景或相同的窗体透明色。";
            if(child.Ink==windows[0].Key)return "C# 文字颜色与窗体透明色相同，请更换文字颜色。";
          }
        }
      }
      if(tick&&!started)return "C# 已设置 Tick 但没有启动计时器，请调用 Start() 或启用计时器。";
      if(countdown&&tick&&!closed)return "C# 倒计时缺少结束动作，请在归零时停止计时器并关闭窗口。";
      return null;
    }
  }
}
