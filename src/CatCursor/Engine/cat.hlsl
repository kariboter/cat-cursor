// The last three vectors are prepared once per bone by Renderer.GpuPrim.
struct Prim { float4 a, b, sh, up, info, body, shadow, lengths; };
struct U { float4 view, headC, headF, headL, headU, fur, fur2, eye, pupil, outline, lineC, inner, acc, p1, p2, p3, shadowBounds; };
cbuffer C0 : register(b0) { U u;
#ifdef CATCURSOR_CARD
    float4 cardTop, cardBottom, halo, sparkle, shine, cardTransform, petClip;
#endif
};
cbuffer C1 : register(b1) { Prim pr[100]; };
float4 vs(uint i : SV_VertexID) : SV_Position { float2 p = float2(i & 2, (i << 1) & 2); return float4(p * 2 - 1, 0, 1); }

float cross2(float2 a, float2 b) { return a.x * b.y - a.y * b.x; }
// Exact distance to a capsule whose ends have different radii.
float cone(float2 p, float2 a, float2 b, float ra, float rb, float4 axis, float l) {
    if (l == 0) return min(length(p - a) - ra, length(p - b) - rb);
    float2 d = axis.xy, q = p - a; float2 w = float2(abs(cross2(d, q)), dot(d, q));
    float s = axis.z, c = axis.w, k = dot(w, float2(-s, c));
    // Both round caps use the same distance calculation. The side uses the original w.
    bool farCap = k > c * l;
    float2 cap = farCap ? float2(l, rb) : float2(0, ra);
    float capDistance = length(w - float2(0, cap.x)) - cap.y;
    return k < 0 || farCap ? capDistance : dot(w, float2(c, s)) - ra;
}
float smin(float a, float b, float k) { if (k < .01) return min(a, b); float h = max(k - abs(a - b), 0.0) / k; return min(a, b) - h * h * k * .25; }
float cover(float d, float aa) { return clamp(.5 - d / aa, 0.0, 1.0); }
float hash(float2 p) { return frac(sin(dot(p, float2(41.3, 289.1))) * 43758.5); }

float4 shade(float2 at) {
    float s = u.view.x, aa = 1.3 / s;
    float2 p = float2(at.x, u.view.y - at.y) / s;
    int n = int(u.view.z);
    float D = 1e3, best = -1e4, nearest = 1e3, S = 1e3, dh = 1e3, headZ = -1e4, dl = 1e3, legZ = -1e4;
    float dEar = 1e3, dEar2 = 1e3, contact = 1e3; int win = 0, near = 0; float wt = 0, nt = 0; float3 nrm = float3(0, 0, 1);
    [loop] for (int i = 0; i < n; i++) {
        Prim q = pr[i];
#ifdef CATCURSOR_PREVIEW_BODY
        int part = int(q.info.x);
        // The endpoint box expanded by the larger radius encloses the tapered capsule.
        // Skip it only when its distance cannot affect the union or any tracked feature.
        float needed = max(max(D + q.up.w, nearest), 0.0);
        if (part == 2) needed = max(needed, dh);
        if (part == 4 || part == 6) needed = max(needed, dl);
        if (part == 8) needed = max(needed, q.info.w > 0 ? dEar : dEar2);
        float2 separation = max(min(q.a.xy, q.b.xy) - p, p - max(q.a.xy, q.b.xy));
        float lower = max(separation.x, separation.y) - max(q.a.w, q.b.w);
        [branch] if (lower > needed + .01) continue;
#endif
        float d = cone(p, q.a.xy, q.b.xy, q.a.w, q.b.w, q.body, q.lengths.x);
        D = smin(D, d, q.up.w);
        float2 ba = q.b.xy - q.a.xy; float t = saturate(dot(p - q.a.xy, ba) * q.lengths.z);
        float r = lerp(q.a.w, q.b.w, t), z = lerp(q.a.z, q.b.z, t);
#ifndef CATCURSOR_PREVIEW_BODY
        int part = int(q.info.x);
#endif
        if (d < nearest) { nearest = d; near = i; nt = t; }
        if (d < 0) {
            float2 off = p - lerp(q.a.xy, q.b.xy, t); float h = sqrt(max(r * r - dot(off, off), 0.0));
            float zz = z + h;
            if (zz > best) { best = zz; win = i; wt = t; nrm = float3(off, h) / r; }
        }
        if (part == 2) { if (d < dh) { dh = d; headZ = z; } }
        if ((part == 4 || part == 6) && d > 0 && d < dl) { dl = d; legZ = z; }
        if (part == 8) { if (q.info.w > 0) dEar = min(dEar, d); else dEar2 = min(dEar2, d); }
    }
    float inside = cover(D, aa), ow = u.p1.y, rim = cover(D - ow, aa);
    // Only the visible strip along the ground needs a second distance pass.
    [branch] if (rim < 1 && u.p3.x > 0 && all(p >= u.shadowBounds.xy) && all(p <= u.shadowBounds.zw)) {
        float2 gy = float2(1, 2.1);
        [loop] for (int j = 0; j < n; j++) {
            Prim q = pr[j];
            float ds = cone(p * gy, q.sh.xy * gy, q.sh.zw * gy, q.a.w * .85, q.b.w * .85, q.shadow, q.lengths.y);
            S = smin(S, ds, 6); if (int(q.info.x) == 7) contact = min(contact, ds);
        }
    }
    float shadow = u.p3.x * (.85 * smoothstep(9.0, -12.0, S) + .75 * smoothstep(8.0, -5.0, contact));
    float halo = .10 * smoothstep(ow + 3.5, ow, D);
    float4 c = float4(0, 0, 0, max(shadow, halo));
    c = c * (1 - rim) + float4(u.outline.rgb, 1) * rim;
    // Outside the silhouette only the shadow, halo and rim can contribute.
    [branch] if (inside == 0) return c;
    if (best < -9e3) { win = near; wt = nt; }
    Prim w = pr[win];
    int part = int(w.info.x), pat = int(u.p1.x);
    float T = lerp(w.info.y, w.info.z, wt), dorsal = dot(nrm, w.up.xyz);
    float3 vF = u.headF.xyz, vL = u.headL.xyz, vU = u.headU.xyz;
    float2 hq = (p - u.headC.xy) / u.headC.w; float hh = 1 - dot(hq, hq);
    float3 hv = float3(hq, sqrt(max(hh, 0.0)));
    float f = dot(hv, vF), l = dot(hv, vL), uu = dot(hv, vU);
    bool isHead = part == 2 || part == 12;

    float3 col = u.fur.rgb; float m = 0;
    if (part <= 9 || part == 12) {
        if (pat == 1) {
            float wv = .04 * sin(dorsal * 5);
            if (part == 0 || part == 1) { float b = abs(frac((T + (part == 1 ? .1 : 0.0) + wv) * 3.4) - .5) * 2; m = smoothstep(0.0, .12, b - lerp(1.02, .60, clamp(dorsal * .75 + .55, 0.0, 1.0))); }
            else if (part == 9) { float b = abs(frac(T * 5.5) - .5) * 2; m = smoothstep(.0, .15, b - .5); }
            else if (part >= 3 && part <= 6) { float b = abs(frac(T * 4 + .2) - .5) * 2; m = smoothstep(.0, .15, b - .72) * step(.2, T); }
            else if (part == 2 && hh > 0) {
                float a = max(0.0, 1 - smoothstep(.35, .95, uu));
                [unroll] for (int k = -1; k <= 1; k++) { float len = k == 0 ? .30 : .42; m = max(m, (1 - smoothstep(.03, .065, abs(l - k * .2))) * smoothstep(len, len + .08, uu)); }
                if (abs(l) > .72) m = max(m, 1 - smoothstep(.03, .06, min(abs(uu - .02), abs(uu + .24))));
                
            }
        } else if (pat == 2) {
            if (part == 0) m = smoothstep(.04, .29, -dorsal - .10 - .14 * abs(T - .5));
            if (part == 1) m = smoothstep(.0, .1, -dorsal - .15);
            if (part == 7) m = 1;
            if (part == 4 || part == 6) m = smoothstep(.72, .76, T);
            if (part == 9) m = smoothstep(.74, .76, T);
            if (part == 2 && hh > 0 && f > 0) m = max(smoothstep(.0, .06, .50 - length(float2(l * .95, uu + .52))), smoothstep(0.0, .03, .10 - abs(l) - max(0.0, uu) * .12) * step(uu, .7) * step(-.5, uu) * (u.p3.z == 1 ? 0.0 : 1.0));
            if (part == 12) m = step(dorsal, .25);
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
        }
        col = lerp(col, u.fur2.rgb, clamp(m, 0.0, 1.0));
        if (u.p3.z == 1 && part == 7) col = u.inner.rgb;                       // fox socks
        if (u.p3.z == 3 && part == 12) col = u.fur2.rgb;                       // bear muzzle
        if (part == 8 && u.p3.z == 0) {
            float d = w.info.w > 0 ? dEar : dEar2;
            float facing = smoothstep(.06, .48, w.up.z);
            float cup = cover(d + lerp(1.7, 2.6, T), aa * 2) * facing * smoothstep(.10, .45, T);
            float depth = smoothstep(.05, .72, dot(nrm, w.up.xyz));
            float baseShade = lerp(.57, .96, smoothstep(.20, .80, T));
            float lip = smoothstep(-3.7, -2.0, d) * smoothstep(.03, .38, dot(nrm, vL) * w.info.w);
            float3 inner = u.inner.rgb * baseShade * lerp(.82, 1.02, depth);
            col = lerp(col, lerp(inner, lerp(u.inner.rgb, u.fur.rgb, .24), lip * .68), cup);
        } else if (part == 8 && u.p3.z != 4) {                                  // inside of the ear
            float d = w.info.w > 0 ? dEar : dEar2, low = u.p3.z == 3 ? 1.0 : smoothstep(.12, .5, T);
            col = lerp(col, u.inner.rgb, cover(d + 2.9, aa * 2) * smoothstep(.15, .4, vF.z) * low);
        }
    } else if (part == 10) col = u.acc.rgb * lerp(.86, 1.0, clamp(nrm.y + .7, 0.0, 1.0));
    else if (part == 11) col = float3(.985, .98, .96) * lerp(.9, 1.0, clamp(nrm.y + .8, 0.0, 1.0));
    if (part == 11 && u.p2.z < 5 && u.p3.w == 1) col = float3(.95, .75, .25) * lerp(.8, 1.05, clamp(nrm.y + .7, 0.0, 1.0));

    // Gently darker towards the ground, which gives light coats some volume
    col *= lerp(float3(.945, .925, .90), ((float3)(1)), smoothstep(-3.0, -.6, (p.y - u.headC.y) / u.headC.w));

    // Soft crease where the head or a leg overlaps the body
    if (!isHead && part != 8 && part < 10 && headZ > best && dh > 0) col = lerp(col, u.lineC.rgb, cover(abs(dh - .5) - .3, aa) * .85 * smoothstep(.12, .4, vF.z) * smoothstep(-.35, .75, dot(normalize(p - u.headC.xy), normalize(float2(-vF.x, -.45)))));
    if (part < 8 && !isHead && legZ + 2 > best && dl < 2) col = lerp(col, u.lineC.rgb, cover(abs(dl - .4) - .25, aa) * .55);

    // Face
    if (isHead && hh > 0 && f > 0) {
        float es = .245 * u.p2.w, ex = .43;
        float2 e = float2(abs(l) - ex, uu - .03) / es; float fw = max(aa / u.headC.w / es * 1.1 / max(.3, abs(f)), .02);
        if (abs(l) < 1) {
            int mode = int(u.p1.z); float open = u.p1.w;
            if (mode == 0 && open < .25) mode = 2;
            if (mode == 0) {
                float2 g = float2(e.x, e.y / lerp(.4, 1.0, open)); float r = length(g);
                col = lerp(col, u.eye.rgb, cover(r - 1, fw));
                col = lerp(col, u.pupil.rgb, cover(r - u.p3.y, fw));
                float gl = u.p3.y > .8 ? .24 : .15;                              // a glint, on the same side in both eyes
                col = lerp(col, ((float3)(1)), cover(length(g - float2(-.24, .30)) - gl, fw));
            } else if (mode == 3) {
                float r = length(e), a = atan2(e.y, e.x) / 6.28318 * (l > 0 ? 1 : -1);
                float sp = abs(frac(r * 2.1 - a - u.view.w * 1.5) - .5) * 2;
                col = lerp(col, u.eye.rgb, cover(r - 1.05, fw) * smoothstep(.35, .6, sp));
            } else {
                float sg = mode == 1 ? 1 : -1; float2 g = float2(e.x, (e.y * sg + .45));
                float arc = max(abs(length(g) - 1) - .17, -(g.y - .25));
                float3 ec = dot(abs(u.eye.rgb - u.fur.rgb), ((float3)(1))) > .5 && u.p3.y < .8 ? u.eye.rgb : u.pupil.rgb;
                if (dot(abs(ec - u.fur.rgb), ((float3)(1))) < .3) ec = u.eye.rgb;
                col = lerp(col, ec, cover(arc, fw));
            }
        }
        float fa = aa / u.headC.w * 1.2;
        if (u.p2.x > .03) {                                                     // open mouth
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
    if ((u.p2.z > 0 || u.p3.z == 1 || u.p3.z == 4) && isHead && vF.z > -.25) { // nose, sits on the muzzle tip
        // DXC otherwise promotes this selection to an FP64 operation on the GPU.
        float reach = u.p3.z == 1 ? 1.34f : (u.p3.z == 4 ? 1.36f : (u.p3.z == 3 ? 1.12f : .97f));
        float2 c = u.headC.xy + (vF.xy * reach - vU.xy * (reach > 1.05 ? .24 : .26)) * u.headC.w;
        float2 g = (p - c) / u.headC.w; float3 nc = reach > 1.05 ? float3(.1, .07, .07) : float3(.93, .50, .55);
        float w2 = (reach > 1.05 ? .15 : .085) * max(.55, abs(vF.z)), h2 = reach > 1.05 ? .11 : .06;
        col = lerp(col, nc, cover((length(g / float2(w2, h2)) - 1) * h2, aa / u.headC.w));
    }

    c = c * (1 - inside) + float4(col, 1) * inside;
    return c;
}
// Only supersample pixels where the colour changes.
#ifdef CATCURSOR_CARD
float4 petPixel(float4 pos) {
#else
float4 fs(float4 pos : SV_Position) : SV_Target {
#endif
    float4 c = shade(pos.xy);
    float3 gx = abs(ddx(c.rgb)), gy = abs(ddy(c.rgb));
    float3 e = gx + gy;
    float edge = max(e.x, max(e.y, e.z));
    if (edge < .06) return c;
#ifdef CATCURSOR_MOTION_AA
    // Sample across the stronger gradient. Keep four taps for small facial details.
    float2 axis = dot(gx, float3(1,1,1)) > dot(gy, float3(1,1,1)) ? float2(.33, .165) : float2(-.165, .33);
    float4 pair = shade(pos.xy - axis) + shade(pos.xy + axis);
    float2 head = float2(pos.x, u.view.y - pos.y) - u.headC.xy * u.view.x;
    float radius = u.headC.w * u.view.x;
    [branch] if (dot(head, head) < radius * radius && edge >= .18) {
        float2 crossAxis = float2(-axis.y, axis.x);
        return (pair + shade(pos.xy - crossAxis) + shade(pos.xy + crossAxis)) * .25;
    }
    return pair * .5;
#else
    return (shade(pos.xy + float2(-.125, -.375)) + shade(pos.xy + float2(.375, -.125)) + shade(pos.xy + float2(-.375, .125)) + shade(pos.xy + float2(.125, .375))) * .25;
#endif
}

#ifdef CATCURSOR_CARD
// Match MainWindow.BuildPreview in card DIPs. Zoom moves the pet but not the backdrop.
float starMask(float2 d, float size, float px) {
    d = abs(d);
    return cover(max(d.x, d.y) + (7.0 / 3.0) * min(d.x, d.y) - size * .5, 2.54 * px);
}
float3 cardColor(float2 at) {
    float2 p = (at - cardTransform.zw) * cardTransform.xy + float2(187, 260);
    float px = cardTransform.x;
    float2 q = p / float2(374, 520) - float2(.35, 0);
    float t = saturate(dot(q, float2(.3, 1)) / 1.09);
    float3 bg = lerp(cardTop.rgb, cardBottom.rgb, t);
    bg = lerp(bg, halo.rgb, halo.a * cover(length(p - float2(187, 265)) - 133, px));
    float a = max(starMask(p - float2(78, 179), 25, px), starMask(p - float2(318, 295), 23, px));
    a = max(a, cover(length(p - float2(45, 281)) - 2.5, px));
    float b = max(starMask(p - float2(93, 157), 11, px), starMask(p - float2(275, 128), 16, px));
    b = max(b, starMask(p - float2(301, 314), 13, px));
    b = max(b, cover(length(p - float2(308, 212)) - 3, px));
    b = max(b, cover(length(p - float2(94, 368)) - 4, px));
    return lerp(lerp(bg, sparkle.rgb, sparkle.a * a), shine.rgb, shine.a * b);
}

float4 fs(float4 pos : SV_Position) : SV_Target {
    float4 pet = 0;
    [branch] if (all(pos.xy >= petClip.xy) && all(pos.xy < petClip.zw))
        pet = petPixel(pos);
    return float4(pet.rgb + cardColor(pos.xy) * (1 - pet.a), 1);
}
#endif
