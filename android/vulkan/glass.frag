#version 450
layout(location=0) out vec4 color;
layout(push_constant) uniform State {
    vec2 size;
    float time;
    float beat;
    vec2 center;
    vec2 tilt;
    float quality;
    float age;
    float pressed;
    float pad;
} s;

// A sheet of rippled glass in front of narrow, curved strips of reflected light.
void main() {
    vec2 st = gl_FragCoord.xy / s.size;
    vec2 p = (st - .5) * s.size / min(s.size.x, s.size.y);
    float t = s.time * .30;
    vec2 d = (st - s.center) * s.size / min(s.size.x,s.size.y);
    float r = length(d);
    float crest = r - s.age * .68;
    float ring = exp(-14.0 * abs(crest)) * exp(-s.age * .95);
    float pull = exp(-8. * r) * s.pressed;
    p += .055 * s.tilt + d / (.012+r) * (.033 * ring * sin(44.*crest) + .07 * pull);

    // Warp broad facets first. More fine caustics only at the higher quality levels.
    vec2 q = p + .13 * sin(p.yx * vec2(3.4,4.2) + vec2(t,-t*.64));
    q += .045 * sin(q.yx * vec2(6.,8.) - vec2(t*.75,t*.30));
    if (s.quality > .68) q += .016 * sin(14.*q.yx + vec2(t,-t));
    float f = q.y + q.x * .58 + .18 * sin(q.x * 3.2 + t*.49) + .06 * cos(5.*q.y+t);
    float phase = f * 5.7 + .18 * sin(t);
    float fold = (.5+.5*cos(phase));
    float edge = abs(sin(phase+.1));
    float light = exp(-11.*edge);
    float mist = exp(-2.2*abs(f+.05));
    vec3 deep = vec3(.043,.065,.166);
    vec3 c = mix(deep, vec3(.15,.138,.355), .24 + .58*fold);
    c += vec3(.016,.23,.29) * (mist + .45 * sin(2.3*q.x-t*.21+.45)) * (.5+fold);
    c += vec3(.23,.065,.125) * exp(-4.*length(q-vec2(.35,.52)));
    c += mix(vec3(.105,.53,.58), vec3(.45,.22,.49), smoothstep(-.38,.32,q.x)) *
         light * (.55 + .35*fold + .1*s.beat);
    if (s.quality > .83) {
        float thread = exp(-90.*abs(sin(phase-.13+.07*sin(9.*q.x+t))));
        c += vec3(.42,.75,.82)*thread*.4;
    }
    c += vec3(.14,.46,.48)*(ring*.50+pull*.8);
    c *= .86 + .12*st.y + .045*s.beat;
    color = vec4(c,1.);
}
