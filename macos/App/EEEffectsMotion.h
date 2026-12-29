#pragma once
#include <algorithm>
#include <cstddef>
#include <cmath>
#include <cstdint>
#include <vector>

// Simulation is in screen points and seconds. Each display and each preview
// owns a field, so pausing one does not affect any other instance's clock.
namespace EEWeather {
// Keep the first six values stable for previously saved favorites.
enum Kind { Snow, Rain, Stars, Confetti, Sakura, Fireflies, Light, Rainbow, Dance, Kinds };
constexpr int maxScenes = 6;
struct Settings {
    int kind = Snow, color = -1;
    double speed = 1, density = 1, wind = 0;
    bool pile = false, interactive = false;
    bool windows() const { return kind == Light || kind == Rainbow || (kind == Rain && interactive); }
    bool pointer() const { return kind == Light || (kind == Snow && interactive); }
    bool needsConsent() const { return windows() || pointer(); }
    bool valid() const {
        return kind >= 0 && kind < Kinds && color >= -1 && color <= 0xffffff &&
            speed >= .2 && speed <= 4 && density >= .1 && density <= 3 &&
            wind >= -3 && wind <= 3 && (!pile || kind == Snow) &&
            (!interactive || kind == Rain || (kind == Snow && pile));
    }
};
// Bounds in local display points, front to back. Only these numeric values
// enter the simulation. No app names, window titles, events or pixels.
struct Pane {
    uint32_t id;
    double x,y,w,h;
    double top() const { return y+h; }
    bool contains(double px,double py) const { return x<=px && px<=x+w && y<=py && py<=top(); }
};
struct Input {
    bool cursor = false, preview = false, valid = true;
    double x = 0, y = 0;
    std::vector<Pane> panes;
    const Pane *find(uint32_t id) const {
        for (auto &p : panes) if (p.id == id) return &p;
        return nullptr;
    }
    bool exposed(uint32_t id,double px,double py) const {
        for (auto &p : panes) {
            if (p.id == id) return true;
            if (p.contains(px,py)) return false;
        }
        return false;
    }
    static Input demo(Settings s,double time,double w,double h) {
        Input v;
        v.preview = true;
        v.cursor = s.pointer();
        v.x = w*(.49+.35*std::sin(1.4*time));
        v.y = s.kind == Snow ? 15+20*(1+std::cos(1.4*time)) : h*(.64+.25*std::cos(time));
        if (s.windows()) {
            if (s.kind != Rainbow || std::fmod(time,3.5)<1.2)
                v.panes.push_back({1,w*.38,h*.16,w*.46,h*.42});
            v.panes.push_back({2,w*.12,h*.27,w*.44,h*.43});
        }
        return v;
    }
};
struct Scene {
    int id;
    Settings settings;
    bool paused = false;
    // Transient, sampled once per frame for every display and the preview.
    double intensity = 0;
    Settings rendered() const {
        Settings s = settings;
        double beat = std::clamp(intensity,0.,1.);
        s.speed = std::min(4.,s.speed*(1.+.85*beat));
        return s;
    }
};
struct Scenes {
    std::vector<Scene> list;
    int serial = 0;
    int start(Settings s) {
        if (!s.valid() || list.size() >= maxScenes) return 0;
        list.push_back({++serial,s});
        return serial;
    }
    Scene *find(int key) {
        for (auto &v : list) if (v.id == key) return &v;
        return nullptr;
    }
    bool running() const {
        for (auto &v : list) if (!v.paused) return true;
        return false;
    }
    void stop(int key) {
        list.erase(std::remove_if(list.begin(),list.end(),[key](const Scene &v){ return v.id == key; }),list.end());
    }
};
struct Particle {
    double x, y, depth, age, phase, size, width, height, angle, alpha;
    unsigned tint;
    uint32_t pane = 0;
    double offset = 0, life = 0, dx = 0, dy = 0;
};
struct Field {
    std::vector<Particle> particles;
    std::vector<double> bank;
    bool bankChanged = false;
    int kind = -1;
    uint32_t seed;
    double time = 0;
    Input last;
    explicit Field(uint32_t n = 1) : seed(n ? n : 1) {}
    double random() {
        seed ^= seed << 13;
        seed ^= seed >> 17;
        seed ^= seed << 5;
        return seed / 4294967296.;
    }
    static int count(Settings s, double area, int screens, int scenes, bool preview) {
        if (s.kind == Light) return 1;
        if (s.kind == Dance) return 26;
        constexpr double perMillion[Kinds] = {140,190,78,94,62,75,1,310,24};
        int cap = preview ? 96 : std::min(420,960/std::max(1,screens*scenes));
        double target = perMillion[s.kind] * s.density * (preview ? .34 : area / 1e6);
        return std::clamp(int(target+.5),2,std::max(2,cap));
    }
    void reset(Particle &p, double w, double h, bool initial) {
        p = {};
        p.width = p.height = 1;
        p.depth = .27 + .73*random();
        p.phase = random()*6.283185;
        p.x = random()*w;
        p.y = initial || kind == Stars || kind == Fireflies ? random()*h : h+18;
        p.age = initial ? random()*4 : 0;
        p.size = .75+random()*.5;
        p.tint = unsigned(random()*8);
    }
    void deposit(int center, double amount) {
        for (int k=-3; k<=3; ++k) {
            int i = center+k;
            if (i < 0 || i >= int(bank.size())) continue;
            // Smooth, finite snow cover. Extra flakes drift off full banks.
            bank[i] = std::min(26.,bank[i]+amount*(1-std::abs(k)*.24)*(1-bank[i]/27.));
        }
        bankChanged = true;
    }
    void sweep(const Input &in,double w,double h) {
        if (!in.cursor || in.y > 53 || bank.empty()) return;
        double x1 = in.x;
        if (last.cursor && last.y <= 53 && std::abs(last.x-in.x)<180) x1 = last.x;
        size_t index = 0;
        for (size_t i=0;i<bank.size();++i) {
            double x = i*8.;
            double distance = std::abs(x-std::clamp(x,std::min(x1,in.x),std::max(x1,in.x)));
            if (distance>=40 || bank[i]<.1 || bank[i]+27<in.y) continue;
            double before = bank[i];
            bank[i] *= distance*distance/1600.;
            bankChanged = true;
            if (before-bank[i]<.4 || index>=particles.size()) continue;
            Particle &p = particles[index++];
            p.x = std::min(w,x);
            p.y = std::min(h,before);
            p.dx = (in.x==x1 ? (x<in.x ? -1 : 1) : (in.x<x1 ? -1 : 1))*(39+62*random());
            p.dy = 54+76*random();
            p.life = .4+.35*random();
        }
    }
    // On a disappearing window emit a bounded burst. A failed metadata
    // query is never interpreted as "all windows closed".
    void rainbow(Settings s,const Input &in,double w,double h,double dt) {
        if (in.valid) {
            std::vector<Pane> closed;
            for (auto &p : last.panes) if (!in.find(p.id)) closed.push_back(p);
            if (!closed.empty()) {
                size_t n = 0;
                for (auto &p : particles) {
                    const Pane &old = closed[n++%closed.size()];
                    double left = std::max(0.,old.x), right = std::min(w,old.x+old.w);
                    double low = std::max(0.,old.y), high = std::min(h,old.top());
                    p.x = left+(right-left)*random();
                    p.y = low+(high-low)*random();
                    p.dx = 100*std::cos(p.phase)+35*s.wind;
                    p.dy = 85*std::sin(p.phase)+48;
                    p.life = 1+.8*random();
                    p.age = 0;
                }
            }
            last = in;
        }
        for (auto &p : particles) {
            p.alpha = 0;
            if (p.age>=p.life) continue;
            p.age += dt;
            p.x += p.dx*dt;
            p.y += p.dy*dt;
            p.dy -= 88*dt;
            p.dx *= std::exp(-1.2*dt);
            p.width = p.height = (8+14*p.depth)*(1-.38*std::min(1.,p.age/p.life));
            p.alpha = std::max(0.,1-p.age/p.life);
            if (p.x<0 || p.y<0 || p.x>w || p.y>h) reset(p,w,h,true);
        }
    }
    // Two mirrored constellations. The upper and lower limbs are connected
    // by the canvas. Reuse the selected scene's normalized audio envelope.
    void duet(Settings s,double w,double h,double pulse) {
        constexpr double offsets[13][2] = {{0,3.45},{0,2.58},{-.74,2.46},{-1.12,1.89},
            {-1.55,2.63},{.74,2.46},{1.2,2.93},{1.48,3.55},{0,1.52},{-.6,.79},{-.75,0},{.55,.8},{.71,0}};
        const double r = std::min({w/10.,h/6.,42.})*(.76+s.density*.06);
        const double t = time*4.2, beat = std::sin(t);
        for (size_t i=0;i<particles.size();++i) {
            Particle &p = particles[i];
            int side = i<13 ? -1 : 1;
            int joint = int(i%13);
            double x = offsets[joint][0], y = offsets[joint][1];
            if (joint==0 || joint==1) x += .21*beat;
            if (joint==3 || joint==4) y += .58*beat;
            if (joint==6 || joint==7) { y += .47*std::cos(t); x += .24*beat; }
            if (joint==9 || joint==10) x -= .2*beat;
            if (joint==11 || joint==12) { x += .2*beat; y += .65*std::max(0.,beat); }
            p.x = w*.5+r*(side*(2.05-x)+.34*beat+.15*s.wind);
            p.y = h*.13+r*(y+(.32+.42*pulse)*std::abs(std::sin(2*t)));
            p.width = p.height = r*(joint==0 ? 2.25 : 1.04);
            p.tint = side<0 ? 0 : 1;
            p.alpha = .86+.12*std::cos(2*t);
        }
    }
    void step(Settings s, double w, double h, int count, double seconds, const Input &in = {}, double pulse = 0) {
        if (kind != s.kind) {
            particles.clear();
            kind = s.kind;
            last = {};
            time = 0;
        }
        bankChanged = false;
        std::size_t bins = s.pile ? 2+std::size_t(w/8) : 0;
        if (bank.size() != bins) {
            bank.assign(bins,0.);
            bankChanged = true;
        }
        double dt = std::clamp(seconds,0.,.09)*s.speed;
        time += dt;
        std::size_t oldSize = particles.size();
        particles.resize(count);
        for (std::size_t i=oldSize; i<particles.size(); ++i) reset(particles[i],w,h,true);
        if (kind == Light) {
            for (auto &p : particles) p.alpha = 0;
            if (!particles.empty() && in.cursor) {
                Particle &p = particles.front();
                p.x = in.x;
                p.y = in.y;
                p.width = p.height = std::min(w,h)*(.36+.37*s.density);
                p.alpha = .24+.04*std::sin(time*2.4);
            }
            return;
        }
        if (kind == Rainbow) { rainbow(s,in,w,h,dt); return; }
        if (kind == Dance) { duet(s,w,h,std::clamp(pulse,0.,1.)); return; }
        if (s.pointer() && dt>0) { sweep(in,w,h); last = in; }
        else if (!s.pointer()) last = {};
        for (auto &p : particles) {
            p.age += dt;
            double d = p.depth, t = p.age, a = p.phase, scale = d*p.size;
            double vx = s.wind*(22+31*d), vy = 0;
            p.width = p.height = 12*scale;
            p.alpha = .28+.65*d;
            p.angle = 0;
            if (kind == Snow && p.life>0) {
                p.life -= dt;
                p.x += p.dx*dt;
                p.y += (p.dy-140*dt)*dt;
                p.dy -= 280*dt;
                p.alpha = std::clamp(p.life*4.,0.,.95);
                if (p.life<=0 || p.y<0 || p.x<0 || p.x>w || p.y>h) reset(p,w,h,false);
                continue;
            }
            if (kind == Rain && p.pane) {
                const Pane *ledge = in.find(p.pane);
                p.life -= dt;
                if (s.interactive && ledge && p.life>0 && p.offset<=ledge->w &&
                    in.exposed(p.pane,ledge->x+p.offset,ledge->top())) {
                    p.x = ledge->x+p.offset;
                    p.y = ledge->top()+1;
                    p.width = 7+11*d;
                    p.height = 2+3*d;
                    p.alpha = std::min(.89,p.life*4.);
                    continue;
                }
                p.pane = 0;
                p.y -= 2;
            }
            switch (kind) {
                case Snow:
                    vx += (6+10*d)*std::sin(t*(1+d)+a);
                    vy = -19-46*d;
                    p.angle = a+std::sin(t+a)+t*.35;
                    p.width = p.height = d > .76 ? 14*scale : 9*scale;
                    break;
                case Rain:
                    vx = -44+1.8*vx;
                    vy = -360-490*d;
                    p.width = .85+1.6*d;
                    p.height = 18+32*scale;
                    p.angle = std::atan2(vx,-vy);
                    p.alpha = .21+.54*d;
                    break;
                case Stars: {
                    double life = 3+3*d;
                    if (t >= life) { reset(p,w,h,false); p.alpha = 0; continue; }
                    double pulse = std::sin(3.14159265*t/life);
                    vx *= .3;
                    vy = 2*d;
                    p.angle = .16*std::sin(a+t*.65);
                    p.width = p.height = (8+20*pulse)*scale;
                    p.alpha = pulse*pulse*(.42+.56*d);
                    break;
                }
                case Confetti:
                    vx += 39*std::cos(2.9*t+a);
                    vy = -62-97*d+18*std::sin(3*t);
                    p.angle = a+1.7*t+1.4*std::sin(2*t+a);
                    p.height = 6+10*scale;
                    p.width = (5+6*scale)*(.13+.87*std::abs(std::cos(5*t+a)));
                    break;
                case Sakura:
                    vx += 13+27*std::cos(t*1.7+a);
                    vy = -23-46*d+9*std::sin(t*3+a);
                    p.angle = a+.8*t+.86*std::cos(t*2+a);
                    p.height = 6+14*scale;
                    p.width = p.height*(.30+.62*std::abs(std::cos(t*2+a)));
                    break;
                case Fireflies: {
                    double pulse = .5+.5*std::sin(a+t*(2+d));
                    vx += 14*std::cos(t*1.8+a)+17*std::sin(t+a);
                    vy = 12+19*std::cos(.8*t+a);
                    p.width = p.height = (24+22*pulse)*scale;
                    p.alpha = .14+.79*pulse;
                    break;
                }
            }
            if (kind == Rain && s.interactive && dt>0) {
                const Pane *hit = nullptr;
                for (const auto &pane : in.panes) {
                    if (p.y<=pane.top() || p.y+vy*dt>pane.top() || (hit && pane.top()<=hit->top())) continue;
                    double x = p.x+vx*(pane.top()-p.y)/vy;
                    if (x<pane.x || x>pane.x+pane.w || !in.exposed(pane.id,x,pane.top())) continue;
                    hit = &pane;
                    p.offset = x-pane.x;
                }
                if (hit) {
                    p.pane = hit->id;
                    p.x = hit->x+p.offset;
                    p.y = hit->top()+1;
                    p.life = .19+.43*d;
                    p.height = 4;
                    p.width = 12;
                    p.angle = 0;
                    continue;
                }
            }
            p.x += vx*dt;
            p.y += vy*dt;
            if (p.x < -15) p.x += w+30;
            if (p.x > w+15) p.x -= w+30;
            if (kind == Fireflies || kind == Stars) {
                if (p.y > h+16) p.y -= h+32;
                if (p.y < -16) p.y += h+32;
            } else if (!bank.empty()) {
                int bin = std::clamp(int(p.x/8),0,int(bank.size())-1);
                if (p.y <= bank[bin]+1) {
                    deposit(bin,.85+1.35*d);
                    reset(p,w,h,false);
                }
            } else if (p.y < -p.height) reset(p,w,h,false);
        }
    }
};
}
