// EEVEE 2d 掌心水族箱
// World units follow the short edge. Reflow the same reef inhabitants on resize.
const {sin,cos,PI,exp,hypot,abs,min,max,sqrt}=Math, tau=2*PI;
const cap=(x,a,b)=>min(b,max(a,x));
let c,W,H,S,t,art,flow=0,lean=0,omega=0,tilt=0,gravity=1;
const fish=[],crumbs=[],bubbles=[],waves=[],N=48;
const z=new Float32Array(N+1),vz=z.slice(),line=z.slice();
const star={r:16,vx:0,vy:0};
let seed=5341;
function rnd(){ seed=(Math.imul(seed,1664525)+1013904223)>>>0; return seed/4294967296 }
function color(g,tones) {
    tones.forEach((v,i)=>g.addColorStop(i/(tones.length-1),v));
    return g;
}
const grad=(x,y,a,b,...v)=>color(c.createLinearGradient(x,y,a,b),v);
function dot(x,y,r,h,v,a=0) {
    c.beginPath(); c.ellipse(x,y,r,h,a,0,tau);
    c.fillStyle=v; c.fill();
}
function halo(x,y,r,v) {
    dot(x,y,r,r,color(c.createRadialGradient(x,y,0,x,y,r),[v,'transparent']));
}
const outlines=new Map();
function curve(path,v,l=0) {
    if(!outlines.has(path))outlines.set(path,new Path2D(path));
    const p=outlines.get(path);
    if(l){ c.strokeStyle=v; c.lineWidth=l; c.stroke(p) }
    else { c.fillStyle=v; c.fill(p) }
}
function place(x,y,s=1,a=0) {
    c.save(); c.translate(x,y); c.rotate(a); c.scale(s,s);
}
function paint(v,l) {
    c.strokeStyle=v;c.lineWidth=l;c.stroke();
}
const sand=x=>H-21-36*(.48+.5*cos(x/W*tau)) - 4*sin(x*.058);
function sky() {
    c.fillStyle=grad(0,0,0,.21*H,'#59caf7','#b6f5ff','#ffefb7');
    c.fillRect(0,0,W,H*.175);
    c.fillStyle=grad(0,H*.17,0,H*.36,'#88dceb','#04a3ca');
    c.fillRect(0,H*.172,W,H*.188);
    for(let i=0;i<9;i++) {
        const x=rnd()*W,y=H*(.041+rnd()*.079);
        for(let j=0;j<6;j++)dot(x+j*9,y,18,3+7*rnd(),'#ffffff9f');
    }
    const sunx=W*.604,suny=H*.084;
    dot(sunx,suny,80,80,color(c.createRadialGradient(sunx,suny,7,sunx,suny,80),
          ['#fffcba','#fffca143','#fffca100']));
    dot(sunx,suny,15,15,'#fffce1');
    for(const side of [1,-1]){
        place(side===1?0:W,.172*H,1);
        c.scale(side*min(W/480,1.5),min(H/520,1.22));
        curve('M0 0V-70 Q28 -77 59 -39 Q82 -54 112 -31 T182 0 Z','#4196ad');
        curve('M0 0V-58 L20 -65 L50 -35 L58 -39 L87 -21 L112 -31 L142 -7 L170 0Z','#3fb9ac');
        curve('M0 0V-47 Q46 -55 125 0Z','#16777b');
        for(let j=0;j<18;j++)dot(j*7,-4-23*(1-j/18),9,6+9*rnd(),'#11856f');
        curve('M0 -16 Q37 -20 153 0 H0Z','#f4db8a');
        for(let j=0;j<2;j++) {
            place(65+45*j,-7,.57+.14*j,.12*j);
            curve('M0 0 Q12 -23 8 -58','#75543f',4);
            for(let a=-3;a<4;a++) {
                place(8,-58,.97,a*.66);
                if(a<0)c.scale(-1,1);
                curve('M0 0Q-9 -24 8 -35 Q5 -31 4 -24 L1 -25 L4 -21 L3 -15 L0 -17 L2 -12Z','#0a6963');
                curve('M0 0Q-4 -21 8 -35','#84be66',.97);
                c.restore();
            }
            c.restore();
        }
        c.restore();
    }
    for(let i=0;i<3;i++) {
        place(W*.45-15*i,.054*H+sin(2*i)*8,1-i*.2);
        curve('M-7 -3Q-2 -4 0 0 Q3 -5 7 -4','#2e6488',1.4);c.restore();
    }
}
function coral(x,y,s,pal) {
    place(x,y,s);
    const [shadow,tip]=pal;
    function arm(x,y,l,a,d) {
        const u=x+sin(a)*l,v=y-cos(a)*l;
        c.beginPath();c.moveTo(x,y);c.quadraticCurveTo((x+u)/2+3,y-l*.3,u,v);
        paint(shadow,2.8+d*2);
        paint(tip,1+d*.8);
        if(!d){dot(u,v,2,2,tip);return}
        arm(u,v,l*(.58+rnd()*.31),a*.73+rnd()*.65-.32,d-1);
        arm((u+x)*.5,(v+y)*.5,l*.72,a+(rnd()<.5?1:-1)*(.44+.66*rnd()),d-1);
    }
    for(let i=-1;i<=1;i++)arm(0,0,28,i*.7,4);
    c.restore();
}
function reef() {
    for(let n=0;n<2;n++) {
        const col=n?'#10599b98':'#1785a391';
        for(let i=0;i<15;i++) {
            const x=rnd()*W,y=H-(.17+.09*n+rnd()*.2)*H*(.69+.31*cos(tau*x/W));
            dot(x,H,35+rnd()*54,H-y,col);
            if(i%3===1)coral(x,y+12,.4+rnd()*.6,[col,col]);
        }
    }
    c.beginPath();c.moveTo(0,H);
    for(let x=0;x<W+5;x+=4)c.lineTo(x,sand(x)-10);
    c.lineTo(W,H);c.fillStyle=grad(0,H-74,0,H,'#398dac','#a8ebe0','#fff3c0','#f6c279');c.fill();
    for(let i=0;i<260;i++) {
        const x=rnd()*W,y=sand(x)-6;
        dot(x,y+rnd()*(H-y),rnd()*3,.8,rnd()<.5?'#916c525c':'#fffbe88a');
    }
    place(W*.51,H-24,min(W/520,1),.08);
    curve('M-120 10Q-116 -25 -55 -14 Q-26 -9 -3 -47 Q0 -30 -10 -25 Q26 -47 57 -39 L81 -68 L73 -38 Q111 -47 122 -37 Q81 -29 75 -4 Q31 -23 -17 7Z',grad(0,-48,0,12,'#da915f','#9c4f47','#482d59'));
    curve('M-85 -7Q-21 -8 7 -25 Q32 -36 65 -34 M80 -34L114 -39','#f5b577',2.4);
    for(let i=0;i<4;i++)dot(26+12*i,-28-i*1.5,9,4,i%2?'#24b091':'#51e8a0');
    c.restore();
    for(const side of [1,-1]) {
        place(side===1?0:W,H,min(W/500,1));
        c.scale(side,1);
        for(let i=0;i<6;i++) {
            const x=i*29,y=-13-62*abs(cos(i*.26));
            dot(x,y,44,32,grad(x,y-32,x,y+32,'#5dcdc6','#207dab','#163161'));
            dot(x-13,y-20,22,6,'#88e0c564',-.32);
        }
        coral(54,-52,1.27,side>0?['#ce316c','#ff947e']:['#7754d0','#ec95fc']);
        coral(137,-43,.8,side>0?['#b13f77','#feb34c']:['#ce3156','#ff8c64']);
        for(let j=0;j<9;j++){
            const x=68+38*rnd(),l=30+rnd()*46;
            const g=grad(x-9,0,x+9,0,'#a62d75','#f9885d','#de2968');
            dot(x,-26-l*.5,8,l*.5,g);
            dot(x,-24-l,8,4,'#ffbe8d'); dot(x,-24-l,6,2.8,'#97204b');
        }
        for(let j=0;j<18;j++) {
            const x=8*j,y=-20+rnd()*13;
            dot(x,y,15,14+rnd()*12,grad(x,y-18,x,y+12,'#80edad','#0f9d91','#116384'));
        }
        c.restore();
    }
    for(let i=0;i<3;i++) {
        const x=W*(.26+i*.21),y=H-8-6*rnd();
        place(x,y,.44+rnd()*.36,.6*rnd()-.35);
        for(let a=-3;a<=3;a++) {
            place(0,0,1,a*.31);
            dot(0,-8,4.2,12,grad(0,-20,0,0,'#fff7bc',i===0?'#f1686d':'#b17ce2'));c.restore();
        }
        dot(0,-2,6,4,'#fff7cc');c.restore();
    }
}
function layout(f) {
    const ox=W||1,oy=H||1;
    S=min(f.w,f.h)/360;W=f.w/S;H=f.h/S;
    for(const p of [...fish,...crumbs,...bubbles,...waves,star]){
        p.x=(p.x??.61)*W/ox;p.y=(p.y??.85)*H/oy;
    }
    if(f.overlay) return;
    art=new OffscreenCanvas(f.w,f.h);c=art.getContext('2d',{willReadFrequently:true});
    c.scale(S,S);c.lineCap='round';seed=747;
    sky();reef();
}

const at=x=>line[cap(Math.round(x*N/W),0,N)];
function wave(x,force) {
    const j=Math.round(x/W*N);
    for(let i=max(j-5,0);i<=min(j+5,N);i++)
        vz[i]+=force*cos((i-j)*.72)*exp(-.15*(i-j)**2);
}
function ocean(f,dt) {
    const gx=f.tiltAvailable?f.tiltX:0,gy=f.tiltAvailable?f.tiltY:0;
    tilt+=(gx-tilt)*(1-exp(-5*dt));gravity=1+gy*.48;
    const steps=Math.ceil(dt*95)||1,delta=dt/steps;
    for(let a=0;a<steps;a++) {
        omega+=((tilt*1.4-lean)*49-omega*5)*delta;lean=cap(lean+omega*delta,-1,1);
        for(let i=0;i<=N;i++) {
            const push=z[max(0,i-1)]+z[min(i+1,N)]-2*z[i];
            vz[i]=cap(vz[i]+(push*765-z[i]*13-2.2*vz[i])*delta,-360,360);
        }
        for(let i=0;i<=N;i++)z[i]=cap(z[i]+delta*vz[i],-36,36);
    }
    for(let i=0;i<=N;i++)line[i]=cap(H*(.174-.213*lean*(i/N-.5))+
        z[i]+sin(i*.44-t*2)*2.7+cos(i*.81+t*1.7)*1.8,10,.36*H);
    flow*=exp(-dt*2.8);
    if(f.overlay)return;
    c.drawImage(art,0,0,W,H);
    c.save();c.beginPath();
    c.moveTo(-15,H+15);c.lineTo(-15,line[0]);
    for(let i=1;i<N;i++)c.quadraticCurveTo(i*W/N,line[i],(i+.5)*W/N,(line[i]+line[i+1])/2);
    c.lineTo(W+15,line[N]);c.lineTo(W+15,H+15);c.closePath();
    c.fillStyle=grad(0,H*.13,0,H,'#9afceb','#26d7dc','#0b99cd','#1567b2','#18438b');
    c.fill();c.clip();
    paint('#16c4c7',18);paint('#70fff0',12);paint('#ffffffdf',5);
    for(let i=0;i<13;i++) {
        const x=W*(i/13+.034*sin(5*i+t*.4));
        place(x,at(x)+5);
        c.transform(1,0,(.67-x/W)*.61+.045*sin(t+i),1,0,0);
        c.scale(W*(.027+.035*(1+sin(i*4))),H*.83);
        halo(0,0,1,'#fffbdc56');c.restore();
    }
    c.beginPath();
    for(let i=0;i<62;i++) {
        const x=(i*413.57)%W, y=at(x)+7+(i*16.8)%24 +2*sin(t*3+i);
        c.moveTo(x,y);c.quadraticCurveTo(x+7,y+sin(t+i)*4,x+16+7*cos(i+t),y);
    }
    paint('#f4ffff6a',1.3);
    for(let i=0;i<18;i++){
        const x=W*(1-((t*.023+i*.532)%1)),y=H*(.39+.35*(i*.303%1)+.027*sin(t+i));
        dot(x,y,7,2.7,'#025e9658');dot(x+7,y,3.2,1.2,'#025e9658',.72);
    }
    const y=Math.ceil(art.height*.36)+1;
    c.drawImage(art,0,y,art.width,art.height-y,0,y/S,W,H-y/S);
    // Small interlocking caustics where surface light reaches the sand.
    c.beginPath();
    const drift=t*1.36;
    for(let row=0;row<4;row++){
        const phase=drift+row*1.8;
        for(let j=-1;j<W/75+1;j++) {
            const x=75*j+13*row+9*sin(phase+j);
            const y=H-8-10*row+5*cos(phase+x*.09);
            c.moveTo(x,y);
            c.bezierCurveTo(x+11,y-14,x+45,y+11,x+75,y-2);
            c.quadraticCurveTo(x+50,y-6,x+62,y-13);
        }
    }
    paint('#ffffda45',1.8);
    c.restore();
}
function grass() {
    const scale=min(W/485,1);
    for(const side of [1,-1]) {
        place(side===1?0:W,H,scale);
        for(let i=0;i<19;i++) {
            const x=i*7,y=-20-14*cos(i*.31),h=(56+55*cos(i*2.7))*(1.34-i/18);
            const d=(sin(i*3.6+t*1.5)*28+side*(flow*.22+tilt*22)+cos(i)*20)*h/100;
            c.beginPath();
            c.moveTo(side*x,y);
            c.bezierCurveTo(side*(x-11),y-h*.2,side*(x-d),y-h*.68,side*(x+d),y-h);
            c.bezierCurveTo(side*(x-d+12),y-h*.56,side*(x+7),y-h*.27,side*x,y);
            c.fillStyle=grad(0,y-h,0,y,i%2?'#bdf978':'#56eba1','#078d80','#053e64');c.fill();
        }
        c.restore();
    }
    place(star.x,star.y,star.r,star.x*.023);
    for(let j=0;j<5;j++) {
        c.rotate(tau/5);
        curve('M-.38 -.16 Q-.19 -1.41 0 -1.29 Q.21 -1.33 .37 -.16 L0 .12Z','#ec6549');
        dot(0,-.47,.17,.64,'#ffa53c');
        for(let i=1;i<=3;i++)dot(0,-i*.26,.075,.075,'#fffab8');
    }
    dot(0,0,.33,.33,'#ffa53c');c.restore();
}

// Glint, back, flank, ventral, markings, fin.
const colors=[
    ['#fffb8e','#ff9d1c','#ff572e','#ffe6a7','#be2953','#ffbf32'],
    ['#96ffeb','#1150c5','#0fa7f9','#ccffff','#15349b','#ffd744'],
    ['#fff8bc','#ff981c','#fff136','#fff8ca','#155878','#ff8031'],
    ['#ffc2f8','#9627bf','#f44aa5','#ffdec6','#822caa','#67faff'],
    ['#deff7a','#078b96','#33e4b8','#defff3','#075b86','#81ffdb']
];
function paintFish(p) {
    const [shine,back,flank,belly,stripe,fin]=colors[p.i];
    const q=sin(p.beat), m=cos(p.beat), r=p.r*(1+.044*min(5,p.meals)+.105*p.full);
    const side=p.dir>0?1:-1, profile=abs(p.dir),front=max(0,1-profile*1.68);
    place(p.x,p.y,r);
    c.rotate(p.dir*(p.pitch+.04*q));
    c.scale(side*(.56+.44*profile),p.i===2?1.17:p.i===4?.82:1);
    c.transform(1,0,-.066*m,1,0,0);
    c.lineJoin='round';

    // Tail fork, narrow bony rays and luminous trailing edge.
    place(-.65,0,1,.25*q);
    c.scale((.89+.15*m)*(.21+.79*profile), .96+.18*q);
    const fork='M.05 -.09C-.22 -.12 -.65 -.68 -.72 -.53 Q-.58 -.04 -.83 .46 C-.62 .58 -.28 .14 .05 .1 Z';
    curve(fork,grad(-.73,0,.02,0,shine,fin,stripe));curve(fork,back,.023);
    c.beginPath();
    for(let k=-4;k<=4;k++) {
        const h=k*.103;
        c.moveTo(0,.18*h);
        c.quadraticCurveTo(-.42,h*.54,-.57-abs(h)*.27,h);
    }
    paint('#ffffca90',.014);c.restore();

    place(-.24,-.35,1,.074*q);
    curve('M-.52 .36Q-.38 .12 -.49 -.26 Q-.64 -.56 .28 -.2 Q.51 -.11 .59 .18Z',
          grad(.15,-.32,0,.24,shine,back,stripe));
    c.beginPath();
    for(let i=0;i<8;i++){
        const x=-.4+i*.092;c.moveTo(x,-.28+x*.32);c.lineTo(x+.22,.14);
    }
    paint('#fffabb80',.011);
    c.restore();
    curve('M-.72 .04Q-.57 .26 -.67 .48 Q-.28 .53 .12 .23Z',grad(-.58,.47,-.34,.23,fin,back));
    curve('M-.26 .26 Q-.19 .83 -.37 .87Q.16 .77 .28 .26Z',grad(0,.29,0,.83,stripe,fin));

    const body=new Path2D('M-.84 -.088 C-.49 -.18 -.38 -.57 .18 -.54 C.58 -.53 .92 -.21 .936 .075 Q.992 .16 .90 .185 C.68 .52 .12 .595 -.25 .39 Q-.53 .22 -.84 .086Z');
    c.fillStyle=grad(0,-.52,0,.53,back,flank,flank,belly);
    c.fill(body);c.save();c.clip(body);
    if(p.i===0) {
        curve('M-.39 -.52 Q-.32 .06 -.51 .46 L-.23 .54 Q-.02 .11 -.09 -.56Z',stripe);
        curve('M-.35 -.52 Q-.23 .12 -.46 .5 L-.28 .54 Q-.08 .02 -.14 -.6Z','#fff6be');
        curve('M.23 -.69Q.08 -.34 .34 -.09Q.46 .17 .21 .56L.48 .58 Q.66 .07 .47 -.24Q.27 -.46 .52 -.55Z','#ffcf59');
    } else if(p.i===1) {
        curve('M-.82 -.17Q-.35 -.65 .22 -.55 Q.72 -.48 .83 -.22 C.52 -.28 -.24 -.32 -.17 -.05Q-.13 .12 .16 .047Q-.02 .34 -.72 .19Z',stripe);
        curve('M-.71 .06 Q-.47 .26 -.11 .25 Q-.35 .42 -.71 .31Z',shine);
    } else {
        const n=p.i===2?3:6;
        c.beginPath();
        for(let i=0;i<n;i++) {
            const x=.39-1.2*i/n;
            c.moveTo(x,-.64); c.bezierCurveTo(x+.12,-.15,x-.35,.16,x-.19,.53);
        }
        paint(stripe,p.i===2?.175:.088);
    }
    // Rows of scalloped scales follow the lateral line.
    c.beginPath();
    for(let j=-2;j<3;j++)for(let i=0;i<7;i++){
        const x=i*.124-.68+(j%2)*.056,y=j*.112*(1-.22*x*x);
        c.moveTo(x,y-.059);
        c.quadraticCurveTo(x-.111,y,x,y+.059);
    }
    paint('#fffec458',.013);
    dot(.12,-.377,.38,.095,'#fffdd45c',.13);
    for(let i=0;i<6;i++)dot(i*.13-.5,sin(i*.9)*.075+.01,.017,.017,shine);
    curve('M.31 -.24 Q.19 .052 .45 .27','#4b19472e',.033);
    curve('M.32 -.24 Q.22 .042 .47 .24','#fff9ce83',.019);
    c.restore();c.strokeStyle='#14276233';c.lineWidth=.017;c.stroke(body);

    // Pectoral fin, moving iris, tiny smile and blush.
    place(.115-.48*front,.074,.89+.12*q,-.4+.39*m);
    curve('M.08 -.05Q-.42 -.23 -.57 .088 Q-.45 .39 .08 .055Z',grad(-.56,0,0,0,shine,fin,back));
    curve('M-.48 .042 Q-.29 -.075 .02 .0M-.398 .147L.014 .009','#fffcc794',.019);
    c.restore();
    const blink=(t+p.i*2.171)%5.7;
    if(front>0) {
        c.save();c.globalAlpha*=front;
        dot(.137,0,.684,.426,grad(0,-.43,0,.405,back,flank,belly));
        c.restore();
        place(.618,.066,front,-.32*m);
        curve('M.01 -.09 Q.61 -.28 .88 .135 Q.43 .43 0 .1Z',grad(.78,0,0,0,shine,fin,back));
        c.restore();
    }
    for(let eye=0;eye<=(front>0?1:0);eye++) {
        const x=eye ? .64-.98*front : .591-.043*front;
        place(x,-.052,eye?front:1);
        c.scale(1+.42*front,1);
        dot(0,.25,.119,.048,'#ff68798f',-.11);
        c.scale(1,blink>5.52?max(.05,abs(blink-5.61)*11.1):1);
        dot(0,0,.191,.197,belly);dot(.007,0,.16,.171,'#183258');
        dot(.014,-.011,.129,.148,'#081837');
        dot(-.028,-.075,.067,.069,'#ffffff');dot(.081,.063,.029,.029,'#c6f6ff');
        c.restore();
    }
    place(-.785*front,0);
    if(p.full>.31)dot(.908,.139,.063,.072,'#a92252');
    else curve('M.804 .134 Q.845 .207 .93 .137','#68244c',.026);
    c.restore();
    if(p.meals>=3){
        place(.275,-.59+.03*sin(4*t),1,.17);
        const crown='M-.21 0L-.314 -.29 L-.11 -.16 L0 -.40 L.13 -.16 L.32 -.29 L.21 0Z';
        curve(crown,grad(0,-.4,0,.01,'#fff2a7','#ffcf20','#ee7912'));curve(crown,'#fffbc4',.026);
        dot(0,-.12,.048,.073,'#f33259');c.restore();
    }
    c.restore();
}

function populate() {
    for(const [i,u,v,r,dir] of [[4,.85,.365,37,-1],[3,.195,.34,41,1],[2,.76,.634,53,-1],
        [1,.239,.647,61,1],[0,.515,.431,77,-1]]) {
        fish.push({i,x:u*W,y:v*H,r,vx:dir*14,vy:0,dir,u,v,beat:i*2,
            pitch:0,meals:0,full:0,startle:0});
    }
}
function bubble(x,y,vx,vy,r,kind=0) {
    if(bubbles.length<75)bubbles.push({x,y,vx,vy,r,kind,age:0});
}
function feed(x,y) {
    if(crumbs.length>=18)return;
    crumbs.push({x:cap(x,14,W-14),y:cap(y,at(x)+10,H-41),
        vx:46*(rnd()-.5),vy:10,r:5.6+rnd()*2.2,age:0,phase:rnd()*tau});
    wave(x,126);
    for(let i=-1;i<=1;i++)bubble(x,at(x),i*64,-66-rnd()*45,2.8,2);
}
function pulse(x,y) {
    if(waves.length<12)waves.push({x,y,age:0});
}
let finger=null,nextSplash=0;
// Each bubble sweeps upward as it shrinks. Depth sets its starting pitch and tilt shifts the stereo image.
function splash(f,x,y,strength) {
    if(t<nextSplash)return;
    nextSplash=t+.095;
    const pan=cap(x/W*1.6-.8+tilt*.23,-1,1);
    const hz=285+340*(1-y/H)+47*sin(t*7.3);
    f.sound.play({wave:'sine',freq:hz,endFreq:hz*2.25,pan,gain:.24*strength,
        duration:.088,attack:.004,decay:.064,sustain:.13,release:.075,reverb:.17});
    f.sound.play({wave:'noise',pan,gain:.096*strength,lowpass:hz*3.7,highpass:hz*.72,
        duration:.115,attack:.006,decay:.069,sustain:.08,release:.065});
}
function push(p,x,y,dx,dy,r,gain) {
    const a=(p.x-x)/r,b=(p.y-y)/r,k=1-a*a-b*b;
    if(k<=0)return;
    p.vx=cap(p.vx+gain*dx*k,-296,296);p.vy=cap(p.vy+gain*dy*k,-205,205);
    if(p.beat!=null)p.startle=.54;
}
function input(f) {
    let began=false;
    function touch(x,y,phase) {
        x=cap(x,0,W);y=cap(y,0,H);
        if(phase==='cancel'){finger=null;return}
        if(phase==='start') {
            began=true;finger={x,y,since:t,feedAt:t+.36,shift:0};
            wave(x,196);
            pulse(x,y);
            splash(f,x,y,1);
            if(hypot(star.x-x,star.y-y)<35)star.vy=-157;
            return;
        }
        if(!finger)return;
        const dx=x-finger.x,dy=y-finger.y,d=hypot(dx,dy);
        finger.shift+=d;finger.x=x;finger.y=y;
        if(d>.22) {
            if(d>3)finger.feedAt=t+.32;
            flow=cap(flow+dx,-124,124);
            const steps=cap(Math.ceil(d/17),1,14);
            for(let i=0;i<steps;i++) {
                const u=x-dx*i/steps,v=y-dy*i/steps;
                wave(u,(dy*1.9+abs(dx)*1.12)/steps);
                wave(u+Math.sign(dx)*W*.062,-abs(dx)*1.5/steps);
                for(const p of fish)push(p,u,v,dx,dy,53+p.r,4/steps);
                for(const p of crumbs)push(p,u,v,dx,dy,75,6/steps);
                push(star,u,v,dx,dy,57,10/steps);
            }
            if(d>2)bubble(x,y,-dx*2,-32-rnd()*20,2+rnd()*4);
            if(d>3)splash(f,x,y,min(.72,d*.049));
        }
        if(phase==='end'){
            if(finger.shift<15&&t-finger.since<=.36)feed(x,y);
            finger=null;
        }
    }
    for(const p of f.stroke||[])touch(p.x/S,p.y/S,p.phase);
    if(!began&&f.tap)touch(f.x/S,f.y/S,'start');
    if(f.down) {
        if(!finger)touch(f.x/S,f.y/S,'start');
        touch(f.x/S,f.y/S,'move');
        if(t>=finger.feedAt){
            feed(finger.x,finger.y);
            splash(f,finger.x,finger.y,.68);
            finger.feedAt=t+.235;
        }
    } else if(finger)touch(f.x/S,f.y/S,'end');
}
function swim(p,dt,f) {
    const r=p.r,i=p.i;
    p.startle=max(0,p.startle-dt);
    p.full*=exp(-dt*2.86);
    let food=null,nearest=Infinity;
    for(const a of crumbs) {
        const d=hypot(a.x-p.x-p.dir*r*.71,a.y-p.y);
        if(d<nearest){food=a;nearest=d}
    }
    let ux=0,uy=0;
    if(food&&p.full<.08) {
        const dx=food.x-p.x,dy=food.y-p.y;
        const d=hypot(dx,dy)||1;
        const chase=cap(2.6*d,95,176+i*12);
        ux=dx*chase/d;uy=dy*chase/d;
        if(abs(dx)<7)ux=36*Math.sign(p.dir);
        const side=p.dir>0?1:-1;
        const nose=hypot(dx-side*r*(.45+.4*abs(p.dir)),dy-r*.1);
        if(nose<r*.4+10||d<r*.55+6) {
            p.meals++;p.full=1;
            pulse(food.x,food.y);
            for(let j=-2;j<=2;j++)bubble(food.x,food.y,j*29,-44-rnd()*48,
                j===0?13:4,j===0?1:0);
            crumbs.splice(crumbs.indexOf(food),1);
        }
    } else {
        const drift=sin(t*(.38+i*.094)+i*1.6);
        const home=p.u*W+(i ? .119 : .219)*W*drift;
        const level=i===1 ? .695 : i===3 ? .317 : p.v;
        ux=cap((home-p.x)*.91,-52,52);
        uy=(H*level+sin(t*.84+i*3.49)*27-p.y)*1.28;
        if(p.full>.08) {
            ux+=p.x<W*.5?128:-128;
            uy+=p.y<H*.5?76:-76;
        }
    }
    // Personal space softens only when several mouths race to the same flake.
    for(const other of fish){
        if(p===other)continue;
        const a=p.x-other.x,b=p.y-other.y;
        const d=hypot(a,b*1.55)||1,overlap=(r+other.r)*(food ? .99 : 1.39)-d;
        if(overlap>0){ux+=a/d*overlap*1.76;uy+=(b*1.6/d)*overlap*2.33}
    }
    const k=1-exp(-dt*(p.startle ? .97 : food ? 4.6 : 2.15));
    p.vx+=(ux+f.wind*11+tilt*12+flow*.37-p.vx)*k;
    p.vy+=(cap(uy,-167,167)-p.vy)*k;
    const lift=z[cap(Math.round(p.x*N/W),0,N)];
    const margin=r*1.17*(1+.044*min(p.meals,5));
    p.x=cap(p.x+p.vx*dt,margin,W-margin);
    p.y=cap(p.y+(p.vy+.66*lift)*dt,at(p.x)+r*.89+7,H-26-r*.59);
    const dir=abs(p.vx)<4?Math.sign(p.dir):Math.sign(p.vx);
    p.dir+=cap(dir-p.dir,-dt*3.96,dt*3.96);
    p.pitch+=(cap(p.vy*.005,-.49,.49)-p.pitch)*(1-exp(-dt*7));
    p.beat+=dt*(3.33+.053*hypot(p.vx,p.vy)+4*p.full);
}
function particles(dt,f) {
    for(let i=crumbs.length-1;i>=0;i--) {
        const p=crumbs[i];p.age+=dt;
        p.vx+=(tilt*66+6*cos(t*3+p.phase)+flow*.31-p.vx)*dt*2;
        p.vy+=(gravity*29-p.vy)*dt*2;
        p.x=cap(p.x+p.vx*dt,15,W-15);
        p.y=cap(p.y+p.vy*dt,at(p.x)+9,H-32);
        if(p.age>8)crumbs.splice(i,1);
    }
    for(let i=fish.length-1;i>=0;i--)swim(fish[i],dt,f);
    star.vy+=dt*264*gravity;
    star.vx+=(tilt*134+flow*.29-star.vx)*dt*2.6;
    star.x=cap(star.x+star.vx*dt,21,W-21);
    star.y=max(at(star.x)+22,star.y+star.vy*dt);
    const floor=sand(star.x)+8;
    if(star.y>floor){star.y=floor;star.vy*=-.31;star.vx*=.97}
    if(rnd()<dt*4*f.intensity)bubble((.1+rnd()*.8)*W,H-48,0,-28-rnd()*27,2+rnd()*4);
    if(rnd()<dt*2.4*f.intensity) {
        const p=fish[Math.floor(rnd()*fish.length)];
        if(abs(p.dir)>.8)bubble(p.x+p.dir*p.r,p.y+p.r*.1,p.dir*9,-36-rnd()*22,2+rnd()*3.6);
    }
    for(let i=bubbles.length-1;i>=0;i--) {
        const p=bubbles[i],splash=p.kind===2;
        p.age+=dt;
        p.x+=dt*(p.vx+9*sin(i+t*4)+flow*.52-tilt*24);
        p.y+=dt*p.vy;
        if(splash)p.vy+=dt*326;
        if((splash?p.vy>0&&p.y>at(p.x):p.y<at(p.x))||p.age>(p.kind?1.12:6))bubbles.splice(i,1);
    }
    for(const p of waves)p.age+=dt;
    while(waves.length&&waves[0].age>.58)waves.shift();
}

function details(f) {
    if(!f.overlay) {
        for(const p of crumbs) {
            place(p.x,p.y,p.r,p.phase+t*2);
            dot(0,0,1.2,.86,'#ad3c2c');
            dot(.04,-.12,1,.73,'#ff9718');
            dot(-.11,-.37,.68,.32,'#fff4ad');c.restore();
        }
    }
    for(const p of fish) {
        c.save();
        if(f.overlay){
            if(p.i>=2){c.restore();continue}
            c.globalAlpha=.72;c.translate(.42*p.x,.42*p.y);c.scale(.58,.58);
        }
        paintFish(p);c.restore();
    }
    for(const p of waves) {
        c.beginPath();c.arc(p.x,p.y,12+p.age*112,0,tau);
        c.globalAlpha=max(0,.79-p.age*1.55);paint('#e7feff',2);c.globalAlpha=1;
    }
    for(const p of bubbles) {
        if(p.kind===1) {
            place(p.x,p.y,p.r*(.72+sin(p.age*PI)*.51),.19*sin(p.age*7));
            const heart='M0 .92 C-2.33 -.45 -.62 -1.52 0 -.54 C.62 -1.52 2.33 -.45 0 .92';
            curve(heart,'#ff3872');curve(heart,'#fff7de',.14);
            dot(-.52,-.47,.16,.14,'#ffffff');c.restore();
        }else if(!f.overlay||p.kind===2){
            c.beginPath();c.arc(p.x,p.y,p.r,0,tau);paint('#ccffff8f',.96);
            dot(p.x-p.r*.28,p.y-p.r*.4,p.r*.26,p.r*.19,'#ffffffc4',-.36);
        }
    }
}
function draw(f) {
    t=f.t;
    if(!W||Math.round(W*S)!==f.w||Math.round(H*S)!==f.h||(!art&&!f.overlay))layout(f);
    if(!fish.length)populate();
    const dt=min(f.dt,.095);
    c=f.ctx;c.clearRect(0,0,f.w,f.h);c.save();
    c.scale(S,S);c.lineJoin='round';c.lineCap='round';
    input(f);
    ocean(f,dt);
    particles(dt,f);
    if(!f.overlay)grass();
    details(f);
    c.restore();
}
