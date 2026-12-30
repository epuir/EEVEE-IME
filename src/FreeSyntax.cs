using System;
using System.Collections.Generic;
using Esprima;
using Esprima.Ast;

namespace EeveeIme {
  internal sealed partial class SceneProgram {
    // Esprima belongs to the editor only. Exported players parse the same
    // strict-mode code with the built-in runtime on explicit launch.
    static partial void CheckJavaScript(string source){
      try{
        const string prefix="\"use strict\";";
        var tree=new JavaScriptParser(new ParserOptions{Tolerant=false,RegExpParseMode=RegExpParseMode.Validate})
          .ParseScript(prefix+source);
        int draws=0;
        foreach(var statement in tree.Body){
          if(statement is FunctionDeclaration fn&&fn.Id?.Name=="draw"){
            if(fn.Async||fn.Generator)throw Error("draw 必须是普通同步函数。");
            draws++;
          }
        }
        if(draws!=1)throw Error("请在顶层声明一个 function draw(g,t,dt,w,h,p,s,mouse)。");
        var stack=new Stack<Node>();
        stack.Push(tree);
        while(stack.Count>0){
          var node=stack.Pop();
          if(node is ImportExpression||node is AwaitExpression||
             node is Identifier id&&(id.Name=="eval"||id.Name=="Function"||id.Name=="Atomics"))
            throw Error("自由程序不支持模块、异步操作、动态执行代码或 Atomics。");
          foreach(var child in node.ChildNodes)stack.Push(child);
        }
      }catch(ParserException e){throw Error("JavaScript 第 "+Math.Max(1,e.Column-13)+" 列 "+e.Description);}
      catch(InsufficientExecutionStackException){throw Error("JavaScript 嵌套过深。");}
    }
  }
}
