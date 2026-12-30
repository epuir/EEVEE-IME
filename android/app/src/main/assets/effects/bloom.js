// 声波花庭 · 低音撑开花冠，中音拨动花瓣，高音引来流萤，手指也可以谱写一段花舞。
const {sin,cos,PI,exp,min,max,abs}=Math, tau=2*PI;
let beat=.16, voice=.24, air=.2, flash=0, reach=0, aim=.5, steer=0, turn=0;
let phase=0, wake=0, surge=0, ringTime=-5;
const waves=[], motes=[];
const clamp=x=>min(1,max(0,x));
const mix=(a,b,t)=>a+(b-a)*t;
function gradient(c,x,y,x1,y1,...stops) {
    const g=c.createLinearGradient(x,y,x1,y1);
    stops.forEach((v,i)=>g.addColorStop(i/(stops.length-1),v));
    return g;
}
function ellipse(c,x,y,a,b,col,spin=0){
    c.fillStyle=col;c.beginPath();c.ellipse(x,y,a,b,spin,0,tau);c.fill();
}
function glow(c,x,y,r,col) {
    const g=c.createRadialGradient(x,y,0,x,y,r);
    g.addColorStop(0,col);g.addColorStop(1,col.slice(0,7)+'00');
    c.fillStyle=g; c.fillRect(x-r,y-r,r*2,r*2);
}
function streak(c,color,width){
    c.strokeStyle=color;c.lineWidth=width;c.stroke();
}
function update(f) {
    const dt=min(.14,f.dt),t=f.t;
    if (f.tap) {
        flash=1;
        if(waves.length<6) waves.push({x:f.x/f.w,y:f.y/f.h,born:t});
    }
    const held=f.down ? .42+.39*(1-f.y/f.h):0;
    const pulse=max(flash,held);
    const bass=f.micAvailable?clamp(f.bass*1.65+f.level*.52):.17+.095*sin(t*2.36);
    const mid=f.micAvailable?clamp(f.mid*1.8+f.level*.28):.19+.113*sin(t*1.51);
    const high=f.micAvailable?clamp(f.treble*2.5+f.level*.43):.12+.08*cos(t*3.7);
    const push=clamp((bass+pulse)*f.intensity);
    if (push-beat>.14 && t-ringTime>.32 && waves.length<6) {
        ringTime=t;
        waves.push({x:.5,y:.70,born:t});
    }
    // Damped spring, so the petals keep moving after a short note.
    const steps=Math.ceil(dt*90),d=dt/max(steps,1);
    for(let i=0;i<steps;i++){
        surge+=((push-beat)*173-15*surge)*d;
        beat=clamp(beat+d*surge);
    }
    voice=mix(voice,clamp(f.intensity*(mid+pulse*.6)),1-exp(-dt*10));
    air=mix(air,clamp(f.intensity*(high+pulse)),1-exp(-dt*14));
    reach=mix(reach,f.down?1-f.y/f.h:.5,1-exp(-dt*6));
    aim=mix(aim,f.down?f.x/f.w:.5,1-exp(-dt*6));
    steer=(aim-.5)*.6+.06*f.wind+.039*sin(t*.81);
    phase+=dt*(.8+voice*2.3);
    turn+=dt*(.4+air*.7+f.wind*.3);
    flash*=exp(-3.87*dt);
    wake+=dt*air*29;
    while(wake>=1){
        wake-=1;
        if(motes.length<85)motes.push({t:0,seed:t*32+motes.length});
    }
    for(let i=motes.length-1;i>=0;i--){
        motes[i].t+=dt;
        if(motes[i].t>2.8)motes.splice(i,1);
    }
    while(waves.length && t-waves[0].born>1.6)waves.shift();
}
function star(c,x,y,r,col) {
    c.fillStyle=col;c.beginPath();c.moveTo(x,y-r);
    c.quadraticCurveTo(x,y,x+r*.65,y);c.quadraticCurveTo(x,y,x,y+r);
    c.quadraticCurveTo(x,y,x-r*.65,y);c.quadraticCurveTo(x,y,x,y-r);c.fill();
}
function sky(c,w,h,s,y,t){
    c.fillStyle=gradient(c,0,0,0,y,'#090b26','#271850','#853469','#f89e80');
    c.fillRect(0,0,w,y);
    glow(c,w*.45,y*.68,s*.8,'#be5deb63');
    const x=w*.655,m=y*.435,r=s*.117;
    glow(c,x,m,r*2.14,'#ff95647c');
    ellipse(c,x,m,r,r,gradient(c,x,m-r,x,m+r,'#fff6d0','#ffb57f'));
    c.beginPath();c.arc(x,m,r*1.15,0,tau);streak(c,'#ffedce68',s*.0015);
    for(let i=0;i<49;i++){
        const a=(i*.46612)%1,b=.8*((i*.73989)%1);
        if((w*a-x)**2+(y*b-m)**2<r*r*1.42)continue;
        star(c,w*a,y*b,s*(.0018+.006*(1+sin(t*2+i*3))),'#ffecccba');
    }
    for(let k=0;k<3;k++){
        c.beginPath(); c.moveTo(0,y+1);
        for(let j=0;j<=68;j++){
            const a=j/68,u=a*10+9*k;
            let v=.11+k*.155+.24*sin(a*PI)-.083*sin(u)-.038*cos(u*3.2)-.013*sin(u*13);
            c.lineTo(a*w,y*(.44+v));
        }
        c.lineTo(w,y+1);c.fillStyle=['#542562','#291a48','#141831'][k];c.fill();
    }
}
function pool(c,w,h,s,y,t){
    c.fillStyle=gradient(c,0,y,0,h,'#873760','#3c2254','#101532','#070c1d');
    c.fillRect(0,y,w,h-y);
    for(let i=0;i<57;i++){
        const a=i/57,b=y+(h-y)*a;
        const x=w*(.5+.17*sin(i*1.42+t*.76));
        ellipse(c,x,b,(sin(i*2.13+t)*.5+.68)*s*.046,s*.0021,
            i%2?'#ff95827a':'#ff91ff88');
        ellipse(c,w*((i*.461)%1),b+s*.005,s*.061,s*.0015,'#8feeff44');
    }
}
function leaves(c,w,h,s,t,front){
    for(let k=0;k<2;k++) {
        c.save();c.translate(w*k,h);c.scale(k?-s:s,s);
        for(let j=0;j<8;j++){
            c.save();
            c.translate(j*.036,-.015);
            c.rotate((j-1)*.188+.043*cos(t*1.4+j)+.16*voice+.14*steer);
            const len=(.14+.31*((j*2.81+.84)%1))*(front ? .7 : 1.35);
            const u=.048+.018*cos(j*2);
            c.beginPath();c.moveTo(0,0); c.bezierCurveTo(-u*2,-len*.36,-u,-len*.91,.06,-len);
            c.bezierCurveTo(.032,-len*.77,.09,-len*.25,0,0);
            c.fillStyle=gradient(c,0,0,.065,-len,front?'#040c1e':'#08142b',front?'#065365':'#2b8c87');c.fill();
            c.beginPath(); c.moveTo(0,0);c.quadraticCurveTo(-.022,-len*.61,.06,-len);
            streak(c,'#91ffdf5c',.003);c.restore();
        }
        c.restore();
    }
}
function bloom(c,x,y,size,roll,t,mini) {
    c.save();c.translate(x,y);c.rotate(roll); c.scale(size,size);
    const pulse=beat;
    if(!mini)glow(c,0,-.155,.68,'#fc5dd667');
    // Each whorl opens at a different rate. The edges stay attached at the centre.
    for(let k=0;k<3;k++){
        const n=k===0?10:k===1?7:5;
        const petal=gradient(c,0,-.51,0,.02,...[
            ['#fff1f5','#fc76ce','#9a2b94','#270e57'],
            ['#ffebc1','#ff85a4','#e32e88','#5b136f'],
            ['#ffc272','#fff4bd','#fc699e','#932c8b']
        ][k]);
        for(let j=0;j<n;j++){
            const i=(j%2?n-1-(j>>1):j>>1);
            const a=(2*i/(n-1)-1)*(1.14+.46*pulse+.22*k);
            const bend=sin(phase*2.1+i*1.3+k)*(.038+voice*.16);
            const len=(1-.21*k)*(.825+.23*pulse+.127*reach)*(1+.05*sin(phase+i*5));
            c.save(); c.rotate(a+bend);
            c.scale((1-.064*k)*(1+.14*voice),len);
            c.beginPath(); c.moveTo(0,.012);
            c.bezierCurveTo(-.09,-.117,-.164,-.268,0,-.5);
            c.bezierCurveTo(.027,-.369,.222,-.255,0,.012);
            c.fillStyle=petal;c.fill();streak(c,'#ffe8d7c8',.0041);
            if(!mini) {
                c.beginPath();c.moveTo(0,-.015);c.quadraticCurveTo(-.036,-.25,0,-.49);
                streak(c,'#fff8d582',.0026);
                c.beginPath();c.moveTo(-.022,-.118);c.quadraticCurveTo(.102,-.207,.025,-.398);
                streak(c,'#ffbdcf5a',.004);
            }
            c.restore();
        }
    }
    for(let j=0;j<11;j++){
        const a=PI*(j/10)*.81+.1*PI,r=.121+.022*sin(j*2.68+phase)+.044*air;
        c.beginPath();c.moveTo(0,.012);c.quadraticCurveTo(r*.41*cos(a),-.098,r*cos(a),-r*sin(a));
        streak(c,'#ffecaa',.003);
        ellipse(c,r*cos(a),-r*sin(a),.009,.013,'#fffbe5',PI/2-a);
    }
    glow(c,0,-.059,.183+beat*.065,'#ffbf30da');
    ellipse(c,0,-.03,.061,.037,'#fff9b8');
    c.restore();
}
function dragonfly(c,x,y,s,t,dir){
    c.save();c.translate(x,y);c.scale(s*dir,s);
    c.rotate(-.26+.11*sin(7*t));
    for(const side of [-1,1]){
        for(let i=0;i<2;i++){
            c.save();c.rotate(side*(1.17+i*.63));c.scale(.4+abs(sin(25*t+i*.3))*.63,1);
            ellipse(c,.46,0,.47,i ? .126 : .151,'#9ffff1ac');
            streak(c,'#caffff',.018);
            ellipse(c,.638,0,.25,.04,'#fff9ad99');c.restore();
        }
    }
    ellipse(c,-.38,0,.48,.041,'#65ced5');
    ellipse(c,.012,0,.163,.088,'#193452');
    ellipse(c,.16,0,.083,.088,'#fff2aa');c.restore();
}
function draw(f){
    const {ctx:c,w,h,t,overlay}=f,s=min(w,h);
    c.clearRect(0,0,w,h); c.save(); update(f);
    const water=h*.699, scale=s*(overlay ? .43 : .88), x=w*(.496+(aim-.5)*.39);
    const y=overlay?h-s*.114:water+s*.044;
    if(!overlay) {
        sky(c,w,h,s,water,t);pool(c,w,h,s,water,t);
        leaves(c,w,h,s,t,false);
        // A pair of smaller blossoms sits farther back.
        bloom(c,w*.14,water-s*.024,s*.24,-.25+steer,t,true);
        bloom(c,w*.85,water-s*.046,s*.3,.23+steer,t,true);
        glow(c,x,water,scale*.39,'#ff639069');
    }
    for(const p of waves){
        const u=(t-p.born)/1.6;
        c.save();c.globalAlpha=(1-u)*.83;
        c.beginPath();c.ellipse(p.x*w,p.y*h,s*(.043+u*.55),s*(.021+u*.099),0,0,tau);
        streak(c,'#ffdda0',s*.007*(1-u));c.restore();
    }
    const base=scale*(.27+.038*beat);
    ellipse(c,x,y+scale*.012,base,base*.205,gradient(c,x-base,y,x+base,y,'#45C49F','#0f5865','#57c7bb'),-.035);
    bloom(c,x,y,scale,steer,t,false);
    if(!overlay)leaves(c,w,h,s,t,true);
    const a=sin(turn*2);
    dragonfly(c,x+scale*.397*a,y-scale*(.537+.062*cos(turn*3)+.138*air),scale*.098,t,cos(turn*2)>=0?1:-1);
    for(const m of motes) {
        const k=m.t/2.8;
        const r=scale*(.006+.014*air)*sin(PI*k);
        const u=x+scale*(.52*sin(m.seed)*k+.084*sin(phase+m.seed)+k*.15*f.wind);
        const v=y-scale*(.065+k*(.45+.26*(1+sin(m.seed*2.1))));
        glow(c,u,v,r*3.3,'#ffc6458f');star(c,u,v,r,'#fff9be');
    }
    c.restore();
}
