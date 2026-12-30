using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace EeveeIme {
  internal partial class PanelApp {
    // Single-use request. Input sources describe their capabilities here.
    // The model adapter never sees raw window handles or this mutable object.
    sealed class WritingRequest {
      internal CommandToolSession ToolSession;
      internal string Message;
      internal WindowShot Shot=null;
      internal Native.Target PanelOrigin=null;
      internal string AppName=AppScope.Panel;
      internal string Parent="";
      internal string Owner=null;
      internal FieldKind Field=FieldKind.Text;
      internal string FieldKey=null;
      internal Discussion Chat=null;
      internal bool AllowSites=false;
      internal FieldEdit Edit=null;
      internal bool JsClient=false;
      internal bool? ConsoleFocus=null;
      internal string DirectText=null;
      internal bool NativeText=false;
      internal NestedCommand Nested=null;
      internal bool TerminalClient=false;
      internal TerminalSubmission Submission=null;
      internal bool LongText=false;
      internal WindowShot TerminalOrigin=null;
      internal bool? TerminalMode=null;
      internal WindowShot SheetOrigin=null;
      internal WindowShot EditorOrigin=null;
      internal string TerminalSnapshot=null;
      internal ModelProfile ExpectedProvider=null;
      internal string prompt,spelling;
      internal bool isFull;
      internal int insertion;
      internal LongText Material;
      internal string Validate(ModelProfile writer){
        var pictures=Chat?.Pictures;
        bool manual=pictures?.Length>0,address=Field==FieldKind.Address;
        if(manual&&(Field==FieldKind.Address||Chat.Navigation||Nested!=null))
          return "!\t地址栏和子指令不发送图片，请在普通指令或聊天中添加";
        if(manual&&pictures.Length>AttachedPicture.MaxCount)return "!\t一次最多添加 4 张图片";
        if(Field==FieldKind.Protected)return "!\t输入框受保护，未发送";
        if(Nested!=null){
          if(!NativeText||Parent.Length!=0||Edit!=null||JsClient||DirectText!=null)return "!\t子指令格式无效";
          Chat=null;AllowSites=false;
          if(Field==FieldKind.Address)Shot=null;
        }
        if(DirectText!=null){
          prompt=DirectText;spelling="";isFull=false;
          if(manual&&string.IsNullOrWhiteSpace(prompt)&&!(Chat.Documents?.Length>0))prompt="请描述所附图片的内容。";
          if(prompt.Length>EeveeIme.LongText.MaxChars)return "!\t"+ChatAttachment.TooLarge;
          if(string.IsNullOrWhiteSpace(prompt)&&!(Chat?.Documents?.Length>0))return "!\t请输入内容或添加文本附件";
          if(prompt.Any(c=>char.IsControl(c)&&c!='\r'&&c!='\n'&&c!='\t'))return "!\t输入含不支持的控制字符，未发送";
        }else if(!Writing.TryParse(Message,out prompt,out spelling,out isFull,out insertion,Chat?.Following==true,NativeText))
          return "!\t请输入有效指令，超过 200,000 个字符请用独立聊天";
        // Accessibility can recognize an address bar after the native card
        // already asked for a screenshot. Drop the request before any capture.
        if(address||Chat?.Navigation==true||Chat?.Following==true)Shot=null;
        // Writing can bind a display-protected window for a text query. Do not
        // use that exception to inspect its editor, terminal or spreadsheet.
        if((Shot??EditorOrigin??SheetOrigin??TerminalOrigin)?.CaptureAllowed()==false){
          EditorOrigin=SheetOrigin=TerminalOrigin=null;
          Edit=null;
        }
        if(Chat!=null){
          if(Chat.Recipient!=null&&Chat.Recipient!=writer)return "!\t聊天模型已切换，请新建聊天";
          Chat.Recipient=writer;
        }
        if(ExpectedProvider!=null&&writer!=ExpectedProvider)return "!\t模型已切换，请重新发送指令";
        return null;
      }
    }
    async Task<string> PreparePrompt(WritingRequest input,CancellationToken ct){
        var prompt=input.prompt;var spelling=input.spelling;var insertion=input.insertion;
        var isFull=input.isFull;bool address=input.Field==FieldKind.Address;var chat=input.Chat;
        LongText material=null;
        if(spelling.Length!=0){
          // Use only the text before the insertion point as decoder context.
          string preceding=prompt.Substring(0,insertion);
          var decoder=await Window.Dispatcher.InvokeAsync(()=>engine);
          string word=decoder?.CommandReading(spelling,preceding,isFull,ct)?.Text;
          if(word==null&&decoder!=null){
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try{
              var first=Lexicon.Guess(spelling,preceding,isFull,new Dictionary<string,string>(),decoder,ct)
                .FirstOrDefault(c=>c.Kind!="原文");
              if(first!=null&&(isFull||first.Segments!=null))word=first.Text;
            }finally{gate.Release();}
          }
          if(string.IsNullOrEmpty(word))return "!\t请先用 "+Shortcuts.Label("Confirm")+" 选定拼音，再按 "+Shortcuts.Label("Generate");
          if(prompt.Length+word.Length>Writing.Limit)return "!\t指令超过 200,000 个字符，请用独立聊天";
          prompt=prompt.Insert(insertion,word);
        }
        if(!address&&chat?.Force==true){
          // Mask the actual text before building any provider's payload or
          // attachment index. Do not mutate the draft used for cancel/retry.
          prompt=chat.SafeText(prompt);
          if(chat.Documents!=null)chat.Documents=chat.Documents.Select(d=>d==null?null:
            new ChatAttachment(chat.SafeText(d.Name),chat.SafeText(d.Text),d.FromPaste)).ToArray();
        }
        if(address&&(prompt.Length>LongText.InlineChars||chat?.Documents?.Length>0))
          return "!\t地址栏只用于导航，长文和附件请在独立聊天中发送";
        if(!address&&(prompt.Length>LongText.InlineChars||chat?.Documents?.Length>0)){
          material=new LongText(prompt,chat?.Documents);
          prompt=material.Prompt;
        }
        input.prompt=prompt;input.Material=material;
        return null;
    }

    // Freeze the submitted frame once, then check ownership and consent
    // (not foreground focus) before each network stage.
    sealed class WritingCapture {
      internal byte[] Preview,Detail;
      internal Func<bool> Current;
      internal async Task<string> Acquire(WindowShot source,Func<bool> sameOrigin,Func<bool> isTarget,
          Func<bool> enabled,CancellationToken ct){
        bool Focused()=>sameOrigin()&&isTarget()&&source.CurrentForWriting();
        if(!Focused())return "!\t截图前原窗口或模型已变化，未发送";
        if(enabled())Preview=await source.Capture(ct,background:true).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(!sameOrigin()||!source.WritingOriginAlive())return "!\t原窗口已关闭或模型已变化，未发送";
        if(Preview==null&&!Focused())return "!\t截图完成前原窗口已切换，未发送。请回原窗口重试";
        if(Preview!=null&&source.Selection!=null)
          Detail=await Task.Run(()=>source.Selection.Detail(Preview),ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(Preview==null||!enabled()||!source.OriginAlive()){
          // No image request has left the machine yet. Use the normal text
          // route once, preserving any separately attached pictures.
          Preview=Detail=null;
          Current=()=>sameOrigin()&&source.WritingOriginAlive();
          return Current()?null:"!\t"+ModelFailure.Changed;
        }
        // Only acquisition needs foreground focus. All later stages use this
        // frame, never the new foreground window. Deactivation clears
        // commandTarget, but reopening the panel replaces target itself.
        Current=()=>sameOrigin()&&enabled()&&source.OriginAlive();
        if(!Current())return "!\t"+ModelFailure.Changed;
        return null;
      }
    }
#if CHECK
    // Existing test fixtures exercise the same request path as native packets.
    Task<string> WriteFromPrompt(string message,CancellationToken ct,WindowShot shot=null,Native.Target panelOrigin=null,string appName=AppScope.Panel,string parent="",string owner=null,FieldKind field=FieldKind.Text,string fieldKey=null,Discussion chat=null,bool allowSites=false,FieldEdit edit=null,bool jsClient=false,bool? consoleFocus=null,string directText=null,bool nativeText=false,NestedCommand nested=null,bool terminalClient=false,TerminalSubmission submission=null,bool longText=false,WindowShot terminalOrigin=null,bool? terminalMode=null,WindowShot sheetOrigin=null,WindowShot editorOrigin=null,string terminalSnapshot=null,ModelProfile expectedProvider=null){
      return GenerateCommand(new WritingRequest{
        Message=message,Shot=shot,PanelOrigin=panelOrigin,AppName=appName,
        Parent=parent,Owner=owner,Field=field,FieldKey=fieldKey,
        Chat=chat,AllowSites=allowSites,Edit=edit,JsClient=jsClient,
        ConsoleFocus=consoleFocus,DirectText=directText,NativeText=nativeText,Nested=nested,
        TerminalClient=terminalClient,Submission=submission,LongText=longText,TerminalOrigin=terminalOrigin,
        TerminalMode=terminalMode,SheetOrigin=sheetOrigin,EditorOrigin=editorOrigin,TerminalSnapshot=terminalSnapshot,
        ExpectedProvider=expectedProvider
      },ct);
    }
#endif
  }
}
