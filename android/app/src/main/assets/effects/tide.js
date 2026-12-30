// 水母潮汐 · Canvas 2D
const pi2 = Math.PI*2;
const shoal = [
    // x, y, bell radius, phase, hue, depth
    [.09,.24,.043,5,193,.31], [.40,.14,.029,2,182,.40],
    [.72,.76,.034,7,209,.40], [.80,.14,.047,2,194,.46],
    [.87,.54,.075,4,245,.79], [.24,.47,.123,1,182,.94],
    [.57,.33,.178,3,318,1]
];
let tideX = .5, tideY = .5, tide = 0;
const ripples = [];
const sin = Math.sin, cos = Math.cos;
const hue = (h,l,a) => 'hsla('+h+',95%,'+l+'%,'+a+')';

function aura(c,x,y,r,color) {
    const glow = c.createRadialGradient(x,y,0,x,y,r);
    glow.addColorStop(0,color);
    glow.addColorStop(1,'transparent');
    c.fillStyle = glow;
    c.fillRect(x-r,y-r,r*2,r*2);
}

function sea(c,w,h,t,amount,drift,overlay) {
    if (!overlay) {
        const water = c.createLinearGradient(.2*w,-.09*h,.57*w,h);
        water.addColorStop(0,'#16859c');
        water.addColorStop(.23,'#084970');
        water.addColorStop(.74,'#091739');
        water.addColorStop(1,'#0c082a');
        c.fillStyle = water;
        c.fillRect(0,0,w,h);
        aura(c,w*.28,h*.02,w*.51,'#27ded842');
        aura(c,w*.92,h*.65,w*.43,'#4e1fac46');
        for (let i=0;i<13;i++) {
            const x = (.055+i*.059+.035*sin(5*i+t*.23))*w;
            const width = (.007+.029*(1+cos(i*13.9)))*w;
            c.save();
            c.translate(x,0);
            c.transform(1,0,.38-x/w*.4+.06*cos(t*.4+i),1,0,0);
            c.scale(width*1.35,h*.82);
            aura(c,0,0,1,'#85ffff39');
            c.restore();
        }
    }
    c.save();
    c.globalCompositeOperation = 'lighter';
    for (let i=0;i<3;i++) {
        const count = amount*(overlay ? 10 : 48)/(i+1);
        c.beginPath();
        for (let j=0;j<count;j++) {
            const k = i*107+j;
            const x = w*((k*.76393 + .015*cos(t*.56+k)+t*.018*drift+100)%1);
            const y = h*(1-(k*.34329 + t*(.022+i*.007+.004*cos(k)))%1);
            const r = Math.min(w,h)*(.0017+.0015*i)*(.97+.55*sin(t+k*2));
            c.moveTo(x+r,y);
            c.arc(x,y,r,0,pi2);
        }
        c.fillStyle = ['#9af8ff86','#57dfff63','#4cafff34'][i];
        c.fill();
    }
    c.restore();
}

// A flexible strand has a short vertical root and is swept sideways at its tip.
function stream(c,t,phase,color,wind,detail) {
    const alpha = c.globalAlpha;
    const ink = c.createLinearGradient(0,0,0,3.4);
    ink.addColorStop(0,hue(color,78,.83));
    ink.addColorStop(.57,hue(color+23,76,.57));
    ink.addColorStop(1,hue(color+59,63,.03));
    c.strokeStyle = ink;
    c.lineCap = 'round';
    const n = detail ? 17 : 7;
    for (let i=0;i<n;i++) {
        const k = i*3.57+phase;
        const root = i/(n-1)*1.68-.84;
        const len = 2.46+.67*sin(k)+.34*cos(k*4);
        const start = .83*root;
        const dx = root*.48+sin(k+1.7*t)*.13;
        const sway = (.18*sin(t*1.21+phase)+wind*.36)*len;
        c.beginPath();
        c.moveTo(start,0);
        c.bezierCurveTo(start+dx*.19,len*.18,root+.26*sin(k-t),len*.29,root+.34*cos(k+t)+sway*.24,len*.49);
        c.bezierCurveTo(root+.49*cos(k+t)+sway*.55,len*.68,root+dx+sway-.48*cos(k+t),len*.83,root+dx+sway,len);
        c.lineWidth = .008+.008*(1+sin(k*3));
        c.stroke();
    }
    if (!detail) return;
    // The four inner arms have translucent, fluttering ruffles.
    for (let i=0;i<4;i++) {
        const k = phase+i*1.91, len = 1.5+.76*(1+sin(k*3.61));
        const root = i*.236-.36;
        const sweep = .43*sin(t*1.27+k*.1)+wind*.28;
        for (let j=0;j<3;j++) {
            c.beginPath();
            for (let a=0;a<=90;a++) {
                const u = a/90, v = u*len;
                const side = .074*(1-u)*(j-1)*(.8+.33*sin(v*24+t*2));
                const x = root + v*u*sweep + .126*sin(v*5-t*2+k)
                        + (.041+.018*j)*sin(v*38-t*3+k) + side;
                c.lineTo(x,v+.04*sin(v*17+t*2+k));
            }
            c.strokeStyle = ink;
            c.lineWidth = j===1 ? .079 : .011;
            c.globalAlpha = alpha*(j===1 ? .31 : .94);
            c.stroke();
        }
    }
    c.globalAlpha = alpha;
}

function bell(c,t,pulse,color,detail) {
    c.save();
    c.scale(1+.066*pulse,1-.12*pulse);
    const rim = c.createLinearGradient(-1,-.61,1,.1);
    rim.addColorStop(0,hue(color+11,93,.95));
    rim.addColorStop(.33,hue(color+6,76,.54));
    rim.addColorStop(.86,hue(color-44,82,.87));
    rim.addColorStop(1,'#d7fbff');
    const glass = c.createRadialGradient(-.28,-.74,.04,0,-.17,1.04);
    glass.addColorStop(0,hue(color+14,88,.78));
    glass.addColorStop(.17,hue(color,69,.6));
    glass.addColorStop(.59,hue(color-24,55,.13));
    glass.addColorStop(.89,hue(color-39,64,.5));
    glass.addColorStop(1,hue(color+5,81,.84));
    c.fillStyle = glass;
    c.strokeStyle = rim;
    c.lineWidth = .023;
    c.beginPath();
    c.moveTo(-1,0);
    c.bezierCurveTo(-.98,-.61,-.58,-1.06,0,-1.06);
    c.bezierCurveTo(.58,-1.06,.98,-.61,1,0);
    c.bezierCurveTo(.61,.28,-.61,.28,-1,0);
    c.fill();
    c.stroke();
    if (detail) {
        // Fine radial channels, with glints just under the outer membrane.
        c.beginPath();
        for (let i=1;i<16;i++) {
            const x = -cos(Math.PI*i/16);
            c.moveTo(.07*x,-1.04);
            c.bezierCurveTo(x*.67,-.95,x,-.58,x,.19*(1-x*x));
        }
        c.strokeStyle = hue(color+24,90,.37);
        c.lineWidth = .008;
        c.stroke();
        c.beginPath();
        for (let i=0;i<116;i++) {
            const a = i*2.39;
            const s = Math.sqrt(i/116)*.97;
            const x = cos(a)*s, y = -.02-.99*Math.sqrt(1-s*s) + .12*sin(a)*s;
            const r = .005+.012*(.5+.5*sin(i*1.6+t));
            c.moveTo(x+r,y);
            c.arc(x,y,r,0,pi2);
        }
        c.fillStyle = hue(color+19,90,.62);
        c.fill();
        c.strokeStyle = '#ebffffc8';
        c.lineWidth = .022;
        c.beginPath();
        c.moveTo(-.76,-.51);
        c.bezierCurveTo(-.61,-.88,-.23,-1.02,.055,-.98);
        c.stroke();
    }
    aura(c,0,-.09,.61,hue(color+32,68,.92));
    c.strokeStyle = rim;
    c.lineWidth = .024;
    c.beginPath();
    c.ellipse(0,-.005,1,.183,0,0,pi2);
    c.stroke();
    c.fillStyle = hue(color+29,71,.43);
    c.fill();
    c.beginPath();
    const steps = detail ? 60 : 18;
    for (let i=0;i<=steps;i++) {
        const a = i*Math.PI/steps;
        c.lineTo(cos(a),sin(a)*.215+.037*cos(24*a+t*2.7));
    }
    c.strokeStyle = hue(color+11,95,.92);
    c.lineWidth = .029;
    c.stroke();
    c.restore();
}

function draw(f) {
    const {ctx:c,w,h,t,dt,x,y,tap,down,wind,intensity,overlay} = f;
    const m = Math.min(w,h);
    const follow = 1-Math.exp(-dt*7);
    if (down || tap) {
        tideX += (x/w-tideX)*follow;
        tideY += (y/h-tideY)*follow;
        if (tap || !ripples.length || t-ripples[ripples.length-1][2]>.39) {
            ripples.push([x/w,y/h,t]);
            if (ripples.length>8) ripples.shift();
        }
    }
    tide += ((down ? 1 : 0)-tide)*(1-Math.exp(-dt*(down ? 4 : 1.56)));
    c.clearRect(0,0,w,h);
    sea(c,w,h,t,intensity,wind,overlay);
    c.save();
    c.globalCompositeOperation = 'lighter';
    for (let i=0;i<shoal.length;i++) {
        const [u,v,r,phase,color,alpha] = shoal[i];
        if ((i<4 && overlay) || i<4*(1.45-intensity)) continue;
        const detail=i>=4;
        const pulse = sin(t*2.4+phase);
        const radius = m*r*(overlay ? .59 : 1);
        const bx = w*u + m*(.045*sin(t*.59+phase)+.09*wind);
        const by = h*v + m*(.043*sin(t*.91+phase)+.025*pulse);
        const drag = tide*(.83-i*.032);
        const px = bx+(tideX*w-bx)*drag, py = by+(tideY*h-by)*drag;
        c.save();
        c.translate(px,py);
        c.scale(radius,radius);
        c.rotate(.18*sin(t*.7+phase)+.15*wind+.52*drag*(tideX-u));
        c.globalAlpha = alpha*(overlay ? .45 : .78);
        aura(c,0,-.23,1.89,hue(color,49,detail ? .41 : .24));
        stream(c,t,phase,color,wind+(u-tideX)*drag*2,detail);
        c.globalAlpha = alpha*(overlay ? .62 : 1);
        bell(c,t,pulse,color,detail);
        c.restore();
    }
    while (ripples.length && t-ripples[0][2]>1.4) ripples.shift();
    for (const [u,v,start] of ripples) {
        const age=(t-start)/1.4, r=m*(.035+.43*Math.sqrt(age));
        c.globalAlpha = (1-age)*(1-age);
        aura(c,u*w,v*h,r,'#29ecff64');
        for (let j=0;j<3;j++) {
            c.lineWidth=m*(.004+j*.003);
            c.strokeStyle=['#a9ffffee','#6bd7ff66','#87d6ff28'][j];
            c.beginPath();
            c.arc(u*w,v*h,r*(1-.09*j),0,pi2);
            c.stroke();
        }
    }
    c.restore();
}
