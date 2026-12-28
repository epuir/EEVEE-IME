#if CHECK
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> TestInlineSpelling(string wire)=>
      WriteFromPrompt(wire,System.Threading.CancellationToken.None,nativeText:true);
  }
  internal static partial class Checks {
    // Explicitly opt in for two isolated live Codex turns. No real window,
    // user-entered text, task, file, clipboard or conversation is read.
    static async Task<int> WritingQuestionDemo(){
      using(var client=new ModelService()){
        client.UseCodex(true);
        var profile=ModelProfile.Preset(4);
        foreach(var prompt in new[]{"今天天气怎么样","一小时有多少分钟，只写数字"}){
          string role=Writing.InstructionsFor(Writing.Classify(prompt))+"\n"+Writing.VisualInstruction;
          string input="应用名（仅作参考）：ChatGPT\n用户指令："+prompt;
          var answer=await client.Chat(profile,role,input,240,System.Threading.CancellationToken.None).ConfigureAwait(false);
          string text=Writing.Format(answer,prompt);
          Console.WriteLine(prompt+" -> "+text);
          if(prompt.StartsWith("一小时")&&text.TrimEnd('。','.')!="60")return 1;
        }
      }
      return 0;
    }
    static void CheckPlainWriting(){
      foreach(var q in new[]{"今天天气怎么样","今天天气怎么样？","今天会下雨吗","这个值怎么算","我想知道明天几点开会","这个活动还有多久？","请问一小时有多少分钟","那明天呢"}){
        Assert(Writing.Classify(q)==Writing.Intent.Question&&Writing.Analyze(q),"Direct answer for "+q);
      }
      foreach(var d in new[]{"帮我问他今天天气怎么样","替我问一下策划几点开会？","帮我回复他，明天能到吗？","翻译成英语：你好吗？","把这句话改成问句","写一首关于天气的诗"})
        Assert(Writing.Classify(d)==Writing.Intent.Draft,"Preserve explicit draft for "+d);
      bool echo=false;
      try{Writing.Format("“今天 天气怎么样？”","今天天气怎么样");}catch(InvalidOperationException){echo=true;}
      Assert(echo&&Writing.Format("我无法查询当地实时天气。","今天天气怎么样")=="我无法查询当地实时天气。",
        "Question echo is rejected before display while real answers survive");
      Assert(Writing.Format("今天天气怎么样？","帮我问他今天天气怎么样")=="今天天气怎么样？",
        "Requested outgoing questions can retain the source wording");
      string numbered="1. 新年快乐！\n\n2. 过年好呀！\n\n3. 新年到，祝福到！";
      Assert(Writing.Format(numbered,"给我三条不同的新年祝福")=="新年快乐！\n\n过年好呀！\n\n新年到，祝福到！","Separate requested greetings without numbering");
      Assert(Writing.Format(numbered,"给我三条新年祝福，带编号")==numbered,"Preserve requested numbering");
      Assert(Writing.Format(numbered,"给我一句祝福")=="新年快乐！","Do not return an unsolicited menu of alternatives");
      Assert(Writing.Format("好的。","回复同意")=="好的。","Preserve short replies");
      Assert(Writing.Format("有空来家里坐坐。\n\n如果你需要帮忙，随时打给我。")=="有空来家里坐坐。\n\n如果你需要帮忙，随时打给我。","Preserve a genuine offer of help");
      const string greeting="见字如面，伏惟珍摄。久疏问候，甚以为念。愿君安好，顺遂无虞。";
      string sample="以下是三种不同风格的古典问候，供您选用：\r\n\r\n**一、书信体**\r\n\r\n"+greeting+
        "\r\n\r\n**二、诗词体**\r\n\r\n清风入帘栊，遥寄一封书。\r\n山川虽间远，此心常如故。"+
        "\r\n\r\n**三、文言短札**\r\n\r\n某某谨启：时维仲夏，暑气渐盛。";
      Assert(Writing.Format(sample,"帮我生成一个儿古典的问候")==greeting,"Screenshot returns one ready-to-send greeting");
      Assert(Writing.Format(sample,"请写三种古典问候")==greeting+"\n\n清风入帘栊，遥寄一封书。\n山川虽间远，此心常如故。\n\n某某谨启：时维仲夏，暑气渐盛。","Keep explicitly requested alternatives");
      Assert(Writing.Format("当然可以！以下是一条回复：\n\n“今晚**七点**见，别迟到！”\n\n如果你需要其他版本，我可以改。","回个消息")=="今晚七点见，别迟到！","Strip framing and follow-up, not the actual reply");
      Assert(Writing.Format("好的，明天 8:30 在 A-3 见。","回复同事")=="好的，明天 8:30 在 A-3 见。","Keep genuine conversational openings");
      Assert(Writing.Format("### 春日\n\n清风拂面，\n燕子归来。\n\n树下孩童笑。","写一首诗")=="春日\n\n清风拂面，\n燕子归来。\n\n树下孩童笑。","Keep poem title, lines and stanzas");
      Assert(Writing.Format("以下是三条祝福：\n- 春来安好。\n- 岁岁平安。\n- 如意顺心。","写三条祝福")=="春来安好。\n岁岁平安。\n如意顺心。","Plain requested list");
      Assert(Writing.Format("第一步，填 3 * 4 = 12。金额 ¥1,200，折扣 20%。")=="第一步，填 3 * 4 = 12。金额 ¥1,200，折扣 20%。","Do not erase meaningful punctuation or arithmetic");
      Assert(Writing.Format("## 抬头\n**强调**","请用 Markdown 格式")=="## 抬头\n**强调**","Respect requested Markdown");
      string sampleCode="def square(x):\n    return x ** 2";
      string fence=new string((char)96,3);
      Assert(Writing.Format(fence+"python\n"+sampleCode+"\n"+fence,"写一段 Python 代码")==sampleCode,"Keep code content without fences");
      Assert(Writing.Format("版本一：夜安。\n版本二：好梦。","写一句晚安")=="夜安。","Keep first inline alternative");
      Assert(Writing.Format("**一、书信体**\n\n子安足下：\n久违了。","写信")=="子安足下：\n久违了。","Keep addressee and salutation");
    }
    static async Task CheckWriting(){
      CheckPlainWriting();
      await CheckNested();
      var grammar=panel.TestDecoder.WritingGrammar;
      foreach(var pair in new[]{new[]{"scyssg","生成一首诗歌"},new[]{"xyfgxx","写一封感谢信"},
        new[]{"qbwxyss","请帮我写一首诗"},new[]{"czysgyctdsg","创作一首关于春天的诗歌"},
        new[]{"sc","生成"},new[]{"sg","诗歌"}}){
        var parsed=grammar.Parse(pair[0],"",System.Threading.CancellationToken.None)?.Text;
        Assert(parsed==pair[1],"Action and genre parsing "+pair[0]+" => "+parsed);
      }
      string prompt,tail;bool full;
      Assert(Writing.TryParse("i\t写一首诗\t\ts",out prompt,out tail,out full)&&prompt=="写一首诗"&&tail==""&&!full,
             "Writing protocol accepts just a prompt");
      Assert(Writing.TryParse("i\t写\tshige\tf",out prompt,out tail,out full)&&full&&tail=="shige",
             "Optional final pinyin segment");
      const string inline="i\t写一首\f，谢谢\tsg\ts";
      Assert(Writing.TryParse(inline,out prompt,out tail,out full,out int slot,false,true)&&
        prompt=="写一首，谢谢"&&slot==3&&tail=="sg"&&!full,"Inline pinyin retains its insert position");
      Assert(!Writing.TryParse(inline,out prompt,out tail,out full),"Only native drafts use the insertion marker");
      foreach(var bad in new[]{"i\t甲\f乙\t\ts","i\t甲\f\f乙\tsg\ts","i\t甲\f\tsg\ts",
        "i\t\r\f\n\tsg\ts","i\t\ud83d\f\ude03\tsg\ts"})
        Assert(!Writing.TryParse(bad,out prompt,out tail,out full,false,true),"Reject misplaced pinyin marker");
      foreach(var bad in new[]{"i\t\t\ts","i\t \t\ts","i\t指令\t\ts\tprivate","i\t指令\n\t\ts",
        "i\t\t#\tf","i\t"+new string('字',Writing.Limit+1)+"\t\ts","i\t写诗\t\tx"})
        Assert(!Writing.TryParse(bad,out prompt,out tail,out full),"Reject malformed writing request");
      Assert(Writing.Format(" 一行\r\n\r\n二行 \r\n")=="一行\n\n二行","Preserve verse and stanza boundaries");
      int calls=0;string received="";
      panel.TestWriter=async (body,code,ct)=>{
        calls++;received=body;
        await Task.Delay(85,ct);
        return "以下是为您创作的诗歌：\r\n\r\n风过**小桥**\r\n\r\n天边月明";
      };
      try{
        Box("Context").Text="private context";
        Box("Keys").Text="<生成一首诗歌";await Task.Delay(260);
        Assert(calls==0&&List.Items.Count==0,"No generation with an open bracket");
        Box("Keys").Text="<生成一首诗歌>";
        for(int i=0;i<70&&List.Items.Count==0;i++)await Task.Delay(20);
        var selected=List.SelectedItem as Candidate;
        Assert(calls==1&&received=="生成一首诗歌"&&selected?.Text=="风过小桥\n\n天边月明"&&
          selected.Kind==panel.Get<TextBlock>("ActiveName").Text+" 创作","Writing preview receives only bracket content and preserves line breaks");
        Assert(!panel.Get<Button>("Expand").IsVisible&&!panel.Get<Button>("Edit").IsVisible,
          "No ordinary expansion or memorization action on prompts");
        Box("Keys").Select(2,1);
        Box("Keys").SelectedText="作";
        await Task.Delay(320);
        Assert(calls==1&&List.Items.Count==0,"Editing inside brackets does not silently submit a second image");
        Box("Keys").Text="<修改>";await Task.Delay(207);Box("Keys").Text="";await Task.Delay(180);
        Assert(List.Items.Count==0&&!panel.Get<Button>("Confirm").IsEnabled,"Clear cancels a pending writing request");
        int before=calls;
        await panel.TestInlineSpelling(inline);
        Assert(calls==before+1&&received=="写一首诗歌，谢谢","Resolve unconfirmed pinyin before the suffix when submitting a draft");
      }finally{panel.TestWriter=null;Box("Context").Clear();Box("Keys").Clear();}
    }
  }
}
#endif
