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
