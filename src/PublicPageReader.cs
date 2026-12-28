using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  // Anonymous, bounded reads of explicitly selected public documents. Resolve
  // and pin each connection, including each permitted redirect. No browser
  // profile, session cookies, model credentials or page scripts are involved.
  internal static class PublicPageReader {
    const int BodyLimit=2*1024*1024;
    static readonly Regex dnsName=new Regex(@"\A[a-z0-9](?:[a-z0-9.-]*[a-z0-9])?\z",RegexOptions.CultureInvariant);
    internal static bool PublicAddress(IPAddress address){
      if(address==null||IPAddress.IsLoopback(address))return false;
      if(address.IsIPv4MappedToIPv6)return PublicAddress(address.MapToIPv4());
      var b=address.GetAddressBytes();
      if(address.AddressFamily==AddressFamily.InterNetworkV6){
        // Global unicast only. Exclude special-purpose, documentation and
        // transition ranges, including 6to4's embedded IPv4 destinations.
        return address.ScopeId==0&&(b[0]&0xe0)==0x20&&
          !(b[0]==0x20&&(b[1]==2||b[1]==1&&(b[2]<2||b[2]==13&&b[3]==184)))&&
          !(b[0]==0x3f&&(b[1]&0xf0)==0xf0);
      }
      if(address.AddressFamily!=AddressFamily.InterNetwork)return false;
      return b[0]!=0&&b[0]!=10&&b[0]!=127&&b[0]<224&&
        !(b[0]==100&&b[1]>=64&&b[1]<=127)&&!(b[0]==169&&b[1]==254)&&
        !(b[0]==172&&b[1]>=16&&b[1]<=31)&&
        !(b[0]==192&&(b[1]==168||b[1]==0||b[1]==88&&b[2]==99))&&
        !(b[0]==198&&(b[1]==18||b[1]==19||b[1]==51&&b[2]==100))&&
        !(b[0]==203&&b[1]==0&&b[2]==113);
    }

    internal static bool Destination(string url,Uri from,out Uri dest){
      dest=null;
      if(!PageCandidate.Allowed(url)||!Uri.TryCreate(url,UriKind.Absolute,out var uri))return false;
      string host=uri.IdnHost.ToLowerInvariant();
      if(!dnsName.IsMatch(host)||host.Contains("..")||!host.Contains(".")||
         Uri.CheckHostName(host)!=UriHostNameType.Dns||IPAddress.TryParse(host,out _))return false;
      if(from!=null&&(!from.IdnHost.Equals(host,StringComparison.OrdinalIgnoreCase)||
         from.Scheme=="https"&&uri.Scheme!="https"))return false;
      // Synthesize the request from checked components; never pass an
      // alternate authority, fragment or command-line characters through.
      string target=uri.Scheme+"://"+host+uri.AbsolutePath+uri.Query;
      if(target.Any(c=>c<'!'||c>'~'||c=='"'||c=='\\'))return false;
      dest=new Uri(target);
      return true;
    }

    internal sealed class Reply {
      internal int Status;
      internal string Type,Location;
      internal byte[] Body;
    }
    static void Stop(Process child){
      try{if(!child.HasExited)child.Kill();}catch(InvalidOperationException){}catch(Win32Exception){}
    }

    // The Windows system curl supports DNS pinning while retaining the
    // original hostname for TLS verification. Shell, config files, proxy,
    // automatic redirects and URL globbing are all disabled. Supply only
    // the checked ASCII URL on stdin, not on the process command line.
    static Reply Download(Uri page,IPAddress address,CancellationToken ct){
      string system=Environment.SystemDirectory;
      string ip=address.AddressFamily==AddressFamily.InterNetworkV6?"["+address+"]":address.ToString();
      var start=new ProcessStartInfo(Path.Combine(system,"curl.exe"),
        "--disable --silent --noproxy * --proto =http,https --globoff --compressed --connect-timeout 4 --max-time 9 "+
        "--max-filesize 2097152 --resolve "+page.IdnHost+":"+page.Port+":"+ip+
        " --header \"Accept: text/html,application/xhtml+xml,text/plain\" --header \"Accept-Language: zh-CN,zh;q=0.9,en;q=0.5\""+
        " --user-agent EEVEE-IME/2.98 --write-out \"\\n%{http_code}\\n%{content_type}\\n%{redirect_url}\\n\" --config -"){
        UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=system,
        RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
      };
      start.EnvironmentVariables.Clear();
      start.EnvironmentVariables["SystemRoot"]=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
      ct.ThrowIfCancellationRequested();
      using(var child=Process.Start(start))
      using(ct.Register(()=>Stop(child))){
        try{
          child.BeginErrorReadLine();
          byte[] line=Encoding.ASCII.GetBytes("url = \""+page.AbsoluteUri+"\"\n");
          child.StandardInput.BaseStream.Write(line,0,line.Length);
          child.StandardInput.Close();
          using(var buffer=new MemoryStream()){
            var chunk=new byte[16384];
            var output=child.StandardOutput.BaseStream;
            int read;
            while((read=output.Read(chunk,0,chunk.Length))>0){
              if(buffer.Length+read>BodyLimit+8192)return null;
              buffer.Write(chunk,0,read);
            }
            if(!child.WaitForExit(1000)||child.ExitCode!=0)return null;
            ct.ThrowIfCancellationRequested();
            var bytes=buffer.GetBuffer();
            int end=(int)buffer.Length;
            if(end==0||bytes[--end]!=10)return null;
            string Tail(){
              int pos=end;
              while(pos>0&&bytes[pos-1]!=10)pos--;
              if(pos==0||end-pos>3000)throw new InvalidDataException();
              string value=Encoding.UTF8.GetString(bytes,pos,end-pos);
              end=pos-1;
              return value.TrimEnd('\r');
            }
            string redirect=Tail(),mime=Tail(),status=Tail();
            if(end>BodyLimit||!int.TryParse(status,out var code))return null;
            return new Reply{Status=code,Type=mime,Location=redirect,Body=new ArraySegment<byte>(bytes,0,end).ToArray()};
          }
        }finally{Stop(child);}
      }
    }

    static async Task<IPAddress[]> Resolve(string host,CancellationToken ct){
      var resolving=Dns.GetHostAddressesAsync(host);
      var expired=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
      using(ct.Register(()=>expired.TrySetResult(true))){
        if(await Task.WhenAny(resolving,expired.Task).ConfigureAwait(false)!=resolving)ct.ThrowIfCancellationRequested();
        return await resolving.ConfigureAwait(false);
      }
    }

    internal static Task<string> Read(string url,Func<bool> current,CancellationToken ct)=>
      Fetch(url,current,ct,Resolve,Download);

    internal static async Task<string> Fetch(string url,Func<bool> current,CancellationToken ct,
        Func<string,CancellationToken,Task<IPAddress[]>> resolve,Func<Uri,IPAddress,CancellationToken,Reply> get){
      Uri previous=null;
      for(int hop=0;hop<=3;hop++){
        ct.ThrowIfCancellationRequested();
        if(!current()||!Destination(url,previous,out var page))return null;
        var addresses=await resolve(page.IdnHost,ct).ConfigureAwait(false);
        if(addresses.Length==0||addresses.Any(a=>!PublicAddress(a)))return null;
        var ip=addresses.FirstOrDefault(a=>a.AddressFamily==AddressFamily.InterNetwork)??addresses[0];
        var reply=await Task.Run(()=>current()?get(page,ip,ct):null,ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(reply==null||!current())return null;
        if(reply.Status==200){
          if(reply.Body==null||reply.Body.Length==0||reply.Body.Length>BodyLimit)return null;
          return PageText.Extract(reply.Body,reply.Type);
        }
        if(reply.Status!=301&&reply.Status!=302&&reply.Status!=303&&reply.Status!=307&&reply.Status!=308)return null;
        previous=page;url=reply.Location;
      }
      return null;
    }
  }
}
