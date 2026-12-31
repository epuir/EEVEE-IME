// Run with node --test android/tools/desktop-physics.test.cjs, no Android SDK required.
'use strict';

const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const source = name => fs.readFileSync(path.join(__dirname, '../app/src/main/assets/code', name), 'utf8');
// The desktop host flattens the bootstrap to preserve line numbers in guest errors.
const physics = vm.runInNewContext(source('physics.js').replace(/\r?\n/g,' ') + ' desktopPhysics()');
const area = {x:10,y:20,w:480,h:660};
const nearly = (value, target) => assert.ok(Math.abs(value - target) < 1e-6, value + ' ≉ ' + target);

test('fixed steps are independent of refresh rate, capped on a stalled frame', () => {
    const run = (n,dt) => {
        const sim=physics(), a={x:220,y:200,r:16,vx:40};
        for(let i=0;i<n;i++) sim.step(dt,[a],area,{gy:200,drag:0});
        return a;
    };
    const after=run(30,1/30);
    nearly(after.x,260);
    nearly(after.vy,200);
    assert.deepEqual(after,run(144,1/144));
    assert.deepEqual(run(1,12),run(1,.1));
});

test('elastic impact conserves momentum and energy for unequal masses', () => {
    const a={x:100,y:100,r:10,mass:1,vx:40}, b={x:121,y:100,r:10,mass:3};
    const hit=physics().step(.06,[a,b],area,{bounce:1,drag:0});
    assert.equal(hit.i,0);
    assert.equal(hit.j,1);
    nearly(hit.speed,40);
    nearly(a.vx,-20);
    nearly(b.vx,20);
    assert.ok(b.x-a.x>=20);
});

test('walls, drag release, and spring settling', () => {
    const sim=physics(), p={x:200,y:70,r:20};
    sim.drag(0,240,70);
    sim.step(.05,[p],area);
    nearly(p.x,240);
    sim.release();
    sim.step(.05,[p],area,{drag:0});
    nearly(p.x,280);
    p.vx=0;
    p.vy=-600;
    const hit=sim.step(.075,[p],area,{drag:0,bounce:.5});
    assert.equal(hit.j,-1);
    nearly(p.vy,300);
    p.homeX=220;
    p.homeY=230;
    for(let i=0;i<160;i++) sim.step(.05,[p],area,{spring:32,drag:7});
    nearly(p.x,220);
    nearly(p.y,230);
});

test('coincident centers separate and invalid samples remain bounded', () => {
    const sim=physics();
    const pair=[{x:30,y:40,r:20},{x:30,y:40,r:20}];
    for(let i=0;i<20;i++) sim.step(.05,pair,area);
    nearly(pair[1].x-pair[0].x,40);
    const balls=Array.from({length:64},()=>({x:NaN,y:Infinity,r:-5,vx:Infinity,vy:1e99}));
    sim.step(.1,balls,area,{gx:NaN,spring:1e99});
    for(const b of balls) {
        assert.ok(b.x>=area.x+b.r&&b.x<=area.x+area.w-b.r);
        assert.ok(b.y>=area.y+b.r&&b.y<=area.y+area.h-b.r);
        assert.ok(Number.isFinite(b.vx)&&Number.isFinite(b.vy));
    }
    assert.throws(()=>sim.step(.01,[...balls,{}],area),/64/);
});

test('per-ball accelerations sample the same state at each fixed substep', () => {
    const run = hz => {
        const sim=physics(), balls=[{x:100,y:100,r:10,mass:1},{x:260,y:200,r:10,mass:3}];
        let count=0, observed;
        const options={gx:5,drag:0,force(b,i){
            assert.equal(b,balls[i]);
            count++;
            if (!i) observed=b.x;
            else assert.equal(balls[0].x,observed);
            return [i ? -15 : 25,12];
        }};
        for (let t=0;t<hz;t++) sim.step(1/hz,balls,area,options);
        assert.equal(count,240);
        nearly(balls[0].vx,30);
        nearly(balls[1].vx,-10);
        nearly(balls[1].vy,12);
        return balls;
    };
    assert.deepEqual(run(30),run(144));
});

test('links conserve momentum, follow a held anchor and ignore stale endpoints', () => {
    const sim=physics(), a={x:120,y:230,r:10}, b={x:240,y:230,r:10,mass:2};
    const options={drag:0,links:[{a:0,b:1,length:60,stiffness:24},{a:0,b:2},{a:0,b:0}]};
    sim.step(1/120,[a,b],area,options);
    nearly(a.vx,12);
    nearly(a.vx+2*b.vx,0);
    nearly(a.vy,0);
    sim.drag(0,110,230);
    for (let i=0;i<200;i++) sim.step(.05,[a,b],area,{...options,drag:5});
    nearly(a.x,110);
    nearly(b.x,170);
    sim.release();
    const v=b.vx;
    sim.step(.1,[a,b],area,{drag:0});
    nearly(b.vx,v);
});

test('switching off pair collisions preserves walls and limits pathological inputs', () => {
    const sim=physics(), balls=[{x:100,y:140,r:10,vx:250},{x:118,y:140,r:10,vx:-250}];
    assert.equal(sim.step(.1,balls,area,{collisions:false,drag:0}),null);
    assert.ok(balls[0].x>balls[1].x);
    balls[1].x=20;
    const hit=sim.step(.01,balls,area,{collisions:false,bounce:1,drag:0});
    assert.equal(hit.j,-1);
    nearly(balls[1].vx,250);
    balls[0].x=balls[1].x;
    sim.step(.1,balls,area,{force:()=>[NaN,1e99],links:[{a:0,b:1,length:1e99,stiffness:Infinity}]});
    for (const b of balls) {
        assert.ok(Number.isFinite(b.x) && Number.isFinite(b.y));
        assert.ok(Math.hypot(b.vx,b.vy)<=600.0001);
    }
    assert.throws(()=>sim.step(.01,balls,area,{links:Array(129)}),/128/);
    assert.throws(()=>sim.step(.01,balls,area,{force:async()=>[0,0]}),/同步/);
});

test('layout preserves dock and folder slots and produces native scene rows', () => {
    const sim=physics();
    const f={icons:[{x:42,y:62,folder:true},{x:90,y:120},{x:110,y:500,dock:true}]};
    const rows=sim.layout(f,(a,i,state)=>{
        assert.equal(state,f);
        assert.equal(a,f.icons[i]);
        if (a.dock) return;
        if (a.folder) return {x:NaN,y:78,rotation:25,scale:.8,rotationY:20,z:40,alpha:.5};
        return {x:104,y:120,rotationX:110,rotationY:-110,scale:0,z:5000,alpha:-1};
    });
    assert.deepEqual([...rows[0]],[42,78,25,.8,0,20,40,.5]);
    assert.deepEqual([...rows[1]],[104,120,0,.35,80,-80,2000,.35]);
    assert.deepEqual([...rows[2]],[110,500,0,1,0,0,0,1]);
    assert.equal(sim.layout({icons:[]}).length,0);
    assert.throws(()=>sim.layout({icons:Array(57)}),/56/);
    assert.throws(()=>sim.layout(f,async()=>({})),/同步/);
});

test('primary pointer follows its id, reports dp/s and releases inertia only once', () => {
    const sim=physics(), f={dt:.02,page:0,revision:1};
    const point=(x,y,id=3)=>({x,y,id});
    const sample=(touches,gesture)=>sim.pointer({...f,touches,gesture});
    const a=sample([point(24,25)],{type:'down'});
    assert.ok(a.pressed && a.down && !a.released);
    const b=sample([point(12,4,8),point(32,21)]);
    assert.deepEqual({...b},{x:32,y:21,dx:8,dy:-4,vx:400,vy:-200,down:true,pressed:false,released:false});
    const c=sample([point(38,21)]);
    nearly(c.dx,14);
    nearly(c.vx,300);
    const d=sample([],{type:'up',x:38,y:21});
    assert.ok(d.released && !d.down && !d.pressed);
    nearly(d.vx,300);
    const idle=sample([]);
    assert.ok(!idle.released && !idle.down && !idle.pressed);
    nearly(idle.vx,0);
});

test('no fling on cancellation, contact replacement, page change or grid refresh', () => {
    for (const end of [{gesture:{type:'cancel'}},{touches:[{id:4,x:180,y:12}]},
            {page:1},{revision:2},{gesture:{type:'page'}}]) {
        const sim=physics();
        const f={dt:1/30,page:0,revision:1,touches:[{id:2,x:24,y:60}]};
        sim.pointer(f);
        f.touches[0].x=34;
        assert.ok(sim.pointer(f).vx>0);
        const release=sim.pointer({...f,...end});
        assert.ok(release.released && !release.down);
        nearly(release.vx,0);
        nearly(release.dx,0);
        const blocked=sim.pointer({...f,...end,gesture:null});
        assert.ok(!blocked.down && !blocked.released);
        sim.pointer({...f,...end,touches:[]});
        const next=sim.pointer({...f,...end,gesture:{type:'down'}});
        assert.ok(next.pressed && next.down);
        nearly(next.vx,0);
    }
});

test('floating launcher responds to touch and tilt, and paints only available artwork', () => {
    let frame, tones=0, icons=0;
    const ee={physics,onDesktop(fn){frame=fn;},sound:{enabled:true,play(){tones++;}}};
    const canvas={getContext:()=>ctx};
    const ctx=new Proxy({
        canvas,drawImage(image){if (image!==canvas) icons++;}
    },{get:(obj,key)=>obj[key]||(()=>({addColorStop(){}}))});
    const document={createElement:()=>canvas,getElementById:()=>canvas};
    const html=source('examples/float.html');
    assert.ok(html.length<48000);
    vm.runInNewContext(html.split('<script>')[1].split('</script>')[0],{ee,devicePixelRatio:3,document});
    for(const [width,height,n] of [[405,820,28],[780,365,16],[320,568,9]]) {
        const f={width,height,area:{x:0,y:0,w:width,h:height-112},icons:Array(n).fill({}),
            touches:[],gesture:null,page:0,art:null,time:0,dt:1/30,tiltX:0,tiltY:0,music:{beat:0},sensors:{}};
        const start=frame(f);
        assert.equal(start.painted,false);
        assert.ok(start.immersive&&start.capture&&!start.labels);
        const [x,y]=start.scene[0];
        f.gesture={type:'down',index:0,x,y};
        f.touches=[{x:x+30,y,id:0}];
        assert.ok(frame(f).scene[0][0]>x+20);
        f.gesture=null;
        f.touches=[];
        f.tiltX=.6;
        for(let i=1;i<15;i++) {
            f.time=i/30;
            for(const row of frame(f).scene) {
                assert.ok(row.every(Number.isFinite));
                assert.ok(row[0]>0&&row[0]<f.area.w&&row[1]>0&&row[1]<f.area.h);
            }
        }
        const before=icons;
        f.art=f.icons.map(()=>({image:{naturalWidth:96}}));
        assert.equal(frame(f).painted,true);
        assert.equal(icons-before,n);
    }
    assert.ok(tones>=3&&tones<12);
});
