#if CHECK
using System;
using System.Linq;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckTaskWebsites(){
      const string board="http://tracker:8080/#/issues/42?mine=owned&tab=all";
      const string home="https://example.org/";
      Assert(TaskWebsite.Normalize(board)==board&&TaskWebsite.Normalize("HTTPS://EXAMPLE.ORG:443")==home&&
        TaskWebsite.Normalize("http://192.168.0.1:8090/board")!=null&&TaskWebsite.Normalize("http://[::1]:8088/")!=null,
        "Task websites: retain intranet, explicit ports, query order and fragment routes");
      string id=new string('a',80);
      var url=TaskWebsite.Normalize(home+"策划案/关卡%20B?id="+id+"#/任务单");
      Assert(url!=null&&Uri.UnescapeDataString(url)==home+"策划案/关卡 B?id="+id+"#/任务单"&&TaskWebsite.Normalize(url)==url,
        "Task websites: Chinese paths, encoded spaces and long document IDs survive a round trip");
      Assert(new[]{null,"","board","//tracker/issues","http:tracker","file:///C:/doc","javascript:alert(1)",
        "https://user:pass@tracker/","https://@tracker/","https://tracker:99999/","https://tracker:/",
        " https://tracker/","https://trac ker/","https://tracker/\t","https://tracker/\u202e","https://tracker\\other",
        home+"%zz",home+"%00",home+"%250a",home+"%E2%80%AE",home+"\"hello"}.All(s=>TaskWebsite.Normalize(s)==null),
        "Task websites: reject malformed URLs, non-web schemes, userinfo, controls and hidden formatting");
      Assert(new[]{"?token=x","?%74oken=x","?%2574oken=x","?name=y&api%5Fkey=z","#access_token=a",
        "#/board?SESSION-ID=abc","?to=https%3A%2F%2Ftracker%2F%3Fpassword%3Da","?data%5Bauth%5D=x",
        "?X-Amz-Signature=abc","?id=2;client_secret=x","#refreshToken=abc","?ticket=x","?code=x"}
        .All(s=>TaskWebsite.Normalize(home+s)==null),"Task websites: block credential keys in queries, fragments and nested parameters");
      string boundary=home+new string('x',2048-home.Length);
      Assert(TaskWebsite.Normalize(boundary)==boundary&&TaskWebsite.Normalize(boundary+"x")==null&&
        TaskWebsite.Normalize(home+new string('名',260))==null,"Task websites: bound both raw and normalized addresses");
    }
  }
}
#endif
