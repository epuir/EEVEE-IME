namespace EeveeIme {
  // Shared by desktop generation, explicit repairs and task discussion.
  internal static class FreeGeneration {
    internal const string Example=
      "<#EeveePanel:range|速度|1|10|1|3;color|星光|#FFCC66;range|星数|12|180|1|90#>EeveeJS/1;duration|0;"+
      "function draw(g,t,dt,w,h,p,s,mouse){s.a=(s.a||0)+dt*p[0]*0.25;"+
      "const x=mouse.inside?mouse.x:w/2,y=mouse.inside?mouse.y:h/2;"+
      "for(let i=0;i<p[2];i++){const a=i*2.4+s.a,r=12*Math.sqrt(i+1);"+
      "g.glow(x+Math.cos(a)*r,y+Math.sin(a)*r,9,p[1],0.88);}}";
    internal const string Language=
      "EEVEE 跨平台自由编程。仅支持桌面绘图。无法实际完成的系统操作请只回复 UNSUPPORTED，不要用动画模拟执行结果。每份脚本严格写成一行，格式为 "+
      "<#EeveePanel:控件;控件#>EeveeJS/1;duration|秒数;function draw(g,t,dt,w,h,p,s,mouse){完整 JavaScript 代码}。\n"+
      SceneGeneration.PanelRules+
      "时长 0 至 86400 秒，0 表示手动停止。也可写 duration|@1 引用第 1 个控件，控件必须是 range，整个范围必须有效。"+
      "只有时长使用 @。JavaScript 每帧从数组 p 读取实时参数，第一个控件为 p[0]，依次类推。颜色为整数，开关为 0/1，选项为从 0 开始的下标。\n"+
      "必须具名声明 function draw(g,t,dt,w,h,p,s,mouse)，由引擎每帧调用。每帧开始时画面透明清空，请重绘完整效果，默认保留透明背景。"+
      "t 是已运行秒数，dt 是帧间隔秒数，w 和 h 是屏幕宽高，左上原点，向右向下，单位为逻辑像素。"+
      "s 是跨帧保留的可变对象，初始为空。mouse.inside 表示光标在本屏，mouse.x 和 mouse.y 在屏外为 -1。"+
      "可用辅助函数、循环、数组、Math、Date 等，自行设计算法和动画。顶层仅定义常量和函数。不要用单行注释、模块、异步、eval、Function、"+
      "Atomics、定时器、DOM、网络、文件、系统接口或外部库。限制循环及状态大小，每帧最多 4096 条绘图命令，ring 和 poly 按展开后的路径计数。"+
      "坐标绝对值最多 32768，尺寸和半径不得为负，线宽和字号在 0 到 1024 之间，字号须大于 0，每段文字最多 512 个 UTF-8 字节。\n"+
      "只用以下 g 方法。c 是 0xRRGGBB 整数或 '#RRGGBB' 字符串，a 是 0 到 1 的不透明度，位于末尾时可省略默认为 1。"+
      "中心坐标用 g.circle(x,y,r,c,a)、g.ellipse(x,y,rx,ry,c,a)、g.glow(x,y,r,c,a)、g.ring(x,y,r,线宽,c,a)、"+
      "g.text(x,y,字号,c,a,字符串)、g.image(形态编号,x,y,尺寸,a)，伊布、水、雷、火、太阳、月亮、叶、冰、仙子依次为 0 至 8。"+
      "左上角坐标用 g.rect(x,y,宽,高,c,a)、g.gradient(x,y,宽,高,顶部颜色,底部颜色,a)。"+
      "线段 g.line(x1,y1,x2,y2,线宽,c,a)，多边形 g.poly([x1,y1,x2,y2,x3,y3],c,a)。"+
      "绘制路径依次用 g.beginPath()、g.moveTo(x,y)、g.lineTo(x,y) 或 g.bezierTo(cx1,cy1,cx2,cy2,x,y)、"+
      "可选 g.closePath()、g.fill(c,a) 和 g.stroke(线宽,c,a)。"+
      "g.project(x,y,z,焦距) 把相对屏幕中心的偏移透视投影成 {x,y,scale}，返回屏幕绝对坐标，焦距默认 600，焦距和 z 加焦距都须为正。\n"+
      "语法示例\n"+Example;
  }
}
