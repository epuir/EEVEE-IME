using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
namespace EeveeIme{
 class Bench{
  static void Main(string[] args){
    try{
      Console.OutputEncoding=new System.Text.UTF8Encoding(false);
      var timer=Stopwatch.StartNew();
      using(var model=new Language()){
        Console.WriteLine("Load "+timer.ElapsedMilliseconds);
        foreach(string input in args){
          timer.Restart();
          string[] p=input.Split(':');
          var r=model.Decode(p[p.Length-1],p.Length>1?p[0]:"",input.StartsWith(":"),CancellationToken.None);
          Console.WriteLine(input+" "+timer.ElapsedMilliseconds+"ms  "+string.Join(" / ",r.GetRange(0,Math.Min(4,r.Count))));
        }
      }
    }catch(Exception e){Console.WriteLine(e.ToString());Environment.ExitCode=1;}
  }
 }
}
