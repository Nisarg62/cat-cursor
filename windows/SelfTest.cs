using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Threading;

/// The Mac app's checks, plus a few that only make sense on Windows. A scripted mouse is used, so the real pointer never moves.
static class SelfTest
{
    static readonly StringBuilder log = new StringBuilder(); static bool ok = true;
    static void Check(string n, bool b, object note = null) { log.AppendLine((b ? "PASS " : "FAIL ") + n + "  " + note); ok &= b; }
    static MouseSample At(double x, double y) => new MouseSample { p = new P2(x, y) };
    static HashSet<Act> Go(double secs, Follower f, Func<double, int, MouseSample> g) { var s = new HashSet<Act>(); for (int i = 0; i < (int)(secs * 60); i++) { f.step(1 / 60.0, g(i / 60.0, i)); s.Add(f.anim.act); } return s; }
    static Follower Fresh() { var f = new Follower { size = 0.72 }; f.jump(new P2(500, 500)); Go(1.5, f, (t, i) => At(500, 500)); return f; }
    static List<Act> Cues(double secs, Func<double, int, MouseSample> g) { var f = Fresh(); var l = new List<Act>(); for (int i = 0; i < (int)(secs * 60); i++) { f.step(1 / 60.0, g(i / 60.0, i)); if (f.cue is Act a) l.Add(a); } return l; }

    public static bool Logic(string path)
    {
        var screen = new Native.RECT { l = -1920, r = 0, b = 1080 };
        Check("full screen on secondary monitor", GamePause.Covers(screen, screen));
        var smaller = screen;
        smaller.b -= 40;
        Check("maximized is not full screen", !GamePause.Covers(smaller, screen));
        Check("browser full screen detection", GamePause.IsBrowser("Chrome_WidgetWin_1") && GamePause.IsBrowser("MozillaWindowClass") && GamePause.CoversExactly(screen, screen));
        Check("desktop and app shells stay visible", GamePause.KeepVisible("WorkerW") && GamePause.KeepVisible("ApplicationFrameWindow") && GamePause.KeepVisible("WinUIDesktopWin32WindowClass") && GamePause.KeepVisible("ControlCenterWindow"));
        Check("auto-hidden taskbar edge is not borderless fullscreen", !GamePause.CoversExactly(new Native.RECT { l = 0, t = 0, r = 1920, b = 1078 }, new Native.RECT { l = 0, t = 0, r = 1920, b = 1080 }));
        Check("unknown borderless engine", !GamePause.KeepVisible("UnknownEngine"));
        screen.t++;
        Check("one pixel rounding", GamePause.Covers(screen, new Native.RECT { l = -1920, b = 1080 }));
        var f = Fresh(); Check("settles to idle", f.anim.act == Act.idle, f.anim.act);
        var paw = Rig.ProjectGround(M.cos(f.anim.heading) * 33, M.sin(f.anim.heading) * 33);
        Check("paws rest on the pointer", M.hypot(f.pos.x + paw.x * 0.72 - 500, f.pos.y + paw.y * 0.72 - 501) < 2);
        foreach (var (n, x, y) in new[] { ("right", 900.0, 500.0), ("left", 100, 500), ("up", 500, 900), ("down", 500, 100) }) { f = Fresh(); var r = Go(0.6, f, (t, i) => At(x, y)); Check("runs " + n, r.Contains(Act.run)); Check("catches up " + n, M.hypot(f.pos.x - x, f.pos.y - y) < 45, f.gap); }
        foreach (var (n, a) in new[] { ("right", 0f), ("left", M.PI), ("up", M.PI / 2), ("down", -M.PI / 2) }) foreach (var v in new[] { 60.0, 150, 400 })
            { f = Fresh(); Go(1, f, (t, i) => At(500 + Math.Cos(a) * v * t, 500 + Math.Sin(a) * v * t)); Check($"faces {n} when going {n} at {v}", M.abs(M.wrapAngle(f.anim.heading - a)) < 0.3f, f.anim.heading); }
        f = Fresh(); float worst = 0; Go(20, f, (t, i) =>
        {
            var m = At(500 + 380 * Math.Sin(t * 3.1) * Math.Cos(t * 1.7), 500 + 300 * Math.Sin(t * 2.3)); m.leftClicks = i % 47 == 0 ? 1 : 0; m.scroll = i % 200 < 30 ? 6 : 0;
            var p = f.anim.pose; worst = new[] { worst, p.head.Length, p.hip.Length, p.chest.Length, p.fl.Length }.Max(); if (float.IsNaN(worst)) worst = 999; return m;
        }); Check("body holds together", worst < 95, worst);
        f = Fresh(); for (int i = 0; i < 40; i++) { var m = At(900, 500); m.leftClicks = 1; f.step(0.5, m); } Check("survives a slow computer", f.anim.pose.head.Length < 95);
        f = Fresh(); Check("slow move walks", Go(1, f, (t, i) => At(500 + 90 * t, 500)).Contains(Act.walk));
        MouseSample Still500(Action<int, Box> c, int i) { var b = new Box { m = At(500, 500) }; c(i, b); return b.m; }
        bool Does(double secs, Act a, Action<int, Box> c) { f = Fresh(); return Go(secs, f, (t, i) => Still500(c, i)).Contains(a); }
        Check("left click", Does(0.1, Act.leftPaw, (i, b) => b.m.leftClicks = i == 2 ? 1 : 0)); Check("the paw lands right after the click", (f.anim.pose.fl - new V3(32, 4, 5)).Length < 5);
        f = Fresh(); float slip = 0; for (int i = 0; i < 40; i++) { var m = At(500, 500); m.left = true; m.leftClicks = i == 0 ? 1 : 0; f.step(0.05, m); if (i > 2) slip = Math.Max(slip, (f.anim.pose.fl - new V3(32, 4, 5)).Length); } Check("a held paw stays on the pointer, also on a slow computer", slip < 5, slip);
        Check("right click", Does(0.1, Act.rightPaw, (i, b) => b.m.rightClicks = i == 2 ? 1 : 0)); Check("middle click", Does(0.1, Act.bothPaws, (i, b) => b.m.otherClicks = i == 2 ? 1 : 0));
        f = Fresh(); Check("drag", Go(0.5, f, (t, i) => { var m = At(500 + 100 * t, 500); m.left = true; m.leftClicks = i == 0 ? 1 : 0; return m; }).Contains(Act.drag));
        Go(1, f, (t, i) => At(550, 500)); Check("drag ends", f.anim.act == Act.idle, f.anim.act);
        MouseSample Wheel(double delta) { var m = At(500, 500); m.scroll = delta; return m; }
        f = Fresh(); int landings = 0, rollCues = 0; float crouch = 0;
        // Reverse halfway through a continuous scroll, then leave the pointer still for one second.
        for (int frame = -23; frame <= 60; frame++)
        {
            float before = f.anim.landingTime;
            f.step(1 / 60.0, Wheel(frame <= -12 ? 4 : frame <= 0 ? -4 : 0));
            if (f.cue == Act.roll) rollCues++;
            if (before < 0 && f.anim.landingTime >= 0) landings++;
            var p = f.anim.pose;
            if (frame == 18) Check("scroll rolls until the wheel settles", f.anim.act == Act.roll && landings == 0);
            if (frame == 26) Check("no burst in midair", p.lift > 0 && !Effects.Active(f.anim));
            if (frame == 29)
            {
                bool grounded = new[] { p.fl, p.fr, p.hl, p.hr }.All(foot => Math.Abs(foot.z - 5) < 0.5f);
                Check("burst at four-paw contact", Effects.Active(f.anim) && grounded && p.lift == 0 && Math.Abs(M.wrapAngle(p.rollY)) < 0.01f);
            }
            if (frame == 32) { crouch = p.chest.z; Check("lands with paws spread", p.fl.y - p.fr.y > 14 && p.hl.y - p.hr.y > 15); }
            if (frame == 42) Check("rebounds after landing", f.anim.landingTime > 0 && p.chest.z > crouch + 1);
        }
        Check("one landing and sound across scroll reversal", landings == 1 && rollCues == 1);
        Check("roll ends", f.anim.act == Act.idle && !f.anim.landing && !Effects.Active(f.anim), f.anim.act);
        Follower AfterScroll(bool allow = true) { var q = Fresh(); q.allowLanding = allow; q.step(1 / 60.0, Wheel(4)); Go(0.55, q, (t, i) => At(500, 500)); return q; }
        f = AfterScroll(false); Check("stickers skip landing", f.anim.act == Act.idle && f.anim.landingTime < 0);
        f = AfterScroll(); Check("single wheel tick lands", f.anim.act == Act.roll && f.anim.landingTime > 0);
        f.step(1 / 60.0, Wheel(-4)); Check("scroll resumes during landing", f.anim.act == Act.roll && f.anim.landingTime < 0);
        // Same wheel gesture in eight directions, with a walk or a run already in progress.
        for (int dir = 0; dir < 8; dir++) foreach (bool fast in new[] { false, true })
        {
            double angle = dir * Math.PI / 4;
            f = Fresh(); bool burst = false; int runFrame = -1; float low = 100;
            for (int frame = -20; frame <= 48; frame++)
            {
                double d = (frame + 20) * (fast ? 6 : 1.5);
                var m = At(500 + d * Math.Cos(angle), 500 + d * Math.Sin(angle));
                if (frame <= 0) m.scroll = dir % 2 == 0 ? 4 : -4;
                f.step(1 / 60.0, m);
                if (f.anim.act == Act.run && runFrame < 0) runFrame = frame;
                if (Effects.Active(f.anim)) { burst = true; low = Math.Min(low, f.anim.pose.chest.z); }
            }
            if (fast) Check($"roll straight into run at {dir * 45} degrees", runFrame == 20 && !burst);
            else Check($"light landing into walk at {dir * 45} degrees", burst && low > crouch + 1 && low < 34 && f.anim.act == Act.walk && !Effects.Active(f.anim));
        }
        f = Fresh(); f.size = 0.4; f.step(1 / 120.0, Wheel(4));
        for (int i = 1; i <= 90; i++) f.step(1 / 120.0, At(500 + i * 0.4, 500));
        Check("subpixel motion gets the shorter landing", f.anim.act == Act.walk);
        f = Fresh(); f.step(1 / 60.0, Wheel(4)); Go(0.4, f, (t, i) => At(500, 500));
        f.step(1 / 60.0, At(700, 500)); Check("sprint in midair skips the burst", f.anim.act == Act.run && !Effects.Active(f.anim));
        f = AfterScroll(); f.step(1 / 60.0, At(700, 500));
        Check("sprint after contact keeps the burst briefly", f.anim.act == Act.run && !f.anim.landing && Effects.Active(f.anim));
        Go(0.1, f, (t, i) => At(700 + 400 * t, 500)); Check("burst fades while running", !Effects.Active(f.anim));
        f = AfterScroll(); f.allowLanding = false; f.step(1 / 60.0, At(500, 500));
        Check("switching to a sticker clears the landing", !f.anim.landing && !Effects.Active(f.anim));
        f = AfterScroll(); var click = At(500, 500); click.leftClicks = 1; f.step(1 / 60.0, click); Check("click interrupts landing", f.anim.act == Act.leftPaw && f.anim.landingTime < 0);
        Check("volume talks", Does(0.1, Act.meow, (i, b) => b.m.volume = i == 1 ? 0.5f : (float?)null)); Check("busy waits", Does(0.2, Act.loading, (i, b) => b.m.busy = true));
        f = Fresh(); var s = Go(1.6, f, (t, i) => At(500 + 35 * Math.Sin(t * 2 * Math.PI * 3), 500)); Check("gentle shake purrs", s.Contains(Act.purr) && !s.Contains(Act.fall));
        f = Fresh(); s = Go(1.6, f, (t, i) => At(500 + 150 * Math.Sin(t * 2 * Math.PI * 4), 500)); Check("hard shake falls", s.Contains(Act.fall) && !s.Contains(Act.purr));
        foreach (var (n, wide, fast, a) in new[] { ("spinning", 150.0, 4.0, Act.fall), ("purring", 35.0, 3.0, Act.purr) })
        {
            f = Fresh(); for (int i = 0; i < 200 && f.anim.act != a; i++) f.step(1 / 60.0, At(500 + wide * Math.Sin(i / 60.0 * 2 * Math.PI * fast), 500));
            int stalls = 0, busy = 0; double far = 0; for (int i = 0; i < 100; i++) { double q = i / 60.0 * 2.2; var p = f.pos; f.step(1 / 60.0, At(500 + 400 * Math.Sin(q), 900 - 400 * Math.Cos(q))); if (f.anim.act == a) busy++; if (i > 30) { far = Math.Max(far, f.gap); if (M.hypot(f.pos.x - p.x, f.pos.y - p.y) < 2) stalls++; } }
            Check("glides along while " + n, stalls == 0 && busy == 100 && far < 260, $"{stalls} stalls, {busy} frames, {far:0} away");
        }
        f = Fresh(); s = Go(60, f, (t, i) => At(500, 500)); Check("sits, then sleeps", s.Contains(Act.sit) && f.anim.act == Act.sleep); Check("wakes", Go(0.3, f, (t, i) => At(530, 500)).Contains(Act.wake));
        f = Fresh(); f.allowSleep = false; Check("no nap when off", !Go(60, f, (t, i) => At(500, 500)).Contains(Act.sleep));
        Follower Left(Plaything toy) { var q = Fresh(); q.toy = toy; return q; }
        f = Left(Plaything.yarn); Check("does not play too soon", !Go(8, f, (t, i) => At(500, 500)).Contains(Act.play)); s = Go(40, f, (t, i) => At(500, 500));
        Check("plays when left alone, with breaks", s.Contains(Act.play) && s.Contains(Act.sit) && !s.Contains(Act.sleep)); Go(40, f, (t, i) => At(500, 500)); Check("sleeps after playing", f.anim.act == Act.sleep);
        f = Left(Plaything.fish); Check("plays nothing while you type", !Go(60, f, (t, i) => { var m = At(500, 500); m.typed = i % 60 == 0; return m; }).Contains(Act.play));
        foreach (var toy in Toys.Real)
        {
            f = Left(toy); Go(18, f, (t, i) => At(500, 500)); Check("plays with " + toy, f.anim.act == Act.play && f.anim.toy == toy && f.anim.toyShow > 0.95f);
            float jump = 0, body = 0; var old = toy.At(0).p; for (int i = 1; i < 3000; i++) { var here = toy.At(i / 120f).p; jump = Math.Max(jump, (here - old).Length); old = here; }
            var a = new Animator { toys = toy }; a.play(Act.play); for (int i = 0; i < 1500; i++) { a.step(1 / 60f); body = new[] { body, a.pose.head.Length, a.pose.fl.Length, a.pose.hl.Length }.Max(); }
            Check(toy + " moves smoothly", jump < 5 && body < 95, jump + " " + body);
            Go(0.1, f, (t, i) => At(560, 500)); Check("drops the " + toy + " when the mouse moves", f.anim.act != Act.play); Go(0.4, f, (t, i) => At(560, 500)); Check("and it is gone", f.anim.toyShow < 0.02f);
        }
        Rodent rat = new Rodent { length = 1, snout = 1, tail = 1 }, ham = default;
        f = Left(Plaything.fish); f.anim.kin = ham; Go(18, f, (t, i) => At(500, 500)); Check("a rodent runs in its wheel", f.anim.act == Act.play && f.anim.toy == Plaything.wheel);
        f.anim.kin = null; Go(0.1, f, (t, i) => At(500, 500)); Check("a cat gets its own toy back", f.anim.toy == Plaything.fish);
        {
            var a = new Animator { kin = ham }; var had2 = new List<Plaything>(); float body = 0, full = 0;
            for (int n = 0; n < 4; n++) { a.play(Act.play, true); had2.Add(a.toy); if (a.toy == Plaything.walnut) for (int i = 0; i < 1500; i++) { a.step(1 / 60f); body = new[] { body, a.pose.head.Length, a.pose.fl.Length, a.pose.hl.Length }.Max(); full = M.max(full, M.min(a.pose.cheekL, a.pose.cheekR)); } }
            Check("wheel and walnut take turns", had2.SequenceEqual(new[] { Plaything.wheel, Plaything.walnut, Plaything.wheel, Plaything.walnut })); Check("walnuts end up in both cheeks", full > 0.9f && full < 1.4f && body < 95, full + " " + body);
            a.play(Act.idle); for (int i = 0; i < 40; i++) a.step(1 / 60f); Check("cheeks empty when it stops", M.abs(a.pose.cheekL) + M.abs(a.pose.cheekR) < 0.1f);
            a = new Animator { kin = rat }; a.play(Act.play); a.play(Act.play, true); float bulge = 0, far = 0; for (int i = 0; i < 1500; i++) { a.step(1 / 60f); bulge = new[] { bulge, a.pose.cheekL, a.pose.cheekR }.Max(); far = new[] { far, a.pose.head.Length, a.pose.fl.Length }.Max(); }
            Check("a rat eats its walnut and keeps nothing", a.toy == Plaything.walnut && bulge < 0.01f && far < 95 && Toys.Walnut(9.3f, false).size < 0.5f && Toys.Walnut(10, false).u == null, bulge + " " + far);
        }
        {
            float jump = 0, body = 0, old = Toys.Wheel(0).turn; for (int i = 1; i < 3600; i++) { float x = Toys.Wheel(i / 120f).turn; jump = M.max(jump, M.abs(x - old)); old = x; }
            int every = Animator.flipEvery; Animator.flipEvery = int.MaxValue; var a = new Animator { kin = rat }; a.play(Act.play); for (int i = 0; i < 1500; i++) { a.step(1 / 60f); body = new[] { body, a.pose.head.Length, a.pose.fl.Length, a.pose.hl.Length }.Max(); }
            Check("wheel moves smoothly", jump < 0.1f && body < 95, jump + " " + body);
            Animator.flipEvery = 1; a = new Animator { kin = rat }; a.play(Act.play); bool top = false, dizzy = false; jump = body = 0; float round = 0; old = a.pose.rollY;
            for (int i = 0; i < 720; i++) { a.step(1 / 60f); float d = M.wrapAngle(a.pose.rollY - old); old = a.pose.rollY; jump = M.max(jump, M.abs(d)); round += d; top |= M.cos(old) < -0.9f; dizzy |= a.eyes == EyeMode.dizzy; body = M.max(body, a.pose.head.Length); }
            Check("the wheel takes it over the top once", top && dizzy && M.abs(round - 2 * M.PI) < 0.4f && jump < 0.2f && body < 95, round + " " + jump + " " + body);
            jump = 0; old = Toys.Wheel(0, true).turn; for (int i = 1; i < 2400; i++) { float x = Toys.Wheel(i / 120f, true).turn; jump = M.max(jump, M.abs(M.wrapAngle(x - old))); old = x; } Check("the wheel never jumps", jump < 0.1f, jump);
            Animator.flipEvery = every; int n = 0; for (int i = 0; i < 2000; i++) { a.play(Act.play, true); if (a.flips) n++; } Check("over the top is rare", n > 50 && n < 160, n);
        }
        f = Left(Plaything.none); f.anim.kin = ham; s = Go(41.5, f, (t, i) => At(500, 500)); Check("a rodent makes its bed first", f.anim.act == Act.sleep && f.anim.nap < 0 && f.anim.eyes == EyeMode.open && f.anim.bedShow > 0.9f);
        Go(4, f, (t, i) => At(500, 500)); Check("then it sleeps in it", f.anim.nap > 0.8f && f.anim.eyes == EyeMode.closed); Check("a rodent wakes", Go(0.3, f, (t, i) => At(530, 500)).Contains(Act.wake)); Go(1, f, (t, i) => At(530, 500)); Check("the bed is gone", f.anim.bedShow < 0.02f);
        f = Left(Plaything.none); Check("no toy, no play", !Go(39, f, (t, i) => At(500, 500)).Contains(Act.play)); f = Left(Plaything.any); Go(18, f, (t, i) => At(500, 500)); Check("surprise picks a real toy", Toys.Real.Contains(f.anim.toy) && f.anim.act == Act.play);
        Check("one sound per click", Cues(1, (t, i) => Still500((n, b) => b.m.leftClicks = n == 2 ? 1 : 0, i)).SequenceEqual(new[] { Act.leftPaw })); Check("one sound per scroll", Cues(1, (t, i) => Still500((n, b) => b.m.scroll = 4, i)).SequenceEqual(new[] { Act.roll }));
        Check("one sound per volume change", Cues(1, (t, i) => Still500((n, b) => b.m.volume = n == 1 ? 0.5f : (float?)null, i)).SequenceEqual(new[] { Act.meow }));
        Check("hard shake sounds once", Cues(1.6, (t, i) => At(500 + 150 * Math.Sin(t * 2 * Math.PI * 4), 500)).SequenceEqual(new[] { Act.fall })); Check("moving and resting are silent", Cues(60, (t, i) => At(500 + Math.Min(400, 300 * t), 500)).Count == 0);
        var broken = Sounds.Broken(); Check("every sound is there", broken.Length == 0, string.Join(" ", broken));
        bool soundMapOk = Enum.GetValues(typeof(Act)).Cast<Act>().All(a => (Sounds.Name(a, Animal.cat) != null) == (SoundEffects.Of(a) != null))
            && SoundEffects.All.All(k => SoundEffects.Of(k.PreviewAct()) == k && Sounds.Name(k.PreviewAct(), Animal.cat) != null)
            && SoundEffects.Of(Act.leftPaw) == SoundEffect.click && SoundEffects.Of(Act.rightPaw) == SoundEffect.click && SoundEffects.Of(Act.bothPaws) == SoundEffect.click
            && SoundEffects.Of(Act.roll) == SoundEffect.roll && SoundEffects.Of(Act.purr) == SoundEffect.purr && SoundEffects.Of(Act.fall) == SoundEffect.fall && SoundEffects.Of(Act.meow) == SoundEffect.voice;
        Check("every sounding act maps to a sound category", soundMapOk);
        f = Fresh(); Go(0.6, f, (t, i) => At(900, 500)); Go(1.5, f, (t, i) => At(900, 500)); Check("turns back to face you", M.abs(M.wrapAngle(f.anim.heading + 0.8f)) < 0.1f, f.anim.heading);
        var hedgehog = Style.Builtins.First(x => x.id == "hedgehog");
        foreach (Act act in Enum.GetValues(typeof(Act)))
        {
            var anim = new Animator(); anim.play(act); anim.seek(0.4f);
            var rig = Rig.Build(anim.pose, hedgehog, -1.7f, anim.eyes, -1, 0.4f);
            Check("hedgehog " + act + ": quill geometry", rig.prims.Count(p => p.info.x == (int)Part.quill) == 35 && rig.prims.Count < 100 && rig.prims.All(p => !float.IsNaN(p.a.x) && !float.IsInfinity(p.a.x) && !float.IsNaN(p.b.y) && !float.IsInfinity(p.b.y)));
        }
        foreach (var character in Style.Builtins.Where(x => x.animal == Animal.godzilla || x.animal == Animal.vader))
        foreach (Act act in Enum.GetValues(typeof(Act)))
        {
            var anim = new Animator(); anim.play(act); anim.seek(0.4f);
            var rig = Rig.Build(anim.pose, character, -1.7f, anim.eyes, -1, 0.4f);
            Check(character.id + " " + act + ": figure and attack anchor", rig.prims.Count > 10 && rig.prims.Count < 100 && rig.prims.All(p => !float.IsNaN(p.a.x) && !float.IsInfinity(p.a.x) && !float.IsNaN(p.b.y) && !float.IsInfinity(p.b.y)) && !float.IsNaN(rig.attackBase.x) && !float.IsInfinity(rig.attackBase.x) && !float.IsNaN(rig.attackBase.y) && !float.IsInfinity(rig.attackBase.y));
        }
        var js = new System.Web.Script.Serialization.JavaScriptSerializer(); int lost = 0;
        for (int i = 0; i < 200; i++) { var r = Style.Surprise(); if (Style.FromJson(js.Deserialize<Dictionary<string, object>>(js.Serialize(r.ToJson()))).Key != r.Key) lost++; } Check("styles survive saving", lost == 0, lost);
        var mac = Style.FromJson(js.Deserialize<Dictionary<string, object>>("{\"id\":\"X\",\"name\":\"From a Mac\",\"animal\":\"fox\",\"pattern\":2,\"accessory\":\"bow\",\"fluff\":2.4000000953674316,\"nose\":true,\"emoji\":\"\U0001F438\"}")); Check("opens a style made on a Mac", mac.animal == Animal.fox && mac.pattern == Pattern.tuxedo && mac.accessory == Accessory.bow && mac.nose);
        var pet = Style.FromJson(js.Deserialize<Dictionary<string, object>>("{\"id\":\"Y\",\"animal\":\"hamster\",\"pattern\":10,\"pinkPaws\":false,\"rodent\":{\"length\":0.85,\"snout\":0.75,\"tail\":0.5}}")); Check("and a rat made on a Mac", pet.Kin is Rodent r1 && r1.tail == 0.5f && !r1.Pouches && pet.pattern == Pattern.mantle && pet.pinkPaws == false && !pet.BarePaws);
        pet.pattern = Pattern.piebald; pet.animal = Animal.cat; pet.FitPattern(); Check("a cat can't keep a rodent's pattern", pet.pattern == Pattern.patches && pet.Kin == null && Toys.Read("wheel") == Plaything.yarn);
        var a1 = new Model();
        Check("all sound categories default to on", SoundEffects.All.All(a1.IsSoundEnabled));
        a1.set.sounds = true; a1.SetSoundEnabled(SoundEffect.click, false); a1.SetSoundEnabled(SoundEffect.voice, false);
        Check("per-sound toggles filter playback and fallback preview",
            !a1.ShouldPlaySound(Act.leftPaw) && !a1.ShouldPlaySound(Act.rightPaw) && !a1.ShouldPlaySound(Act.bothPaws) && !a1.ShouldPlaySound(Act.meow)
            && a1.ShouldPlaySound(Act.roll) && a1.ShouldPlaySound(Act.purr) && a1.ShouldPlaySound(Act.fall) && !a1.ShouldPlaySound(Act.idle)
            && a1.PreviewSoundAct == Act.roll);
        a1.set.sounds = false;
        Check("master mute silences without losing per-sound choices", !a1.ShouldPlaySound(Act.roll) && a1.PreviewSoundAct == null && a1.IsSoundEnabled(SoundEffect.roll) && !a1.IsSoundEnabled(SoundEffect.click));
        a1.set.sounds = true; foreach (var k in SoundEffects.All) a1.SetSoundEnabled(k, false);
        Check("muting all categories stays silent and keeps master on", a1.set.sounds && a1.PreviewSoundAct == null);
        foreach (var k in SoundEffects.All) a1.SetSoundEnabled(k, k != SoundEffect.click && k != SoundEffect.voice);
        Check("game pause defaults to on", a1.set.pauseInGames);
        a1.set.pauseInGames = false;
        a1.set.sounds = false; a1.set.soundVolume = 0.3; a1.Select("marmalade"); a1.Edit(x => x.fur = "3366FF"); a1.Edit(x => x.name = "Blue"); Check("editing a built-in makes one copy", a1.custom.Count == 1 && a1.Current.name == "Blue" && Style.Builtins[1].fur == "F08C2E");
        a1.Save(); var b1 = new Model(); Check("settings and styles survive a restart", b1.custom.Count == 1 && b1.Current.Key == a1.Current.Key && !b1.set.sounds && b1.set.soundVolume == 0.3 && !b1.IsSoundEnabled(SoundEffect.click) && !b1.IsSoundEnabled(SoundEffect.voice) && b1.IsSoundEnabled(SoundEffect.roll) && b1.IsSoundEnabled(SoundEffect.purr) && b1.IsSoundEnabled(SoundEffect.fall));
        Check("game pause stays off after restart", !b1.set.pauseInGames);
        string setFile = Path.Combine(Store.Folder, "settings.json");
        File.WriteAllText(setFile, "{\"sounds\":true,\"soundVolume\":0.5}");
        var legacy = new Model(); Check("legacy config without mutedSounds enables all", SoundEffects.All.All(legacy.IsSoundEnabled));
        File.WriteAllText(setFile, "{\"sounds\":true,\"mutedSounds\":null}");
        var nullMuted = new Model(); Check("null mutedSounds defaults to all enabled", SoundEffects.All.All(nullMuted.IsSoundEnabled));
        File.WriteAllText(setFile, "{\"sounds\":true,\"mutedSounds\":[\"purr\",\"unknown_sound\",null]}");
        var mixed = new Model(); Check("unknown muted sound keys are ignored", !mixed.IsSoundEnabled(SoundEffect.purr) && mixed.IsSoundEnabled(SoundEffect.click) && mixed.IsSoundEnabled(SoundEffect.roll) && mixed.IsSoundEnabled(SoundEffect.fall) && mixed.IsSoundEnabled(SoundEffect.voice));
        b1.Remove(b1.Current); Check("delete falls back to Midnight", b1.custom.Count == 0 && b1.Current.id == "midnight"); foreach (var k in SoundEffects.All) b1.SetSoundEnabled(k, true); b1.Save();
        b1.Select("lihua");
        Check("Lihua has its own coat", b1.Current.id == "lihua" && b1.Current.IsBuiltin && b1.Current.animal == Animal.cat && b1.Current.Coat == Pattern.lihua);
        var coat = Style.FromJson(js.Deserialize<Dictionary<string, object>>(js.Serialize(b1.Current.ToJson())));
        Check("Lihua saves as a tabby for older apps", coat.pattern == Pattern.tabby && coat.Coat == Pattern.lihua);
        coat.Coat = Pattern.tabby;
        Check("ordinary tabby clears Lihua markings", coat.Coat == Pattern.tabby && !coat.ToJson().ContainsKey("tabbyVariant"));
        // The bird has its own moves: every one must stay on the canvas, fit the shader's 100 bones and never jump.
        float over = 0, leap = 0; int most = 0;
        foreach (Act act in Enum.GetValues(typeof(Act))) foreach (var toy in act == Act.play ? Toys.Choices(false).Where(x => x != Plaything.none) : new[] { Plaything.yarn })
        {
            var a = new Animator { bird = true, toys = toy, gait = act == Act.run ? 2.6f : 1.6f }; for (int i = 0; i < 60; i++) a.step(1 / 60f); a.play(act); var before = a.pose.head;
            for (int i = 0; i < 420; i++)
            {
                a.step(1 / 60f); var r = Rig.Build(a.pose, Style.Builtins.First(x => x.animal == Animal.bird), a.heading + a.spin, a.eyes, -1, a.time); most = Math.Max(most, r.prims.Count);
                foreach (var q in r.prims) over = new[] { over, -q.a.x + q.a.w, q.a.x + q.a.w - Rig.CanvasW, -q.a.y + q.a.w, q.a.y + q.a.w - Rig.CanvasH, -q.b.x + q.b.w, q.b.x + q.b.w - Rig.CanvasW, -q.b.y + q.b.w, q.b.y + q.b.w - Rig.CanvasH }.Max();
                leap = Math.Max(leap, (a.pose.head - before).Length); before = a.pose.head;
            }
        }
        Check("the bird's moves fit and flow", over <= 0 && most <= 100 && leap < 14, over + " " + most + " " + leap);
        {   // Every setting in the editor must do something to the bird, and it copies the other pets now and then.
            var plain = Style.Builtins.First(x => x.animal == Animal.bird); var a = new Animator { bird = true }; a.play(Act.meow); a.seek(0.4f);
            string Shape(Style look) => string.Join(" ", Rig.Build(a.pose, look, -2.3f, a.eyes, -1, a.time).prims.SelectMany(q => new[] { q.a.x, q.a.y, q.a.w, q.b.x, q.b.y, q.b.w }).Select(x => x.ToString("F2")));
            var idle = new List<string>(); foreach (var field in new[] { "chub", "head", "ears", "tail", "fluff" }) { var one = plain.Copy(); typeof(Style).GetField(field).SetValue(one, 1.3f); if (Shape(one) == Shape(plain)) idle.Add(field); }
            Check("every shape setting changes the bird", idle.Count == 0, string.Join(" ", idle));
            var b = new Animator { bird = true }; var said = new List<string>(); for (int i = 0; i < 9; i++) { b.play(Act.meow, true); for (int k = 0; k < 90; k++) b.step(1 / 60f); said.Add(plain.Voice(b.echo).ToString()); b.play(Act.idle); }
            Check("the bird copies the others", string.Join(" ", said) == "bird bird cat bird bird dog bird bird fox", string.Join(" ", said));
            var named = plain.Copy(); named.word = "HELLO"; Check("a bird with its own word keeps it", named.Call(Animal.cat) == "HELLO" && named.Voice(Animal.cat) == Animal.bird && Style.Builtins[0].Voice(Animal.dog) == Animal.cat);
            b.play(Act.sit); for (int k = 0; k < 300; k++) b.step(1 / 60f); float fry = b.pose.snack; b.play(Act.walk); for (int k = 0; k < 40; k++) b.step(1 / 60f); Check("the bird eats a fry, and drops it to leave", fry > 0.4f && b.pose.snack < 0.05f, fry + " " + b.pose.snack);
        }
        {   // Two birds: the jenday comes first, and one can be turned into the other.
            var birds = Style.Builtins.Where(x => x.animal == Animal.bird).ToList(); var other = birds[1].Copy(); other.Become("jenday"); var old = new Dictionary<string, object> { ["animal"] = "bird" };
            Check("the jenday is the first bird", string.Join(" ", birds.Select(x => x.id)) == "jenday conure" && string.Join(" ", Style.Breeds) == "jenday conure" && birds[0].breed == 1 && birds[1].breed == 0);
            Check("a bird can become the other", other.breed == 1 && other.fur == birds[0].fur && other.inner == birds[0].inner && Style.FromJson(other.ToJson()).breed == 1 && Style.FromJson(old).breed == 0);
            var hat = birds[0].Copy(); hat.accessory = Accessory.santa; int Crest(Style s) => Rig.Build(new Animator { bird = true }.pose, s, -2.3f, EyeMode.open, -1, 0).prims.Count(q => (int)q.info.x == (int)Part.ear); Check("no crest under a hat", Crest(birds[0]) == 3 && Crest(hat) == 0);
        }
        var en = Lang.English.texts; var ids = Lang.All.Where(l => l.file == null).Select(l => l.id).ToArray(); Check("ships five languages", new[] { "en", "zh-Hans", "fr", "ja", "es" }.All(ids.Contains), string.Join(" ", ids));
        foreach (var l in Lang.All.Where(l => l.file == null && l.id != "en")) { var gone = en.Keys.Where(k => Language.Base(k) == k && !l.texts.ContainsKey(k)).ToArray(); Check(l.code + " is complete", gone.Length == 0, string.Join(" ", gone)); }
        var need = Enum.GetNames(typeof(Act)).Select(x => "move." + x).Concat(new[] { "sound.title" }).Concat(Enum.GetNames(typeof(SoundEffect)).Select(x => "sound." + x)).Concat(Toys.Choices(false).Concat(Toys.Choices(true)).Select(x => "toy." + x)).Concat(Enum.GetNames(typeof(Animal)).Select(x => "animal." + x)).Concat(Enum.GetNames(typeof(Pattern)).Select(x => "pattern." + x)).Concat(Enum.GetNames(typeof(Accessory)).Select(x => "wear." + x)).Concat(Enum.GetNames(typeof(Power)).Select(x => "power." + x)).Concat(Style.Builtins.Select(x => "style." + x.id)).Where(k => !en.ContainsKey(k)).ToArray(); Check("every move and style has a text", need.Length == 0, string.Join(" ", need));
        Lang.Use("en"); Check("English stays as it was", Style.Builtins.All(x => x.Title == x.name && x.Says == x.word) && Lang.L("menu.off") == "Turn off" && Lang.L("cursor.login") == "Open when I sign in");
        string Finds(params string[] w) => Lang.Match(w)?.id;
        Check("follows the computer", Finds("fr-CA") == "fr" && Finds("zh-CN") == "zh-Hans" && Finds("es-MX") == "es" && Finds("ja") == "ja" && Finds("xx", "ja-JP") == "ja" && Finds("en-GB", "fr") == "en" && Finds("") == null); Check("Traditional Chinese readers don't get Simplified", Finds("zh-Hant-TW") == null && Finds("zh-HK") == null);
        Lang.Use("fr"); var own = Style.Builtins[8].Copy(); string was = own.Title; own.id = "X"; own.word = "Hello"; Check("built-in styles are translated, own names and words are not", was == "Ours" && own.Title == "Bear" && own.Says == "Hello" && Style.Builtins[8].Says == "GROAR !");
        Check("a copy of a copy keeps its name", Model.CopyName("Ours") == "Ours à moi" && Model.CopyName("Ours à moi") == "Ours à moi"); Check("fills in words", Lang.L("delete.ask", "name", "{name} $1") == "Supprimer « {name} $1 » ?");
        Language Read(string t) { try { return new Language(t, "t", null, en); } catch (Language.Problem) { return null; } }
        var bits = Read("{\"language\":\"Test\",\"code\":\"xx\",\"texts\":{\"tab.style\":\"Look\",\"delete.ask\":\"Gone?\",\"nonsense\":\"x\",\"tab.cursor\":5,\"edit.nose\":\" \"}}"); Check("keeps only the good lines of a file", bits != null && bits.texts.Count == 1 && bits.texts["tab.style"] == "Look");
        Check("refuses broken files", Read("{") == null && Read("[]") == null && Read("{\"texts\":{\"tab.style\":\"x\"}}") == null && Read("{\"language\":\"A\",\"texts\":{}}") == null); Check("the file to translate opens again", Read(Lang.Template())?.texts.Count == en.Count && Lang.Template().Contains("My language"));
        string mineFile = Path.Combine(Store.Folder, "in.txt"); File.WriteAllText(mineFile, "{\"language\":\"Nederlands\",\"code\":\"nl\",\"author\":\"../../An na\",\"texts\":{\"tab.style\":\"Stijl\"}}"); var nl = Lang.Add(mineFile); int had = Lang.All.Count; Lang.Add(mineFile);
        b1.Speak(nl.id); Check("somebody's own language works", Lang.L("tab.style") == "Stijl" && Lang.L("tab.cursor") == "Cursor" && Finds("nl-BE") == nl.id, nl.id); Check("its file stays in its folder", Path.GetFullPath(Path.GetDirectoryName(nl.file)) == Path.GetFullPath(Lang.Folder)); Check("adding it again replaces it", Lang.All.Count == had);
        b1.Save(); Lang.Use("en"); var again = new Model(); Check("the language is remembered", again.set.language == nl.id && Lang.Now.id == nl.id); Lang.Remove(nl); again.Speak(""); Check("a language can be removed", Lang.All.Count == had - 1 && Lang.Now.file == null); again.Speak("en"); again.Save();
        string Ticks() => string.Join(",", Tray.SizeMenu(b1).DropDownItems.Cast<System.Windows.Forms.ToolStripMenuItem>().Select(x => x.Text + (x.Checked ? "*" : ""))); int told = 0; Action hear = () => told++; b1.Changed += hear; b1.Resize(72); string first = Ticks();
        Tray.SizeMenu(b1).DropDownItems[2].PerformClick(); string big = Ticks(); double chosen = b1.set.size; b1.Resize(90); string between = Ticks(); b1.Changed -= hear; b1.Resize(chosen); b1.Save(); double kept = new Model().set.size; Lang.Use("en");
        Check("the tray menu changes the size", first == "Small,Medium*,Large" && big == "Small,Medium,Large*" && between == "Small,Medium,Large" && chosen == 110 && kept == 110 && told == 3, first + " " + big + " " + between + " " + kept); b1.Resize(72);
        // Heroes
        Check("six heroes", Style.Builtins.Count(x => x.hero != Power.none) == 6); Style Json(string t) => Style.FromJson(js.Deserialize<Dictionary<string, object>>(t));
        Check("styles saved before heroes still open", Json("{\"id\":\"OLD\",\"name\":\"Old\",\"accessory\":\"collar\",\"pattern\":1}").hero == Power.none && !Style.Builtins[0].ToJson().ContainsKey("hero"));
        var brave = Json("{\"id\":\"X\",\"animal\":\"bear\",\"pattern\":7,\"accessory\":\"cape\",\"hero\":\"quake\"}"); Check("opens a hero made on a Mac", brave.animal == Animal.bear && brave.pattern == Pattern.hood && brave.accessory == Accessory.cape && brave.hero == Power.quake);
        var later = Json("{\"id\":\"X\",\"name\":\"Later\",\"accessory\":\"jetpack\",\"fur\":\"112233\"}"); Check("something unknown doesn't lose the style", later.name == "Later" && later.fur == "112233" && later.accessory == Accessory.none);
        foreach (var x in Style.Builtins)
        {
            var p = new Powers(); bool hero = x.hero != Power.none; f = Fresh(); int mostSparks = 0;
            void Run(double secs, Func<double, int, MouseSample> g) { for (int i = 0; i < (int)(secs * 60); i++) { f.step(1 / 60.0, g(i / 60.0, i)); p.Step(1 / 60.0, x.hero, x, f.pos, 0.72, f.anim.act, f.cue, f.pos); mostSparks = Math.Max(mostSparks, p.Sparks(x, 0.72).Count); } }
            Run(3, (t, i) => At(500 + 700 * Math.Sin(t * 4), 500 + 300 * Math.Cos(t * 5))); int behind = mostSparks; Run(3, (t, i) => At(500, 500)); mostSparks = 0; Run(0.4, (t, i) => { var m = At(500, 500); m.leftClicks = i == 2 ? 1 : 0; return m; });
            Check(x.name + ": trail and tap", hero ? behind > 15 && mostSparks > 3 : behind == 0 && mostSparks == 0, $"trail {behind}, tap {mostSparks}"); Run(45, (t, i) => At(500, 500)); Check(x.name + ": nothing left while asleep", p.Empty);
        }
        // Long fur, and own recordings
        var fluffy = Style.Builtins.First(x => x.id == "simba"); int parts = 0;
        foreach (Act act in Enum.GetValues(typeof(Act))) foreach (Accessory wear in Enum.GetValues(typeof(Accessory))) { var x = fluffy.Copy(); x.accessory = wear; var a = new Animator { heading = 1 }; a.play(act); for (int i = 0; i < 40; i++) { a.step(1 / 20f); parts = Math.Max(parts, Rig.Build(a.pose, x, a.heading + a.spin, a.eyes, -1, a.time).prims.Count); } }
        Check("long fur fits the renderer", parts > 60 && parts <= 100, parts); Check("long fur survives saving", Style.FromJson(js.Deserialize<Dictionary<string, object>>(js.Serialize(fluffy.ToJson()))).Key == fluffy.Key && !Style.Builtins[0].ToJson().ContainsKey("hair"));
        string rec = Path.Combine(Store.Folder, "my cat.wav"); using (var from = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("purr.wav")) using (var to = File.Create(rec)) from.CopyTo(to);
        var c1 = new Model(); c1.Select("simba"); Check("no recording at first", c1.Own == null); Check("a recording can be played", Sounds.Playable(rec)); File.WriteAllText(rec + ".mp3", "not a sound"); Check("a broken one is refused", !Sounds.Playable(rec + ".mp3"));
        c1.UseSound(rec); string mine = Path.Combine(Store.Folder, c1.Own.file); Check("keeps its own copy", File.Exists(mine) && c1.Own.on && c1.Own.name == "my cat.wav"); c1.UseOwn(false); c1.Save(); var c2 = new Model(); Check("the switch survives a restart", c2.Own != null && !c2.Own.on); c2.UseOwn(true);
        c2.Edit(x => x.fur = "101010"); Check("a changed copy keeps the sound", c2.Current.id != "simba" && c2.Own?.on == true); c2.Remove(c2.Current); Check("deleting the copy leaves Simba's sound", File.Exists(mine)); c2.Select("simba"); c2.UseSound(rec); Check("a new sound replaces the old file", !File.Exists(mine) && c2.Own != null);
        c2.set.voices = new Dictionary<string, Voice> { ["simba"] = new Voice { file = "..\\outside.wav" } }; c2.Save(); Check("never plays files from elsewhere", new Model().Own == null); c2.set.voices = new Dictionary<string, Voice>(); c2.Select("midnight"); c2.Save();
        b1.AtLogin = true; bool on = b1.AtLogin; b1.AtLogin = false; Check("opens at sign-in, and can be turned off", on && !b1.AtLogin);
        // Verify all 10 new idle moves trigger + 5-minute bedtime quilt/nightcap.
        var idleCat = Fresh(); idleCat.allowSleep = false; idleCat.toy = Plaything.none;
        var idleSeen = Go(320, idleCat, (t, i) => At(500, 500));
        var wantMoves = new[] { Act.groom, Act.knead, Act.stretch, Act.wave, Act.ask, Act.coy, Act.sniff, Act.scratch, Act.earShake, Act.loafRest };
        var missingMoves = wantMoves.Where(m => !idleSeen.Contains(m)).ToArray();
        Check("all idle moves trigger", missingMoves.Length == 0, string.Join(",", missingMoves));
        var napCat = Fresh(); napCat.allowSleep = true; napCat.toy = Plaything.none;
        var napSeen = Go(45, napCat, (t, i) => At(500, 500));
        Check("yawns before napping", napSeen.Contains(Act.yawn) && napCat.anim.act == Act.sleep && !napCat.anim.tuckedIn);
        napCat.step(0.05, At(500, 500), 260);
        Check("tucked in after 5 minutes", napCat.anim.act == Act.sleep && napCat.anim.tuckedIn);
        Check("updater version compare", Updater.IsNewer("v1.0.6", new Version(1, 0, 5)) && !Updater.IsNewer("v1.0.5", new Version(1, 0, 5)) && !Updater.IsNewer("v1.0.4", new Version(1, 0, 5)));
        File.WriteAllText(path, log.ToString()); return ok;
    }
    sealed class Box { public MouseSample m; }

    static void Shot(string path) { var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds; using (var i = new Bitmap(b.Width, b.Height)) { using (var g = Graphics.FromImage(i)) g.CopyFromScreen(b.X, b.Y, 0, 0, b.Size); i.Save(path, ImageFormat.Png); } }

    /// Puts the real overlay on the real screen, first with a scripted pointer, then with simulated mouse input.
    public static bool Screen(string dir)
    {
        var area = System.Windows.Forms.Screen.PrimaryScreen.Bounds; double cx = area.Width / 2.0, cy = -area.Height / 2.0; var seen = new HashSet<Act>(); int n = 0, frames = 0; double next = 0; var end = new ManualResetEvent(false);
        var model = new Model(); model.set.sounds = false; model.Select("marmalade");
        var o = new Overlay(model) { done = () => end.Set() };
        o.script = t =>
        {
            var m = At(cx, cy);
            if (t < 1.5) m.p = new P2(cx + 300 * Math.Cos(t * 3), cy + 160 * Math.Sin(t * 3));
            else if (t < 3) m.leftClicks = t > 2.2 && !seen.Contains(Act.leftPaw) ? 1 : 0;
            else if (t < 4) m.scroll = 5;
            else if (t < 5.5) m.volume = t > 4.4 && !seen.Contains(Act.meow) ? 0.8f : (float?)null;
            else if (t < 7) m.p = new P2(cx + 160 * Math.Sin(t * 25), cy);
            else if (t > 10) return null;
            return m;
        };
        o.watch = (t, s, f) => { frames++; seen.Add(f.anim.act); if (t > next) { next = t + 0.5; s.bmp.Save(Path.Combine(dir, $"frame{++n:00}.png"), ImageFormat.Png); } };
        var w = System.Diagnostics.Stopwatch.StartNew(); o.Start(); Thread.Sleep(4800); Shot(Path.Combine(dir, "screen.png")); end.WaitOne(20000); double secs = w.Elapsed.TotalSeconds; o.Stop();
        Check("the cat runs on screen", o.failed == null && frames > 50, $"{frames} frames in {secs:0.0} s, software drawing: {Renderer.Shared.Software} {o.failed}");
        foreach (var a in new[] { Act.run, Act.leftPaw, Act.roll, Act.meow, Act.fall }) Check("shows " + a, seen.Contains(a));

        // Real input, sent through Windows itself
        var originals = new[] { 32649, 32513, 32644, 32645, 32514 }.ToDictionary(id => id, SystemPointer.Fingerprint);
        long arrow = SystemPointer.Fingerprint(); seen.Clear(); o = new Overlay(model); o.watch = (t, s, f) => { lock (seen) seen.Add(f.anim.act); };
        o.Start();
        Check("pointer replacement starts", Soon(() => o.DotVisible || (!SystemPointer.Hidden && SystemPointer.Fingerprint() != arrow)));
        long dot = SystemPointer.Fingerprint(); bool native = SystemPointer.Hidden;
        bool ShowingDot() => native ? SystemPointer.Hidden && o.DotVisible : SystemPointer.Fingerprint() == dot;
        bool Restored() => !SystemPointer.Hidden && !o.DotVisible && SystemPointer.Fingerprint() == arrow;
        Check("the dot is visible", ShowingDot() && (native || dot != arrow));
        foreach (var id in originals.Keys) Check("pointer " + id, SystemPointer.Fingerprint(id) == (native ? originals[id] : dot));
        void Send(int x, int y, int data, int flags) => Native.SendInput(1, new[] { new Native.MOUSEINPUT { dx = x, dy = y, data = data, flags = flags } }, System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MOUSEINPUT)));
        void Move(double x, double y) => Send((int)(x * 65535), (int)(y * 65535), 0, 0x8001);
        bool Saw(Act a) { lock (seen) return seen.Contains(a); }
        for (int i = 0; i < 40; i++) { Move(0.3 + i * 0.01, 0.5); Thread.Sleep(15); } Thread.Sleep(900); Native.GetCursorPos(out var at); Check("simulated mouse moves the pointer", Math.Abs(at.x - 0.69 * area.Width) < 5, at.x); Check("follows the real pointer", Saw(Act.run) || Saw(Act.walk)); double S = Native.Scale(at);
        Check("stands at the real pointer", M.hypot(o.follower.pos.x - at.x / S, o.follower.pos.y + at.y / S) < 45, $"{o.follower.pos.x:0},{o.follower.pos.y:0} pointer {at.x},{at.y}"); Shot(Path.Combine(dir, "live.png"));
        Send(0, 0, 0, 0x8); Send(0, 0, 0, 0x10); Thread.Sleep(600); Check("hears a right click", Saw(Act.rightPaw));
        // Exercise the new wheel path independently of Raw Input, without a focused studio window.
        using (var wheel = new WheelListener())
        {
            Send(0, 0, -120, 0x800); Thread.Sleep(250);
            Check("global wheel listener hears vertical scrolling", wheel.Drain() < 0);
            Send(0, 0, 120, 0x1000); Thread.Sleep(250);
            Check("global wheel listener hears horizontal scrolling", wheel.Drain() > 0);
        }
        lock (seen) seen.Remove(Act.roll);
        for (int i = 0; i < 6; i++) { Send(0, 0, -120, 0x800); Thread.Sleep(60); } Thread.Sleep(300); Check("hears scrolling", Saw(Act.roll));
        o.ToggleYarn(); Thread.Sleep(500); Check("throws the yarn", o.HasYarn && o.failed == null); Shot(Path.Combine(dir, "yarn.png")); o.ToggleYarn(); Thread.Sleep(300); Check("puts the yarn away", !o.HasYarn);
        model.set.hidePointer = false; Thread.Sleep(500); Check("shows the arrow when asked", Soon(Restored)); model.set.hidePointer = true; Thread.Sleep(500);
        // Typing hides everything, but clicks in an administrator program must not be mistaken for typing.
        void Key() { foreach (int up in new[] { 0, 2 }) Native.SendInput(1, new[] { new Native.MOUSEINPUT { type = (IntPtr)1, dx = 0x10, dy = up } }, System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MOUSEINPUT))); }
        bool Soon(Func<bool> f) => SpinWait.SpinUntil(() => { Thread.Sleep(30); return f(); }, 3000);
        Check("asks Windows what it may hear", Reach.Now() == Hearing.all, Reach.Now());
        Key(); Check("typing hides the dot", Soon(() => native ? SystemPointer.Hidden && !o.DotVisible : SystemPointer.Fingerprint() != dot && SystemPointer.Fingerprint() != arrow));
        if (!native) Check("typing hides the other pointers", Soon(() => originals.Keys.All(id => SystemPointer.Fingerprint(id) == SystemPointer.Fingerprint())));
        o.hearing = () => Hearing.administrator; Check("the dot is back in an administrator program", Soon(ShowingDot));
        Key(); Thread.Sleep(700); Check("and stays there", ShowingDot());
        o.hearing = () => Hearing.elsewhere; Check("the permission screen gets the normal arrow", Soon(Restored));
        o.hearing = () => Hearing.all; Check("and the dot returns after it", Soon(ShowingDot));
        o.Stop(); Check("gives the arrow back", Soon(Restored)); Check("no errors", o.failed == null, o.failed);
        foreach (var p in originals) Check("restores pointer " + p.Key, Soon(() => SystemPointer.Fingerprint(p.Key) == p.Value));
        File.WriteAllText(Path.Combine(dir, "screen.txt"), log.ToString()); return ok;
    }

    /// If a test gets stuck, writes down what every step was doing instead of just timing out.
    static string step = "start";
    static void Watch(string file, int seconds)
    {
        var main = Thread.CurrentThread;
        new Thread(() =>
        {
            Thread.Sleep(seconds * 1000);
#pragma warning disable 618
            string where; try { main.Suspend(); where = new System.Diagnostics.StackTrace(main, false).ToString(); } catch (Exception e) { where = e.Message; } finally { try { main.Resume(); } catch (ThreadStateException) { } }
#pragma warning restore 618
            File.WriteAllText(file, log + "FAIL stuck at " + step + "\n" + where); Environment.Exit(4);
        }) { IsBackground = true }.Start();
    }

    public static bool StudioTest(string dir)
    {
        Directory.CreateDirectory(dir); Watch(Path.Combine(dir, "studio.txt"), 240);
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown }; var model = new Model(); model.set.sounds = false; model.Select("tuxedo");
        var s = new Studio(model); s.Show(); Exception bad = null; app.DispatcherUnhandledException += (o, e) => { bad = e.Exception; e.Handled = true; };
        // The timer goes first: without a graphics card the preview can keep the window so busy that a timer in the background never gets its turn.
        void Wait(double secs) { var f = new DispatcherFrame(); var t = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(secs) }; t.Tick += (o, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
        Wait(1.5); s.Snap(Path.Combine(dir, "studio-style.png")); Shot(Path.Combine(dir, "studio-screen.png")); int steps = 0;
        foreach (var now in s.ClickEverything()) { step = now; Wait(0.06); steps++; if (now == "cursor tab") { Wait(0.4); s.Snap(Path.Combine(dir, "studio-cursor.png")); } if (now == "style Emoji") { Wait(0.4); s.Snap(Path.Combine(dir, "studio-emoji.png")); } if (bad != null) { Check(now, false, bad); break; } }
        Check("every button works", bad == null, steps + " presses");
        foreach (var l in Lang.All)
        {
            step = "language " + l.id; model.Speak(l.id); var on = new[] { "bear", "fox", "marmalade", "voltpaw", "simba", "smoke" };
            foreach (var look in new[] { "yarn", "parts" })
            {
                s.Dress(look); for (int i = 0; i < 6; i++) { if (l.id != "en" && i != 5 && (look == "yarn") != (i % 2 == 0)) continue; model.Select(on[i]); s.OpenTab(i); Wait(0.2); s.Snap(Path.Combine(dir, l.id + "-" + look + "-" + i + ".png")); }
                model.set.sounds = true; model.SetSoundEnabled(SoundEffect.roll, false); model.SetSoundEnabled(SoundEffect.fall, false); s.OpenTab(5); s.ScrollPanel(470); Wait(0.2); s.Snap(Path.Combine(dir, l.id + "-" + look + "-sounds.png"));
                if (l.id == "en" && look == "yarn") { model.set.sounds = false; s.OpenTab(5); s.ScrollPanel(470); Wait(0.2); s.Snap(Path.Combine(dir, "en-yarn-sounds-off.png")); }
                model.set.sounds = false; foreach (var k in SoundEffects.All) model.SetSoundEnabled(k, true);
                Studio.Snap(s.Languages(), Path.Combine(dir, l.id + "-picker-" + look + ".png"));
            }
            s.Dress("yarn"); model.Select("frog"); s.OpenTab(0); Wait(0.2); s.Snap(Path.Combine(dir, l.id + "-emoji.png"));
            foreach (var id in new[] { "midnight", "bunny", "lihua" }) using (var i = Still.Image(Style.Builtins.First(x => x.id == id), Act.meow, 0.5f)) i.Save(Path.Combine(dir, l.id + "-says-" + id + ".png"), ImageFormat.Png);
        }
        Check("switches languages while open", bad == null && model.custom.Count == 0, bad); step = "language menu"; var menu = s.Languages(); Check("the picker lists every language", Studio.Count(menu, "language") == Lang.All.Count + 1, Studio.Count(menu, "language")); s.OpenLanguages(true); Wait(0.3); Check("the picker opens", s.LanguagesOpen); Shot(Path.Combine(dir, "picker-screen.png")); s.OpenLanguages(false); Wait(0.3); Check("the picker closes", !s.LanguagesOpen && bad == null, bad); model.Speak("en");
        step = "rodent"; foreach (var id in new[] { "syrian", "fancyrat" }) { model.Select(id); foreach (int i in new[] { 0, 2, 5 }) { s.OpenTab(i); Wait(0.3); s.Snap(Path.Combine(dir, "studio-" + id + "-" + i + ".png")); } } foreach (int i in new[] { 0, 2, 5 }) s.ClickForm(i); Check("every setting of a rodent moves", bad == null, bad); model.Remove(model.Current);
        step = "own styles"; model.Select("fox"); model.Edit(x => x.fur = "3366FF"); model.Add(Style.Surprise()); Wait(0.6); s.Snap(Path.Combine(dir, "studio-own.png"));
        foreach (bool red in new[] { true, false }) { Model.Red = red; Still.AppIcon(Style.Builtins[1], 256).Save(Path.Combine(dir, red ? "icon-yarn.png" : "icon-parts.png")); }
        step = "every setting"; int pressed = 0; foreach (var look in new[] { "parts", "yarn" }) { s.Dress(look); for (int i = 0; i < 6; i++) { model.Edit(x => x.animal = Animal.cat); pressed += s.ClickForm(i); Wait(0.05); } } Check("every setting moves", pressed > 100 && bad == null, pressed + " " + bad); Check("the design is remembered", model.set.look == "yarn"); s.Snap(Path.Combine(dir, "studio-after.png")); Check("own styles appear", model.custom.Count == 2 && bad == null, bad);
        step = "closing"; s.Close(); Wait(0.2); Check("closes", bad == null, bad); File.WriteAllText(Path.Combine(dir, "studio.txt"), log.ToString()); return ok;
    }
}
