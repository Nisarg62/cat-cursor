// The Mac shader, in HLSL.
struct Prim { float4 a, b, sh, up, info; };
struct U { float4 view, headC, headF, headL, headU, fur, fur2, eye, pupil, outline, lineC, inner, acc, p1, p2, p3; };
// The picture is drawn in squares. Each has its share of the list: where it starts, where the bones end that are near it, and where those end whose shadow falls on it.
struct Tile { float4 box; uint4 share; };
cbuffer C0 : register(b0) { U u; };
cbuffer C1 : register(b1) { Prim pr[100]; };
cbuffer C2 : register(b2) { uint4 list[2048]; };
cbuffer C3 : register(b3) { Tile tiles[400]; };
struct V { float4 pos : SV_Position; nointerpolation uint4 share : SHARE; };
V vs(uint i : SV_VertexID, uint n : SV_InstanceID) {
    float4 b = tiles[n].box; V o; o.pos = float4(i & 2 ? b.z : b.x, i & 1 ? b.w : b.y, 0, 1); o.share = tiles[n].share; return o;
}

float cross2(float2 a, float2 b) { return a.x * b.y - a.y * b.x; }
// Exact distance to a capsule whose ends have different radii.
float cone(float2 p, float2 a, float2 b, float ra, float rb) {
    float2 ba = b - a; float l2 = dot(ba, ba), dr = ra - rb;
    if (l2 <= dr * dr + 1e-4) return min(length(p - a) - ra, length(p - b) - rb);
    float l = sqrt(l2); float2 d = ba / l, q = p - a; float2 w = float2(abs(cross2(d, q)), dot(d, q));
    float s = dr / l, c = sqrt(1 - s * s), k = dot(w, float2(-s, c));
    if (k < 0) return length(w) - ra;
    if (k > c * l) return length(w - float2(0, l)) - rb;
    return dot(w, float2(c, s)) - ra;
}
float smin(float a, float b, float k) { if (k < .01) return min(a, b); float h = max(k - abs(a - b), 0.0) / k; return min(a, b) - h * h * k * .25; }
float cover(float d, float aa) { return clamp(.5 - d / aa, 0.0, 1.0); }
float hash(float2 p) { return frac(sin(dot(p, float2(41.3, 289.1))) * 43758.5); }

// Fur grain follows the local surface, so it stays attached during a turn.
float grain(float2 uv) {
    float2 cell = floor(uv), q = frac(uv);
    q = q * q * (3 - 2 * q);
    return lerp(lerp(hash(cell), hash(cell + float2(1, 0)), q.x),
                lerp(hash(cell + float2(0, 1)), hash(cell + 1), q.x), q.y) - .5;
}

// The bird's feathers. Colours and patterns are laid out over the whole bird, not bone by bone, so there is no seam where two bones meet.
// at0 = the point on the surface, nrm = which way it faces, tip = how far that is along the bone, T = place on the bone, kind = which feather.
float bars(float x) { return smoothstep(.50, .74, abs(frac(x) - .5) * 2); }
float3 plumage(int part, float T, float kind, float3 at0, float3 nrm, float tip) {
    float3 green = u.fur.rgb, sun = u.fur2.rgb, blush = u.inner.rgb, cream = float3(.91, .86, .75), red = lerp(blush, float3(.90, .22, .08), .68), orange = lerp(sun, float3(.96, .47, .20), .72);
    bool jenday = u.headF.w > .5; int pat = int(u.p1.x); float m = 0; float3 c = green, root = green;
    if (part >= 4 && part <= 7) return jenday ? float3(.47, .43, .44) : float3(.89, .68, .64);
    if (part == 13) return (jenday ? lerp(float3(.27, .25, .28), float3(.13, .12, .14), smoothstep(.45, 1.0, T)) : lerp(float3(.93, .87, .79), float3(.72, .62, .58), smoothstep(.45, 1.0, T))) * lerp(.90, 1.03, clamp(nrm.y + .5, 0.0, 1.0));
    if (part == 15) return float3(.70, .20, .24);
    if (part == 16) return lerp(lerp(float3(1.0, .91, .60), float3(.80, .50, .20), 1 - smoothstep(.05, .20, T + .45 * tip)), float3(.70, .44, .16), smoothstep(.70, .90, length(nrm.xy)));     // the fry it holds
    if (part == 1 || part == 2 || part == 8) {                                         // head and crest: h = forward, sideways, up
        float3 v = normalize(at0 - u.headC.xyz + float3(0, 0, 1e-3)); float f = dot(v, u.headF.xyz), l = dot(v, u.headL.xyz), uu = dot(v, u.headU.xyz); float3 h = float3(f, abs(l), uu);
        if (jenday) {
            c = lerp(sun, blush, .55 * (1 - smoothstep(.25, .75, length((h - float3(.80, .52, .05)) * float3(1, 1, .9)))));
            c = lerp(c, blush, .45 * (1 - smoothstep(.15, .50, length(h - float3(.92, .0, .38)))));
            c = lerp(c, blush, .60 * (1 - smoothstep(.12, .42, length(h - float3(.42, .86, -.22)))));
            c = lerp(c, lerp(sun, cream, .45), smoothstep(.45, .95, h.z) * .6);
        } else {
            c = lerp(orange, sun, smoothstep(-.25, -.85, h.z) * .7);
            c = lerp(c, lerp(orange, cream, .45), smoothstep(.40, .95, h.z) * .8);
            c = lerp(c, lerp(orange, red, .35), 1 - smoothstep(.22, .46, length((h - float3(.90, .0, .34)) * float3(1, .75, 1.3))));
            c = lerp(c, lerp(sun, green, .10), 1 - smoothstep(.34, .62, length(h - float3(.80, .25, -.42))));
            c = lerp(c, lerp(blush, red, .55), 1 - smoothstep(.16, .40, length(h - float3(.42, .86, -.20))));
            c = lerp(c, green, smoothstep(-.10, .22, -f * .95 - max(uu, 0.0) * .28 + (part == 8 ? .12 * T : 0.0)));
        }
        float rear = 1 - smoothstep(.10, .35, f), low = smoothstep(-.65, -.25, uu);
        if (pat == 1) m = bars(uu * 2.1 + .1) * rear * low * (1 - smoothstep(.55, .75, uu));
        if (pat == 2) m = smoothstep(.0, .16, f - uu * .9 - .12);
        if (pat == 3) m = rear * low * smoothstep(.0, .12, l * 1.1 + uu * .55 - .28 + .06 * sin(uu * 9));
        if (pat == 4) m = 1 - smoothstep(.45, .85, length(float2(l, uu + .10)) + (f < 0 ? 1.0 : 0.0));
        if (pat == 5) { float2 g = float2(l, uu) * 2.6 + 7, k = floor(g), o = frac(g) - .5; float r = hash(k); m = rear * low * (r > .3 ? 1 - smoothstep(.18, .30, length(o - (r - .5) * .3)) : 0.0); }
    }
    float3 crown = c;
    if (part <= 1 || part == 3 || (part == 14 && kind < .5)) {
        float3 A = pr[0].a.xyz, B = pr[0].b.xyz, N = pr[1].b.xyz, up0 = pr[0].up.xyz, ax = normalize(B - A + float3(0, 0, 1e-3)), an = normalize(N - B + float3(0, 0, 1e-3));
        float len = max(length(B - A), 6.0), ln = max(length(N - B), 6.0), a0 = dot(at0 - A, ax) / len, a1 = dot(at0 - B, an) / ln, on = smoothstep(-.15, .65, a1);
        float3 u0 = normalize(up0 - ax * dot(up0, ax)), u1 = normalize(up0 - an * dot(up0, an)), r0 = at0 - lerp(A, B, clamp(a0, 0.0, 1.0)), r1 = at0 - lerp(B, N, clamp(a1, 0.0, 1.0));
        float3 v0 = normalize(r0 + float3(0, 0, 1e-3)), v1 = normalize(r1 + float3(0, 0, 1e-3));
        float a = lerp(min(a0, 1.2), 1 + max(a1, 0.0) * .6, on), dorsal = lerp(dot(v0, u0), dot(v1, u1), on), lat = lerp(dot(v0, cross(ax, u0)), dot(v1, cross(an, u1)), on), back;
        float wings = smoothstep(.15, .55, a) * (1 - smoothstep(1.15, 1.6, a));
        if (jenday) {
            c = lerp(sun, blush, 1 - smoothstep(.75, 1.45, a));
            c = lerp(c, red, (1 - smoothstep(.25, .85, length(float2(a - .25, lat * .8)))) * smoothstep(.0, .5, -dorsal) * .55);
            c = lerp(c, green, smoothstep(-.25, -.60, a) * .6);
            back = smoothstep(-.12, .20, dorsal + .60 * abs(lat) * wings) * (1 - smoothstep(1.0, 1.4, a));
            c = lerp(c, green, back);
        } else {
            c = lerp(lerp(sun, blush, .10 * smoothstep(.15, .55, a)), lerp(sun, orange, .45), smoothstep(1.1, 1.6, a));
            c = lerp(c, red, (1 - smoothstep(.25, .62, length(float2((a - .12) * 1.25, lat * .8)))) * smoothstep(.0, .5, -dorsal));
            c = lerp(c, lerp(sun, green, .35), smoothstep(-.28, -.45, a) * .7);
            back = smoothstep(-.12, .18, dorsal + .60 * abs(lat) * wings);
            c = lerp(c, green, back);
        }
        if (part == 1) c = lerp(c, crown, smoothstep(1.20, 1.60, a));
        m = 0; if (part == 3) { c = lerp(c, lerp(jenday ? blush : sun, green, .10), .7 * (1 - back)); }
        float free = smoothstep(-.05, .25, dorsal) * (1 - smoothstep(.75, 1.10, a)) * (part == 3 ? 0.0 : 1.0);
        if (pat == 1) m = bars(a * 2.2) * free;
        if (pat == 2) m = part == 3 ? 1.0 : 1 - back;
        if (pat == 3) m = free * smoothstep(.0, .14, sin(a * 5 + dorsal * 1.5));
        if (pat == 5) { float2 g = float2(a * 2.6 + 3, lat * 1.6 + 9.5), k = floor(g), o = frac(g) - .5; float r = hash(k); m = free * (r > .3 ? 1 - smoothstep(.18, .30, length(o - (r - .5) * .3)) : 0.0); }
        root = lerp(green, c, smoothstep(.50, .95, dorsal));
    }
    if (part == 9 || part == 14) {
        float3 blue = lerp(green * float3(.35, .45, .75), float3(.13, .33, .66), .75);
        if (part == 9) c = lerp(green * .92, jenday ? blue : blush * float3(.70, .38, .32), smoothstep(.38, .95, T)) * (1 - .10 * (kind - 1));
        else {
            c = lerp(green, jenday ? blue : green * float3(.50, .60, .70), smoothstep(.42, .95, T));
            c = kind < .5 ? lerp(root, c, smoothstep(.0, .22, T)) : lerp(c, (jenday ? c : green) * 1.12 + .05, smoothstep(.62, .95, length(nrm.xy)) * .75 * smoothstep(.30, .46, T));
        }
        float free = smoothstep(.32, .48, T); m = 0;
        if (pat == 1) m = bars(T * 3.3) * free;
        if (pat == 2) m = smoothstep(.66, .80, T);
        if (pat == 3) m = (kind == 2 || kind == 4 ? 1.0 : 0.0) * free;
        if (pat == 4) m = smoothstep(.45, .80, T);
        if (pat == 5) { float2 g = float2(T * 5 + kind * 1.7, dot(nrm.xy, nrm.yx) + 9.5), k = floor(g), o = frac(g) - .5; float r = hash(k); m = free * (r > .3 ? 1 - smoothstep(.20, .34, length(o * float2(1, .8))) : 0.0); }
    }
    float same = pat == 2 || pat == 4 ? 0.0 : 1 - smoothstep(.10, .45, length(c - sun));
    return lerp(c, lerp(sun, green, same), clamp(m, 0.0, 1.0));
}

// The smoky coat away from the head: x how white, y how light the grey is, with soft strands along long fur.
float2 smoky(int part, float T, float dorsal, float hair) {
    float m = 1, back = 1;
    if (part == 0) { m = smoothstep(.02, -.62, dorsal); back = lerp(.82, 1.02, smoothstep(-.05, .40, T)); }
    else if (part == 1) m = max(smoothstep(.15, -.35, dorsal), smoothstep(.30, .75, T));                      // the white collar behind the head
    else if (part == 3) m = smoothstep(-.05, .30, T);
    else if (part == 5) { m = smoothstep(.16, .52, T); back = .84; }
    else if (part == 9) { m = 0; back = lerp(.78, 1.02, smoothstep(.0, .45, T)); }
    float flow = part == 9 ? dorsal * 7 + T * 15 : T * 21 + dorsal * 4;
    return float2(m, back * (1 + hair * .045 * (sin(flow + 1.6 * sin(flow * .37)) + .5 * sin(flow * 2.3 + 1))));
}

float4 shade(float2 at, int4 share) {
    float s = u.view.x, aa = 1.3 / s, ow = u.p1.y;
    float2 p = float2(at.x, u.view.y - at.y) / s;
    float D = 1e3, best = -1e4, nearest = 1e3, S = 1e3, dh = 1e3, headZ = -1e4, dl = 1e3, legZ = -1e4;
    float runnerZ = -1e4; float3 runnerN = 0;
    float dEar = 1e3, dEar2 = 1e3, contact = 1e3, dw = 1e3, wingZ = -1e4; int win = 0, near = 0; float wt = 0, nt = 0; float3 nrm = float3(0, 0, 1), side = nrm;
    float hair = u.headU.w; float3 mix = float3(0, 0, 0); bool blend = int(u.p1.x) == 14;
    [loop] for (int j = share.x; j < share.y; j++) {
        int i = list[j >> 2][j & 3]; Prim q = pr[i];
        float d = cone(p, q.a.xy, q.b.xy, q.a.w, q.b.w);
        D = smin(D, d, q.up.w);
        float2 ba = q.b.xy - q.a.xy; float t = clamp(dot(p - q.a.xy, ba) / max(dot(ba, ba), 1e-3), 0.0, 1.0);
        float r = lerp(q.a.w, q.b.w, t), z = lerp(q.a.z, q.b.z, t);
        int part = int(q.info.x); bool worn = u.p3.z == 5 && (part == 10 || part == 11 || part == 13 || part == 15);
        bool tuft = part != 8 && part != 14 && q.info.w > 4;                    // only shapes the edge; its colour comes from the body part beside it
        float2 off = p - lerp(q.a.xy, q.b.xy, t);
        if (d < nearest && !tuft) { nearest = d; near = i; nt = t; side = float3(off / max(length(off), .01), 0); }
        if (d < 0 && !tuft) {
            float h = sqrt(max(r * r - dot(off, off), 0.0));
            float zz = z + h + (worn ? (part == 13 && abs(q.info.z - .85) > .01 ? 1.4 : 3.0) : 0.0);
            if (zz > best) { runnerZ = best; runnerN = nrm; best = zz; win = i; wt = t; nrm = float3(off, h) / r; }
            else if (zz > runnerZ) { runnerZ = zz; runnerN = float3(off, h) / r; }
            if (blend && part <= 7 && part != 2) mix += float3(smoky(part, lerp(q.info.y, q.info.z, t), dot(float3(off, h) / r, q.up.xyz), hair), 1) * exp(zz * .32);       // no seams between body and legs
        }
        if ((part == 2 || part == 13) && !tuft) { dh = min(dh, d); if (d < 3) headZ = max(headZ, z); }
        if ((part == 4 || part == 6) && d > 0 && d < dl) { dl = d; legZ = z; }
        if (part == 8) { if (q.info.w > 0) dEar = min(dEar, d); else dEar2 = min(dEar2, d); }
        if (part == 14 && q.info.w > 0 && d < dw) { dw = d; wingZ = z; }
    }
    if (D > ow - aa) [loop] for (int j1 = share.y; j1 < share.z; j1++) {       // the cat and its outline hide the shadow
        // The shadow lies on the ground, so it is as squashed as the ground is.
        Prim q = pr[list[j1 >> 2][j1 & 3]]; float2 gy = float2(1, 2.1); float ds = cone(p * gy, q.sh.xy * gy, q.sh.zw * gy, q.a.w * .85, q.b.w * .85);
        S = smin(S, ds, 6); if (int(q.info.x) == 7) contact = min(contact, ds);
    }
    float inside = cover(D, aa), rim = cover(D - ow, aa);
    float shadow = u.p3.x * (.85 * smoothstep(9.0, -12.0, S) + .75 * smoothstep(8.0, -5.0, contact));
    float halo = .10 * smoothstep(ow + 3.5, ow, D);                             // keeps the white edge readable on white pages
    float4 c = float4(0, 0, 0, max(shadow, halo));
    c = c * (1 - rim) + float4(u.outline.rgb, 1) * rim;
    if (D > aa) return c;                                                       // outside the outline: no colour to work out
    if (best < -9e3) { win = near; wt = nt; if (hair > 0) nrm = side; }
    Prim w = pr[win];
    int part = int(w.info.x), pat = int(u.p1.x);
    float T = lerp(w.info.y, w.info.z, wt), dorsal = dot(nrm, w.up.xyz);
    float3 vF = u.headF.xyz, vL = u.headL.xyz, vU = u.headU.xyz;
    float2 hq = (p - u.headC.xy) / u.headC.w; float hh = 1 - dot(hq, hq);
    float3 hv = float3(hq, sqrt(max(hh, 0.0)));
    bool ham = u.p3.z == 5;
    if (ham && hh <= 0) hv = float3(normalize(hq), 0);                          // markings run on over the cheeks
    float f = dot(hv, vF), l = dot(hv, vL), uu = dot(hv, vU);
    bool isHead = part == 2 || part == 12 || (ham && part == 13), bird = u.p3.z == 7, corgi = u.p3.z == 11;
    if (corgi && best > -9e3 && part != 8 && part != 11)
        nrm = normalize(lerp(nrm, runnerN, .5 * (1 - smoothstep(0, 5, best - runnerZ))));
    float fibre = 0;
    [branch] if (corgi && D < aa) {
        float2 uv = isHead ? float2(l, uu) : float2(nrm.x, nrm.y) + (w.b.xy - w.a.xy) * wt * .055;
        if (part == 8) uv = float2(dot(hq, vL.xy), dot(hq, vU.xy));
        uv.x *= 1.0 - .29 * uv.y;
        fibre = grain(uv * float2(19, 6)) + .55 * grain(uv * float2(38, 13)) * saturate(s - .5);
    }

    float3 col = u.fur.rgb, crease = u.lineC.rgb; float m = 0;
    if (bird && part != 10 && part != 11) {
        bool soft = part <= 3 || part == 8 || part == 9 || part == 14, open = best < -9e3; float3 sum = float3(0, 0, 0); float all = 0;
        [loop] for (int jb = share.x; jb < share.y; jb++) {
            int ib = list[jb >> 2][jb & 3]; Prim q = pr[ib]; int o = int(q.info.x);
            if (ib != win && (!soft || !(o <= 3 || o == 8 || o == 9 || o == 14))) continue;
            float2 ba = q.b.xy - q.a.xy; float t = clamp(dot(p - q.a.xy, ba) / max(dot(ba, ba), 1e-3), 0.0, 1.0), r = lerp(q.a.w, q.b.w, t), z = lerp(q.a.z, q.b.z, t);
            float2 off = p - lerp(q.a.xy, q.b.xy, t); float d = length(off) - r, h = sqrt(max(r * r - dot(off, off), 0.0));
            float k = ib == win ? 1.0 : open ? clamp(1 - (d - nearest) / 3, 0.0, 1.0) : d < 0 ? clamp(1 - (best - z - h) / 5, 0.0, 1.0) : 0.0;
            if (k <= 0) continue;
            float3 nn = float3(off, h) / max(length(float3(off, h)), .001);
            sum += k * k * plumage(o, lerp(q.info.y, q.info.z, t), q.info.w, float3(p, z + h), nn, dot(nn, normalize(q.b.xyz - q.a.xyz + float3(0, 0, 1e-3)))); all += k * k;
        }
        col = sum / all; crease = col * .72;
    }
    if (part <= 9 || part >= 12) {
        if (bird && pat < 6) {
        } else if (pat == 1) {
            float wv = .04 * sin(dorsal * 5);
            if (part == 0 || part == 1) { float b = abs(frac((T + (part == 1 ? .1 : 0.0) + wv) * 3.4) - .5) * 2; m = smoothstep(0.0, .12, b - lerp(1.02, .60, clamp(dorsal * .75 + .55, 0.0, 1.0))); }
            else if (part == 9) { float b = abs(frac(T * 5.5) - .5) * 2; m = smoothstep(.0, .15, b - .5); }
            else if (part >= 3 && part <= 6) { float b = abs(frac(T * 4 + .2) - .5) * 2; m = smoothstep(.0, .15, b - .72) * step(.2, T); }
            else if (part == 2 && hh > 0) {
                float a = max(0.0, 1 - smoothstep(.35, .95, uu));
                [unroll] for (int k = -1; k <= 1; k++) { float len = k == 0 ? .30 : .42; m = max(m, (1 - smoothstep(.03, .065, abs(l - k * .2))) * smoothstep(len, len + .08, uu)); }
                if (abs(l) > .72) m = max(m, 1 - smoothstep(.03, .06, min(abs(uu - .02), abs(uu + .24))));
                
            }
        } else if (pat == 13) {  // Lihua
            if (part == 2 && hh > 0 && f > 0) {
                // Three tapered stripes follow the crown, with shorter strokes above the eyes.
                float2 face = float2(abs(l), uu);
                float edge = aa / u.headC.w;
                float bend = max(uu - .44, 0.0);
                float centre = cone(face, float2(0, .34), float2(0, .96), .012, .10);
                float side = cone(face - float2(.52 * bend * bend, 0), float2(.19, .46), float2(.26, .94), .012, .085);
                float brow = .84 * cover(min(centre, side), edge);
                float cheek = min(cone(face, float2(.60, .02), float2(.96, .22), .065, .018),
                                  cone(face, float2(.47, -.30), float2(.94, -.10), .018, .066));
                m = max(brow, cover(cheek, edge));
                float chin = length((face - float2(.13, -.435)) / float2(.255, .215));
                col = lerp(col, float3(1, .95, .85), .78 * cover((chin - 1) * .215, edge));
            } else if (part == 0 || part == 1) {
                // Feather the tan into the base coat near the chest and belly edges.
                float belly = 1 - smoothstep(-.88, .18, dorsal);
                if (part == 1) belly = 1 - smoothstep(-.80, .50, dorsal);
                float tanAmount = .30 * belly * smoothstep(.12, .90, nrm.z);
                col = lerp(col, float3(.97, .78, .55), tanAmount);
                if (part == 0) {
                    // Project along the torso in 3D so the ribs also wrap around the hips.
                    float3 axis = w.b.xyz - w.a.xyz;
                    float along = T + dot(nrm, axis) * lerp(w.a.w, w.b.w, T) / max(dot(axis, axis), .001);
                    float arc = along * 3.4 + .40 * (1 - dorsal) * (1 - dorsal);
                    // Vary each stripe by its index so the markings stay fixed during motion.
                    float stripe = floor(arc);
                    float rib = abs(arc - stripe - .5 - .09 * sin(stripe * 2.3));
                    float height = dorsal + .16 * sin(stripe * 2.7 + .8);
                    float width = .035 + .14 * smoothstep(-.32, .88, height);
                    float bars = (1 - smoothstep(width - .035, width + .035, rib)) * smoothstep(-.34, .32, height);
                    m = max(.92 * smoothstep(.76, .93, dorsal), bars);
                }
            } else if (part >= 3 && part <= 6) {
                float band = T + .04 * dorsal;
                m = 1 - smoothstep(.045, .08, min(abs(band - .29), abs(band - .65)));
            } else if (part == 9) {
                m = max(smoothstep(.23, .33, abs(frac(T * 4.5) - .5)), smoothstep(.85, .88, T));
            }
        } else if (pat == 2) {
            if (part == 0) m = smoothstep(.12, .2, -dorsal - .1);
            if (part == 1) m = smoothstep(.0, .1, -dorsal - .15);
            if (part == 7) m = 1;
            if (part == 4 || part == 6) m = smoothstep(.72, .76, T);
            if (part == 9) m = smoothstep(.74, .76, T);
            if (part == 2 && hh > 0 && f > 0) m = max(smoothstep(.0, .06, .50 - length(float2(l * .95, uu + .52))), smoothstep(0.0, .03, .10 - abs(l) - max(0.0, uu) * .12) * step(uu, .7) * step(-.5, uu) * (u.p3.z == 1 ? 0.0 : 1.0));
            if (part == 12) m = step(dorsal, .25);
            if (corgi) {
                if (part == 1 || part == 12) m = 1;
                if (part == 0) m = max(m, smoothstep(.72, .79, T));
                if (part == 2) {
                    float blaze = .115 + .34 * smoothstep(.04, .46, -uu) + .06 * smoothstep(.32, .85, uu);
                    float jaw = -uu - .15 * abs(l) + .035 * fibre;
                    m = max(smoothstep(.32, .54, jaw), (1 - smoothstep(blaze - .04, blaze + .055, abs(l + .025) + .045 * fibre)) * smoothstep(-.1, .25, f));
                }
                if (part == 0) {
                    float bib = T + .12 * (1 - dorsal) + .035 * fibre;
                    m = max(smoothstep(.83, 1.01, bib), smoothstep(.28, .62, -dorsal));
                }
                if (part == 4 || part == 6) m = smoothstep(.48, .74, T + .035 * fibre);
            }
        } else if (pat == 3) {
            if (part == 0) m = step(.42, sin(T * 6.5 + 1.2) * .7 + dorsal * .75);
            if (part == 2 && hh > 0) m = step(.0, l * 1.1 + uu * .55 - .28 + .06 * sin(uu * 9));
            if (part == 8) m = w.info.w > 0 ? 1 : 0;
            if (part == 9) m = step(.35, T);
            if (part == 5) m = step(T, .3);
            if (u.p3.z == 4 && part == 8) m = 1;
        } else if (pat == 4) {
            if (part >= 7 && part <= 9) m = 1;
            if (part == 4 || part == 6) m = smoothstep(.45, 1.0, T);
            if (part == 2 && hh > 0) m = 1 - smoothstep(.45, .95, length(float2(l, uu + .22)) + (f < 0 ? 1.0 : 0.0));
            if (part == 12) m = 1;
        } else if (pat == 5) {
            float2 g = part == 2 ? float2(l, uu) * 2.6 + 7 : float2(T * 4 + part * 3.1, dorsal * 2.1 + 9);
            float2 c = floor(g), o = frac(g) - .5; float r = hash(c);
            m = r > .3 ? 1 - smoothstep(.2, .28, length(o - (r - .5) * .3)) : 0;
            if (part == 2 && f > .3 && uu < .25) m = 0;
            if (part == 7) m = 0;
        } else if (pat == 14) {                                                // smoky: grey back, white underneath, a dark mask with a white blaze
            float back = 1;                                                    // how light the grey is here
            if (part == 9 || (part <= 7 && part != 2)) { float2 c = part < 9 && mix.z > 0 ? mix.xy / mix.z : smoky(part, T, dorsal, hair); m = c.x; back = c.y; }
            if (part == 8) back = lerp(.80, .62, smoothstep(.10, .55, T));
            if (part == 2) {
                back = .80;
                if (hh > 0) {
                    float a = abs(l), front = smoothstep(-.15, .35, f);
                    back = lerp(.80, .74, front * smoothstep(-.35, .25, uu));
                    back = lerp(back, .50, front * smoothstep(.62, .22, length(float2((a - .42) * .95, uu - .02))));                    // darkest around the eyes
                    [unroll] for (int k = 0; k < 2; k++) back = lerp(back, .58, front * smoothstep(.09, .02, abs(a - (k == 0 ? .10 : .34) - uu * .08)) * smoothstep(.30, .42, uu) * smoothstep(.98, .80, uu));    // stripes on the forehead
                    float muzzle = length(float2(a * .92, (uu + .64) * (uu < -.64 ? .7 : 1.0))) - .50, blaze = max(a - lerp(.15, .035, smoothstep(-.2, .42, uu)), max(uu - .42, -.6 - uu));
                    m = front * smoothstep(.05, -.04, min(muzzle, blaze));
                    [unroll] for (int j = 0; j < 3; j++) {                      // whiskers, seen where they cross the grey cheeks
                        float2 q = float2(a, uu) - float2(.34, -.36 - .06 * j), dir = normalize(float2(1, .20 - .26 * j)); float along = dot(q, dir);
                        m = max(m, front * .8 * cover(abs(cross2(dir, q) + along * along * .10) - .010, aa / u.headC.w) * step(0.0, along) * step(along, .62));
                    }
                }
            }
            col *= back;
        } else if (pat == 6 || pat == 7) {                                     // hero suit
            if (part <= 1 || (part >= 3 && part <= 7)) m = 1;
            if (part == 2 && hh > 0 && f > 0) {
                float se = aa / u.headC.w;
                if (pat == 6) m = cover(max(abs(uu - .03) - .27 + .10 * abs(l) - .05 * smoothstep(.12, .0, abs(l)), abs(l) - .93), se * 1.5);   // eye mask
                else m = 1 - cover(length(float2(l * .92, uu + .62)) - .46, se * 1.5);                       // hood, open around the mouth
            } else if (part == 2 && pat == 7) m = 1;
            if (part == 2 && pat == 6 && hh > 0 && f <= 0) m = 1 - smoothstep(.08, .12, abs(uu - .03));       // the mask's band goes round
            if (part == 8 && pat == 7) m = 1;
        } else if (ham && pat >= 8) {
            // A hamster's head and body are one lump, so its markings are measured on the lump and not bone by bone: how high a
            // point is and how far from the middle line, once for the head and once for the body, melting into each other.
            Prim b = pr[0];
            float3 P = float3(p, best < -9e3 ? lerp(w.a.z, w.b.z, wt) : best), q = (P - u.headC.xyz) / u.headC.w, g = P - b.a.xyz;
            float hf = dot(q, vF), hl = dot(q, vL), hu = dot(q, vU), away = smoothstep(.85, 1.9, length(q));
            float3 across = normalize(cross(b.b.xyz - b.a.xyz, b.up.xyz) + float3(1e-4, 0, 0)); if (dot(across, vL) < 0) across = -across;
            float high = lerp(hu + .30 - .34 * smoothstep(.12, .75, abs(hl)) * smoothstep(.0, .7, hf) + max(0.0, -hf) * .3, dot(g, b.up.xyz) / b.a.w + .12, away);
            high -= (u.headF.w - .97) * .36 * (1 - away) * smoothstep(.3, .8, hf);      // on a pointed snout the pale fur reaches up to the nose
            float mid = abs(lerp(hl, dot(g, across) / b.a.w, away));
            float pale = part == 8 || part == 9 ? 0.0 : part == 4 || part == 6 || part == 7 ? 1.0 : 1 - smoothstep(-.025, .025, high);
            if (pat == 8) m = pale;
            else if (pat == 12) {                                              // Roborovski: a pale belly, white eyebrows and no line down the back
                float brow = 1 - smoothstep(.95, 1.05, length(float2((abs(hl) - .42) / .19, (hu - .40 + abs(hl) * .12) / .115)));
                m = max(pale, isHead && hf > 0 ? brow : 0.0);
            } else if (pat == 11) {                                            // piebald: white, with a coloured cap split by a blaze, and broken blotches down the back
                float along = dot(g, normalize(b.b.xyz - b.a.xyz + float3(0, 0, 1e-4))) / b.a.w, side = dot(g, across) / b.a.w;
                float cap = smoothstep(-.03, .03, hu + .10 + .05 * sin(hl * 8)) * smoothstep(-.02, .02, abs(hl) - (hf > 0 ? .10 + .16 * smoothstep(.35, -.15, hu) : -1.0)) * (1 - smoothstep(1.02, 1.06, hf));
                float blot = .34 + .20 * sin(along * 5.2 + side * 1.6 + .6) + .06 * sin(along * 11 + side * 7);
                float back = smoothstep(-.03, .03, blot - mid) * smoothstep(.2, .3, high);
                float body = smoothstep(1.15, 1.18, length(q) + .05 * sin(hl * 6)) * (1 - smoothstep(.6, .8, hf));
                m = part == 8 ? 0.0 : part == 4 || part == 6 || part == 7 || part == 9 ? 1.0 : 1 - lerp(cap, back, body);
            } else if (pat == 10) {                                              // hooded rat: a coloured head and shoulders, and a line down the back
                float hood = 1 - smoothstep(1.50, 1.55, length(q) + .07 * sin(hl * 7)), back2 = (1 - smoothstep(.17, .21, mid)) * smoothstep(.2, .3, high);
                m = part == 8 ? 0.0 : part == 4 || part == 6 || part == 7 || part == 9 ? 1.0 : 1 - max(hood, back2);
            } else {
                col = lerp(col, lerp(col, ((float3)(1)), .82), pale);
                if (part != 8 && part != 9) m = (1 - smoothstep(.10, .13, mid + (hf > 0 ? max(0.0, .45 - hu) * .5 * (1 - away) : 0.0))) * smoothstep(.2, .3, high);
            }
        } else if (pat == 10) {
            float across = dot(nrm, normalize(cross(w.b.xyz - w.a.xyz + float3(0, 0, 1e-4), w.up.xyz) + float3(1e-4, 0, 0)));
            if (part == 0) m = 1 - max(smoothstep(.70, .74, T + .03 * sin(dorsal * 6)), (1 - smoothstep(.16, .2, abs(across))) * smoothstep(.0, .1, dorsal));
            if ((part >= 3 && part <= 7) || part == 9) m = 1;
        } else if (pat == 8 || pat == 9) {                                       // pale belly; with 9 also a dark line down the back
            // Between two bones there is no surface to ask, so the way out from the nearest one stands in for it.
            float3 nn = best < -9e3 ? normalize(float3(p - lerp(w.a.xy, w.b.xy, wt), 1e-3)) : nrm; float dn = dot(nn, w.up.xyz);
            float pale = 0; float3 ax = normalize(w.b.xyz - w.a.xyz + float3(0, 0, 1e-4));
            float side = dot(nn, normalize(cross(ax, w.up.xyz) + float3(1e-4, 0, 0)));      // 0 on the middle line, 1 on the flank
            if (part <= 1) pale = smoothstep(.0, .07, .5 * smoothstep(.25, .8, dot(nn, ax)) - dn - .12);
            if (part >= 3 && part <= 7) pale = part == 5 ? smoothstep(.3, .36, T) : 1;
            if (part == 9) pale = smoothstep(.74, .76, T);
            if (part == 12) pale = 1 - smoothstep(-.05, .05, dn);
            if ((part == 2 && (hh > 0 || ham)) || part == 13) pale = 1 - smoothstep(-.02, .03, uu + .30 - .34 * smoothstep(.12, .75, abs(l)) * (ham ? smoothstep(.0, .6, f) : 1.0) + max(0.0, -f) * .4);
            if (pat == 8) m = pale;
            else {
                col = lerp(col, lerp(col, ((float3)(1)), .82), pale);
                if (part <= 1) m = (1 - smoothstep(.12, .15, abs(side))) * smoothstep(-.35, -.25, dn) * (1 - pale);
                if (part == 2 && hh > 0) m = (1 - smoothstep(.10, .13, abs(l) + (f < 0 ? 0.0 : max(0.0, .45 - uu) * .5))) * step(f < 0 ? -.8 : .0, uu);
                if (part == 9) m = 1 - pale;
            }
        } else if (pat == 15) {                                                // tortoiseshell and white
            if (part == 0 || (part == 9 && T < .44)) {
                Prim body = pr[0];
                float3 spine = body.b.xyz - body.a.xyz;
                float3 surface = float3(p, best) - body.a.xyz;
                float x = dot(surface, spine) / max(dot(spine, spine), .001);
                float y = dot(surface, body.up.xyz) / body.a.w;
                float side = dot(surface, cross(body.up.xyz, normalize(spine + float3(0, 0, 1e-4)))) / body.a.w;
                float flank = smoothstep(-.85, .85, side);
                float edge = .27 + .34 * flank - .32 * y + .09 * sin(4 * y + side);
                float haunch = 1 - smoothstep(edge - .27, edge + .22, x);
                float saddle = smoothstep(.32, .98, y) * smoothstep(-.38, .26, x);
                m = (.08 + (.35 + .10 * flank) * haunch * smoothstep(-.32, .19, x)) * (1 - .85 * saddle);
                m *= 1 - smoothstep(.44, .89, x);
                m += .12 * (1 - smoothstep(.04, .31, abs(x + .37 * y - .63))) * saturate(-side);
            }
            if (part == 2 && hh > 0) {
                float brow = length(float2((l + .71) * 1.6, (uu - .18 + .24 * l) * 2.1));
                float fleck = length(float2((l - .6) * 3.3, (uu + .22 - .28 * (l - .6)) * 8));
                float temple = length(float2((l + .43) * .94, uu - .03));
                float copper = (1 - smoothstep(.62, 1, brow)) * (1 - .76 * smoothstep(.28, .76, temple));
                m = max(copper, .84 * (1 - smoothstep(.6, 1, fleck))) * smoothstep(-.32, .18, f);
            }
            if (part == 4 && w.info.w < 0) m = smoothstep(.47, .56, T);
            if (part == 6) m = .72 * smoothstep(.56, .72, T);
            if (part == 9) {
                float strand = T + .085 * dorsal;
                float root = smoothstep(.09, .43, T);
                float plume = .05 + (.39 - .09 * dorsal) * (1 - smoothstep(.31, .74, strand));
                m = lerp(m, plume, root);
                m += smoothstep(.78, .98, T) * (.39 + .12 * dorsal);
            }
        }
        col = lerp(col, u.fur2.rgb, clamp(m, 0.0, 1.0));
        if (pat == 15) {
            float bib = 0;
            if (part == 0 && w.info.w != 3) bib = smoothstep(.59, .83, -dorsal + .12 * sin(9 * T)) * smoothstep(.16, .54, T);
            if (part == 1) bib = w.info.w == 2 ? 1 : smoothstep(-.12, .08, -dorsal);
            if (part == 7) bib = 1;
            if (part == 4 || part == 6) bib = smoothstep(.75, .8, T);
            if (part == 2 && hh > 0) {
                float pad = smoothstep(-.53, -.23, l) * (1 - smoothstep(-.16, .045, l));
                float edge = .49 + .48 * sqrt(l * l + .012) - .257 * pad;
                float feather = max(.055, aa / u.headC.w * .68);
                bib = smoothstep(edge - feather, edge + feather, -uu) * smoothstep(.12, .45, f);
            }
            col = lerp(col, float3(1, .975, .94), bib);
            col *= .83 + .17 * saturate(nrm.z + .45 * nrm.y);
            if (part == 9) col = lerp(u.fur.rgb, u.fur2.rgb, clamp(m, 0.0, 1.0)) * (.96 + .04 * nrm.z);
        }
        if (pat == 6 || pat == 7) {                                            // boots and belt in the cape's colour
            float ac = part == 7 ? 1.0 : (part == 4 || part == 6) ? smoothstep(.70, .74, T) : part == 0 ? 1 - smoothstep(.055, .075, abs(T - .30)) : 0.0;
            col = lerp(col, u.acc.rgb, ac);
        }
        if (corgi && u.p3.w == 1 && (part == 0 || part == 3)) {
            float hem = part == 0 ? .2 + T * .61 : .7 - T * .55;
            float3 knit = u.acc.rgb * (.86 + .14 * saturate(nrm.y + .6));
            col = lerp(col, knit, smoothstep(.14, .18, hem) * (1 - smoothstep(.78, .84, hem)));
            col = lerp(col, u.fur2.rgb, 1 - smoothstep(.012, .03, abs(hem - .27)));
        }
        if (u.p3.z == 1 && part == 7 && pat < 6) col = u.inner.rgb;                       // fox socks
        if (ham && part == 7) col = lerp(u.inner.rgb, ((float3)(1)), .55);     // a hint of pink under the fur
        if (ham && ((part == 9 && u.headL.w > 0) || (part == 7 && u.p3.w == 2))) col = u.inner.rgb;   // bare pink tail and paws
        if (u.p3.z == 3 && part == 12 && pat != 9 && pat != 10) col = u.fur2.rgb;                       // bear muzzle
        if (hair > 0 && !blend && (part <= 1 || part == 3 || part == 5 || part == 9)) col *= smoky(part, T, dorsal, hair).y / smoky(part, T, dorsal, 0).y;      // long fur on other coats
        if (part == 8 && u.p3.z != 4 && !bird) {                                        // inside of the ear
            float d = w.info.w > 0 ? dEar : dEar2, low = (u.p3.z == 3 || ham || u.p3.z == 8) ? 1.0 : smoothstep(.12, .5, T);
            if (corgi) {
                float height = dot(hq, vU.xy);
                float cavity = smoothstep(.42, .92, height) * (1 - smoothstep(-4.7, -1.6, d + .5 * fibre));
                col = lerp(col, u.inner.rgb, cavity * smoothstep(.05, .44, vF.z));
                col += float3(.12, .065, .03) * smoothstep(1.05, 1.55, height);
            } else col = lerp(col, u.inner.rgb, cover(d + 2.9, aa * 2) * smoothstep(.15, .4, vF.z) * low);
        }
    } else if (part == 10) col = u.acc.rgb * lerp(.86, 1.0, clamp(nrm.y + .7, 0.0, 1.0));
    else if (part == 11) col = float3(.985, .98, .96) * lerp(.9, 1.0, clamp(nrm.y + .8, 0.0, 1.0));
    else if (!ham && !bird && part == 13) col = lerp(u.fur2.rgb, lerp(u.fur2.rgb, u.fur.rgb, .7), smoothstep(.72, .96, T));
    else if (!ham && !bird && part == 14) col = u.fur2.rgb;
    else if (!bird && part == 15) col = u.fur.rgb * lerp(.72, 1.05, clamp(nrm.y * .5 + .5, 0.0, 1.0));
    else if (!bird && part == 16) col = u.fur2.rgb;
    else if (part == 17) col = u.inner.rgb;
    else if (part == 18) col = u.acc.rgb;
    else if (part >= 19 && part <= 22) {
        float light = saturate(dot(nrm, float3(-.35, .76, .55)));
        float3 cloth = part == 21 ? float3(.78, .86, 1) : part == 22 ? float3(1, .96, .85) : float3(.30, .42, .76);
        if (part == 19) {
            float3 surface = float3(p, best) - w.a.xyz;
            float3 axis = normalize(w.b.xyz - w.a.xyz + float3(0, 0, 1e-4));
            float2 uv = float2(dot(surface, axis), dot(surface, normalize(cross(axis, w.up.xyz) + float3(1e-4, 0, 0))));
            float2 grid = abs(frac(float2(uv.x + uv.y, uv.x - uv.y) / 14) - .5);
            float stitch = 1 - smoothstep(.015, .065, min(grid.x, grid.y));
            cloth += stitch * .13;
            light *= 1 - .12 * stitch;
        }
        col = cloth * (.59 + .46 * light) + .06 * pow(light, 5);
    }
    if (part == 11 && u.p2.z < 5 && u.p3.w == 1) col = float3(.95, .75, .25) * lerp(.8, 1.05, clamp(nrm.y + .7, 0.0, 1.0));

    // Gently darker towards the ground, which gives light coats some volume
    col *= lerp(float3(.945, .925, .90), ((float3)(1)), smoothstep(-3.0, -.6, (p.y - u.headC.y) / u.headC.w));

    [branch] if (corgi) {
        float3 normal = part == 2 ? normalize(lerp(nrm, hv, .68)) : nrm;
        if (part == 8) normal = float3(-.18, .22, .85);
        float light = saturate(dot(normal, float3(-.43, .69, .58)) * .5 + .5);
        float edge = pow(saturate(1 - normal.z), 3);
        col *= lerp(float3(.69, .57, .51), float3(1.12, 1.08, 1.03), light);
        col += float3(.12, .085, .052) * edge + fibre * (part == 10 ? .035 : .062);
        if (part == 8) {
            float hollow = smoothstep(.46, .92, dot(hq, vU.xy)) * smoothstep(.25, .75, vF.z);
            col *= 1 - .25 * hollow * (1 - smoothstep(-6, -2, nearest));
            col += float3(.13, .065, .045) * hollow * saturate(nrm.y + .4);
        }
        if (part == 2) {
            float socket = length(float2(abs(l) - .43, uu - .035));
            col *= 1 - .25 * (1 - smoothstep(.18, .36, socket));
            float brow = length(float2((abs(l) - .47) * .72, uu - .32));
            col = lerp(col, u.fur2.rgb, .32 * (1 - smoothstep(.02, .18, brow)) * smoothstep(.2, .7, f));
        }
        if (part == 1 || part == 0 || part == 3)
            col *= 1 - .21 * (1 - smoothstep(0, 7, dh)) * smoothstep(-5, 8, headZ - best);
        if (part == 10) col += .055 * sin(T * 12 + normal.x * 4) * saturate(normal.z);
        if (part == 11 && u.p3.w == 3) col = lerp(col, float3(1, .975, .935), .32);
    }
    // Soft crease where the head or a leg overlaps the body
    if (!corgi && !ham && !isHead && part != 8 && part < 10 && headZ > best && dh > 0) col = lerp(col, crease, cover(abs(dh - .5) - .3, aa) * (bird ? .7 * smoothstep(1.0, 8.0, headZ - best) : .85) * smoothstep(.12, .4, vF.z) * smoothstep(-.35, .75, dot(normalize(p - u.headC.xy), normalize(float2(-vF.x, -.45)))));
    if (!corgi && part < 8 && !isHead && legZ + 2 > best && dl < 2) col = lerp(col, crease, cover(abs(dl - .4) - .25, aa) * .55);
    if (bird && part < 9 && part != 8 && !isHead && dw > 0) col = lerp(col, crease, cover(abs(dw - .5) - .3, aa) * .7 * smoothstep(-5.0, 1.0, wingZ - best));

    // Face
    if (isHead && hh > 0 && f > 0) {
        float es = .245 * u.p2.w, ex = bird ? .50 : .43;
        float2 e = float2(abs(l) - ex, uu - (bird ? .12 : .03)) / es; float fw = max(aa / u.headC.w / es * 1.1 / max(.3, abs(f)), .02);
        if (abs(l) < 1) {
            int mode = int(u.p1.z); float open = u.p1.w;
            if (mode == 0 && open < .25) mode = 2;
            if (mode == 0) {
                float2 g = float2(e.x, e.y / lerp(.4, 1.0, open)); float r = length(g);
                col = lerp(col, u.eye.rgb, cover(r - 1, fw));
                col = lerp(col, u.pupil.rgb, cover(r - u.p3.y, fw));
                if (corgi) {
                    float3 iris = lerp(u.eye.rgb, float3(.54, .30, .13), saturate(-g.y) * .85);
                    float3 glass = lerp(iris, u.pupil.rgb, cover(r - .72 * u.p3.y, fw));
                    glass = lerp(glass, float3(.056, .038, .033), smoothstep(.81, 1, r));
                    glass += float3(.17, .21, .26) * smoothstep(.04, .72, g.y);
                    glass += .6 * cover(length(g - float2(.32, -.28)) - .095, fw);
                    col = lerp(col, glass, cover(r - 1, fw));
                }
                float gl = u.p3.y > .8 ? .24 : .15;                              // a glint, on the same side in both eyes
                col = lerp(col, ((float3)(1)), cover(length(g - float2(-.24, .30)) - gl, fw));
            } else if (mode == 3) {
                float r = length(e), a = atan2(e.y, e.x) / 6.28318 * (l > 0 ? 1 : -1);
                float sp = abs(frac(r * 2.1 - a - u.view.w * 1.5) - .5) * 2;
                col = lerp(col, bird ? u.pupil.rgb : u.eye.rgb, cover(r - 1.05, fw) * smoothstep(.35, .6, sp));
            } else {
                float sg = mode == 1 ? 1 : -1; float2 g = float2(e.x, (e.y * sg + .45));
                float arc = max(abs(length(g) - 1) - .17, -(g.y - .25));
                float3 ec = dot(abs(u.eye.rgb - u.fur.rgb), ((float3)(1))) > .5 && u.p3.y < .8 ? u.eye.rgb : u.pupil.rgb;
                if (dot(abs(ec - u.fur.rgb), ((float3)(1))) < .3) ec = u.eye.rgb;
                if (bird) ec = u.pupil.rgb;
                col = lerp(col, ec, cover(arc, fw));
            }
        }
        float fa = aa / u.headC.w * 1.2;
        if (ham && u.p2.x > .03) {                                              // a rodent's mouth. 1 is a squeak, 2 a yawn
            float k = u.p2.x; float2 r = float2(.12 + .075 * k, .15 * k), g = float2(l, uu + .34 + r.y);
            float2 n = abs(g / r); float mth = (pow(pow(n.x, 3.0) + pow(n.y, 3.0), 1 / 3.0) - 1) * min(r.x, r.y), inn = mth + .02;
            col = lerp(col, float3(.60, .12, .17), cover(mth, fa));
            col = lerp(col, float3(.88, .38, .42), cover(max(inn, (length((g + float2(0, r.y * .5)) / float2(r.x * .74, r.y * .5)) - 1) * .1), fa));
            float low = max(abs(abs(l) - .024 - .015 * k) - .018 - .013 * k, g.y - r.y * .12), top = max(abs(abs(l) - .030 - .012 * k) - .022 - .011 * k, r.y * .62 - g.y);
            col = lerp(col, float3(1, .96, .84), cover(max(min(low, top), inn), fa) * step(.35, k));
        } else if (u.p2.x > .03 && !bird) {                                                     // open mouth
            float k = u.p2.x; float2 g = float2(l, uu + .42);
            float mth = max(length(g / float2(.20, .30 * k)) - 1, (g.y - .12 * k) / .2) * .2;
            col = lerp(col, float3(.66, .13, .18), cover(mth, fa));
            col = lerp(col, float3(.95, .50, .52), cover(max(mth, (length((g + float2(0, .22 * k)) / float2(.13, .12)) - 1) * .12), fa));
            float tooth = max(abs(abs(l) - .09) - .035 * clamp((g.y + .02) / (.12 * k) , 0.0, 1.0), -g.y - .02);
            col = lerp(col, ((float3)(1)), cover(max(tooth, mth), fa) * step(.4, k));
        }
        if (u.p2.y >= 0) {                                                      // loading spinner on the forehead
            float2 g = float2(l, uu - .52); float r = length(g), a = atan2(g.x, g.y) / 6.28318;
            float cell = floor(a * 8 + .5), ca = cell / 8 * 6.28318; float2 c = float2(sin(ca), cos(ca)) * .155;
            float on = frac(cell / 8 - u.p2.y);
            float3 sc = dot(u.fur.rgb, ((float3)(.33))) > .5 ? ((float3)(.1)) : ((float3)(1));
            col = lerp(col, sc, cover(length(g - c) - .036, fa) * lerp(.15, 1.0, on * on) * step(r, .3));
        }
    }
    if ((u.p2.z > 0 || u.p3.z == 1 || u.p3.z == 4 || corgi) && isHead && !bird && vF.z > -.25) { // nose, sits on the muzzle tip
        float reach = u.p3.z == 1 ? 1.34 : (corgi ? 1.26 : u.p3.z == 4 ? 1.36 : (u.p3.z == 3 ? 1.12 : (u.p3.z == 8 ? 1.34 : ham ? u.headF.w : .97))); bool dark = reach > 1.05 && !ham;
        float2 c = u.headC.xy + (vF.xy * reach - vU.xy * (reach > 1.05 ? .24 : .26)) * u.headC.w;
        float2 g = (p - c) / u.headC.w; float3 nc = dark ? float3(.1, .07, .07) : float3(.93, .50, .55);
        float w2 = (dark ? .15 : .085) * max(.55, abs(vF.z)), h2 = dark ? .11 : .06;
        if (corgi) {
            w2 *= 1.52; h2 *= 1.53;
            float2 nose = g / float2(w2, h2);
            w2 *= 1 + .18 * clamp(nose.y, -1, 1);
            nc = float3(.083, .069, .074) + .14 * smoothstep(-.1, .85, nose.y);
            nc += .21 * (1 - smoothstep(.0, .47, length((nose - float2(-.14, .52)) * float2(.66, 1.7))));
            nc *= .28 + .72 * smoothstep(.11, .29, length(float2(abs(nose.x) - .48, nose.y + .17)));
            if (u.p2.x < .03 && vF.z > .35) {
                float2 mouth = float2(dot(g, vL.xy) / max(.5, length(vL.xy)), dot(g, vU.xy));
                float smile = abs(mouth.y + .225 - 1.45 * mouth.x * mouth.x);
                float stroke = min(max(smile, abs(mouth.x) - .188), max(abs(mouth.x), abs(mouth.y + .17) - .08));
                col = lerp(col, float3(.24, .13, .10), .74 * cover(stroke - .014, aa / u.headC.w));
            }
        }
        col = lerp(col, nc, cover((length(g / float2(w2, h2)) - 1) * h2, aa / u.headC.w));
    }

    c = c * (1 - inside) + float4(col, 1) * inside;
    return c;
}
// Coat markings have hard edges, so pixels where the colour changes are drawn from four samples.
// The first sample and those four share one loop: with shade in five places the compiler takes much longer, and the cat appears later.
float4 fs(V v) : SV_Target {
    int4 share = int4(v.share); float4 c = 0, sum = 0; bool more = false;
    [loop] for (int i = 0; i < 5; i++) {
        [branch] if (i == 0 || more) c = shade(v.pos.xy + (i == 0 ? 0.0 : i < 3 ? 1.0 : -1.0) * (i & 1 ? float2(-.125, -.375) : float2(.375, -.125)), share);
        float3 e = fwidth(c.rgb);
        if (i == 0) { sum = c; more = max(e.x, max(e.y, e.z)) >= .06; } else if (more) sum = i == 1 ? c : sum + c;
    }
    return more ? sum * .25 : sum;
}
