/* Desktop and EEVEE Runtime sandboxes. All distances in dp, all times in seconds. */
function desktopPhysics() {
    'use strict';
    const h = 1 / 120;
    const clamp = (v, min, max, fallback) => Number.isFinite(v) ? Math.max(min, Math.min(max, v)) : fallback;
    const coord = v => clamp(v, -1e5, 1e5, 0);

    return function create() {
        let carry = 0, held = -1, targetX = 0, targetY = 0;
        const weights = new Float64Array(64);
        let hit;
        function impact(i, j, speed) {
            if (speed > 0 && (!hit || speed > hit.speed)) hit = {i, j, speed};
        }

        function collide(a, b, i, j, bounce) {
            const contact = a.r + b.r;
            let dx = b.x - a.x, dy = b.y - a.y;
            if (Math.abs(dx) >= contact || Math.abs(dy) >= contact) return;
            const distance = Math.sqrt(dx*dx + dy*dy);
            if (distance >= contact) return;
            if (distance > 1e-6) {
                dx /= distance;
                dy /= distance;
            } else {
                dx = 1;
                dy = 0;
            }
            const share = weights[i] / (weights[i] + weights[j]);
            const push = contact - distance;
            a.x -= dx * push * share;
            a.y -= dy * push * share;
            b.x += dx * push * (1 - share);
            b.y += dy * push * (1 - share);
            const speed = dx * (a.vx - b.vx) + dy * (a.vy - b.vy);
            if (speed <= 0) return;
            const impulse = (1 + bounce) * speed;
            a.vx -= dx * impulse * share;
            a.vy -= dy * impulse * share;
            b.vx += dx * impulse * (1 - share);
            b.vy += dy * impulse * (1 - share);
            impact(i, j, speed);
        }

        function walls(p, i, x, y, w, height, bounce) {
            if (p.x < x+p.r || p.x > x+w-p.r) {
                const side = p.x < x+p.r ? -1 : 1;
                p.x = side < 0 ? x+p.r : x+w-p.r;
                if (side * p.vx > 0) {
                    impact(i, -1, side * p.vx);
                    p.vx *= -bounce;
                }
            }
            if (p.y < y+p.r || p.y > y+height-p.r) {
                const side = p.y < y+p.r ? -1 : 1;
                p.y = side < 0 ? y+p.r : y+height-p.r;
                if (side * p.vy > 0) {
                    impact(i, -1, side * p.vy);
                    p.vy *= -bounce;
                }
            }
        }

        function step(dt, balls, area, options = {}) {
            if (!Array.isArray(balls) || balls.length > 64) throw RangeError('物理模拟每次最多 64 个圆球');
            const x = coord(area.x), y = coord(area.y);
            const w = clamp(area.w, 2, 1e5, 2), height = clamp(area.h, 2, 1e5, 2);
            const gx = coord(options.gx), gy = coord(options.gy);
            const bounce = clamp(options.bounce, 0, 1, .72);
            const spring = clamp(options.spring, 0, 2000, 0);
            const damping = Math.exp(-h * clamp(options.drag, 0, 100, 1.2));
            if (held >= balls.length) held = -1;
            for (let i=0; i<balls.length; i++) {
                const p = balls[i];
                const maxR = Math.min(w, height) * .5;
                p.r = clamp(p.r, 1, maxR, Math.min(maxR, 18));
                p.x = clamp(p.x, x + p.r, x + w - p.r, x + w/2);
                p.y = clamp(p.y, y + p.r, y + height - p.r, y + height/2);
                p.vx = coord(p.vx);
                p.vy = coord(p.vy);
                weights[i] = held === i ? 0 : 1 / clamp(p.mass, .05, 100, 1);
            }
            hit = null;
            carry += clamp(dt, 0, .1, 0);
            const steps = Math.floor((carry + 1e-10) / h);
            if (held !== -1 && steps) {
                /* Preserve throw speed across all substeps and sweep through other balls. */
                const p = balls[held];
                p.vx = (clamp(targetX, x+p.r, x+w-p.r, p.x) - p.x) / (steps * h);
                p.vy = (clamp(targetY, y+p.r, y+height-p.r, p.y) - p.y) / (steps * h);
            }
            for (let n=0; n<steps; n++) {
                carry -= h;
                for (let i=0; i<balls.length; i++) {
                    const p = balls[i];
                    if (held !== i) {
                        const sx = Number.isFinite(p.homeX) ? coord(p.homeX) - p.x : 0;
                        const sy = Number.isFinite(p.homeY) ? coord(p.homeY) - p.y : 0;
                        p.vx = (p.vx + h * (gx + sx * spring * weights[i])) * damping;
                        p.vy = (p.vy + h * (gy + sy * spring * weights[i])) * damping;
                    }
                    /* A substep travels at most half the radius, even for a fast throw. */
                    const maxSpeed = Math.min(2400, .5 * p.r / h);
                    const speed2 = p.vx*p.vx + p.vy*p.vy;
                    if (speed2 > maxSpeed*maxSpeed) {
                        const factor = maxSpeed / Math.sqrt(speed2);
                        p.vx *= factor;
                        p.vy *= factor;
                    }
                    p.x += p.vx * h;
                    p.y += p.vy * h;
                }
                for (let pass=0; pass<2; pass++) {
                    for (let i=0; i<balls.length; i++) {
                        for (let j=i+1; j<balls.length; j++) collide(balls[i], balls[j], i, j, bounce);
                    }
                    for (let i=0; i<balls.length; i++) walls(balls[i], i, x, y, w, height, bounce);
                }
            }
            return hit;
        }

        return {
            step,
            drag(i, x, y) {
                held = Number.isInteger(i) && i >= 0 && i < 64 ? i : -1;
                targetX = coord(x);
                targetY = coord(y);
            },
            release() { held = -1; }
        };
    };
}
