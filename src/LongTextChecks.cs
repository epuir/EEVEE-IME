#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<Discussion> LongTurn(Discussion previous,string prompt)=>Discuss(previous,prompt,CancellationToken.None);
  }
  internal static partial class Checks {
    static async Task CheckLongText(ModelService model){
      var ct=CancellationToken.None;
      string tabbed="  test\r\n\treturn 42;\n"+new string('甲',Writing.Limit-20);
      string wire="i\t"+tabbed.Replace('\t','\v')+"\t\ts";
      Assert(tabbed.Length==Writing.Limit&&Writing.TryParse(wire,out string txt,out _,out _,nativeText:true)&&txt==tabbed&&
        !Writing.TryParse(wire,out _,out _,out _),"Long text: 200,000 native characters with CRLF and tabs");
      string article=new string('文',11999)+"🧡\r\n\t"+new string('Z',13000)+"END";
      var input=new LongText(article);
      string role="",body="";
      input.Attach(ref role,ref body,12,null);
      Assert(body.Contains("🧡\r\n\t")&&body.Contains("END")&&body.Contains("区间 [0,11999)")&&
        body.Length<article.Length+500,"Long text: medium pasted code sent in full sections without breaking surrogate pairs");
      string Read(LongText doc,int id,int offset)=>doc.Call("eevee_read_text",
        new Dictionary<string,object>{{"document",id},{"offset",offset}},ct);
      string Find(LongText doc,int id,string query)=>doc.Call("eevee_search_text",
        new Dictionary<string,object>{{"document",id},{"query",query}},ct);
      var fullDraft=new LongText(tabbed);
      var all=new StringBuilder();
      while(all.Length<tabbed.Length){
        string block=Read(fullDraft,1,all.Length);
        if(!block.Contains("\n"))break;
        all.Append(block.Substring(block.IndexOf('\n')+1));
      }
      Assert(all.ToString()==tabbed,"Long text: one tool budget can read the entire 200,000-unit draft");
      var copy=new StringBuilder();
      while(copy.Length<article.Length){
        string chunk=Read(input,1,copy.Length);
        if(!chunk.Contains("\n"))break;
        copy.Append(chunk.Substring(chunk.IndexOf('\n')+1));
      }
      Assert(copy.ToString()==article&&Read(input,0,0).Contains("无效")&&Read(input,1,-1).Contains("超出")&&
        Find(input,1,".*").Contains("没有更多"),"Long text: lossless paging and literal search only");
      var full=new LongText("",new[]{new ChatAttachment("limit.txt",new string('界',LongText.MaxChars))});
      Assert(full.Original.EndsWith("界"),"Long text: attachment metadata does not consume the input budget");
      bool refused=false;
      try{new LongText("多",new[]{new ChatAttachment("limit.txt",new string('界',LongText.MaxChars))});}
      catch(InvalidOperationException){refused=true;}
      Assert(refused,"Long text: rejects the entire over-budget message without silent truncation");
      var saved=panel.taskBook;
      var mock=model.TestCodex;
      using(var book=new TaskBook(Path.Combine(folder,"long-text"),null,(r,t,c)=>Task.FromResult("1|演示|检查代码"))){
        try{
          panel.taskBook=book;
          string js=new string('a',55000)+"\n\tfunction insideTarget(){return 29;}\n"+new string('b',55000)+"\n<script>tailMarker()</script>";
          string answer="关键点\n\t"+new string('段',8501)+"\n回答完毕";
          string sent="",status="",partial="";
          int count=0;
          model.TestCodex=(r,t,img,c,p)=>{
            count++;sent=t;
            model.TestStream?.Invoke("正文\n[[EEVEE_CHOICES]]");
            return Task.FromResult(answer);
          };
          Discussion Room()=>new Discussion{App=AppScope.Panel,Owner="panel",Id=""};
          var start=Room();
          start.Documents=new[]{new ChatAttachment(@"X:\private\example.html",js)};
          start.StreamText=x=>partial=x;start.ContextStatus=x=>status=x;
          var first=await panel.LongTurn(start,"请检查脚本\r\n\t尤其是结束部分");
          Assert(first.Id.Length==32&&first.Answer==answer&&first.Documents==null&&partial=="正文\n"&&status.Contains("直送")&&
            sent.Contains("\r\n\t尤其")&&!sent.Contains("private")&&sent.Contains("example.html")&&sent.Contains("tailMarker")&&
            !sent.Contains("insideTarget")&&model.TestSearch==null&&model.TestDocuments!=null&&
            Find(model.TestDocuments,1,"insideTarget").Contains("return 29;")&&status.Contains("调阅"),
            "Long text: chat transports code as a request-scoped document, streams and preserves an 8,500+ character answer");
          answer="结尾是 tailMarker。";
          var second=await panel.LongTurn(first,"再看看中间和最后");
          Assert(second.Id.Length==32&&model.TestDocuments!=null&&model.TestSearch==null&&
            sent.Contains("历史-")&&!sent.Contains("insideTarget")&&Find(model.TestDocuments,1,"insideTarget").Contains("return 29;")&&
            Find(model.TestDocuments,2,"回答完毕").Contains("回答完毕"),
            "Long text: follow-up retrieves previous question and answer originals, never public search");
          await panel.LongTurn(Room(),"新的独立问题");
          Assert(model.TestDocuments==null&&!sent.Contains("insideTarget")&&!sent.Contains("tailMarker"),
            "Long text: newly opened isolated chat cannot read earlier material");
          var url=Room();url.Navigation=true;url.Documents=start.Documents;
          bool blocked=false;
          try{await panel.LongTurn(url,"导航");}catch(InvalidOperationException){blocked=true;}
          Assert(blocked&&count==3,"Long text: no document sent through address bar");
          var secret=Room();secret.Documents=new[]{new ChatAttachment("notes.txt","测试验证码：589264。先核对收件人。")};
          var sensitive=await panel.LongTurn(secret,"只概括");
          Assert(sensitive.Id?.Length==32&&sensitive.Status.Contains("已脱敏")&&!sensitive.Question.Contains("589264")&&
            !sent.Contains("589264")&&sensitive.Question.Contains("先核对收件人"),"Long text: redact the value and keep safe attachment context");
          answer=new string('答',8600);
          var routed=new Discussion();
          var result=await panel.RouteTest(routed,"写一篇长文");
          Assert(result==Discussion.Opened&&routed.Answer==answer,"Long text: oversized ordinary preview opens in read-only chat");
        }finally{
          model.TestCodex=mock;model.TestDocuments=null;model.TestStream=null;panel.taskBook=saved;
        }
      }
    }
  }
}
#endif
