using System;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

sealed class LicenseDialog:Form {
    readonly CheckBox agreement=new CheckBox();
    internal bool Agreed=>agreement.Checked;

    internal LicenseDialog(string markdown,string version,bool enableOnly,bool updating){
        string action=enableOnly?"启用":updating?"升级或重装":"安装";
        Text=$"EEVEE 输入法  {version}  ·  {action}";
        Icon=Icon.ExtractAssociatedIcon(typeof(LicenseDialog).Assembly.Location);
        StartPosition=FormStartPosition.CenterScreen;
        MinimizeBox=false;
        BackColor=Color.White;
        ForeColor=Color.FromArgb(30,41,59);
        Font=new Font("Microsoft YaHei UI",10);
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(680,610);
        MinimumSize=new Size(496,470);

        var page=new TableLayoutPanel{
            Dock=DockStyle.Fill,Padding=new Padding(22,16,22,16),ColumnCount=1,RowCount=6
        };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<page.RowCount;i++)page.RowStyles.Add(i==2?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
        page.Controls.Add(new Label{
            AutoSize=true,Text=enableOnly?"启用前请阅读授权协议":"安装前请阅读授权协议",Font=new Font(Font.FontFamily,15,FontStyle.Bold),
            Margin=new Padding(0,0,0,6)
        },0,0);
        page.Controls.Add(new Label{
            AutoSize=true,Dock=DockStyle.Fill,Margin=new Padding(0,0,0,12),
            Text="非商业用途可免费使用、学习和修改。商用须事先取得著作权人书面同意。"
        },0,1);

        var terms=new RichTextBox{
            Name="Terms",AccessibleName="EEVEE 输入法非商业授权协议全文",ReadOnly=true,DetectUrls=false,
            ScrollBars=RichTextBoxScrollBars.ForcedVertical,BorderStyle=BorderStyle.FixedSingle,
            BackColor=Color.FromArgb(248,250,252),ForeColor=ForeColor,Dock=DockStyle.Fill,
            Margin=Padding.Empty,TabIndex=0,Font=Font
        };
        // Format the repository document for reading. Keep link labels and URLs visible offline.
        string text=markdown.Replace("\r\n","\n").Replace("<br>","").Replace("**","");
        text=Regex.Replace(text,@"\[(.+?)\]\((https://[^)]+)\)","$1（$2）");
        terms.Text=Regex.Replace(text,@"(?m)^#{1,2} ","");
        terms.SelectAll();
        terms.SelectionIndent=terms.SelectionRightIndent=12;
        using(var bold=new Font(Font,FontStyle.Bold)){
            foreach(Match title in Regex.Matches(terms.Text,@"(?m)^(EEVEE 输入法非商业授权协议|第[一二三四五六七八九十]+条[^\n]*)")){
                terms.Select(title.Index,title.Length);
                terms.SelectionFont=bold;
            }
        }
        terms.Select(0,0);
        terms.ScrollToCaret();
        page.Controls.Add(terms,0,2);
        page.Controls.Add(new Label{
            AutoSize=true,Dock=DockStyle.Fill,Margin=new Padding(0,12,0,12),ForeColor=Color.FromArgb(71,85,105),
            Text=(enableOnly?"将为当前用户启用 EEVEE 输入法。":"将安装到 Program Files，添加简体中文输入法，保留现有输入法和设置。")+
                "\n新用户默认使用 Codex。停顿补全会向 OpenAI 发送输入和相关前文，提交 AI 指令时默认附当前窗口截图，会消耗账号额度。可在设置中关闭。"
        },0,3);
        agreement.Name="Agree";
        agreement.Text="我已阅读并同意《EEVEE 输入法非商业授权协议》";
        agreement.AutoSize=true;
        agreement.Font=new Font(Font,FontStyle.Bold);
        agreement.Margin=new Padding(0,0,0,14);
        agreement.TabIndex=1;
        page.Controls.Add(agreement,0,4);

        var buttons=new FlowLayoutPanel{
            AutoSize=true,Anchor=AnchorStyles.Right,WrapContents=false,Margin=Padding.Empty,TabIndex=2
        };
        var cancel=new Button{Name="Cancel",Text="取消",DialogResult=DialogResult.Cancel,Size=new Size(90,36),Margin=Padding.Empty};
        var next=new Button{
            Name="Continue",Text=enableOnly?"继续启用":"继续安装",Enabled=false,Size=new Size(120,36),
            Margin=new Padding(10,0,0,0),UseVisualStyleBackColor=true
        };
        next.FlatAppearance.BorderSize=0;
        agreement.CheckedChanged+=(s,e)=>{
            next.Enabled=Agreed;
            next.FlatStyle=Agreed?FlatStyle.Flat:FlatStyle.Standard;
            next.BackColor=Agreed?Color.FromArgb(29,78,216):SystemColors.Control;
            next.UseVisualStyleBackColor=!Agreed;
            next.ForeColor=Agreed?Color.White:ForeColor;
        };
        next.Click+=(s,e)=>{if(Agreed)DialogResult=DialogResult.OK;};
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(next);
        page.Controls.Add(buttons,0,5);
        Controls.Add(page);
        AcceptButton=next;
        CancelButton=cancel;
        ActiveControl=terms;
    }

    protected override void OnLoad(EventArgs e){
        var area=Screen.FromControl(this).WorkingArea;
        MinimumSize=new Size(Math.Min(MinimumSize.Width,area.Width),Math.Min(MinimumSize.Height,area.Height));
        Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
        CenterToScreen();
        base.OnLoad(e);
    }
}
