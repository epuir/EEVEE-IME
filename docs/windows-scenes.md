# 跨平台桌面场景

Windows 2.99.34 的「指令中心 → AI 指令」新标签默认「自动选择」。所有模型共用本机判断。桌面特效和跨平台绘图用自由编程，管理文件和 Windows 系统操作用 PowerShell。跨平台请求涉及不支持的系统操作时会提示限制。

可以描述效果让当前模型生成，也可以直接粘贴下方任意一行，按 Enter 离线检查。点「… → 导出」，核对脚本与参数，再选择 Windows 或 macOS。想同时保留两份文件，保存一次后切换目标再保存即可。两次打包都在本机完成。

Windows 导出独立 EXE。Mac 导出包含通用 .app 的 ZIP，适用于 macOS 13 及以上的 Apple 芯片和 Intel 电脑。两端都带伊布调节面板，运行时能换主题、切换日夜、调整数值和恢复默认。Mac 包未经 Apple 开发者签名或公证，系统可能阻止启动。

普通 PowerShell 和 CMD 任务仍使用原来的运行方式。跨平台场景只绘制效果，不能调用系统命令。导出应用只包含独立播放器、公开的场景内容及其资源，不包含账号、运行记录或聊天。请检查文字、任务名称和控件标签后再分享。

## 自由编程

试着输入「做一颗跟随鼠标旋转的星球，亮度、星星数量和转速可调」。每个模型都能编写自己的绘图算法。预览和导出时只做静态检查。点「核对并运行」后，脚本才开始绘图。程序出错时可核对诊断，再选择修复。要手动指定模式，点「•••（更多）」选择「自动选择」「自由编程」或 PowerShell。各标签的选择互不影响。已有方案时切换会保留原方案，并在新标签中准备草稿，等待确认生成。

下面的星光螺旋会跟随鼠标。将第三项的默认值从 90 改成 150，或在运行时拖动「星数」，就能改变密度。

```text
<#EeveePanel:range|速度|1|10|1|3;color|星光|#FFCC66;range|星数|12|180|1|90#>EeveeJS/1;duration|0;function draw(g,t,dt,w,h,p,s,mouse){s.a=(s.a||0)+dt*p[0]*0.25;const x=mouse.inside?mouse.x:w/2,y=mouse.inside?mouse.y:h/2;for(let i=0;i<p[2];i++){const a=i*2.4+s.a,r=12*Math.sqrt(i+1);g.glow(x+Math.cos(a)*r,y+Math.sin(a)*r,9,p[1],0.88);}}
```

开头用下文的面板格式声明 1 至 16 项控件，接着写 `EeveeJS/1;duration|秒数;` 和 JavaScript 正文。时长可为 0 至 86,400 秒，0 表示手动停止。`duration|@1` 引用第一个滑块。整行最多 24,000 个字符，同时受指令长度设置限制。

引擎每帧清空为透明，再调用 `function draw(g,t,dt,w,h,p,s,mouse)`。每块屏幕单独运行。

| 参数 | 用途 |
| --- | --- |
| `g` | 绘图接口 |
| `t` / `dt` | 运行秒数和上一帧至今的秒数，首帧的 `dt` 为 0 |
| `w` / `h` | 屏幕逻辑宽高，左上角为原点，向右和向下为正 |
| `p` | 每帧更新的控件值。第一个值为 `p[0]`，颜色为整数，开关取 0 或 1，选项从 0 编号 |
| `s` | 跨帧保留的对象。可存粒子位置、速度和角度，开始时为空 |
| `mouse` | `inside` 表示鼠标是否在本屏，屏外的 `x` 和 `y` 均为 -1。透明窗口不会拦截点击 |

颜色 `c` 接受 RGB 整数或 `'#RRGGBB'`。不透明度 `a` 为 0 到 1，省略时为 1。

| 用途 | 方法 |
| --- | --- |
| 以中心定位 | `g.circle(x,y,r,c,a)`、`g.ellipse(x,y,rx,ry,c,a)`、`g.glow(x,y,r,c,a)`、`g.ring(x,y,r,线宽,c,a)` |
| 以左上角定位 | `g.rect(x,y,宽,高,c,a)`、`g.gradient(x,y,宽,高,上色,下色,a)` |
| 文字和内置图案 | `g.text(x,y,字号,c,a,文字)`、`g.image(形态编号,x,y,尺寸,a)`，均以中心定位 |
| 线段和填色多边形 | `g.line(x1,y1,x2,y2,线宽,c,a)`、`g.poly([x1,y1,x2,y2,x3,y3],c,a)` |
| 路径 | `g.beginPath()`、`g.moveTo(x,y)`、`g.lineTo(x,y)`、`g.bezierTo(cx1,cy1,cx2,cy2,x,y)`、`g.closePath()`、`g.fill(c,a)`、`g.stroke(线宽,c,a)` |
| 透视投影 | `g.project(x,y,z,焦距)` 将相对屏幕中心的三维位置投影成 `{x,y,scale}`。焦距默认 600，深度 z 必须大于负焦距 |

自由模式使用严格模式的同步 JavaScript。可定义函数、使用数组和数学运算。没有 DOM、网络、文件、外部模块和系统命令接口。程序在 Windows x64 和 Mac 上使用相同的脚本引擎，字体和像素渲染随系统略有差异。每屏脚本堆上限 24 MiB，初始化预算约 300 毫秒，每帧约 75 毫秒，超时在引擎检查点中断。每帧最多 4096 条底层绘图指令，还会检查路径复杂度和绘图量。单段文字最多 512 个 UTF-8 字节。请用 `dt` 推进动画，不要写等待循环。

## 旧版脚本兼容

原「轻量」入口已移除。收藏和最近记录里的 `EeveeScene/1` 脚本仍可使用，粘贴完整脚本会显示「旧版脚本」。运行、调参、修复和导出都保留原格式。清空后按本页模式生成，另开标签默认自动选择。下面三个旧版示例可以直接粘贴。

**冬夜倒计时**持续 10 秒，可调节时长、飘雪、速度、文字颜色、雪花数量和倒计时开关。

```text
<#EeveePanel:range|时长|1|60|1|10;toggle|飘雪|1;range|雪花速度|0|240|0.5|56.5;color|文字颜色|#FFF0B4;range|雪花数量|1|500|1|160;toggle|显示文字|1#>EeveeScene/1;duration|@1;stars|#FFD788|45|35|7|90;snow|#E6F5FF|@5|@3|7|90|@2;countdown|@4|162|50|50|100|@6
```

**柔光和时钟**会持续显示，在「当前」里停止。可开关右上角时钟。

```text
<#EeveePanel:color|柔光色|#FFA45A;range|强度|0|35|0.5|12;toggle|显示时钟|1#>EeveeScene/1;duration|0;tint|@1|@2;clock|#FFFFFF|36|85|10|94|@3
```

**水面气泡**会在 30 秒后结束。

```text
<#EeveePanel:range|速度|10|150|5|40;range|数量|5|100|5|25;color|颜色|#77CDFF#>EeveeScene/1;duration|30;bubbles|@3|@2|@1|32|85
```

## 旧版脚本格式与共用控件

一行最多 8,192 个字符，也受指令长度设置限制。开头用 `<#EeveePanel:...#>` 声明 1 到 16 个控件，接着写 `EeveeScene/1;duration|秒数` 和 1 到 8 个图层。各控件和各条绘图指令分别用分号分隔，字段用竖线分隔，末尾不加分号。

- `range|名称|最小值|最大值|步长|默认值` 表示数字滑块，支持小数。
- `color|名称|#RRGGBB` 表示选色器。
- `toggle|名称|1` 表示默认开启的开关，0 为关闭。
- `choice|名称|默认序号|选项一|选项二` 表示下拉菜单，支持 2 到 12 项，序号从 0 开始。

用 `@1` 引用第一个控件，`@2` 引用第二个，以此类推。所有控件都要使用。数值参数可引用滑块或选项序号，控件的整个范围都要符合要求。颜色可引用选色器。图层末尾可加一个开关，如 `|@3`。时长可为 0 到 86,400 秒，0 表示手动停止。有倒计时图层时，最短时长为 1 秒。

| 图层 | 从左到右的字段 |
| --- | --- |
| tint | 颜色、不透明度（最高 90） |
| snow、rain、stars、bubbles | 颜色、数量（1 到 500 的整数）、速度（0 到 300）、尺寸（1 到 60）、不透明度 |
| text | 文字（最多 120 字符）、颜色、字号（10 到 240）、X、Y、不透明度 |
| clock、countdown | 颜色、字号（10 到 240）、X、Y、不透明度 |
| circle、rect | 颜色、宽、高（各 1 到 1,200）、X、Y、不透明度 |
| buddy | 形态编号（0 到 8 的整数）、尺寸（20 到 400）、X、Y、水平速度（0 到 300）、不透明度 |

每块屏幕单独绘制。X、Y 代表图形中心距左侧、顶部的百分比。位置和不透明度都填 0 到 100 的数值，不写百分号。形态编号依次对应伊布、水、雷、火、太阳、月亮、叶、冰和仙子。字体、缩放和颜色显示可能随系统略有不同。

## 维护与检查

`SceneProgram.cs` 校验版本、参数类型和范围，编辑器通过 `FreeSyntax.cs` 检查 JavaScript。Windows 任务与独立 EXE 共同使用 `SceneRenderer.cs` 和 `FreeRenderer.cs`。Mac 将图层或 JavaScript 和控件数据写入 Task.plist，再打包 AppKit 播放器。两端共用 `Standalone/Free/ee.c` 中的 [QuickJS](https://bellard.org/quickjs/) 运行环境和绘图指令。修改协议时请同步更新两个渲染器、生成规则与导出检查。

用安装了 ziglang 0.14.1 的 Python 3.11 及以上环境依次运行 `python src/Standalone/Free/build.py` 和 `python src/Standalone/Mac/build.py`。首次构建下载并校验指定版本的 QuickJS 源码。两个命令都可加 `--check` 复核二进制。常规 Windows 打包直接嵌入已构建的模板。离线测试使用 `EEVEE_UI=desktop-routing`、 `EEVEE_UI=free-generation`、`free-engine`、`scene-generation`、`scene-engine`、`mac-export`、`export`、`desktop-command`、`task-host`。
