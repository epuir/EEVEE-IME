#if CHECK
namespace EeveeIme {
  internal static partial class Checks {
    static void CheckRequestPrivacy(){
      foreach(string source in new[]{
        "搭建局域网聊天室", "聊天室无需密码，点击登录", "label.Text = \"密码：\";",
        "聊天记录显示为 昵称@192.168.1.3:8080，TCP 监听 0.0.0.0:8080",
        "http://localhost:9000/ 转发 {\"peer\":\"nick@127.0.0.1\"}",
        "$token = $cts.Token", "CancellationToken token = cts.Token;",
        "string password = Console.ReadLine();", "$password = Read-Host '请输入密码' -AsSecureString",
        "var token = new CancellationTokenSource().Token;", "this.token = cancellationToken;",
        "$token = [System.Threading.CancellationToken]::None;", "Write-Host '密码：' -NoNewline",
        "{\"sent\":1700000000000,\"text\":\"不需要密码\"}",
        "Add-Type -TypeDefinition 'class Chat { public string Title=\"密码\"; }'",
        new string('x',199960)+"; $token = $cts.Token"
      })Assert(!TerminalRequestPrivacy.IsSensitive(source),"Terminal request privacy: normal program text passes");
      foreach(string source in new[]{
        "echo password=sample |", "Write-Output 'password=example'", "apiKey=abc",
        "$state['token']='example';", "var accessToken = \"example\";", "const string token = \";sample\";",
        "ConvertTo-SecureString 'example' -AsPlainText -Force", "pwd=example", "【验证码】123456",
        "{\"password\":\"example\"}", "{\"fix\":\"var secret = \\\"example\\\";\"}",
        "Add-Type -TypeDefinition 'class Chat { string password=\"example\"; }'",
        "密码是示例文本", "验证码：123456", "银行卡号：1700000000000",
        "curl --token example", "Authorization: Bearer example",
        "-----BEGIN RSA PRIVATE KEY-----", "sk-"+"example12345",
        "name@example.test", "nick@192.168.1.2.example.test", "13800138000", "138 0013 8000",
        "11010119900101002X", "4111 1111 1111 1111",
        new string('x',199960)+"; $token = 'example'"
      })Assert(TerminalRequestPrivacy.IsSensitive(source),"Terminal request privacy: suspect values are not forwarded");
      Assert(DialogueBook.IsSensitive("聊天室无需密码")&&DialogueBook.IsSensitive("CancellationToken token = cts.Token;"),
        "Terminal request privacy: normal chat and memory remain on their own rules");
    }
  }
}
#endif
