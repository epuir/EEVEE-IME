using System;
using System.Linq;
using System.Text;

namespace EeveeIme {
  internal sealed class GuideLesson {
    internal string Id,Title,Summary,Question,ActionLabel,Target,Tip,Quiz,Correct,Alternative;
    internal string[] Steps,Keywords;
  }

  // IDs identify local progress. Keep them stable when editing the text.
  // The lesson, its help answer, navigation target and search terms live together.
  internal static class GuideCatalog {
    static GuideLesson Lesson(string id,string title,string summary,string question,
        string action,string target,string tip,string quiz,string correct,string alternative,
        string keywords,params string[] steps)=>
      new GuideLesson{Id=id,Title=title,Summary=summary,Question=question,ActionLabel=action,
        Target=target,Tip=tip,Quiz=quiz,Correct=correct,Alternative=alternative,
        Keywords=keywords.Split('|'),Steps=steps};

    static string Key(string id)=>Shortcuts.Label(id);
    static string Alternate(string id)=>Shortcuts.Code(id)==0?"":"，也可按 "+Key(id);
    static string Binding(string id)=>Shortcuts.Code(id)==0?"":"|"+Key(id);

    // Resolve labels at display time so a saved key remapping is visible immediately.
    internal static GuideLesson[] Lessons=>new[]{
      Lesson("input","拼音入门","用拼音选词，试试简拼和中英文切换。","怎么用拼音打出「我想去旅游」？",
        "打开输入设置","InputPage","全拼和首字母可以混着打，选中后按 "+Key("Confirm")+" 确认。",
        "没连接 AI 模型，能用拼音打字吗？","能，使用本地快选","必须先登录模型",
        "拼音|输入法|打字|拼写|简拼|混拼|全拼|首字母|中英文|切换英文|切换中文|中文输入|英文输入|切换语言|候选词|选词|选字|中文模式|英文模式|个人词库|~快捷键|改键|woxiangquly|pinyin"+Binding("Language")+Binding("Spelling"),
        "按 Win+空格切换到 EEVEE。在输入框按 "+Key("Language")+" 可以切换中英文。",
        "用中文模式输入 woxiangquly，找到「我想去旅游」。点选它，或选中后按 "+Key("Confirm")+" 确认。",
        "试试 nihaosj 拼出「你好世界」。按 "+Key("Spelling")+" 可切换混拼和简拼。",
        "本地快选无需账号。需要改键时，打开「输入设置 → 快捷键」，改好后点「保存快捷键」。"),

      Lesson("command","AI 指令","把需求写进输入框，点选答案直接填入。","怎么起名字并连续填入几个答案？",
        "打开输入面板","Compose","点「固定」后，选完一项还可以继续输入、再选下一项。",
        "想把两个候选名字依次填入同一个输入框，先点哪里？","固定","追问",
        "~AI指令|~指令|指令框|候选|选项|多个答案|几个答案|点选|填入|填回|上屏|固定|连续选|连续填|追问|起名|取名|名字|橘猫|补全|写作|改写|翻译|回复消息|输入面板|怎么用AI|AI怎么用"+Binding("Command")+Binding("Generate")+Binding("Panel"),
        "在「AI 能力」保存并启用模型。真实指令会发给所选服务，可能消耗额度。",
        "在普通输入框按 "+Key("Command")+"，输入「帮我给一只橘猫起名字」，按 "+Key("Generate")+" 生成。",
        "点选喜欢的名字即可填入。想多选几个，先点「固定」，选好第一项后可自己输入分隔符。",
        "想换个风格，点「追问」，补充「再来几个和水果有关的」，再按 "+Key("Generate")+"。"),

      Lesson("desktop","桌面助手","预览桌面效果，学会查找和停止任务。","怎么让桌面下雨？",
        "打开桌面指令","Desktop","在「AI 指令」点「＋ 新指令」可同时生成多个方案。切换标签时，其他指令会继续生成。",
        "怎么停止正在运行的桌面飘雪？","在「当前」选中它并关闭任务","隐藏任务中心窗口",
        "桌面|特效|下雨|下雪|雨幕|飘雪|星星|星光|倒计时|屏幕上|屏幕显示|终端|任务中心|指令中心|专注模式|后台任务|停止任务|关闭任务|停止脚本|结束脚本|开机自启|脚本|powershell|命令行|新指令|多标签|切换标签|同时生成|并发|排队|取消排队"+Binding("DesktopCommand")+Binding("Terminal"),
        "打开「指令中心 → AI 指令」"+Alternate("DesktopCommand")+"。右上角可切换专注模式。桌面指令不会自动附图。",
        "输入「让桌面下雨，可以调节风力」，按 Enter 生成方案。真实生成需要连接模型。",
        "点「＋ 新指令」另开标签。最多同时生成 "+DesktopGenerationQueue.Limit+" 条，其余依次排队。按 Ctrl+Tab 切换，可单独取消。",
        "点选方案，点「核对并运行」查看脚本与工作目录。确认运行可能改动文件和系统设置，练习时只看预览即可。",
        "打开「指令中心」"+Alternate("Terminal")+"。在「当前」选中任务，可调节已有参数，点「关闭任务」可停止它。"),

      Lesson("vision","看懂屏幕","手动加图，或指定一个模型协助识图。","怎么用 DeepSeek 看图？",
        "设置图片处理","SettingsPage","先检查图片和接收方。只想分享局部时，可以手动贴一张裁好的图。",
        "只想让模型看窗口中的一小块，该怎么做？","裁好图片再手动添加","开启自动附上完整窗口截图",
        "截图|看图|读图|识图|图像|传图|发图|贴图|附图|加图|拖图|图片|照片|视觉|看屏幕|看懂屏幕|看我的屏幕|画面|多模态|OCR|图中文字",
        "到「AI 能力」检查所选模型的识图能力。在「图片处理」中可以选助手，核对接收方后再授权保存。",
        "例如 DeepSeek Pro 只支持文字时，可由 Flash 先识图，再把识图记录交给 Pro 回答。两次调用可能分别计费。",
        "在普通指令框或独立聊天中点击加图按钮，也可以粘贴或拖入图片。发送前先遮住私人信息。",
        "需要自动附图时，在「AI 能力」开启提交指令时附上完整窗口截图。地址栏只用文字，独立聊天只发手动添加的图片。"),

      Lesson("web","网页与收藏","查找网址、合成资料页，再收藏或转发。","怎么生成一个网站并转成 PDF？",
        "打开网站管理","WebsitesPage","本地资料页可以从「转发」选择 HTML 或 PDF，发出前先核对内容。",
        "想把 AI 生成的资料页发给别人打印，选哪项？","转发 → PDF 文件","收藏网址",
        "网站|网页|网址|站点|官网|浏览器|地址栏|查证|链接|公开搜索|搜资料|查资料|拼接|合成页|收藏|转发|导出PDF|PDF|HTML|URL",
        "在浏览器按 Ctrl+L 定位地址栏，切到 EEVEE，按 "+Key("Command")+" 输入「查找杭州旅行攻略」，按 "+Key("Generate")+"。",
        "点选网址只会填入地址栏。要合成资料页，选「AI 生成网页」，勾选来源后点「AI 生成」。",
        "只想并排看原站，点「拼接原网页」，勾选 2 至 5 个公开网址。联网整理时，所选模型会收到需求、网址和可用摘录。",
        "到「网站管理 → 合成网页」查看结果，点星标收藏。从「转发」可复制原 HTML 文件，AI 生成页还可选 PDF。"),

      Lesson("office","表格办公","在 Excel 或 WPS 里预览公式和写入范围。","怎么让 Excel 自动求和？",
        "检查 AI 设置","SettingsPage","先在表格预览里检查公式和单元格范围，再决定是否写入。",
        "在预览中切换公式方案，会立刻改动工作表吗？","不会，确认写入后才改动","会立即覆盖选区",
        "Excel|WPS|电子表格|表格|工作表|工作簿|单元格|求和|合计|总和|公式|填表|数据处理|选区|办公|sum|xlsx",
        "先检查「AI 能力」中的截图设置。修改选区时，确认后会把选中的内容和公式发给当前模型。",
        "在 Excel 或 WPS 工作表选中 D2 到 D10，按 "+Key("Command")+" 输入「填充公式，每行将 B 列和 C 列求和」，按 "+Key("Generate")+"。",
        "在「表格预览」里检查工作簿、工作表和范围。点公式单元格可以查看完整公式。",
        "确认无误再点「写入表格」。覆盖已有内容需另行确认，写入后请自己保存工作簿。"),

      Lesson("creative","创作助手","为 Cocos 选颜色，在 Blender 预览建模脚本。","怎么在 Cocos 里换颜色？",
        "检查 AI 设置","SettingsPage","在目标输入框里说明颜色格式或对象名称，核对候选后再填入。",
        "给 Cocos 节点换颜色，在哪儿发指令更合适？","目标属性的颜色输入框","资源搜索框",
        "Cocos|Creator|Blender|建模|模型上色|配色|颜色|色值|色号|颜色代码|调色|换色|改色|透明度|HEX|RGBA|节点|材质|命名|创作助手|三维|3D|建个模型",
        "在「AI 能力」检查应用上下文和截图授权。项目名称和窗口内容可能出现在截图中。",
        "点进 Cocos Creator 的颜色输入框，按 "+Key("Command")+" 输入「给我三种梅花粉，八位 RGBA，不带井号」，按 "+Key("Generate")+"。",
        "按输入框的实际格式核对位数和透明度，再点选色值。需要不同格式时，可在追问中说明。",
        "在 Blender 文本编辑器也可以提交「用 Python 建一间小屋」。先看脚本预览，语法检查不能保证运行效果。"),

      Lesson("memory","记忆与项目","管理个人偏好，指定项目资料和查询权限。","怎么让伊布认识我的项目？",
        "打开工作空间","TasksPage","只添加你希望查询的资料，并在「使用权限」里限定可用软件。",
        "想让伊布查询某个项目的资料，先去哪里添加？","工作空间 → 项目资料库","伊布记忆 → 管理偏好",
        "项目|资料库|工作空间|工作区|记忆|记住|忘记|偏好|称呼|昵称|语气|短期|子任务|任务单|跨软件|上下文|资料权限|代码库|文件夹|资料来源|仓库|git|工作习惯"+Binding("Tasks"),
        "打开「工作空间 → 项目资料库」"+Alternate("Tasks")+"。点「＋ 文件」或「＋ 文件夹」，核对名称后点「创建并添加」。",
        "检查「项目查询」和项目旁的「允许查询」。项目和查询授权由所有模型共用。「使用权限」默认允许所有未排除的软件查项目，关闭后仅允许勾选的软件。",
        "在获准的软件里询问项目内容。匹配项目时可能发送项目名，查询时还可能发送文件摘录。首次读取子任务资料时请核对授权。",
        "只想让伊布记住称呼或语气，去「伊布记忆 → 主人记忆 → 管理偏好」，点「保存偏好」。"),

      Lesson("models","模型管理","连接服务、选择思考档位，并分配协作角色。","怎么连接模型并调整思考档位？",
        "打开 AI 能力","SettingsPage","主模型负责回答。需要其他模型识图或复核时，再分别授权。",
        "只想更新可选模型目录，不发送测试问题，点哪个？","刷新列表","测试连接",
        "模型管理|切换模型|换模型|连接模型|选择模型|配置模型|模型列表|~模型|AI能力|服务商|接口|密钥|API Key|API|连接器|专家|连接失败|测试连接|登录|思考|推理|档位|协作|复核|搭配|额度|~隐私|~授权|~AIOA|~Codex|~DeepSeek|~OpenAI",
        "在「AI 能力 → 模型管理器」选择服务和连接。Codex 使用桌面登录，API 服务请只在密钥框填写密钥。",
        "点「刷新列表」选择模型。列表缺失时可手动填写 ID，并按服务实际支持情况设置识图能力和思考档位。",
        "核对模型、接收地址和权限，点「保存并启用」。刷新列表不发测试问题，点「测试连接」可能消耗额度。",
        "如需协作，分别指定识图、复核或团队开发模型。授权的助手可能收到图片、问题或草稿，多次请求分别计费。")
    };

    internal static GuideLesson Find(string id)=>Lessons.FirstOrDefault(x=>x.Id==id);

    // Match locally against the declared topic phrases, not arbitrary words in
    // instructions. A specific action (e.g. 看图) outranks a broad term (~).
    static string Normalize(string text){
      var result=new StringBuilder();
      foreach(char ch in text??"")if(char.IsLetterOrDigit(ch))result.Append(char.ToLowerInvariant(ch));
      return result.ToString();
    }
    static int Score(GuideLesson lesson,string query){
      if(query==Normalize(lesson.Question)||query==Normalize(lesson.Title))return 1000;
      int score=0;
      foreach(string keyword in lesson.Keywords){
        string word=Normalize(keyword);
        if(word.Length==0||query.IndexOf(word,StringComparison.Ordinal)<0)continue;
        if(query==word)return 500;
        score+=keyword[0]=='~'?1:10+Math.Min(word.Length,4);
      }
      return score;
    }
    internal static GuideLesson[] Search(string query){
      if(string.IsNullOrWhiteSpace(query))return Array.Empty<GuideLesson>();
      string text=Normalize(query);
      if(text.Length==0)return Lessons.Where(x=>x.Keywords.Contains(query.Trim())).ToArray();
      return Lessons.Select(item=>new{item,score=Score(item,text)}).Where(hit=>hit.score>0)
        .OrderByDescending(hit=>hit.score).Select(hit=>hit.item).ToArray();
    }
  }
}
