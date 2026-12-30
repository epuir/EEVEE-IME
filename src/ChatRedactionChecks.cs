#if CHECK
using System;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckChatRedaction(){
      const string hidden="[已脱敏]";
      Assert(ChatRedaction.Mask(null)==null&&ChatRedaction.Mask("")=="","Chat privacy: optional text remains optional");
      foreach(var line in new[]{
        "Tushare Token 和证券账户密码都保存在你本机，不需要发给我。",
        "如何保护密码和密钥？验证码、身份证、银行卡号码和助记词不要发给别人。",
        "什么是 API Key？Token 是什么？登录密码是什么？",
        "验证码会过期，修改密码后请重新登录。", "NEVER share your password or private key.",
        "The API key is used for authentication. Use a password manager.", "tokenization is a concept",
        "助记词是什么？如何创建 Bearer Token？", "How to reset password on Windows",
        "密钥："+hidden+"，请继续。"
      })Assert(ChatRedaction.Mask(line)==line,"Chat privacy: plain discussion is preserved");
      void Check(string type,string value,params string[] pieces){
        string text="前文。"+value+"。请继续";
        string safe=ChatRedaction.Mask(text);
        bool masked=safe.StartsWith("前文。")&&safe.EndsWith("。请继续")&&safe.Contains(hidden);
        foreach(string secret in pieces)masked&=!safe.Contains(secret);
        Assert(masked&&ChatRedaction.Mask(safe)==safe,"Chat privacy: "+type);
      }
      Check("Chinese assignment","我的证券账户密码是Example#042","Example#042");
      Check("Chinese quoted value","密码为“模拟 凭据”","模拟","凭据");
      Check("quoted JSON","{\"api_key\":\"demo=44 xx\",\"password\":\"sample 777\"}","demo=44","xx","sample","777");
      Check("personal data","号码 138-0000-0000、身份证 11000020001212345X、银行卡号 6222 1111 1111 2222","138","0000","2345","6222","1111","2222");
      Check("contact and phone","联系 me.sample+ops@example.invalid，13111111111","me.sample","invalid","13111111111");
      Check("short codes","登录码 7492，验证码3399，支付码：8802，授权码 1019","7492","3399","8802","1019");
      Check("confirmation message","724193 是您的验证码，60 秒内有效","724193");
      Check("SMS","您的验证码为：689201，动态码【3183】","689201","3183");
      Check("unicode mail","测试人员@例子.公司","测试人员","例子");
      Check("token assignment","Tushare Token = 'demo_secret_000'","demo_secret_000");
      Check("bare tokens","Bearer DemoAuth-123，sk-example01234","DemoAuth","example01234");
      Check("key block","-----BEGIN PRIVATE KEY-----\nexampleSecret\n-----END PRIVATE KEY-----","exampleSecret");
      Assert(ChatRedaction.Mask("-----BEGIN RSA PRIVATE KEY-----\nexampleSecret")==hidden,"Chat privacy: truncated key block");
      Check("mnemonic","助记词：alpha beta gamma delta","alpha","delta");
      Check("punctuation in password","密码是p#A?bc:123@x&345","p#A","bc","123","345");
      Check("URI","https://sample:Example44@host.invalid/","sample","Example44");
      string question="请检查 token=MockEcho_47，验证码 317229",reply="收到 MockEcho_47。结果有三种。",evidence="编号 317229。";
      ChatRedaction.MaskTurn(ref question,ref reply,ref evidence);
      Assert(reply=="收到 "+hidden+"。结果有三种。"&&evidence=="编号 "+hidden+"。"&&
        !question.Contains("MockEcho_47")&&!question.Contains("317229"),"Chat privacy: raw echoes removed across the turn");
      question="地址中 token=DemoKey_645&language=cn";reply="返回 DemoKey_645";evidence=null;
      ChatRedaction.MaskTurn(ref question,ref reply,ref evidence);
      Assert(!reply.Contains("DemoKey_645")&&evidence==null,"Chat privacy: query parameter echo removed");
      string article=new string('甲',150000)+"密码：DemoABC321。"+new string('乙',150000);
      Assert(ChatRedaction.Mask(article)==article.Replace("DemoABC321",hidden),"Chat privacy: mask before shortening documents");
    }
  }
}
#endif
