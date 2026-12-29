using System;
using System.Collections.Generic;
using System.Linq;
using static M;

struct P2 { public double x, y; public P2(double x, double y) { this.x = x; this.y = y; } }

/// One frame of mouse state. The live app reads it from Windows; the self-test feeds a script. y points up.
struct MouseSample
{
    public P2 p;
    public bool left, right, other;                     // currently held
    public int leftClicks, rightClicks, otherClicks;    // new presses since last frame
    public double scroll;
    public float? volume;                               // set when the volume just changed
    public float spotify, master, playerVolume;
    public bool busy, small, typed;
}

/// Decides what the cat does and where it stands. Position is the cat's feet.
sealed class Follower
{
    public readonly Animator anim = new Animator();
    public P2 pos = new P2(400, 400);
    public double size = 1, followSpeed = 1, extraGap = 0;             // points per rig unit
    public bool allowSleep = true, allowLanding = true, spotifyOn = true, typingAnim = false, politeAvoid = false;
    public double workL = -1e9, workR = 1e9, workB = -1e9, workT = 1e9;
    public Plaything toy = Plaything.none;      // what it plays with when nothing happens
    public double calm; double playFrom = 12, playFor = 15;   // calm: no mouse and no keyboard
    public double shrink = 1, idle, gap;
    public Act? cue;                    // set for the one frame where a move with a sound begins
    public bool Avoiding => avoiding;
    P2? last, trail, downAt;            // trail: dragged behind the pointer like a leash, so the cat faces where it is going
    bool avoiding; P2 avoidSpot, avoidAnchor; double avoidTime;
    int lastAvoidDir = -1; readonly List<int> avoidBag = new List<int>();
    double velocity, scrollIdle = 9, dirX, runX, runStart, clock, cooldown, nextStretch = 14;
    static readonly double[] CornerAngles = { 2.35, -2.35, 0.78, -0.78 };

    P2 PickAvoidSpot(P2 anchor, double k)
    {
        double dist = Math.Max(34, 90 * k), pad = Math.Max(52, 125 * k), padTop = Math.Max(76, 165 * k);
        double minX = workL + pad, maxX = workR - pad, minY = workB + pad, maxY = workT - padTop;
        bool hasBounds = minX < maxX && minY < maxY;
        bool Fits(P2 p) => !hasBounds || (p.x >= minX && p.x <= maxX && p.y >= minY && p.y <= maxY);
        if (avoidBag.Count == 0)
        {
            avoidBag.AddRange(new[] { 0, 1, 2, 3 });
            for (int i = avoidBag.Count - 1; i > 0; i--) { int j = (int)Math.Floor(random(0, i + 1)); int tmp = avoidBag[i]; avoidBag[i] = avoidBag[j]; avoidBag[j] = tmp; }
            if (avoidBag[0] == lastAvoidDir) { int tmp = avoidBag[0]; avoidBag[0] = avoidBag[1]; avoidBag[1] = tmp; }
        }
        for (int i = 0; i < avoidBag.Count; i++)
        {
            int dir = avoidBag[i];
            if (dir == lastAvoidDir) continue;
            double a = CornerAngles[dir] + random(-0.14, 0.14), r = dist * random(0.95, 1.08);
            var p = new P2(anchor.x + Math.Cos(a) * r, anchor.y + Math.Sin(a) * r);
            if (Fits(p)) { avoidBag.RemoveAt(i); lastAvoidDir = dir; return p; }
        }
        for (int dir = 0; dir < CornerAngles.Length; dir++)
        {
            if (dir == lastAvoidDir) continue;
            double a = CornerAngles[dir], r = dist;
            var p = new P2(anchor.x + Math.Cos(a) * r, anchor.y + Math.Sin(a) * r);
            if (Fits(p)) { lastAvoidDir = dir; return p; }
        }
        if (hasBounds) return new P2(Math.Max(minX, Math.Min(maxX, anchor.x + (anchor.x > (minX + maxX) * 0.5 ? -dist : dist))), Math.Max(minY, Math.Min(maxY, anchor.y + (anchor.y > (minY + maxY) * 0.5 ? -dist : dist))));
        return new P2(anchor.x - dist * 0.7, anchor.y + dist * 0.7);
    }
    double typingUntil, lastInputPulse = -1, nextRest = 11;
    P2 typingAnchor;
    bool seated;
    Act? lastActivity;
    readonly HashSet<Act> recent = new HashSet<Act>();
    int lastNap = -1;
    double lastSound = -10, lastBeat = -10;
    float average, beatPeriod = 0.5f;
    float wanted = -2.3f; bool dragging;
    readonly List<(double at, double speed)> reversals = new List<(double, double)>();

    static readonly Act[] RestMoves = { Act.groom, Act.knead, Act.stretch, Act.wave, Act.ask, Act.coy, Act.sniff, Act.scratch, Act.earShake, Act.loafRest };
    static readonly Act[] EarlyMoves = { Act.groom, Act.knead, Act.stretch };

    Act ChooseIdle(Act[] moves)
    {
        var choices = moves.Where(a => a != lastActivity && (a != Act.play || toy != Plaything.none)).ToArray();
        if (choices.Length == 0) choices = moves;
        if (choices.All(recent.Contains)) recent.Clear();
        choices = choices.Where(a => !recent.Contains(a)).ToArray();
        Act next = choices[(int)random(0, choices.Length)];
        recent.Add(next); lastActivity = next;
        return next;
    }
    int ChooseNap()
    {
        int n = (int)random(0, lastNap < 0 ? 4 : 3);
        if (lastNap >= 0 && n >= lastNap) n++;
        return lastNap = n;
    }
    bool Music(float dt, MouseSample m)
    {
        if (!spotifyOn || anim.bird)
        {
            anim.music = false; anim.band = 0; anim.rock = 0; anim.pulse = 0;
            return false;
        }
        float peak = m.master > 0 ? m.spotify : 0;
        if (peak > 0.0001f)
        {
            lastSound = clock;
            float interval = (float)(clock - lastBeat);
            if (peak > 1.22f * average && interval > 0.29f)
            {
                if (interval < 0.86f) beatPeriod += 0.32f * (interval - beatPeriod);
                lastBeat = clock;
            }
        }
        average += (peak - average) * (1 - (float)Math.Exp(-5 * dt));
        float level = m.playerVolume < 0 ? m.master : m.playerVolume;
        bool playing = clock - lastSound < 0.48 && m.master > 0 && level > 0.25f && calm >= 15;
        anim.band = !playing ? 0 : level >= 0.99999f ? 4 : level >= 0.8f ? 3 : level >= 0.5f ? 2 : 1;
        float energy = anim.band == 4 ? 1 : anim.band == 3 ? 0.73f : anim.band == 2 ? 0.42f : 0;
        anim.rock += (energy - anim.rock) * (1 - (float)Math.Exp(-7 * dt));
        anim.music = playing;
        if (playing) anim.beatPhase = wrapAngle(anim.beatPhase + PI * dt / beatPeriod);
        anim.pulse = (float)Math.Exp(-8 * (clock - lastBeat));
        return playing;
    }

    public void step(double dt, MouseSample m, double elapsed = 0)
    {
        if (elapsed <= 0) elapsed = dt;
        clock += dt; cooldown -= dt; cue = null;
        var from = last ?? m.p; last = m.p;
        double dx = m.p.x - from.x, moved = hypot(dx, m.p.y - from.y), wasIdle = idle;
        bool click = m.leftClicks + m.rightClicks + m.otherClicks > 0;
        bool button = click || m.left || m.right || m.other;
        if (moved > 0.5 || click || m.scroll != 0) idle = 0; else idle += elapsed;
        if (idle < wasIdle) { nextStretch = random(12, 17); nextRest = 11; }

        bool richIdle = !anim.bird && anim.kin == null;
        bool typingActive = false;
        if (typingAnim && richIdle)
        {
            bool awayFromKeys = seated ? hypot(m.p.x - typingAnchor.x, m.p.y - typingAnchor.y) > 5 : moved > 0.5;
            if (seated && m.typed && !button && m.scroll == 0) { typingAnchor = m.p; awayFromKeys = false; }
            if (awayFromKeys || button || m.scroll != 0) { typingUntil = 0; lastInputPulse = -1; }
            else if (m.typed)
            {
                if (clock < typingUntil || clock - lastInputPulse < 1.2)
                {
                    if (clock >= typingUntil) typingAnchor = m.p;
                    typingUntil = clock + 12; seated = true;
                }
                lastInputPulse = clock;
            }
            anim.tapStrength = 1 - smooth((float)(clock - lastInputPulse - 0.32) / 0.52f);
            typingActive = m.typed && (clock < typingUntil || anim.music);
        }
        else { typingUntil = 0; lastInputPulse = -1; seated = false; anim.tapStrength = 1; }

        if (idle == 0 || m.typed || typingActive || button) { if (calm > 0) { playFrom = random(11, 14); playFor = random(14, 20); } calm = 0; } else calm += elapsed;
        bool playing = Music((float)dt, m);
        shrink += ((m.small ? 0.62 : 1) - shrink) * (1 - Math.Exp(-12 * dt));
        double k = size * shrink; var act = anim.act;

        if (richIdle && typingAnim && seated && !button && m.scroll == 0 && (act == Act.typing || act == Act.sit) && hypot(m.p.x - typingAnchor.x, m.p.y - typingAnchor.y) > 5)
        {
            seated = false;
            anim.play(Act.rise);
        }
        if (act != Act.typing && act != Act.sit && clock >= typingUntil) seated = false;

        // Shake: several quick left-right reversals. Speed tells petting from shaking.
        if (dx != 0)
        {
            if (dx * dirX < 0)
            {
                if (Math.Abs(runX) > 14 && clock - runStart < 0.6) reversals.Add((clock, Math.Abs(runX) / Math.Max(0.01, clock - runStart)));
                runX = 0; runStart = clock;
            }
            if (runX == 0) runStart = clock - dt;
            runX += dx; dirX = dx;
        }
        reversals.RemoveAll(r => clock - r.at > 1.3);
        Act? shake = null;
        if (reversals.Count >= 5 && cooldown <= 0 && !m.left) { shake = reversals.Average(r => r.speed) > 1100 ? Act.fall : Act.purr; reversals.Clear(); cooldown = 3; }

        // Where to look and stand: paws just behind the pointer, or politely tucked in a nearby corner while typing.
        P2 to = new P2(m.p.x - pos.x, m.p.y - pos.y); double dist = hypot(to.x, to.y);
        scrollIdle = m.scroll != 0 ? 0 : scrollIdle + dt;
        bool locked = (act == Act.fall || act == Act.purr) && !anim.finished;
        bool wantTypingAside = typingAnim && richIdle && (act == Act.typing || clock < typingUntil);
        if (!wantTypingAside || click || button || m.scroll != 0 || m.busy || locked) avoiding = false;
        else if (avoiding)
        {
            if (hypot(m.p.x - avoidAnchor.x, m.p.y - avoidAnchor.y) > 16) avoiding = false;
            else avoidTime += dt;
        }
        else
        {
            avoiding = true; avoidAnchor = m.p; avoidTime = 0;
            avoidSpot = PickAvoidSpot(m.p, k);
        }
        if (avoiding)
        {
            double ax = avoidSpot.x - pos.x, ay = avoidSpot.y - pos.y;
            wanted = hypot(ax, ay) > 10 * k ? (float)Math.Atan2(ay / 0.62, ax) : (avoidSpot.x <= m.p.x ? -0.8f : -2.35f);
            trail = m.p;
        }
        else
        {
            var tail = trail ?? m.p; double px = m.p.x - tail.x, py = m.p.y - tail.y, leash = hypot(px, py), reachLeash = 12 * k;
            trail = tail;
            if (leash > reachLeash)
            {
                trail = new P2(m.p.x - px / leash * reachLeash, m.p.y - py / leash * reachLeash);
                wanted = (float)Math.Atan2(py / 0.62, px);
            }
            // Settle facing the viewer, so the body never hides what the pointer is on for long.
            else if (idle > 0.35 && !m.left && act != Act.fall && act != Act.purr) wanted = cos(wanted) <= 0 ? -2.35f : -0.8f;
        }
        if (!locked)
        {
            float turn = wrapAngle(wanted - anim.heading);
            // Turn around through the front, so the face stays in view.
            if (abs(turn) > 2.2f && sin(wanted) < 0.4f && sin(anim.heading + turn / 2) > 0.1f) turn -= turn > 0 ? 2 * PI : -2 * PI;
            float maxTurn = (float)dt * 15, now = clamp(turn * (float)(1 - Math.Exp(-18 * dt)), -maxTurn, maxTurn);
            anim.heading = wrapAngle(anim.heading + now);
            anim.turnRate += (now / (float)dt - anim.turnRate) * (float)(1 - Math.Exp(-20 * dt));
        }
        else anim.turnRate = 0;
        double ex, ey;
        if (avoiding) { ex = avoidSpot.x - pos.x; ey = avoidSpot.y - pos.y; }
        else
        {
            float offset = 33 + (float)extraGap;
            var g = Rig.ProjectGround(cos(anim.heading) * offset, sin(anim.heading) * offset);
            ex = m.p.x - g.x * k - pos.x; ey = m.p.y - (g.y * k - 1) - pos.y;
        }
        double err = hypot(ex, ey), speed = 0;
        gap = dist;
        // Busy spinning or purring: stay put, but glide along if the pointer leaves.
        double pullIn = locked ? Math.Max(0, 1 - 90 / Math.Max(err, 1)) : 1;
        if (pullIn > 0)
        {
            double rate = avoiding ? 7.5 : m.left ? 22.0 : 11.0;
            double f = (1 - Math.Exp(-rate * followSpeed * dt)) * pullIn;
            pos.x += ex * f; pos.y += ey * f; speed = err * f / dt;
        }
        double unit = speed / k;        // rig units per second
        double push = (unit - velocity) * (1 - Math.Exp(-9 * dt)); velocity += push;
        anim.push = clamp((float)(push / dt) / 2200, -1, 1);

        // Pick the move, most urgent first.
        anim.held = m.left || m.right || m.other;
        if (m.leftClicks > 0) downAt = m.p;
        if (!m.left) { downAt = null; dragging = false; } else if (downAt is P2 d && hypot(m.p.x - d.x, m.p.y - d.y) > 6) dragging = true;
        bool moving = unit > 26 || err > 9 * k;
        bool running = unit > (act == Act.run ? 190 : 260);
        // Turning back towards the viewer moves the feet even with the pointer at rest.
        bool movingPointer = moving && (moved > 0 || idle < 0.3);
        bool interruptible = act.IsQuietActivity() || act == Act.ask || act == Act.coy || act == Act.wave || act == Act.groom || act == Act.knead || act == Act.yawn || act == Act.stretch;
        bool interrupted = moved > 0.5 && err > 9 * k;
        double napAt = toy == Plaything.none ? 40 : 80;
        void Hit(Act a) { anim.play(a, true); cue = a; }
        if (shake is Act s)
        {
            if (s == Act.fall) { anim.heading = cos(anim.heading) <= 0 ? -2.75f : -0.4f; wanted = anim.heading; }
            Hit(s);
        }
        else if (m.leftClicks > 0) Hit(Act.leftPaw);
        else if (m.rightClicks > 0) Hit(Act.rightPaw);
        else if (m.otherClicks > 0) Hit(Act.bothPaws);
        else if (dragging) anim.play(Act.drag);
        else if (m.volume is float v && clock - lastSound > 0.48 && !seated)
        {
            anim.loudness = v; bool again = act == Act.meow; Hit(Act.meow);
            if (again) anim.step(0.13f);        // already talking: skip the pop-in
        }
        else if (typingAnim && richIdle && clock < typingUntil) anim.play(Act.typing);
        else if (playing && !moving && !button && m.scroll == 0 && act != Act.roll && (interruptible || act == Act.sleep || act == Act.play)) anim.play(Act.sit);
        else if (richIdle && act == Act.ask && !anim.finished && moved > 0.5 && moved < 16 && m.scroll == 0) anim.play(Act.coy);
        else if (richIdle && act == Act.coy && anim.t < 0.5f && moved < 4 && m.scroll == 0 && !m.typed) { }
        else if (interruptible && !anim.finished && !moving && !interrupted && !m.typed && m.scroll == 0 && !m.busy) { }
        else if (!interruptible && act != Act.rise && act.Duration() != null && !anim.finished && !(moving && (act == Act.stretch || act == Act.wake) && dist > 70 * k)) { }
        else if (scrollIdle < 0.32 && (Math.Abs(m.scroll) > 0 || act == Act.roll))
        {
            if (act != Act.roll) cue = Act.roll;
            anim.play(Act.roll, anim.landing);
        }
        else if (act == Act.roll && allowLanding && !m.busy && !(movingPointer && running) && anim.landingTime < 0.36f)
            anim.land((float)dt, movingPointer);
        else if (moving)
        {
            if (act == Act.sleep && anim.nap > 3 && dist < 90 * k) anim.play(Act.wake);
            else anim.play(running ? Act.run : Act.walk);
        }
        else if (playing && !button) anim.play(Act.sit);
        else if (m.busy) anim.play(Act.loading);
        else if (act == Act.sleep && idle < 0.1) anim.play(anim.nap < 0 ? Act.idle : Act.wake);
        else if (idle > napAt && allowSleep && !anim.aloft)
        {
            if (act != Act.sleep && richIdle) anim.napPose = ChooseNap();
            anim.play(Act.sleep);
        }
        else if (richIdle && allowSleep && idle >= napAt - 2.4 && act != Act.yawn && !anim.held) anim.play(Act.yawn);
        else if (toy != Plaything.none && calm > playFrom)
        {
            anim.toys = toy;
            if (calm < playFrom + playFor) anim.play(Act.play); else { playFrom = calm + random(8, 14); playFor = random(14, 20); anim.play(Act.sit); }
        }
        else if (richIdle && calm >= nextRest && !anim.held && (!allowSleep || idle < napAt - 6))
        {
            anim.play(ChooseIdle(calm < 20 ? EarlyMoves : RestMoves));
            nextRest = calm + random(16, 21);
        }
        else if (idle > 6 || (avoiding && avoidTime > 1.2))
        {
            if (!richIdle && idle > nextStretch) { nextStretch = idle + random(14, 24); anim.play(Act.stretch, true); }
            else anim.play(Act.sit);
        }
        else anim.play(Act.idle);

        anim.resting = calm > 5 && !seated && !playing;
        anim.tuckedIn = richIdle && allowSleep && anim.act == Act.sleep && idle >= 300;
        anim.gait = anim.act == Act.run ? (float)Math.Min(3.4, Math.Max(2, unit / 120)) : (float)Math.Min(2.6, Math.Max(1.1, unit / 55));
        if (m.scroll != 0) anim.rollSpeed = clamp((float)Math.Abs(m.scroll) * 1.1f + 4, 4, 16) * (m.scroll > 0 ? -1 : 1);
        anim.step((float)dt);
    }
    public void jump(P2 p) { pos = p; last = p; trail = null; avoiding = false; }
}
