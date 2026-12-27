using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // An immutable, local display row. Only the exact URL can be used as a source.
  internal sealed class PageCandidate {
    internal readonly string Label,Url,Intro;
    // The position on the original card, before privacy filtering. Manual
    // and imported rows have no address-bar selection handle.
    internal readonly int Index;
    internal PageCandidate(string label,string url,string intro=""):this(label,url,intro,-1){}
    PageCandidate(string label,string url,string intro,int index){
      Label=label;Url=url;Intro=intro;Index=index;
    }

    // These URLs can leave the device in a later request. Reject credentials
    // even in encoded parameters or fragments; never strip or rewrite a URL.
    static readonly Regex privateUrl=new Regex(
      @"%[0-9a-f]{2}|[\\]|[?&#;](?:access[_-]?token|refresh[_-]?token|token|passw(?:or)?d|secret|auth(?:orization)?|api[_-]?key|key|code|ticket|session(?:id)?|sid|sig(?:nature)?|x-amz-[^=&#]+)\s*="+
      @"|/(?:log(?:in|out)|sign[-_]?(?:in|out)|oauth2?|auth|sso|inbox|checkout|private|session|password)(?:[/?#;]|$)",
      RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static bool Allowed(string url){
      if(!PublicSearch.PublicUrl(url)||DialogueBook.IsSensitive(url))return false;
      string decoded=Uri.UnescapeDataString(url);
      return CommandChoice.Clean(decoded,1500)&&!privateUrl.IsMatch(decoded);
    }

    // The only non-search exception is the local homepage actually supplied
    // for this turn by the built-in directory or the confirmed address book.
    internal static PageCandidate[] Capture(CommandChoice[] rows,PublicSearch search,string localHome=null,PageCandidate[] pinned=null){
      var found=new List<PageCandidate>();
      var seen=new HashSet<string>(StringComparer.Ordinal);
      for(int i=0;i<rows.Length&&i<CommandChoice.MaxRows;i++){
        var row=rows[i];
        string url=row.Value;
        if(!Allowed(url)||!seen.Add(url))continue;
        // An explicitly kept prefix is backed by the prior immutable row,
        // never by model text or arbitrary URLs from a request.
        if(pinned!=null&&i<pinned.Length&&pinned[i].Url==url){
          found.Add(new PageCandidate(pinned[i].Label,url,pinned[i].Intro,i));
          continue;
        }
        if(search?.VerifiedLink(url)!=url&&!(url==localHome&&SiteNavigation.IsHome(url)))continue;
        string label=CommandChoice.Clean(row.Label??"",30)?row.Label:new Uri(url).Host;
        string intro=CommandChoice.Clean(row.Intro??"",48)?row.Intro:"";
        found.Add(new PageCandidate(label,url,intro,i));
      }
      return found.ToArray();
    }

    // Each checkbox refers to its original absolute index, even after changing
    // pages. Keep the old one-digit encoding for selections from page one.
    internal static bool ValidSelection(string selection,int max,int min=0)=>
      ReadSelection(selection,max,min,out _);
    internal static bool ReadSelection(string selection,int max,int min,out KeyValuePair<string,int>[] refs){
      refs=null;
      if(selection==null)return false;
      bool wide=selection.StartsWith("@",StringComparison.Ordinal);
      int start=wide?1:0,width=wide?36:33,count=(selection.Length-start)/width;
      if(count<min||count>max||selection.Length!=start+count*width)return false;
      var rows=new KeyValuePair<string,int>[count];
      bool beyondFirst=false;
      for(int i=0;i<count;i++){
        int pos=start+i*width;
        string id=selection.Substring(pos,32);
        if(!Guid.TryParseExact(id,"N",out var turn)||turn.ToString("N")!=id)return false;
        int index=0;
        for(int offset=32;offset<width;offset++){
          int digit=selection[pos+offset]-'0';
          if(digit<0||digit>9)return false;
          index=index*10+digit;
        }
        if(index>=CommandChoice.MaxRows||rows.Take(i).Any(r=>r.Key==id&&r.Value==index))return false;
        if(index>=5)beyondFirst=true;
        rows[i]=new KeyValuePair<string,int>(id,index);
      }
      if(wide!=beyondFirst)return false;
      refs=rows;
      return true;
    }
  }

  internal sealed partial class DialogueBook {
    // Read this turn only. Neither previous answers nor a page's own text
    // can nominate other links, even when the topic spans several turns.
    internal PageCandidate[] PageOptions(string id,string app,string owner){
      if(!Guid.TryParseExact(id,"N",out _)||!CommandField.Browser(app)||string.IsNullOrEmpty(owner))
        return Array.Empty<PageCandidate>();
      lock(io){
        var row=isolated.FindLast(t=>t.Id==id&&t.PageApp==app&&t.App==owner);
        return row?.PageRows?.ToArray()??Array.Empty<PageCandidate>();
      }
    }

    // Called under io. Walk the isolated turns in reverse insertion order,
    // following only explicit batch changes. A normal follow-up starts a new list.
    IEnumerable<Turn> PageBatches(string id,string app,string owner){
      if(!Guid.TryParseExact(id,"N",out _)||!CommandField.Browser(app)||string.IsNullOrEmpty(owner))yield break;
      for(int i=isolated.Count-1;i>=0;i--){
        var row=isolated[i];
        if(row.Id!=id)continue;
        if(row.PageApp!=app||row.App!=owner||row.PageRows==null||row.Asking||row.Contact||
          row.PageRows.Any(p=>p==null||p.Index<0||p.Index>=CommandChoice.MaxRows))yield break;
        yield return row;
        if(!row.PageBatch||string.IsNullOrEmpty(row.PageParent)||row.PageParent!=row.Parent)yield break;
        id=row.PageParent;
      }
    }

    internal string[] PreviousPageUrls(string parent,string app,string owner){
      lock(io){
        return PageBatches(parent,app,owner).SelectMany(row=>row.PageRows)
          .Select(p=>p.Url).Distinct(StringComparer.Ordinal).ToArray();
      }
    }

    // Each record names a broker-issued lower-case turn id and one original
    // card index. An unavailable row invalidates the entire selection.
    internal PageCandidate[] ChosenPages(string id,string app,string owner,string selection){
      if(!PageCandidate.ReadSelection(selection,5,1,out var refs))return null;
      lock(io){
        var batches=PageBatches(id,app,owner).ToDictionary(row=>row.Id,StringComparer.Ordinal);
        var chosen=new PageCandidate[refs.Length];
        var seen=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<chosen.Length;i++){
          int index=refs[i].Value;
          if(!batches.TryGetValue(refs[i].Key,out var row))return null;
          var page=Array.Find(row.PageRows,p=>p.Index==index);
          if(page==null||!PageCandidate.Allowed(page.Url)||!seen.Add(page.Url))return null;
          chosen[i]=page;
        }
        return chosen;
      }
    }
  }
}
