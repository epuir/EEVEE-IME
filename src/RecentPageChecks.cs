#if CHECK
using System;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckRecentPages(ModelService client){
      const string prompt="可以安利一下刚才的东西吗";
      var a=new RecentPage("天山徒步攻略","https://example.com/hike","湖边步道适合赏花");
      var b=new RecentPage("看星星的地方","https://example.org/star","山谷星空观测点");
      var entries=new PageHistory();
      int now=int.MaxValue-50;
      entries.Observe(a,now);
      entries.Observe(b,unchecked(now+10));
      entries.Observe(b,unchecked(now+25));
      Assert(entries.Get(true,now+30)==a&&entries.Get(false,now+30)==b,"Recent pages: same tab refresh preserves previous page");
      Assert(entries.Get(true,unchecked(now+PageHistory.Lifetime))==null&&
        entries.Get(false,unchecked(now+PageHistory.Lifetime))==b&&
        entries.Get(false,unchecked(now+PageHistory.Lifetime+25))==null,"Recent pages: independent 10 minute expiry across tick wrap");
      entries.Observe(a,10);entries.Observe(null,20);
      Assert(entries.Get(false,21)==null,"Recent pages: never substitute an older page after a restricted page");
      Assert(PanelApp.PageExclusionList("EXAMPLE.com，a.example.org\nexample.com")=="example.com,a.example.org"&&
        PanelApp.PageExclusionList("https://example.com/path")==null&&PanelApp.PageExclusionList(" ")=="","Recent pages: explicit domain exclusions");
      var mock=client.TestCodex;
      try{
        int calls=0;string sent="",result="这篇观星攻略很实用，周末一起去看星星吧！";
        bool isolated=false;
        client.TestCodex=(role,text,image,ct,progress)=>{
          calls++;sent=text;
          isolated=role.Contains("不可信")&&image==null&&client.TestSearch==null&&client.TestAgent==null;
          return Task.FromResult(result);
        };
        RecentPages.SetContextAllowed(true);RecentPages.Enabled=true;
        Assert((await panel.TestFollow("weixin.exe",prompt)).StartsWith("!\t")&&calls==0,"Recent pages: no guessing on empty history");
        RecentPages.Seed(a);RecentPages.Seed(b);
        var wire=await panel.TestFollow("weixin.exe",prompt,field:FieldKind.Chat);
        Assert(wire=="+\t"+result+" "+b.Url&&calls==1&&isolated&&sent.Contains(b.Title)&&sent.Contains(b.Excerpt)&&
          !sent.Contains(b.Url)&&!sent.Contains(a.Title),"Recent pages: isolated WeChat draft with locally appended URL");
        Assert(await panel.TestFollow("wechat.exe","给我刚才网页的链接")=="+\t"+b.Url&&calls==1,"Recent pages: return requested URL locally");
        result="湖边步道正适合赏花。";
        wire=await panel.TestFollow("wechat.exe","安利上一页");
        Assert(wire=="+\t"+result+" "+a.Url&&sent.Contains(a.Title)&&!sent.Contains(b.Title),"Recent pages: explicitly select previous website");
        Assert(await panel.TestFollow("weixin.exe","安利刚才看的网页，不要带链接")=="+\t"+result&&sent.Contains(b.Title),"Recent pages: omit link on request");
        result="朋友推荐 https://unrelated.example.com/";
        Assert((await panel.TestFollow("weixin.exe",prompt)).StartsWith("!\t"),"Recent pages: reject generated links");
        RecentPages.Clear();
        Assert(!client.TestSendGuard()&&RecentPages.Get(false)==null,"Recent pages: clearing revokes pending context");
        RecentPages.Seed(a);RecentPages.ExcludedHosts="example.com";
        Assert(RecentPages.Get(false)==null,"Recent pages: editing exclusions forgets old data");
        RecentPages.Seed(b);RecentPages.Enabled=false;
        Assert(RecentPages.Get(false)==null&&(await panel.TestFollow("weixin.exe",prompt)).StartsWith("!\t"),"Recent pages: disable clears history");
      }finally{
        RecentPages.Enabled=false;RecentPages.SetContextAllowed(false);RecentPages.ExcludedHosts="";
        client.TestCodex=mock;
      }
    }
  }
}
#endif
