using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using Pixel=System.Drawing.Point;

namespace EeveeIme {
  // This path is local, separate from command capture, memory and model requests.
  internal sealed class FieldHint {
    internal readonly string Title,Detail;
    internal FieldHint(string title,string detail){Title=title;Detail=detail;}

    static string Clean(string name)=>(name??"").Trim().TrimEnd('：',':','*',' ').Trim();
    static bool Sensitive(string s)=>Regex.IsMatch(s,@"password|passcode|secret|captcha|api[ _-]?key|token|credit[ _-]?card|one[ _-]?time|(?:^|\W)(?:pin|otp|cvv|cvc)(?:\W|$)|密码|密钥|口令|验证码|动态码|安全码|银行卡|信用卡|身份证",RegexOptions.IgnoreCase);
    internal static FieldHint Describe(string app,string id,string cls,string name,string label,bool page,bool number,bool password,bool readOnly){
      if(password||readOnly||Sensitive(id+" "+name+" "+label))return null;
      label=Clean(label);name=Clean(name);
      var role=CommandField.Identify(app,FieldKind.Text,id,cls,name,page,false);
      if(role==FieldKind.Text&&label.Length>0)role=CommandField.Identify(app,role,id,cls,label,page,false);
      switch(role){
        case FieldKind.Address:return new FieldHint("地址栏","输入网址打开网页，或搜索关键词。");
        case FieldKind.Search:return new FieldHint("搜索框","输入名称或关键词，查找匹配的内容。");
        case FieldKind.Chat:return new FieldHint("消息框","在这里写要发给当前对话的消息。");
        case FieldKind.Subject:return new FieldHint("邮件主题","用一句话概括这封邮件的内容。");
      }
      // A control's accessible name can mirror its current value. Only use it
      // for recognition. Free-form captions must come from a separate label.
      foreach(var s in new[]{label,name,id}){
        if(string.IsNullOrEmpty(s)||s.Length>48)continue;
        string key=Regex.Replace(s,@"[ _\-]","").ToLowerInvariant();
        if(app=="excel.exe"){
          if(Regex.IsMatch(key,@"^(?:编辑栏|公式栏|公式编辑栏|formulabar|formulaedit)$"))return Formula();
          if(key=="名称框"||key=="namebox")return NameBox();
        }
        switch(key){
          case "收件人":case "tofield":return new FieldHint("收件人","填写接收这封邮件的人或邮箱地址。");
          case "抄送":case "ccfield":return new FieldHint("抄送","填写也需要收到邮件副本的人。");
          case "电子邮箱":case "电子邮件地址":case "邮箱":case "邮箱地址":case "email":case "emailaddress":
            return new FieldHint("邮箱地址","填写完整邮箱，如 a@example.com。");
          case "文件名":case "文件名(n)":case "filename":case "filenametextbox":
            return new FieldHint("文件名","填写文件的名称，留意扩展名。");
          case "替换为":case "replacewith":return new FieldHint("替换内容","填写要用来替换匹配项的新文字。");
          case "width":case "宽度":return new FieldHint("宽度","设置对象水平方向的尺寸。");
          case "height":case "高度":return new FieldHint("高度","设置对象垂直方向的尺寸。");
          case "anchorpoint":case "锚点":return new FieldHint("锚点","设置对象定位、缩放和旋转的基准点。");
          case "搜索名称或uuid":case "搜索名称或uuid...":return new FieldHint("名称或 UUID","输入名称或唯一标识，筛选当前列表。");
        }
        if(Regex.IsMatch(key,@"^(?:请输入)?(?:搜索|查找|搜尋|search|find).{0,18}$"))
          return new FieldHint("搜索框","输入关键词，查找当前范围内的内容。");
      }
      if(!Regex.IsMatch(label,@"\A[\p{L}][\p{L}\p{Nd} _()（）/\-]{0,13}\z"))label="";
      if(number)return new FieldHint(label.Length>0?label:"数值框","在这里填写数值。");
      if(label.Length>0)return new FieldHint("字段用途","填写"+label+"。");
      return null;
    }
    static FieldHint Formula()=>new FieldHint("公式栏","编辑当前单元格，公式以 = 开头。");
    static FieldHint NameBox()=>new FieldHint("名称框","输入地址后回车跳转，例如 A22。");
    internal static FieldHint ExcelBar(string cls,string parent){
      if(cls=="EXCEL<"||parent=="EXCEL<")return Formula();
      if((cls=="Edit"||cls=="ComboBox")&&parent=="EXCEL;")return NameBox();
      return null;
    }
    internal static FieldHint Cell(int row,int col){
      if(row<0||row>=1048576||col<0||col>=16384)return null;
      string address="";
      for(int i=col+1;i>0;i=(i-1)/26)address=(char)('A'+(i-1)%26)+address;
      return new FieldHint("单元格 "+address+(row+1),"输入新内容，或按 F2 编辑原内容。");
    }
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Pixel pt);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr h,uint kind);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder name,int size);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Edges rect);
    [StructLayout(LayoutKind.Sequential)]struct Edges{public int left,top,right,bottom;}
    static string Class(IntPtr h){
      var name=new StringBuilder(100);
      return GetClassName(h,name,name.Capacity)>0?name.ToString():"";
    }
    static bool WebPage(AutomationElement element){
      for(int i=0;i<20;i++){
        element=TreeWalker.RawViewWalker.GetParent(element);
        if(element==null)break;
        var kind=element.Current.ControlType;
        if(kind==ControlType.Document)return true;
        if(kind==ControlType.ToolBar||kind==ControlType.Window)return false;
      }
      return true;
    }
    internal static FieldHint Editor(AutomationElement element,string app){
      if(element==null||element.Current.IsPassword||!element.Current.IsEnabled)return null;
      var type=element.Current.ControlType;
      if(type!=ControlType.Edit&&type!=ControlType.Spinner&&type!=ControlType.ComboBox)return null;
      // Read only the read-only flag, never the Value or Text pattern.
      var readOnly=element.GetCurrentPropertyValue(ValuePattern.IsReadOnlyProperty,true);
      if(true.Equals(readOnly)||type==ControlType.ComboBox&&readOnly==AutomationElement.NotSupported)return null;
      var caption=element.Current.LabeledBy;
      string label=caption!=null&&caption.Current.ProcessId==element.Current.ProcessId&&
        caption.Current.ControlType==ControlType.Text&&!caption.Current.IsPassword?caption.Current.Name:null;
      var id=element.Current.AutomationId;
      var cls=element.Current.ClassName;
      var name=element.Current.Name;
      bool page=CommandField.Browser(app)&&(CommandField.Identify(app,FieldKind.Text,id,cls,name,false,false)==FieldKind.Address||
        CommandField.Identify(app,FieldKind.Text,id,cls,label,false,false)==FieldKind.Address)&&WebPage(element);
      bool number=type==ControlType.Spinner||true.Equals(element.GetCurrentPropertyValue(AutomationElement.IsRangeValuePatternAvailableProperty));
      return Describe(app,id,cls,name,label,page,number,false,false);
    }
    internal static FieldHint Read(Native.Target t,Pixel click,out Rect bounds){
      bounds=Rect.Empty;
      var hit=WindowFromPoint(click);
      if(hit==IntPtr.Zero||GetAncestor(hit,2)!=t.Window||!CommandField.Current(t))return null;
      var p=new Point(click.X,click.Y);
      if(t.App=="excel.exe"){
        // Excel often leaves UI Automation focus on a cell while its formula
        // bar is being edited. The native control under the click disambiguates.
        var cls=Class(hit);
        var parent=GetAncestor(hit,1);
        if(cls=="Edit"&&Class(parent)=="ComboBox")parent=GetAncestor(parent,1);
        var bar=ExcelBar(cls,Class(parent));
        if(bar!=null&&GetWindowRect(hit,out var r)&&r.right>r.left&&r.bottom>r.top){
          bounds=new Rect(r.left,r.top,r.right-r.left,r.bottom-r.top);
          return bounds.Contains(p)?bar:null;
        }
        if(cls=="EXCEL7"){
          var cell=AutomationElement.FromPoint(p);
          if(cell==null||cell.Current.ProcessId!=t.Process||cell.Current.IsPassword||!cell.Current.IsEnabled||
             !cell.TryGetCurrentPattern(GridItemPattern.Pattern,out var item))return null;
          bounds=cell.Current.BoundingRectangle;
          var grid=((GridItemPattern)item).Current;
          return bounds.Contains(p)?Cell(grid.Row,grid.Column):null;
        }
      }
      var el=AutomationElement.FocusedElement;
      if(el==null||el.Current.ProcessId!=t.Process||el.Current.IsOffscreen||!el.Current.HasKeyboardFocus)return null;
      bounds=el.Current.BoundingRectangle;
      return bounds.Contains(p)?Editor(el,t.App):null;
    }
  }
}
