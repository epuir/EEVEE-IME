// 晴雨航线 · 拖动水面造浪，点天空切换昼夜。倾斜掌舵，摇动时吹来一阵雨。
const {sin,cos,PI,exp,min,max,abs} = Math, tau=2*PI;
const clamp=(v,a=0,b=1)=>min(b,max(a,v));
const mix=(a,b,u)=>a+(b-a)*u;
const sea=new Float32Array(81), velocity=new Float32Array(81);
let sun=1, flip=false, helm=.42, drift=0, roll=0, gust=0, spin=0, rain=0;
let waveTime=0, bow=.41, pitch=0, lastHit=-5, warm=false;
function tint(day,night) {
    const a=parseInt(day,16), b=parseInt(night,16);
    return 'rgb('+[16,8,0].map(s=>Math.round(mix((b>>s)&255,(a>>s)&255,sun))).join(',')+')';
}
function gradient(c,y,end,...colors) {
    const g=c.createLinearGradient(0,y,0,end);
    colors.forEach((color,i)=>g.addColorStop(i/(colors.length-1),color));
    return g;
}
function spot(c,x,y,r,color) {
    c.beginPath(); c.arc(x,y,r,0,tau); c.fillStyle=color; c.fill();
}
function halo(c,x,y,r,color) {
    const g=c.createRadialGradient(x,y,0,x,y,r);
    g.addColorStop(0,color); g.addColorStop(1,color.slice(0,7)+'00');
    c.fillStyle=g; c.fillRect(x-r,y-r,r*2,r*2);
}
function line(c,w,color,...p) {
    c.beginPath(); c.moveTo(p[0],p[1]);
    for(let i=2;i<p.length;i+=2)c.lineTo(p[i],p[i+1]);
    c.strokeStyle=color;c.lineWidth=w;c.stroke();
}
function fill(c,color) {c.closePath();c.fillStyle=color;c.fill()}
function spike(x,strength) {
    for(let i=1;i<80;i++){
        const d=(x*80-i)/2;
        if(abs(d)<4) velocity[i]=clamp(velocity[i]+exp(-d*d)*strength,-5,5);
    }
}
function advance(f,H) {
    const dt=min(.14,f.dt), power=f.intensity;
    const level=f.lightAvailable?clamp((Math.log(1+f.lux)-.8)/3.4):1;
    if (f.tap && f.y<H*.78) flip=!flip;
    const target=(f.proximityAvailable&&f.near)?0:(flip?1-level:level);
    sun=warm?mix(sun,target,1-exp(-dt*3.4)):target; warm=true;
    const turn=f.gyroAvailable?clamp(-f.gyroZ,-2.2,2.2):0;
    spin=spin*exp(-dt*2.3)+turn*dt;
    pitch=mix(pitch,f.tiltAvailable?f.tiltY:0,1-exp(-dt*4));
    const motion=f.accelAvailable?f.shake:0;
    if (motion>.23 && f.t-lastHit>.48) {
        lastHit=f.t;
        spike(helm-.1,3.7*motion);spike(helm+.11,-3.7*motion);
        gust=max(gust,motion);rain=min(1,rain+.6+motion);
    }
    if(f.tap && f.y>=H*.78)spike(f.x/f.w,3.4);
    if(f.down && f.y>=H*.78)spike(f.x/f.w,clamp((f.y/H-1)*2,-1,1)*dt*15);
    const tilt=f.tiltAvailable?f.tiltX:0;
    const x=f.down?f.x/f.w:.42+.076*sin(f.t*.62)+.32*tilt+.16*spin+.09*f.wind;
    gust*=exp(-dt*1.2); rain*=exp(-dt*.44);
    const count=Math.ceil(dt*90), d=dt/max(count,1);
    for(let step=0;step<count;step++) {
        drift+=((clamp(x,.2,.79)-helm)*21-6.6*drift)*d;
        helm+=drift*d;
        // Damped wave equation, with open ends to absorb reflections.
        for(let i=1;i<80;i++) {
            const lap=sea[i-1]+sea[i+1]-2*sea[i];
            velocity[i]+=(lap*850-velocity[i]*1.75-sea[i]*5)*d;
        }
        for(let i=1;i<80;i++)sea[i]+=velocity[i]*d;
        sea[0]=sea[1]; sea[80]=sea[79];
    }
    waveTime+=dt*(1.25+.75*abs(f.wind)+gust*2+.46*power);
    bow=mix(bow,helm,1-exp(-dt*7));
}
function wave(x,layer) {
    const k=clamp(x*80,0,79.99), i=Math.floor(k);
    const ripple=mix(sea[i],sea[i+1],k-i);
    return (sin(x*13-waveTime+layer*2)*.52+sin(x*25.6+waveTime*.7+layer)*.33+
            sin(x*43-waveTime*1.6-layer)*.15)*(1+gust*2)+ripple*8;
}
function sky(c,w,h,s,H,t,wind) {
    c.fillStyle=gradient(c,0,H,tint('197DB6','10133C'),tint('84D8E6','313967'),
        tint('FFD696','D07084'));
    c.fillRect(0,0,w,H+2);
    const x=w*.68,y=H*.49,r=s*.105;
    c.save();
    c.globalAlpha=1-sun;
    for(let i=0;i<49;i++){
        let u=(.02+i*.618034)%1, v=(.12+i*.34122)%1;
        if((u*w-x)**2+(v*H*.73-y)**2>r*r)spot(c,u*w,v*H*.73,s*(.0018+.0013*sin(t*2+i)),'#ffe2ac');
    }
    c.restore();
    halo(c,x,y,s*.36,sun>.5?'#ffdc7cbf':'#a3eaff88');
    c.save();c.beginPath();
    c.arc(x+r*(.32+2*sun),y-r*.27,r*.85,0,tau);
    c.rect(0,0,w,H+2);c.clip('evenodd');
    spot(c,x,y,r,tint('FFF6D7','D8FCFF'));c.restore();
    for(let j=0;j<5;j++) {
        const u=((j*.313+t*(.005+j*.002+wind*.011)+10)%1.36)-.18;
        c.save(); c.translate(w*u,H*(.16+(j%3)*.135+.05*sin(j*9)));
        c.scale(s*(.55+j*.12),s*(.33+j*.09));
        c.beginPath(); c.moveTo(-.17,0);
        c.quadraticCurveTo(-.135,-.022,-.09,-.017);
        c.bezierCurveTo(-.06,-.091,.027,-.105,.05,-.04);
        c.quadraticCurveTo(.104,-.043,.115,-.017);
        c.lineTo(.22,-.004); fill(c,tint('FFEDD0','5F6492'));
        c.restore();
    }
    for(let j=0;j<3;j++){
        c.beginPath();c.moveTo(0,H+2);
        for(let i=0;i<=56;i++){
            let u=i/56;
            const b=sin(u*21+1.7*j)*.31+sin(u*36+j)*.14+sin(u*85)*.06;
            c.lineTo(u*w,H-s*(.18-.047*j)*max(.1,1+b-.7*sin(u*PI)));
        }
        c.lineTo(w,H+2);fill(c,tint(['899cad','547989','205269'][j],['43456D','282F50','151E3D'][j]));
    }
    // Lighthouse, with a revolving beam after dusk.
    c.save(); c.translate(w*.86,H);c.scale(s*.217,s*.217);
    c.beginPath(); c.moveTo(-.7,0);c.lineTo(-.24,-.24); c.lineTo(.36,-.2);
    c.lineTo(.6,-.13); c.lineTo(1.8,0); fill(c,tint('143F54','111A34'));
    c.save();c.globalAlpha=(1-sun)*.4;
    c.beginPath();c.moveTo(0,-.98);c.lineTo(-3.1,-1.23+.5*sin(t));c.lineTo(-3.1,-.88+.5*sin(t));fill(c,'#fff4af');
    c.restore();
    c.beginPath();c.moveTo(-.158,-.19);c.lineTo(-.076,-.91);c.lineTo(.076,-.91);c.lineTo(.158,-.19);
    fill(c,tint('FFF5D9','9CABC6'));
    c.beginPath();c.moveTo(-.106,-.66);c.lineTo(.106,-.66);c.lineTo(.124,-.5);c.lineTo(-.124,-.5);fill(c,'#df4e38');
    c.fillStyle='#203659';c.fillRect(-.139,-.923,.278,.054);c.fillRect(-.04,-.38,.08,.17);
    c.fillStyle='#ffe799';c.fillRect(-.077,-1.064,.154,.141);
    c.beginPath();c.moveTo(-.139,-1.055);c.lineTo(0,-1.194);c.lineTo(.139,-1.055);fill(c,'#de563c');
    halo(c,0,-.99,.38,'#fff396a0');c.restore();
    for(let i=0;i<4;i++){
        const birdX=w*((.039+i*.071+t*.021)%1), birdY=H*(.293+.084*sin(i*2)+.03*cos(t+i));
        const a=s*(.016+i*.001),flap=sin(t*3+i)*a*.37;
        line(c,max(1,s*.003),tint('256075','C8C8DF'),birdX-a,birdY+flap,birdX,birdY+a*.25,birdX+a,birdY+flap);
    }
}
function yacht(c,x,y,size,angle,t,wind) {
    c.save();c.translate(x,y);c.rotate(angle);c.scale(size,size);
    const puff=.04*sin(t*2)+clamp(wind+spin,-1,1)*.062;
    line(c,.012,'#173854',-.069,-.064,-.069,-.941);
    line(c,.006,'#9d6558',-.42,-.092,-.069,-.86,.388,-.09);
    // Canvas bellies and seams.
    c.beginPath(); c.moveTo(-.048,-.86);
    c.bezierCurveTo(.054,-.62,.283+puff,-.506,.35,-.193);
    c.quadraticCurveTo(.144,-.15,-.048,-.201);fill(c,gradient(c,-.74,-.18,'#fffdf2','#fff2c8','#f5c390'));
    c.beginPath();c.moveTo(-.047,-.43);c.quadraticCurveTo(.134,-.369,.302+puff*.47,-.35);
    c.lineTo(.329+puff*.27,-.286);c.quadraticCurveTo(.111,-.29,-.047,-.36);fill(c,'#ed6646');
    c.beginPath();c.moveTo(-.09,-.771);c.quadraticCurveTo(-.334+puff,-.54,-.401,-.204);
    c.lineTo(-.09,-.267);fill(c,gradient(c,-.66,-.22,'#ffe3aa','#ff9454','#e7493d'));
    line(c,.009,'#fff5ba',-.31+puff*.66,-.45,-.09,-.48);
    // Pennant and cabin.
    c.beginPath();c.moveTo(-.073,-.946);c.lineTo(-.256,-.91+sin(t*7)*.024);c.lineTo(-.073,-.856);fill(c,'#e83a31');
    c.fillStyle='#fef3d0';c.fillRect(-.201,-.165,.27,.08);
    c.fillStyle='#154663'; c.fillRect(-.226,-.18,.31,.02);
    for(let k=0;k<3;k++) c.fillRect(-.18+.083*k,-.151,.054,.04);
    c.beginPath();c.moveTo(-.45,-.113);c.quadraticCurveTo(.125,-.058,.462,-.155);
    c.quadraticCurveTo(.379,.011,.221,.046);c.lineTo(-.317,.046);fill(c,'#143956');
    c.beginPath();c.moveTo(-.433,-.089);c.quadraticCurveTo(.154,-.034,.446,-.132);
    c.lineTo(.412,-.085);c.quadraticCurveTo(.181,-.012,-.397,-.049);fill(c,'#ffa84c');
    c.restore();
}
function draw(f){
    const {ctx:c,w,h,t,overlay}=f,s=min(w,h);
    const H=h*(overlay ? .84 : .528);
    advance(f,H);
    c.clearRect(0,0,w,h); c.save(); c.lineCap='round';c.lineJoin='round';
    if(!overlay)sky(c,w,h,s,H,t,f.wind);
    const amplitude=s*(.014+.011*f.intensity);
    const size=s*(overlay ? .235 : .445);
    const waterY=(x,j)=>H+(overlay?s*.044:h*.106)*j+wave(x,j)*amplitude*(.35+.42*j);
    const coat=[['408B9A','254973'],['0C627E','132F56'],['06445C','0B1937'],['08324C','0B142C']];
    for(let j=0;j<(overlay?2:4);j++){
        if(j===1) {
            const x=bow*w, y=waterY(bow,1)+size*.035, dx=.23*size/w;
            const slope=Math.atan2(waterY(bow+dx,1)-waterY(bow-dx,1),.46*size);
            roll=mix(roll,clamp(slope+.14*spin+.16*drift+.085*pitch,-.46,.46),1-exp(-f.dt*8));
            yacht(c,x,y,size,roll,t,f.wind);
        }
        const left=overlay?max(0,bow-.78*size/w):0, right=overlay?min(1,bow+.78*size/w):1;
        const col=tint(...coat[j]);
        c.beginPath();
        for(let i=0;i<=72;i++){
            const x=mix(left,right,i/72);
            if (i===0)c.moveTo(x*w,waterY(x,j));else c.lineTo(x*w,waterY(x,j));
        }
        c.strokeStyle=overlay?'#94f6ff99':tint('97E6DB','79ABC1');c.lineWidth=s*.006;c.stroke();
        if(!overlay) {
            c.lineTo(w,h+1);c.lineTo(0,h+1);
            const crest=tint(['50BFC3','2EADB7','1B859A','146479'][j],['446889','325072','274368','193150'][j]);
            fill(c,gradient(c,H+h*.106*j-amplitude,H+h*(.106*j+.16),crest,col));
        }
        for(let i=0;i<(overlay?9:26);i++){
            const x=mix(left,right,(.29+i*.618+.035*sin(t+i))%1);
            const y=waterY(x,j)+s*(.008+.027*((i*.47)%1));
            const width=s*(.007+.024*(1+sin(t*1.7+i*5)));
            line(c,s*.0045,i%4?'#a2f7ef77':'#f7ffeccb',x*w,y,x*w+width,y-1);
        }
        if(!overlay){
            for(let i=0;i<18;i++) {
                const u=.68+.071*sin(i*53+j+t*1.5)*(1+.23*j), d=s*(.013+.004*j)*(1.18+cos(i*54+t*2));
                const y=waterY(u,j)+h*.0057*i;
                line(c,s*(.004+.001*j),sun>.5?'#ffe4a491':'#c3e6ff85',u*w-d,y,u*w+d,y);
            }
        }
    }
    if(rain>.05) {
        c.globalAlpha=.52*rain;
        for(let i=0;i<rain*(overlay?45:145);i++){
            const x=((i*.351+t*.25*(f.wind-.53)+10000)%1)*w;
            const y=((i*.173+t*(1+i%7*.08))%1)*h;
            line(c,s*.003,'#e2fbff',x,y,x+(f.wind-.53)*s*.014,y+s*.034);
        }
    }
    c.restore();
}
