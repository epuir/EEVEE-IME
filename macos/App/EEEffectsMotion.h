#pragma once
#include <algorithm>
#include <cstddef>
#include <cmath>
#include <cstdint>
#include <vector>

// Simulation is in screen points and seconds. Each display and each preview
// owns a field, so pausing one does not affect any other instance's clock.
namespace EEWeather {
enum Kind { Snow, Rain, Stars, Confetti, Sakura, Fireflies, Kinds };
constexpr int maxScenes = 6;
struct Settings {
    int kind = Snow, color = -1;
    double speed = 1, density = 1, wind = 0;
    bool pile = false;
    bool valid() const {
        return kind >= 0 && kind < Kinds && color >= -1 && color <= 0xffffff &&
            speed >= .2 && speed <= 4 && density >= .1 && density <= 3 &&
            wind >= -3 && wind <= 3 && (!pile || kind == Snow);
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
};
struct Field {
    std::vector<Particle> particles;
    std::vector<double> bank;
    bool bankChanged = false;
    int kind = -1;
    uint32_t seed;
    explicit Field(uint32_t n = 1) : seed(n ? n : 1) {}
    double random() {
        seed ^= seed << 13;
        seed ^= seed >> 17;
        seed ^= seed << 5;
        return seed / 4294967296.;
    }
    static int count(Settings s, double area, int screens, int scenes, bool preview) {
        constexpr double perMillion[Kinds] = {140,190,78,94,62,75};
        int cap = preview ? 96 : std::min(420,960/std::max(1,screens*scenes));
        double target = perMillion[s.kind] * s.density * (preview ? .34 : area / 1e6);
        return std::clamp(int(target+.5),2,std::max(2,cap));
    }
    void reset(Particle &p, double w, double h, bool initial) {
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
    void step(Settings s, double w, double h, int count, double seconds) {
        if (kind != s.kind) {
            particles.clear();
            kind = s.kind;
        }
        bankChanged = false;
        std::size_t bins = s.pile ? 2+std::size_t(w/8) : 0;
        if (bank.size() != bins) {
            bank.assign(bins,0.);
            bankChanged = true;
        }
        double dt = std::clamp(seconds,0.,.09)*s.speed;
        std::size_t oldSize = particles.size();
        particles.resize(count);
        for (std::size_t i=oldSize; i<particles.size(); ++i) reset(particles[i],w,h,true);
        for (auto &p : particles) {
            p.age += dt;
            double d = p.depth, t = p.age, a = p.phase, scale = d*p.size;
            double vx = s.wind*(22+31*d), vy = 0;
            p.width = p.height = 12*scale;
            p.alpha = .28+.65*d;
            p.angle = 0;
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
