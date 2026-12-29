using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Interop;

namespace EeveeIme {
  internal partial class PanelApp {
    WebsiteEntry webSharing;
    CancellationTokenSource webCopyJob;

    void InitWebSharing(){
      On("WebOriginal",()=>CopyWebFormat(false,false));
      On("WebMakePdf",()=>CopyWebFormat(true,false));
      On("WebLinksPdf",()=>CopyWebFormat(true,true));
      On("WebCancelShare",CloseWebFormat);
      On("WebPdfFolder",()=>{
        string folder=WebsitePdf.DirectoryName(settingsFolder);
        try{
          if(!WebArchive.LocalDirectory(folder))throw new IOException();
          Process.Start(new ProcessStartInfo(folder){UseShellExecute=true})?.Dispose();
        }catch{WebMessage("无法打开 PDF 文件夹，请刷新列表后重试。");}
      });
    }

    void ChooseWebFormat(WebsiteEntry item){
      if(item==null||webBusy||closing||webSharing!=null)return;
      WebConfirmReset();
      webSharing=item;
      Get<Grid>("WebBrowse").IsEnabled=Get<DockPanel>("WebEdit").IsEnabled=false;
      bool online=item.Name=="";
      bool report=!online&&!item.Stitched;
      Label("WebShareTitle").Text=item.Title;
      Label("WebOriginalTitle").Text=online?"网址链接":"HTML 网页";
      Label("WebOriginalHint").Text=online?"复制原网址，粘贴后可直接打开":
        item.Stitched?"保留拼接布局，查看原网站需要联网":"保留网页原貌和表格筛选功能";
      Label("WebPdfTitle").Text=report?"PDF 文件":"PDF 正文摘录";
      Label("WebPdfHint").Text=report?"离线排版，保留正文、表格和来源链接":
        item.Stitched?"联网读取各站公开正文，未读到的站点保留链接":"联网读取公开正文并附上原网址，不使用登录信息";
      Show("WebLinksPdf",item.Stitched);
      WebFormatState(false,"选好后会复制到剪贴板。PDF 同时保存在本机的 PDF 文件夹。");
      Show("WebFormat",true);
      B("WebOriginal").Focus();
    }
    void WebFormatState(bool busy,string note){
      Get<StackPanel>("WebFormatChoices").IsEnabled=!busy;
      Show("WebPrintProgress",busy);
      Get<ProgressBar>("WebPrintProgress").IsIndeterminate=busy;
      Label("WebFormatNote").Text=note;
    }
    void CloseWebFormat(){
      if(webSharing==null)return;
      webCopyJob?.Cancel();
      webCopyJob=null;
      webSharing=null;
      WebFormatState(false,"");
      Show("WebFormat",false);
      Label("WebShareTitle").Text="";
      Get<Grid>("WebBrowse").IsEnabled=Get<DockPanel>("WebEdit").IsEnabled=true;
    }

    async void CopyWebFormat(bool pdf,bool links){
      var item=webSharing;
      if(item==null||closing||webCopyJob!=null||links&&!item.Stitched)return;
      using(var job=new CancellationTokenSource(TimeSpan.FromSeconds(50))){
        webCopyJob=job;
        var ct=job.Token;
        bool Current()=>!closing&&webCopyJob==job&&Get<Grid>("WebsitesPage").IsVisible;
        string failure="无法核对网站记录，请刷新后重试。";
        string path=null;
        int missing=0;
        try{
          WebFormatState(true,"正在核对网站记录…");
          var file=await Task.Run(()=>websites.Verify(item),ct);
          ct.ThrowIfCancellationRequested();
          if(!Current())return;
          if(pdf){
            bool fetch=!links&&(file==null||file.Stitched);
            WebFormatState(true,fetch?"正在读取公开正文，不使用登录信息…":"正在排版…");
            var prepared=await Task.Run(()=>WebsitePdf.Prepare(item,file,links,ct),ct);
            ct.ThrowIfCancellationRequested();
            if(!Current())return;
            missing=prepared.Missing;
            WebFormatState(true,"正在生成 PDF 文件…");
            failure="无法生成 PDF，请检查 WebView2 运行时后重试。";
            var bytes=await WebsitePdf.Print(new WindowInteropHelper(Window).Handle,settingsFolder,prepared.Html,ct);
            ct.ThrowIfCancellationRequested();
            if(!Current())return;
            failure="无法保存 PDF，请检查磁盘空间和文件夹权限。";
            path=await Task.Run(()=>{
              // Revalidate after the potentially long print operation.
              websites.Verify(item);
              ct.ThrowIfCancellationRequested();
              return WebsitePdf.Save(settingsFolder,item.Title,bytes);
            },ct);
            ct.ThrowIfCancellationRequested();
            if(!Current())return;
            Show("WebPdfFolder",true);
          }
          failure=pdf?"PDF 已保存，但复制失败。可从「PDF 文件夹」取用。":"复制失败，请检查剪贴板是否被占用后重试。";
          try{DeliverWebsite(path??file?.FileName??item.Url,pdf||file!=null,true);}
          catch{throw new InvalidOperationException(failure);}
          string message="已复制"+(pdf?" PDF 文件":file!=null?" HTML 文件":"网址")+
            (missing>0?"，其中 "+missing+" 个网站仅保留链接":"")+"。请到聊天窗口按 Ctrl + V 粘贴后发送。";
          CloseWebFormat();
          ChangeWebsites(async()=>{
            try{await Task.Run(()=>websites.Shared(item,pdf));}
            catch{return "已复制，但无法保存转发记录。";}
            return message;
          });
        }catch(Exception ex){
          if(Current()){
            string note=ct.IsCancellationRequested?"处理超时，请重试或选择其他转发格式。":
              ex is InvalidOperationException?ex.Message:failure;
            WebFormatState(false,note);
            WebMessage(note);
          }
        }finally{if(webCopyJob==job)webCopyJob=null;}
      }
    }
  }
}
