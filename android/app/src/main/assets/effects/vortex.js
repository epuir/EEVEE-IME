// 引力星环 · WebGL 1
let orbit, pullX = 0, pullY = 0, pull = 0, flashTime = -10;

function createOrbit(gl) {
    const vertex = `
        attribute vec2 pos;
        void main() { gl_Position = vec4(pos, 0.0, 1.0); }`;
    const fragment = `
        #ifdef GL_FRAGMENT_PRECISION_HIGH
        precision highp float;
        #else
        precision mediump float;
        #endif
        uniform sampler2D field;
        uniform vec2 size, offset;
        uniform float time, age, press, wind, light, floating;

        float fog(vec2 p) { return texture2D(field, p).r; }
        float glow(float x) { return 1.0 / (1.0 + x*x); }

        // Two sparse layers at different depths bend around the event horizon.
        vec3 stars(vec2 p) {
            vec2 cell = floor(p);
            vec3 rnd = texture2D(field, (cell+.5) / 256.0).gba;
            float bright = smoothstep(.76, 1.0, rnd.z);
            vec2 d = fract(p) - .1 - .8*rnd.xy;
            float point = glow(dot(d,d)*300.0);
            float sparkle = glow(d.x*82.0)*glow(d.y*9.0) + glow(d.y*82.0)*glow(d.x*9.0);
            return mix(vec3(.42,.72,1.),vec3(1.,.81,.56),rnd.x)
                 * (point + .5*bright*sparkle) * bright * (.86+.23*sin(2.*time+cell.y));
        }

        void main() {
            float scale = min(size.x,size.y);
            vec2 uv = (gl_FragCoord.xy - .5*size) / scale;
            vec2 p = (uv - offset) * mix(4.96,8.3,floating);
            float tilt = .23 + .035*sin(time*.44) + .08*wind + .15*press;
            float c = cos(tilt), s = sin(tilt);
            p = mat2(c,-s,s,c) * p;
            float r = max(.001, length(p));
            if (floating > .5 && (r > 4.6 || abs(p.y) > 2.55)) {
                gl_FragColor = vec4(0.);
                return;
            }
            float a = atan(p.y,p.x);
            float pulse = glow((r - .95 - age*3.1)*8.0) * max(0.,1.-age*.47);
            vec2 lens = p * (1. - (.68 + .15*press)/(r*r+.08) + .055*pulse);
            vec3 sky = vec3(0.);
            if (floating < .5) {
                vec2 q = lens*.087 + vec2(.24+.003*time,.21);
                float mist = fog(q + .11*fog(q*1.7)) + .32*fog(q*2.7);
                float nebula = max(0.,mist-.27);
                vec3 hue = mix(vec3(.07,.24,.54),vec3(.52,.12,.49),smoothstep(-2.,2.,p.x+.4*p.y));
                sky = vec3(.007,.012,.055) + hue*nebula*nebula*1.24;
                sky += stars(lens*4.8) + .7*stars(lens*10.1+31.);
                sky *= .58 + .42*glow(dot(uv,uv)*2.4);
            }

            // Hot gas on the far side is lensed into concentric arcs.
            float arc = r * (1. - .10*sin(a)) + .02*sin(3.*a+time*.7);
            float lane = fog(vec2(.22*cos(a)+.07*time,arc*.79 + .04*sin(a-time)));
            float fine = fog(vec2(a*.31-.18*time, arc*2.6 + lane*.12));
            float gas = .28 + 2.4*lane*fine;
            vec3 amber = vec3(1.,.34,.085);
            vec3 color = mix(amber, vec3(.48,.19,.98),smoothstep(-.6,1.8,p.x));
            vec3 arcLight = color * gas * (glow((arc-1.14)*7.) + .34*glow((arc-1.46)*4.));
            arcLight += vec3(1.,.74,.44)*gas*.64*glow((arc-1.095)*30.);
            vec3 scene = (sky + arcLight)*smoothstep(.96,1.04,r);
            float edge = r-1.;
            scene += (1.+.25*press) * (vec3(1.,.90,.75)*1.6*glow(edge*109.)
                     + mix(amber,vec3(.91,.4,1.),.59+.32*cos(a))*glow(edge*21.));

            // Flatten a second annulus. The near rim passes in front of the shadow.
            float y = p.y + .16*glow(p.x*.53);
            vec2 plane = vec2(p.x, y*5.8);
            float radius = max(length(plane),.02);
            float spirals = radius + .14*sin(2.*atan(plane.y,plane.x) - time*1.72 + radius*1.9);
            float cloud = fog(vec2(.07*time+.13*p.x,spirals*.40));
            float streak = fog(vec2(p.x*.059-.23*time,spirals*1.52+cloud*.17));
            float disk = smoothstep(1.08,1.6,radius)*glow((radius-1.6)*.59);
            disk *= mix(1.,smoothstep(.98,1.26,r),smoothstep(-.15,0.,y));
            float energy = disk * (.21 + 3.6*cloud*streak) * (1.28-.56*p.x/(1.+abs(p.x)));
            scene += mix(color,vec3(1.,.72,.41),cloud*.76) * energy;
            scene += vec3(1.,.86,.68)*energy*energy*.39;
            scene += color*glow(y*8.)*smoothstep(.98,1.23,r)*glow(p.x*.42)*1.5;
            scene += vec3(.32,.7,1.)*pulse*(.55+.7*lane);
            vec3 rgb = 1. - exp(-scene * (.6+.4*light));
            if (floating > .5) {
                float fade = (1.-smoothstep(2.5,4.6,r))*(1.-smoothstep(1.55,2.55,abs(p.y)));
                float alpha = max(max(rgb.r,rgb.g),rgb.b)*.83*fade;
                gl_FragColor = vec4(rgb * .83*fade, alpha);
            } else {
                gl_FragColor = vec4(rgb,1.);
            }
        }`;

    const program = gl.createProgram();
    function shader(type, source) {
        const item = gl.createShader(type);
        gl.shaderSource(item, source);
        gl.compileShader(item);
        if (!gl.getShaderParameter(item, gl.COMPILE_STATUS)) throw Error(gl.getShaderInfoLog(item));
        gl.attachShader(program, item);
        gl.deleteShader(item);
    }
    shader(gl.VERTEX_SHADER, vertex);
    shader(gl.FRAGMENT_SHADER, fragment);
    gl.linkProgram(program);
    if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw Error(gl.getProgramInfoLog(program));
    gl.useProgram(program);
    const index = gl.getAttribLocation(program, "pos");
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1,-1,3,-1,-1,3]), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(index);
    gl.vertexAttribPointer(index, 2, gl.FLOAT, false, 0, 0);

    // A tile of turbulence is prepared once, avoiding per-fragment noise loops.
    const pixels = new Uint8Array(256*256*4);
    let seed = 3769;
    for (let i=0; i<pixels.length; ++i) {
        seed = (Math.imul(seed,1664525)+1013904223) >>> 0;
        pixels[i] = seed >>> 24;
    }
    const smooth = x => x*x*(3-2*x);
    for (let oct=0; oct<6; ++oct) {
        const n = 4 << oct;
        const mask = n-1;
        const val = (x,y) => pixels[((x&mask)+(y&mask)*n)*4+1];
        const weight = [0.40,0.24,0.15,0.10,0.07,0.04][oct];
        for (let y=0; y<256; y++) {
            const v = y*n/256, b = Math.floor(v), fy = smooth(v-b);
            for (let x=0; x<256; x++) {
                const u = x*n/256, a = Math.floor(u), fx = smooth(u-a);
                const s = val(a,b)*(1-fx)+val(a+1,b)*fx;
                const t = val(a,b+1)*(1-fx)+val(a+1,b+1)*fx;
                const i = (x+256*y)*4;
                pixels[i] = (oct ? pixels[i] : 0) + weight*(s+(t-s)*fy);
            }
        }
    }
    gl.bindTexture(gl.TEXTURE_2D,gl.createTexture());
    gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,256,256,0,gl.RGBA,gl.UNSIGNED_BYTE,pixels);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
    const locations = {};
    for (const key of ["size","offset","time","age","press","wind","light","floating"]) {
        locations[key] = gl.getUniformLocation(program,key);
    }
    return locations;
}

function draw(f) {
    const {gl,w,h,t,dt,down,x,y,tap} = f;
    if (!orbit) orbit = createOrbit(gl);
    if (tap) flashTime = t;
    const unit = Math.min(w,h);
    const mix = 1-Math.exp(-dt*(down ? 9 : 3));
    pull += ((down ? 1 : 0)-pull)*mix;
    pullX += ((down ? (x-w*.5)/unit*.86 : .024*Math.sin(.62*t))-pullX)*mix;
    pullY += ((down ? (h*.5-y)/unit*.86 : .023*Math.sin(.43*t))-pullY)*mix;
    gl.viewport(0,0,w,h);
    gl.uniform2f(orbit.size,w,h);
    gl.uniform2f(orbit.offset,pullX,pullY);
    gl.uniform1f(orbit.time,t);
    gl.uniform1f(orbit.age,Math.min(3,t-flashTime));
    gl.uniform1f(orbit.press,pull);
    gl.uniform1f(orbit.wind,f.wind);
    gl.uniform1f(orbit.light,f.intensity);
    gl.uniform1f(orbit.floating,f.overlay ? 1 : 0);
    gl.drawArrays(gl.TRIANGLES,0,3);
}
