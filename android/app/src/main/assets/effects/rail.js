// 画轨运球 · 云上的机械工坊
// Horizontal units stay fixed. Vertical coordinates rescale when opening fullscreen.
const TAU = 2*Math.PI;
const titles = ['云端码头','齿轮峡谷','弹簧高地'];
const ink='#203f51', paper='#fff7da', green='#21ad96', red='#e75043', orange='#ffad3b';
const clamp = (x,lo,hi)=>Math.max(lo,Math.min(hi,x));
const dist = (x,y)=>Math.sqrt(x*x+y*y);
let c, stage=0, H=0, topY, bottomY, S, dx, dy, clock=0, sky, tiny=false;
let sy,gy,py,blade,limit,used=0, strokes=[], pencil, ball;
let state='plan', reason='', phaseTime=0, runningTime=0, accumulator=0, down=false, padTime=0;
const startX=78, goalX=551, padX=314, radius=17, contact=22, step=1/180;

function layout(f){
    tiny=!!f.overlay;
    S=tiny ? Math.min(f.w*.39/640,f.h*.18/272) : Math.min(f.w/640,f.h/390);
    const height=tiny?272:Math.min(1480,f.h/S), tall=height>660;
    topY=tiny?0:tall?142:58;
    bottomY=tiny?height:height-(tall?126:82);
    dx=tiny?f.w*.96-640*S:(f.w-640*S)/2;
    dy=tiny?f.h*.17:(f.h-height*S)/2;
    const old=H;
    H=bottomY-topY;
    sy=H*.235;
    gy=H*(stage===2?.34:.795);
    py=H*.798;
    blade={x:319, y:H*.505, r:clamp(H*.135,34,67)};
    limit=stage===0 ? dist(475,.55*H)+160 : stage===1 ? 365+dist(160,.52*H) : dist(224,.548*H)+105;
    if(old && Math.abs(H-old)>.001){
        const k=H/old;
        finishStroke();
        for(const track of strokes) for(const p of track) p.y*=k;
        measure();
        if(ball){
            ball.y=state==='plan'?sy-radius:state==='won'?gy-6:ball.y*k;
            ball.vy*=k;
        }
    }
}
function rewind(){
    state='plan'; reason=''; phaseTime=runningTime=accumulator=padTime=0;
    ball={x:startX,y:sy-radius,vx:0,vy:0,angle:0,boost:false};
    pencil=null;
}
function reset(){ strokes=[]; used=0; rewind(); }
function play(){
    rewind(); state='run'; ball.vx=134;
}
function undo(){
    rewind();
    strokes.pop(); measure();
}
function append(x,y,last){
    if(!pencil) return;
    x=clamp(x,0,640); y=clamp(y,0,H);
    if(pencil.docked){
        if(x<122) return;
        if(x<174) y=Math.max(y,sy+6);
        else pencil.docked=false;
    }
    const p=pencil[pencil.length-1], d=dist(x-p.x,y-p.y);
    if(d<(last?1:6)) return;
    const k=clamp((limit-used)/d,0,1);
    if(k>0){
        pencil.push({x:p.x+(x-p.x)*k, y:p.y+(y-p.y)*k});
        used+=d*k;
    }
    if(k<1) finishStroke();
}
function finishStroke(){
    if(!pencil) return;
    if(pencil.length<2) strokes.pop();
    else {
        // Suppress finger jitter without losing corners or displacing either anchor.
        for(let pass=0;pass<3;pass++){
            let prev=pencil[0];
            for(let i=1;i<pencil.length-1;i++){
                const p=pencil[i],n=pencil[i+1];
                if(dist(n.x-prev.x,n.y-prev.y)<64) pencil[i]={
                    x:(prev.x+2*p.x+n.x)/4,
                    y:(prev.y+2*p.y+n.y)/4
                };
                prev=p;
            }
        }
        measure();
    }
    pencil=null;
}
function measure(){
    used=0;
    for(const t of strokes)for(let i=1;i<t.length;i++)used+=dist(t[i].x-t[i-1].x,t[i].y-t[i-1].y);
}
function device(f){
    const events=f.stroke || [{x:f.x,y:f.y,phase:f.tap?'start':f.down?'move':down?'end':'idle'}];
    down=f.down;
    for(const e of events){
        const x=(e.x-dx)/S, yy=(e.y-dy)/S, y=yy-topY;
        if(e.phase==='start'){
            finishStroke();
            if(x<0||x>640) continue;
            if(yy>=bottomY){
                if(x<185) undo();
                else if(x<359) reset();
                else if(state==='won'){
                    stage=(stage+1)%3; reset(); layout(f); rewind();
                } else if(state==='run') rewind();
                else play();
                continue;
            }
            if(state==='won'||y<0||y>H) continue;
            if(state==='fail') rewind();
            if(used>=limit||strokes.length>=32) continue;
            if(dist(x-startX,y-sy)<51) {
                pencil=[{x:98,y:sy+6}]; pencil.docked=true;
            } else pencil=[{x,y}];
            strokes.push(pencil);
        } else if(e.phase==='move') append(x,y,false);
        else if(e.phase==='end'||e.phase==='cancel'){
            if(e.phase==='end') append(x,y,true);
            finishStroke();
        }
    }
}
function end(won,msg){
    state=won?'won':'fail'; phaseTime=0; pencil=null; reason=msg;
    if(won){ ball.x=goalX; ball.y=gy-6; }
}
// Project onto the closest capsule, then remove only inward velocity. Using one
// normal per pass prevents a seam on a densely sampled curve from trapping the ball.
function collide(b){
    let best=contact, nx=0,ny=0;
    for(const track of strokes){
        for(let i=1;i<track.length;i++){
            const a=track[i-1],p=track[i];
            if(b.x<Math.min(a.x,p.x)-contact||b.x>Math.max(a.x,p.x)+contact
                ||b.y<Math.min(a.y,p.y)-contact||b.y>Math.max(a.y,p.y)+contact) continue;
            const vx=p.x-a.x,vy=p.y-a.y;
            const k=clamp(((b.x-a.x)*vx+(b.y-a.y)*vy)/(vx*vx+vy*vy),0,1);
            const x=b.x-a.x-k*vx,y=b.y-a.y-k*vy,d=dist(x,y);
            if(d>.001&&d<best){
                best=d; nx=x/d; ny=y/d;
            }
        }
    }
    if(best===contact) return;
    b.x+=nx*(contact-best); b.y+=ny*(contact-best);
    const push=Math.min(0,nx*b.vx+ny*b.vy);
    b.vx-=push*nx; b.vy-=push*ny;
}
function stepBall(){
    const b=ball;
    runningTime+=step;
    b.vy+=H*3.7*step;
    b.vy=clamp(b.vy,-2500,1600);
    b.vx=clamp(b.vx,-420,420);
    b.x+=b.vx*step; b.y+=b.vy*step;
    b.angle+=b.vx*step/radius;
    if(b.x>=17&&b.x<=123&&b.y>sy-radius&&b.y<=sy+radius&&b.vy>=0){
        b.vy=0; b.y=sy-radius;
    }
    if(!b.boost||b.vy>0) collide(b);
    if(stage===1&&dist(b.x-blade.x,b.y-blade.y)<radius+blade.r-3) return end(false,'碰到齿轮，试着绕上方');
    if(stage===2&&!b.boost&&Math.abs(b.x-padX)<70&&b.y>=py-contact-4&&b.y<py+10&&b.vy>=0){
        b.boost=true; b.y=py-contact; b.vy=-2.10*H;
        b.vx=(goalX-b.x)/.86; padTime=.52;
    }
    if(Math.abs(b.x-goalX)<61&&b.y>=gy-34&&b.y<=gy+26&&b.vy>=0){
        if(stage===2&&!b.boost) return end(false,'先踩弹簧，解锁终点');
        return end(true,'');
    }
    if(b.y>H+radius||b.x>668||b.x< -24||runningTime>7)
        end(false,stage===2?'画到弹簧上方试试':'没接住，撤销再画一笔');
}
function demo(f){
    if(!strokes.length){
        const route=stage===0?[[99,sy+6],[266,H*.43],[420,H*.62],[550,gy+4]]:
            stage===1?[[95,sy+7],[252,H*.275],[380,H*.285],[542,gy]]:
            [[96,sy+8],[195,H*.46],[299,py+5]];
        pencil=[]; strokes.push(pencil);
        for(const [x,y] of route) pencil.push({x,y});
        pencil=null;
    }
    if(state==='plan'&&phaseTime>.75) play();
    if((state==='fail'||state==='won')&&phaseTime>1.4){
        stage=(stage+1)%3; reset(); layout(f); rewind();
    }
}
function update(f){
    layout(f); if(!ball) rewind();
    if(tiny) demo(f); else device(f);
    const delta=Math.min(.14,f.dt);
    clock+=delta; phaseTime+=delta; padTime=Math.max(0,padTime-delta);
    if(state==='run'){
        accumulator+=delta;
        while(state==='run'&&accumulator>=step){ accumulator-=step; stepBall(); }
    }
}

function paint(color,edge,width){
    if(color){ c.fillStyle=color; c.fill(); }
    if(edge){ c.strokeStyle=edge; c.lineWidth=width||3; c.stroke(); }
}
function oval(x,y,w,h,color,edge,line){
    c.beginPath(); c.ellipse(x,y,w,h,0,0,TAU); paint(color,edge,line);
}
function rect(x,y,w,h,r,color,edge,line){
    r=Math.min(r,w/2,h/2);
    c.beginPath(); c.moveTo(x+r,y); c.arcTo(x+w,y,x+w,y+h,r);
    c.arcTo(x+w,y+h,x,y+h,r); c.arcTo(x,y+h,x,y,r); c.arcTo(x,y,x+w,y,r); c.closePath();
    paint(color,edge,line);
}
function path(a,color,edge,line){
    c.beginPath(); c.moveTo(a[0],a[1]);
    for(let i=2;i<a.length;i+=2) c.lineTo(a[i],a[i+1]);
    if(color) c.closePath(); paint(color,edge,line);
}
function line(a,color,width){ path(a,null,color,width); }
function type(t,x,y,n,col,align){
    c.font='bold '+n+'px sans-serif'; c.fillStyle=col;
    c.textAlign=align||'center'; c.textBaseline='middle'; c.fillText(t,x,y+1);
}
function ramp(y,h,...colors){
    const g=c.createLinearGradient(0,y,0,y+h);
    colors.forEach((p,i)=>g.addColorStop(i/(colors.length-1),p));
    return g;
}
function move(x,y,a=0,s=1){ c.save(); c.translate(x,y); c.rotate(a); c.scale(s,s); }
function cloud(x,y,s){
    move(x,y,0,s);
    c.beginPath(); c.moveTo(-86,9);
    c.bezierCurveTo(-113,-7,-81,-29,-56,-20);
    c.bezierCurveTo(-53,-59,7,-76,22,-28);
    c.bezierCurveTo(47,-42,67,-27,64,-10);
    c.bezierCurveTo(94,-14,106,14,82,14);
    c.closePath(); paint('#fff8e6');
    c.restore();
}
function pin(x,y,r){
    oval(x,y,r,r,'#fff3ba',ink,2);
    line([x-r*.38,y+r*.38,x+r*.38,y-r*.38],ink,1.5);
}
function gear(x,y,r,angle,danger){
    move(x,y,angle,r/40);
    const a=[];
    for(let i=0;i<12;i++){
        for(const [phase,p] of [[0,30],[.1,39],[.64,39],[.74,30]]){
            const t=(i+phase)*TAU/12; a.push(Math.cos(t)*p,Math.sin(t)*p);
        }
    }
    path(a,danger?'#f05644':'#d58a38',ink,3);
    oval(0,0,26,26,danger?'#ff955a':'#ffce61',ink,2);
    for(let i=0;i<6;i++){
        oval(0,17,4,5,danger?'#9c3744':'#a05b3e'); c.rotate(TAU/6);
    }
    pin(0,0,10); c.restore();
}
function mill(x,y,s,a){
    move(x,y,0,s);
    path([-11,8,-21,68,21,68,11,8],'#f4e3bc','#587d83',2);
    rect(-5,44,10,24,4,'#557582');
    path([-20,9,0,-20,20,9],'#d77c53','#587d83',2);
    c.rotate(a);
    for(let i=0;i<4;i++){
        line([0,0,0,-57],'#54717a',3);
        path([0,-15,15,-49,2,-56],'#fff2c5','#66858b',2); c.rotate(TAU/4);
    }
    oval(0,0,7,7,orange,'#587d83',2); c.restore();
}
function island(x,y,w,h,accent){
    move(x,y);
    const r=w/2;
    path([-r,-1,-r+10,23,-r*.5,h*.62,-r*.34,h*.96,-r*.12,h*.79,
        r*.13,h,r*.42,h*.59,r*.67,h*.51,r-6,18,r,2],
        ramp(0,h,'#ba7956','#655467','#515776'),ink,3);
    path([-r+9,19,-r*.31,21,-r*.45,h*.56,-r*.72,h*.42],'#df985a');
    path([15,h*.92,24,19,r*.81,13,r*.63,h*.48,r*.38,h*.55],'#554560');
    path([-10,11,19,19,4,h*.74,-8,h*.56],'#916054');
    rect(-r,-4,w,23,11,'#198378',ink,3);
    for(let i=0;i<5;i++){
        const u=-r+14+i*(w-28)/4;
        oval(u,11,12,10+(i*13%7),'#1b9678');
        if(i%2){
            line([u,18,u+3,37,u-3,46],'#286868',3);
            oval(u+4,32,6,4,'#4fc287');
        }
    }
    rect(-r+1,-9,w-2,17,8,accent?'#bedd55':'#71d38a','#286868',2);
    line([-r+12,-5,r-12,-5],'#edfb92',3);
    c.restore();
}
function balloon(x,y,s){
    move(x,y,.06*Math.sin(clock),s);
    line([-17,18,-9,52,10,52,17,18],ink,2);
    rect(-10,45,20,14,4,'#a9673c',ink,2); rect(-13,43,26,5,2,orange,ink,2);
    c.beginPath(); c.moveTo(0,-43);
    c.bezierCurveTo(-48,-43,-48,3,-11,32); c.lineTo(11,32);
    c.bezierCurveTo(48,3,48,-43,0,-43); paint('#ec6551',ink,3);
    c.beginPath(); c.moveTo(0,-43);
    c.bezierCurveTo(-25,-41,-22,8,-6,32); c.lineTo(6,32);
    c.bezierCurveTo(22,8,25,-41,0,-43); paint(paper);
    rect(-13,28,26,7,3,'#e1a943',ink,2);
    c.restore();
}

function backdrop(f){
    const cacheKey=f.w+'x'+f.h+'-'+stage;
    if(!sky||sky.key!==cacheKey){
        const bg=new OffscreenCanvas(f.w,f.h), old=c;
        sky={key:cacheKey,bg};
        c=bg.getContext('2d');
        c.lineCap=c.lineJoin='round';
        c.translate(dx,dy+topY*S); c.scale(S,S);
        const left=-dx/S, width=f.w/S, ceiling=-dy/S-topY, depth=f.h/S;
        c.fillStyle=ramp(ceiling, depth,stage===2?'#6a95d8':'#4bbdd9',
            stage===1?'#fde5bb':'#adf1ea','#ffe6ae');
        c.fillRect(left,ceiling,width,depth);
        const sunX=401, sunY=H*(H>520?.064:.13);
        for(const [r,opacity] of [[104,.13],[79,.17],[61,.22],[43,1]]){
            c.globalAlpha=opacity; oval(sunX,sunY,r,r,'#fff7c0');
        }
        c.globalAlpha=1;
        for(let j=0;j<2;j++){
            const points=[left,depth];
            for(let u=left-60;u<=left+width+60;u+=48){
                const y=(.75+j*.17+.1*Math.sin(.027*u+j)+.15*Math.sin(.009*u+.9*j))*H;
                points.push(u,y,u+12,y-5);
            }
            points.push(left+width,depth);
            path(points,j?'#87cbc0':'#94d5ce');
        }
        c.globalAlpha=.72;
        for(let i=-3;i<3;i++){
            cloud(300+i*265, H*(.89+.05*Math.sin(i*8)),1.6);
        }
        c.globalAlpha=1;
        for(let i=-3;i<6;i++) cloud(62+i*193,.965*H+12+19*Math.sin(i*2),1.35);
        c.globalAlpha=.67;
        if(H>460){
            cloud(67,H*.41,1); cloud(581,H*.56,1.1);
            cloud(392,H*.86,1.18);
        }
        c.restore(); c=old;
    }
    c.save();c.setTransform(1,0,0,1,0,0);c.drawImage(sky.bg,0,0);c.restore();
    c.globalAlpha=.78;
    cloud(5+Math.sin(clock*.21)*36, H*.113,1);
    cloud(598+Math.cos(clock*.11)*64,H*.175,.92);
    cloud(280+Math.sin(clock*.13)*54,H*.31,.63);
    c.globalAlpha=.65;
    const city=H*(stage===2?.68:.64);
    island(156,city+35,108,52,false);
    mill(147,city,.65,clock*.55);
    if(H>420){
        island(517,H*.62,92,50,false);
        mill(520,H*.62-42,.65,clock*.55);
    }
    c.globalAlpha=1;
    balloon(220+Math.sin(clock*.35)*19,H*(H>460?.102:.108)+5*Math.cos(clock*.84),H>460?.96:.61);
    for(let b=0;b<3;b++){
        const u=470+b*28+8*Math.sin(clock*.67),v=H*.07+12*Math.sin(b*2);
        const flap=4+2*Math.cos(clock*4+b);
        line([u-7,v-flap,u,v,u+7,v-flap],'#3a8795',2.4);
    }
}
function station(){
    move(71,sy);
    island(0,12,144,86,true);
    // The brass cradle and small push piston.
    gear(-27,42,19,-clock*.8,false);
    gear(3,43,11,clock*1.4,false);
    rect(-64,-44,21,41,6,'#247b83',ink);
    rect(-68,-51,29,12,4,orange,ink);
    rect(-51,-23,26,11,4,paper,ink);
    rect(-30,-33,10,33,4,red,ink);
    rect(-59,-2,112,12,5,ramp(-3,13,'#ffe791','#ce763c'),ink);
    pin(-45,4,3.8); pin(35,4,3.8);
    if(!tiny && state==='plan'){
        const k=42+5*Math.sin(clock*4);
        path([k-3,-30,k+11,-20,k-3,-10,k+2,-20],paper,ink,2);
    }
    c.restore();
}
function goal(){
    move(goalX,gy);
    island(0,41,155,88,false);
    rect(33,-81,6,91,2,paper,ink,2);
    oval(36,-83,6,6,orange,ink,2);
    move(39,-78);
    const flagOffset=3*Math.sin(clock*4);
    path([0,0,39,flagOffset,39,30+flagOffset,0,30],paper,ink,2.6);
    for(let x=0;x<4;x++) for(let y=0;y<3;y++){
        if((x+y)%2) rect(x*9.7,y*10+x*.25*flagOffset,9.9,10,0,ink);
    }
    c.restore();
    path([-54,0,-33,36,33,36,54,0],ramp(0,36,'#f58b4c','#b44937'),ink,3);
    path([-47,5,-27,31,-15,31,-23,5],'#ffbf52');
    rect(-61,-6,122,20,8,'#feb24f',ink,3);
    oval(0,-3,59,12,'#944b32',ink,3); oval(0,-2,49,8,'#503349');
    pin(-45,13,4); pin(45,13,4);
    if(stage===2&&!ball.boost){
        rect(-10,-48,20,24,9,null,ink,5);
        rect(-16,-38,32,23,5,orange,ink);oval(0,-27,3,5,ink);
    }else if(state!=='won'){
        move(-4,-39+5*Math.sin(clock*4));
        path([-7,-15,7,-15,7,0,17,0,0,16,-17,0,-7,0],state==='run'?'#fff48f':'#9bf574',ink,3);
        c.restore();
    }
    c.restore();
}
function spring(){
    move(padX,py);
    island(0,43,138,71,true);
    const p=-22*Math.sin(padTime*32)*padTime/.52;
    for(const x of [-36,36]){
        const a=[];
        for(let j=0;j<=6;j++) a.push(x+(j%2?12:-12),p+(34-p)*j/6);
        line(a,ink,9);line(a,'#fdbe50',4);
    }
    rect(-69,p-8,138,20,7,'#e2593b',ink);
    rect(-69,p-10,138,10,4,'#fff3b9',ink,2);
    for(let k=-2;k<=2;k++) path([k*24-7,p-8,k*24,p-16,k*24+7,p-8],orange,ink,2);
    if(!ball.boost){
        move(3,-34+Math.sin(clock*4)*3,.41);
        path([0,-19,18,-2,7,-2,7,14,-7,14,-7,-2,-18,-2],'#ffcb40',ink);
        c.restore();
    }
    c.restore();
}
function marble(b){
    if(state==='fail'&&b.y>H) return;
    move(b.x,b.y);
    const g=c.createRadialGradient(-7,-8,2,0,0,radius);
    g.addColorStop(0,'#ff9c5b');g.addColorStop(.55,'#f14631');g.addColorStop(1,'#a32038');
    oval(0,0,radius,radius,g,ink,3);
    c.rotate(b.angle-.5);
    oval(0,0,radius-2,7,null,'#fff3b5',3.8);
    c.rotate(.5-b.angle);
    oval(-6,-8,4,3,'white');
    c.restore();
}
function rails(){
    if(!tiny && !strokes.length&&state==='plan'&&stage===0){
        c.setLineDash([9,13]); c.lineDashOffset=-clock*24;
        const a=[110,sy+7,260,H*.4,387,H*.58,537,gy];
        line(a,'#336878',6); line(a,'#ffec8c',3.4);
        c.setLineDash([]);
        const p=.5+.38*Math.sin(clock*1.27);
        move(110+420*p,sy+8+(gy-sy-4)*p,-.34);
        path([0,0,4,-19,19,-11],paper,ink,2);
        path([4,-19,17,-46,32,-39,19,-11],orange,ink,2.5);
        path([17,-46,20,-53,35,-46,32,-39],'#f36b54',ink,2.5);
        line([11,-15,24,-42],paper,2);
        c.restore();
    }
    for(const track of strokes){
        if(!track.length) continue;
        const start=track[0],end=track[track.length-1];
        c.beginPath();c.moveTo(start.x,start.y);
        for(let i=1;i<track.length;i++) c.lineTo(track[i].x,track[i].y);
        paint(null,ink,14); paint(null,'#db7a38',9); paint(null,'#ffd967',6);
        c.setLineDash([4,15]); paint(null,paper,3); c.setLineDash([]);
        pin(start.x,start.y,7);
        if(track.length>1) pin(end.x,end.y,7);
    }
}
function scene(f){
    if(!tiny) backdrop(f);
    station(); goal();
    if(stage===2) spring();
    rails();
    if(stage===1) gear(blade.x,blade.y,blade.r,clock*1.7,true);
    marble(ball);
    if(state==='won'){
        for(let i=-1;i<=1;i++){
            const k=Math.min(1,phaseTime*3);
            move(goalX-7+i*37,gy-16-(i?35:63)*k,Math.sin(clock*2+i)*.17,k);
            const a=[];
            for(let n=0;n<10;n++){
                const r=n%2?10:20;
                a.push(Math.sin(n*.6283)*r,-Math.cos(n*.6283)*r);
            }
            path(a,'#ffce37',ink,2.5); c.restore();
        }
    }
}
function button(x,w,label,action,accent,tall){
    move(x,bottomY+(tall?14:6));
    const h=tall?77:62;
    rect(0,5,w,h,18,'#25475a');
    rect(0,0,w,h,18,accent?ramp(0,h,'#ffdd69','#ffad43'):paper,ink,3);
    line([17,5,w-17,5],'#fff9dd',3);
    move(34,h/2);
    if(action==='undo'){
        line([-10,-6,2,-6,8,-4,11,2,9,8,5,11,-6,11],ink,4.5);
        path([-15,-6,-4,-15,-4,3],ink);
    } else if(action==='play') path([-8,-13,13,0,-8,13],ink);
    else if(action==='stop') rect(-10,-10,20,20,4,ink);
    else if(action==='skip'){
        path([-12,-12,7,0,-12,12],ink); line([11,-11,11,11],ink,4);
    } else {
        c.beginPath(); c.arc(0,0,11,-1.6,3.65); paint(null,ink,4);
        path([-6,-12,3,-18,3,-6],ink);
    }
    c.restore();
    type(label,w*.5+15,h/2,tall?27:25,ink);
    c.restore();
}
function controls(){
    const tall=topY>100, fill=Math.max(0,1-used/limit);
    const won=state==='won', fail=state==='fail', live=state==='run';
    const text=won?(stage===2?'三关全通！':'成功送达！'):fail?reason:live?'小球出发啦':used>=limit?'轨道用完了，点撤销':
        strokes.length?'点放球，试试你的轨道':['画线连到漏斗，再放球','画轨道绕开红齿轮','画到弹簧，弹进漏斗'][stage];
    move(0,tall?22:7);
    rect(10,0,tall?245:196,tall?60:46,19,ink);
    const q=tall?30:23;
    oval(39,q,tall?22:18,tall?22:18,'#ffca49');
    type(stage+1,39,q,tall?27:23,ink);
    type(titles[stage],tall?154:127,q,tall?29:25,paper);
    const mx=tall?281:484;
    rect(mx,0,tall?248:145,tall?60:46,19,paper,ink,2.5);
    const size=tall?123:73;
    rect(mx+11,q-7,size,14,7,ink);
    if(fill>0) rect(mx+14,q-4,(size-6)*fill,8,4,fill<.18?red:green);
    type(Math.round(fill*100)+'%',mx+size+(tall?66:39),q,tall?25:20,ink);
    if(tall){
        rect(12,71,616,43,15,'#ffffff95');
        type(text,320,91,25,fail?'#aa303a':ink);
    }else{
        rect(213,2,263,42,16,'#ffffffbf');
        type(text,344,22,text.length>10?21:23,fail?'#ae2d3b':ink);
    }
    c.restore();
    button(11,166,'撤销','undo',false,tall);
    button(187,165,'重画','restart',false,tall);
    button(362,267,won?(stage===2?'再玩一轮':'下一关'):live?'收球':fail?'再试一次':'放球',
           won?'skip':live?'stop':'play',true,tall);
}
function draw(f){
    update(f);
    c=f.ctx; c.clearRect(0,0,f.w,f.h);
    c.save(); c.lineCap=c.lineJoin='round';
    c.translate(dx,dy); c.scale(S,S);
    c.save(); c.translate(0,topY); scene(f); c.restore();
    if(!tiny) controls();
    c.restore();
}
