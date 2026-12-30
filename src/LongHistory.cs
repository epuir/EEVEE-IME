using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace EeveeIme {
  internal sealed partial class DialogueBook {
    const int ExcerptLimit=1850,HistoryBudget=12*1024*1024,OriginalBudget=LongText.StorageChars+LongText.MaxChars;
    static bool NeedsOriginal(string text)=>text.Length>ExcerptLimit||text.Contains("【附件 ");
    static string DocumentName(Turn row,bool answer)=>
      "历史-"+row.Id.Substring(0,8)+(answer?"-回答.txt":"-提问.txt");

    static readonly Regex heading=new Regex(
      @"^[ \t]{0,64}(?:(?:export|public|private|static|async|internal|default)\s+){0,4}(?:class |function |def |interface |enum |const |struct |#{1,6} |第.{1,12}[章节])",
      RegexOptions.Multiline|RegexOptions.CultureInvariant);
    // Extract a local outline. Never ask the model to summarize a stored
    // document and never split a UTF-16 surrogate pair at an excerpt edge.
    static string Excerpt(string text,int limit){
      if(text.Length<=limit)return text;
      string outline="";
      if(limit>=1000){
        var marks=new List<string>();
        foreach(Match m in heading.Matches(text)){
          int length=Math.Min(text.Length-m.Index,72);
          int end=text.IndexOf('\n',m.Index,length);
          string label=text.Substring(m.Index,end<0?length:end-m.Index).Trim();
          if(label.Length>0&&char.IsHighSurrogate(label[label.Length-1]))label=label.Substring(0,label.Length-1);
          marks.Add("偏移 "+m.Index+" "+label);
          if(marks.Count==6)break;
        }
        if(marks.Count>0)outline="\n段落索引\n"+string.Join("\n",marks);
      }
      string middle="\n…（共 "+text.Length+" 字，以下为结尾节选）…\n";
      int budget=limit-middle.Length-outline.Length-1;
      int start=text.Length-budget/2;
      if(char.IsLowSurrogate(text[start]))start++;
      return Cut(text,budget-budget/2)+outline+middle+text.Substring(start);
    }
    static string Summary(Turn row,string text,bool answer){
      if(!NeedsOriginal(text))return text;
      string title="【"+DocumentName(row,answer)+" · "+text.Length+" 字】\n";
      // A task may span several windows. Keep the attachment itself out of
      // shared context, including short files whose whole text would fit.
      int file=text.IndexOf("【附件 ",StringComparison.Ordinal);
      if(file>=0)text=text.Substring(0,file)+"（附件原文仅供本轮后续查阅）";
      return title+Excerpt(text,ExcerptLimit-title.Length);
    }
    static string OriginalPrefix(string key)=>"original-"+Guid.ParseExact(key,"N").ToString("N")+"-";
    string OriginalPath(string key,string id)=>Path.Combine(folder,OriginalPrefix(key)+Guid.ParseExact(id,"N").ToString("N")+".dat");
    static byte[] Salt(string key,Turn row)=>Encoding.UTF8.GetBytes(key+"|"+row.Id+"|"+row.Document);
    static readonly Encoding utf8Strict=new UTF8Encoding(false,true);
    void WriteOriginal(string key,Turn row,string question,string answer){
      Directory.CreateDirectory(folder);
      using(var buffer=new MemoryStream()){
        using(var writer=new BinaryWriter(buffer,utf8Strict,true)){
          writer.Write(question);
          writer.Write(answer);
        }
        byte[] encrypted=ProtectedData.Protect(buffer.ToArray(),Salt(key,row),DataProtectionScope.CurrentUser);
        using(var file=new FileStream(OriginalPath(key,row.Document),FileMode.CreateNew,FileAccess.Write,FileShare.None)){
          file.Write(encrypted,0,encrypted.Length);
          file.Flush(true);
        }
      }
    }
    KeyValuePair<string,string> ReadOriginal(string key,Turn row){
      try{
        string path=OriginalPath(key,row.Document);
        if(row.Units<1||row.Units>OriginalBudget||new FileInfo(path).Length>3L*row.Units+65536)
          throw new InvalidDataException();
        var plain=ProtectedData.Unprotect(File.ReadAllBytes(path),Salt(key,row),DataProtectionScope.CurrentUser);
        using(var reader=new BinaryReader(new MemoryStream(plain),utf8Strict)){
          var pair=new KeyValuePair<string,string>(reader.ReadString(),reader.ReadString());
          if(pair.Key.Length+pair.Value.Length!=row.Units||reader.BaseStream.Position!=plain.Length)throw new InvalidDataException();
          return pair;
        }
      }catch(Exception e){
        throw new InvalidOperationException("历史长文已丢失或无法解密，请重新发送原文或附件。",e);
      }
    }
    // Only remove our own uniquely named blobs after committing the index.
    // This also collects orphans after an interrupted save on the next write.
    bool CollectOriginals(string key,List<Turn> rows=null){
      try{
        if(!Directory.Exists(folder))return true;
        var keep=new HashSet<string>((rows??new List<Turn>()).Select(t=>t.Document));
        string prefix=OriginalPrefix(key);
        bool ok=true;
        foreach(string file in Directory.GetFiles(folder,prefix+"*.dat")){
          string id=Path.GetFileNameWithoutExtension(file).Substring(prefix.Length);
          if(!Guid.TryParseExact(id,"N",out _)||keep.Contains(id))continue;
          try{SettingsFiles.Retry(()=>File.Delete(file));}catch{ok=false;}
        }
        return ok;
      }catch{return false;}
    }
    void Store(TaskHint task,List<Turn> rows,Turn row,CancellationToken ct){
      string question=row.Question,answer=row.Answer;
      row.Units=question.Length+answer.Length;
      row.Document=null;
      if(NeedsOriginal(question)||NeedsOriginal(answer)){
        row.Document=Guid.NewGuid().ToString("N");
        row.ShortQuestion=Summary(row,question,false);
        row.ShortAnswer=Summary(row,answer,true);
        if(task==null||task.Comparison!=null)row.Original=new Lazy<KeyValuePair<string,string>>(()=>new KeyValuePair<string,string>(question,answer));
      }
      int size=rows.Sum(t=>t.Units>0?t.Units:t.ShortQuestion.Length+t.ShortAnswer.Length);
      int capacity=task==null?100:Stored;
      while(rows.Count>capacity||size>HistoryBudget){
        var oldest=rows[0];
        size-=oldest.Units>0?oldest.Units:oldest.ShortQuestion.Length+oldest.ShortAnswer.Length;
        rows.RemoveAt(0);
      }
      ct.ThrowIfCancellationRequested();
      if(task?.Comparison!=null){
        if(!task.Current())throw new InvalidOperationException(ModelFailure.Changed);
        if(comparisonLogs.Count>=32&&!comparisonLogs.ContainsKey(task.Id))comparisonLogs.Remove(comparisonLogs.Keys.First());
        comparisonLogs[task.Id]=rows;
        return;
      }
      if(task==null){
        isolated.Clear();
        isolated.AddRange(rows);
        return;
      }
      try{
        if(row.Document!=null)WriteOriginal(task.Id,row,question,answer);
        ct.ThrowIfCancellationRequested();
        if(!task.Current())throw new InvalidOperationException(ModelFailure.Changed);
        Save(task.Id,rows);
      }catch{
        if(row.Document!=null)try{SettingsFiles.Retry(()=>File.Delete(OriginalPath(task.Id,row.Document)));}catch{}
        throw;
      }
    }
    // Only follow explicit answer pointers from the current authorized
    // history. Never search by subject, app name or file name for originals.
    internal List<KeyValuePair<string,string>> Originals(TaskHint task,string owner,string parent,CancellationToken ct,Discussion conversation=null){
      var result=new List<KeyValuePair<string,string>>();
      ct.ThrowIfCancellationRequested();
      if(string.IsNullOrEmpty(parent)||task==null&&string.IsNullOrEmpty(owner))return result;
      lock(io){
        if(task!=null&&!task.Current())throw new InvalidOperationException(ModelFailure.Changed);
        var rows=task==null?isolated:Load(task.Id);
        int available=OriginalBudget;
        var seen=new HashSet<string>();
        bool? contact=null;
        while(!string.IsNullOrEmpty(parent)&&seen.Count<6&&seen.Add(parent)){
          ct.ThrowIfCancellationRequested();
          var row=rows.FirstOrDefault(t=>t.Id==parent);
          if(row==null||!Allowed(row,task,owner)||contact.HasValue&&contact!=row.Contact)break;
          contact=row.Contact;
          parent=row.Parent;
          if(row.Units>available&&row.Document!=null)break;
          if(row.Document==null&&!NeedsOriginal(row.ShortQuestion)&&!NeedsOriginal(row.ShortAnswer))continue;
          foreach(bool answer in new[]{false,true}){
            string text=answer?row.Answer:row.Question;
            if(!NeedsOriginal(text)||text.Length>available)continue;
            if(conversation!=null)text=conversation.SafeText(text);
            result.Add(new KeyValuePair<string,string>(DocumentName(row,answer),text));
            available-=text.Length;
          }
        }
        ct.ThrowIfCancellationRequested();
        if(task!=null&&!task.Current())throw new InvalidOperationException(ModelFailure.Changed);
        return result;
      }
    }
  }
}
