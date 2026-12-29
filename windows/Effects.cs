using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

/// Hand-drawn extras around the character: speech bubble, Zzz, hearts, stars, tap marks. Canvas units, y up.
static class Effects
{
    static readonly Color White = Style.Rgb("FAFAF7");
    static readonly FontFamily Bubble = new[] { "Comic Sans MS", "Segoe Print", "Segoe UI Black", "Segoe UI" }.Select(n => { try { return new FontFamily(n); } catch (ArgumentException) { return null; } }).FirstOrDefault(f => f != null) ?? FontFamily.GenericSansSerif;

    /// The hand-written font only knows European letters, and GDI+ doesn't look for others by itself.
    static FontFamily BubbleFor(string s)
    {
        foreach (char c in s ?? "")
        {
            string n = c >= 0x3040 && c < 0x3100 ? "Yu Gothic UI" : c >= 0x2E80 && c < 0xA000 || c >= 0xFF00 && c < 0xFFEF ? (Lang.Now.code.StartsWith("ja") ? "Yu Gothic UI" : "Microsoft YaHei") : c >= 0xAC00 && c < 0xD7B0 ? "Malgun Gothic" : c >= 0x0900 && c < 0x0E00 ? "Nirmala UI" : c >= 0x0E00 && c < 0x0F00 ? "Leelawadee UI" : null;
            if (n == null) continue;
            lock (fonts) { if (!fonts.TryGetValue(n, out var f)) { try { f = new FontFamily(n); } catch (ArgumentException) { f = FontFamily.GenericSansSerif; } fonts[n] = f; } return f; }
        }
        return Bubble;
    }
    static readonly Dictionary<string, FontFamily> fonts = new Dictionary<string, FontFamily>();

    public static bool Active(Animator a, Style s = null) => (a.music && a.act == Act.sit) || s?.animal == Animal.vader || a.burstTime >= 0 || a.toyShow > 0.02f || a.bedShow > 0.02f || a.act == Act.leftPaw || a.act == Act.rightPaw || a.act == Act.bothPaws || a.act == Act.sleep || a.act == Act.meow || a.act == Act.wave || a.act == Act.purr || a.act == Act.fall;

    /// Sets up `g` so that canvas units, y up, land on the picture.
    public static void Setup(Graphics g, int h, float scale, float ox = 0, float oy = 0)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.ResetTransform(); g.TranslateTransform(-ox * scale, h + oy * scale); g.ScaleTransform(scale, -scale);
    }
    static float Sin(double x) => (float)Math.Sin(x);
    static float Cos(double x) => (float)Math.Cos(x);
    static Color Fade(Color c, double k) => Color.FromArgb((int)(c.A * Math.Max(0, Math.Min(1, k))), c);
    static Color Grey(double w, double k) => Fade(Color.FromArgb((int)(w * 255), (int)(w * 255), (int)(w * 255)), k);

    public static void Draw(Graphics g, Animator a, RigFrame f, Style s, bool bones = false)
    {
        float t = a.t, hx = f.head.x, top = f.earTop.y; var accent = Style.Rgb(s.accent);
        if (a.music && a.act == Act.sit) MusicNotes(g, a, f);
        if (a.toyShow > 0.02f) Toys.Draw(g, a);
        if (a.bedShow > 0.02f) Bed(g, a);
        Weapon(g, a, f, s);
        switch (a.act)
        {
            case Act.roll:
            case Act.run:
                if (a.burstTime >= 0 && s.animal != Animal.picture) Landing(g, f, a.burstTime, a.landingSide);
                break;
            case Act.leftPaw: case Act.rightPaw: case Act.bothPaws:
            {
                if (s.animal == Animal.godzilla || s.animal == Animal.vader) break;
                float k = (t - 0.03f) / 0.3f; if (k <= 0 || k >= 1) break;
                double way = Math.Atan2(Math.Sin(a.heading) * 0.42, Math.Cos(a.heading));
                for (int i = -2; i <= 2; i++)
                {
                    double q = way + i * 0.5; float r0 = 9 + 7 * k, r1 = r0 + 7 * (1 - k * 0.6f), ux = Cos(q), uy = Sin(q) * 0.75f;
                    Line(g, new[] { new PointF(f.paw.x + ux * r0, f.paw.y + uy * r0), new PointF(f.paw.x + ux * r1, f.paw.y + uy * r1) }, Grey(0.1, 1 - k), 1.7f, Fade(White, 0.8 * (1 - k)));
                }
                break;
            }
            case Act.sleep when a.nap > 1.2f:
                for (int i = 0; i < 3; i++)
                {
                    float k = ((a.nap - 1.2f) / 2.7f + i / 3f) % 1;
                    Text(g, "Z", hx + 12 + 17 * k + Sin(k * 7) * 2, top + 2 + 36 * k, 9 + 9 * k, Grey(0.15, Math.Min(1, k * 6) * (1 - k)), White, 0.15f);
                }
                break;
            case Act.meow:
            {
                if (s.animal == Animal.godzilla) break;
                float pop = Math.Min(1, t / 0.13f), fade = Math.Max(0, (t - 0.88f) / 0.22f), size = (0.62f + 0.5f * a.loudness) * (pop < 1 ? pop * 1.12f : 1) * (1 - fade * 0.35f), al = 1 - fade;
                if (size <= 0.05f) break;
                string say = s.Call(a.echo);
                float left = Math.Cos(a.heading) > 0.2 ? 1 : -1, w = Math.Max(60, Width(say, 23) + 28), half = w / 2 * size;
                float x = Math.Min(Math.Max(hx + left * 26, half + 4), Rig.CanvasW - half - 4), y = Math.Min(top + 24, Rig.CanvasH - 21);
                var st = g.Save(); g.TranslateTransform(x, y); g.ScaleTransform(size, size);
                foreach (var (dx, dy, r) in new[] { (-left * 14, -24f, 4.2f), (-left * 18, -32f, 2.6f) }) Oval(g, new RectangleF(dx - r, dy - r * 0.85f, 2 * r, 1.7f * r), 2, al);
                g.RotateTransform((Sin(t * 18) * 0.02f + 0.02f) * 57.3f);
                Oval(g, new RectangleF(-w / 2, -17, w, 34), 3, al);
                Text(g, say, 0, 0, 23, Grey(0.04, al), null, 0.03f); g.Restore(st);
                break;
            }
            case Act.wave:
            {
                float k = Math.Min(1, t / 1.2f);
                Heart(g, hx + 20, top - 6 + 26 * k, 8, Fade(Style.Rgb("FF639E"), 1 - k * k), Fade(White, 1 - k * k));
                break;
            }
            case Act.purr:
            {
                for (int i = 0; i < 4; i++)
                {
                    float k = t / 1.5f - i * 0.16f; if (k <= 0 || k >= 1) continue;
                    Heart(g, hx + (i % 2 == 0 ? 1 : -1) * (17 + i * 4) + Sin(k * 8) * 2, top - 8 + 34 * k, 5.5f + i % 3 * 1.6f, Fade(accent, 1 - k * k), Fade(White, 1 - k * k));
                }
                float v = Sin(t * 45);
                foreach (int side in new[] { -1, 1 }) for (int i = 0; i < 2; i++)
                    {
                        float x = 120 + side * ((i == 0 ? 46 : 51) + v), c = x + side * 10 / 3f;
                        using (var p = Round(Grey(0.45, i == 0 ? 0.75 : 0.35), 1.6f)) g.DrawBezier(p, x, 82, c, 89.3f, c, 96.7f, x, 104);
                    }
                break;
            }
            case Act.fall when t > 0.8f: Stars(g, a, f, s, Math.Min(1, (t - 0.8) * 5) * Math.Min(1, Math.Max(0, (2.6 - t) * 4))); break;
        }
        if (bones) Bones(g, f);
    }
    static void Stars(Graphics g, Animator a, RigFrame f, Style s, double fade)
    {
        for (int i = 0; i < 5; i++) { double q = i / 5.0 * 2 * Math.PI + a.t * 4; Star(g, f.head.x + Cos(q) * 23, f.head.y + 27 + Sin(q) * 7, 4.2f - Sin(q), Fade(Style.Rgb(s.accent), fade), Fade(White, fade)); }
    }
    /// The runner is inside its wheel, so then the drawings go behind it...
    public static bool Behind(Animator a) => a.toy == Plaything.wheel && a.toyShow > 0.02f;
    /// ...except the near rim, and the stars after a trip over the top.
    public static void InFront(Graphics g, Animator a, RigFrame f, Style s)
    {
        Toys.DrawWheel(g, a, true);
        if (a.act == Act.play && a.eyes == EyeMode.dizzy) Stars(g, a, f, s, Math.Min(1, (a.t - 7.7) * 5) * Math.Min(1, Math.Max(0, (9.4 - a.t) * 4)));
    }
    /// A rodent's bed: wood shavings that fly up from its hands while it digs and land in a ring in front of it. It sleeps in the middle.
    static void Bed(Graphics g, Animator a)
    {
        float t = a.bedTime, h = a.heading + a.spin, show = a.bedShow, wide = 38 + 10 * a.kin.GetValueOrDefault().length;
        PointF On(V3 v) => new PointF(120 + v.x * Cos(h) - v.y * Sin(h), 58 + (v.x * Sin(h) + v.y * Cos(h)) * 0.42f + v.z * 0.9075f);
        float Any(int i, int k) => M.frac(Sin(i * 12.99 + k * 78.23) * 437.58f);
        var l = new List<(float y, GraphicsPath path, int colour)>();
        for (int i = 0; i < 54; i++)
        {
            float q = (t - (i % 2 == 0 ? 0.4f : 1.7f) - Any(i, 1) * 0.75f) / 0.42f; if (q <= 0) continue;
            float way = M.PI * (1.02f + 0.96f * (i + Any(i, 2)) / 54), up = Any(i, 3), k = Math.Min(1, q); PointF from = On(new V3(24, i % 4 < 2 ? 5 : -5, 4)), to = new PointF(119 + Cos(way) * wide * (0.94f + 0.12f * up), 55 + Sin(way) * 19 + up * 7);
            float x = from.X + (to.X - from.X) * k, y = from.Y + (to.Y - from.Y) * k + 26 * 4 * k * (1 - k) * (0.6f + 0.5f * up), turn = Any(i, 4) * 2 * M.PI + (1 - k) * 7, bend = Any(i, 6) * 1.1f + 0.1f, size = (3 + 2.4f * Any(i, 5)) * show * Math.Min(1, k * 4);
            PointF a1 = new PointF(-size, -size * 0.3f), b1 = new PointF(size, -size * 0.3f), mid = new PointF(size * 0.3f, size * bend); var p = new GraphicsPath();
            p.AddBezier(a1, new PointF(a1.X + (mid.X - a1.X) * 2 / 3, a1.Y + (mid.Y - a1.Y) * 2 / 3), new PointF(b1.X + (mid.X - b1.X) * 2 / 3, b1.Y + (mid.Y - b1.Y) * 2 / 3), b1);
            using (var m = new Matrix()) { m.Translate(x, y); m.Rotate(turn * 57.29578f); p.Transform(m); } l.Add((y, p, i % 3));
        }
        double fade = Math.Min(1, show * 1.5); var wood = new[] { "EBCF9B", "DDB676", "CF9F5B" };
        foreach (var (_, p, c) in l.OrderByDescending(x => x.y)) using (p) { using (var n = Round(Fade(White, fade), 4.6f)) g.DrawPath(n, p); using (var n = Round(Fade(Style.Rgb(wood[c]), fade), 2.7f)) g.DrawPath(n, p); }
    }
    public static void Bones(Graphics g, RigFrame f)
    {
        var cols = new[] { "E8536B", "4FB3E0", "E8536B", "4FB3E0", "9A6BE8", "E5B437", "62D08C", "62D08C" };
        for (int i = 0; i < f.bones.Count; i++)
        {
            var col = Style.Rgb(cols[i % 8]); var pts = f.bones[i].Select(p => new PointF(p.x, p.y)).ToArray();
            Line(g, pts, col, 1.3f, null);
            using (var p = new Pen(col, 0.7f)) foreach (var q in pts) { g.FillEllipse(Brushes.White, q.X - 1.5f, q.Y - 1.5f, 3, 3); g.DrawEllipse(p, q.X - 1.5f, q.Y - 1.5f, 3, 3); }
        }
    }

    // Fan three marks out from the front foot and two from the back. Draw the dots
    // separately from the stems so the marks read the same at cursor size on both platforms.
    static void Landing(Graphics g, RigFrame f, float age, float front)
    {
        float k = M.clamp01(age / 0.34f), travel = 1 - (1 - k) * (1 - k) * (1 - k);
        float fade = 1 - M.smooth((k - 0.48f) / 0.52f);
        float pop = (0.38f + 0.62f * M.smooth(k / 0.21f)) * (0.65f + 0.35f * fade);
        var yellow = Fade(Color.Gold, fade); var ink = Fade(Style.Rgb("553317"), fade);
        using (var mark = new GraphicsPath())
        {
            mark.AddBezier(-1.6f, -1, -2, 3, -4.6f, 10, 0, 10);
            mark.AddBezier(0, 10, 4.6f, 10, 2, 3, 1.6f, -1);
            mark.CloseFigure(); mark.AddEllipse(-2.2f, -8, 4.4f, 4.4f);
            void Bang(float side, float dx, float dy, float tilt, float size)
            {
                var foot = side < 0 ? f.leftFoot : f.rightFoot;
                var state = g.Save();
                // A far paw projects higher on screen. Keep its marks below the muzzle.
                g.TranslateTransform(foot.x + side * (7 + dx * travel), Math.Min(foot.y, Rig.OriginY) - 4 + dy * travel);
                g.RotateTransform(-side * tilt * 57.3f); g.ScaleTransform(size * pop, size * pop);
                Shape(g, mark, yellow, ink);
                g.Restore(state);
            }
            Bang(front, 22, 26, 0.38f, 1.13f);
            Bang(front, 34, 9, 0.8f, 0.94f);
            Bang(front, 23, -10, 1.16f, 0.76f);
            Bang(-front, 20, 22, 0.48f, 1.03f);
            Bang(-front, 30, -2, 1.02f, 0.87f);
        }
    }

    // In-canvas beam and blade effects are attached to projected rig joints.
    static void Weapon(Graphics g, Animator a, RigFrame f, Style s)
    {
        if (s.animal != Animal.godzilla && s.animal != Animal.vader) return;
        bool attack = a.act == Act.leftPaw || a.act == Act.rightPaw || a.act == Act.bothPaws;
        float x = f.attackBase.x, y = f.attackBase.y, t = a.t, dx, dy, length, width, alpha = 1;
        if (s.animal == Animal.godzilla)
        {
            if (!attack && a.act != Act.meow) return;
            float duration = a.act == Act.meow ? 1.1f : 0.42f;
            alpha = Math.Min(1, t / 0.08f) * Math.Min(1, Math.Max(0, duration - t) / 0.10f);
            if (alpha <= 0) return;
            float norm = Math.Max(0.08f, (float)Math.Sqrt(f.attackDir.x * f.attackDir.x + f.attackDir.y * f.attackDir.y));
            dx = f.attackDir.x / norm; dy = f.attackDir.y / norm; length = 85 * Math.Min(1, t / 0.11f); width = 8 + Sin(t * 35) * 1.3f;
        }
        else
        {
            if (a.act == Act.sleep && t > 0.5f) return;
            float sign = Cos(a.heading) > 0 ? 1 : -1, phase = attack ? Math.Min(1, t / 0.42f) : 0;
            double angle = Math.PI / 2 - sign * (0.30 + (attack ? Math.Sin(phase * Math.PI) * 1.9 : 0));
            dx = Cos(angle); dy = Sin(angle); length = 49; width = 3.6f;
        }
        if (dx > 0.001f) length = Math.Min(length, (Rig.CanvasW - 10 - x) / dx);
        if (dx < -0.001f) length = Math.Min(length, (10 - x) / dx);
        if (dy > 0.001f) length = Math.Min(length, (Rig.CanvasH - 10 - y) / dy);
        if (dy < -0.001f) length = Math.Min(length, (10 - y) / dy);
        if (length <= 1) return;
        var points = new[] { new PointF(x, y), new PointF(x + dx * length, y + dy * length) };
        var color = Style.Rgb(s.accent);
        Line(g, points, Fade(color, alpha * 0.18), width * 3.6f, null);
        Line(g, points, Fade(color, alpha * 0.58), width * 1.9f, null);
        Line(g, points, Fade(color, alpha), width, null);
        Line(g, points, Fade(Color.White, alpha), width * 0.44f, null);
    }

    static void MusicNotes(Graphics g, Animator a, RigFrame f)
    {
        var pink = Style.Rgb("FF80B5");
        var lilac = Style.Rgb("B299FF");
        int count = Math.Max(1, a.band + 1);
        for (int i = 0; i < count; i++)
        {
            float k = (a.time * (0.38f + 0.11f * a.band) + i / (float)count) % 1;
            float side = i % 2 == 0 ? 1 : -1;
            float x = f.head.x + side * (36 + 14 * k + 4 * Sin(k * 7 + i));
            float y = Math.Min(202, f.head.y + 52 * k - 4);
            float alpha = Math.Min(1, Math.Min(k, 1 - k) * 6);
            var color = Fade(i % 2 == 0 ? pink : lilac, alpha);
            var halo = Fade(White, alpha);
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.RotateTransform(side * (14 + 12 * Sin(k * 6)));
            float size = 0.82f + 0.085f * a.band;
            g.ScaleTransform(size, size);
            Line(g, new[] { new PointF(0, 0), new PointF(0, 9), new PointF(4, 7) }, color, 2.2f, halo);
            using (var dot = new GraphicsPath()) { dot.AddEllipse(-5, -2, 6, 4.8f); Shape(g, dot, color, halo); }
            g.Restore(state);
        }
        if (a.band == 4)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float x = f.head.x + side * 39, y = f.head.y - 18 + 5 * Sin(a.beatPhase * 4);
                Line(g, new[] { new PointF(x + side * 3, y + 8), new PointF(x - side * 3, y), new PointF(x + side * 3, y), new PointF(x - side * 3, y - 9) }, Style.Rgb("FFAD32"), 3, White);
            }
        }
    }

    static Pen Round(Color c, float w) => new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    static void Line(Graphics g, PointF[] p, Color c, float w, Color? halo)
    {
        if (halo is Color h) using (var q = Round(h, w + 2.4f)) g.DrawLines(q, p);
        using (var q = Round(c, w)) g.DrawLines(q, p);
    }
    static void Oval(Graphics g, RectangleF r, float w, float al)
    {
        using (var b = new SolidBrush(Fade(Color.White, al))) g.FillEllipse(b, r);
        using (var p = new Pen(Grey(0.04, al), w)) g.DrawEllipse(p, r);
        if (r.Width > 30) using (var p = new Pen(Grey(0.04, al), w * 0.55f)) { var q = r; q.Inflate(0.6f, -1); q.Offset(1.1f, -0.8f); g.DrawEllipse(p, q); }
    }
    static float Width(string s, float size) { using (var p = new GraphicsPath()) { p.AddString(s, BubbleFor(s), (int)FontStyle.Bold, size, new PointF(0, 0), StringFormat.GenericTypographic); return p.GetBounds().Width; } }
    static void Text(Graphics g, string s, float x, float y, float size, Color c, Color? halo, float tilt)
    {
        if (string.IsNullOrEmpty(s) || c.A == 0) return;
        using (var p = new GraphicsPath())
        {
            p.AddString(s, BubbleFor(s), (int)FontStyle.Bold, size, new PointF(0, 0), StringFormat.GenericTypographic);
            var b = p.GetBounds(); var st = g.Save();
            g.TranslateTransform(x, y); g.RotateTransform(tilt * 57.3f); g.ScaleTransform(1, -1); g.TranslateTransform(-b.X - b.Width / 2, -b.Y - b.Height / 2);
            if (halo is Color h) using (var q = Round(Fade(h, c.A / 255.0 * 0.9), size * 0.2f)) g.DrawPath(q, p);
            using (var q = new SolidBrush(c)) g.FillPath(q, p);
            g.Restore(st);
        }
    }
    static void Shape(Graphics g, GraphicsPath p, Color c, Color halo) { using (var q = Round(halo, 2.4f)) g.DrawPath(q, p); using (var b = new SolidBrush(c)) g.FillPath(b, p); }
    static void Heart(Graphics g, float x, float y, float r, Color c, Color halo)
    {
        PointF Q(float a, float b) => new PointF(x + a * r, y + b * r);
        using (var p = new GraphicsPath()) { p.AddBezier(Q(0, -0.9f), Q(-1.5f, 0.1f), Q(-0.8f, 1.25f), Q(0, 0.5f)); p.AddBezier(Q(0, 0.5f), Q(0.8f, 1.25f), Q(1.5f, 0.1f), Q(0, -0.9f)); p.CloseFigure(); Shape(g, p, c, halo); }
    }
    static void Star(Graphics g, float x, float y, float r, Color c, Color halo)
    {
        using (var p = new GraphicsPath())
        {
            p.AddPolygon(Enumerable.Range(0, 10).Select(i => { double q = i / 10.0 * 2 * Math.PI + Math.PI / 2; float k = i % 2 == 0 ? r : r * 0.48f; return new PointF(x + Cos(q) * k, y + Sin(q) * k); }).ToArray());
            Shape(g, p, c, halo);
        }
    }
}
