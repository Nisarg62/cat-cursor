using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Skin = global::Style;

/// Shared DwmFlush-paced ticker so tray menu animations run at the monitor's native
/// refresh rate (60/120/144/165+ Hz) without WM_TIMER's 15.6 ms ceiling.
static class DisplaySync
{
    static readonly object gate = new object();
    static readonly List<Entry> list = new List<Entry>();
    static readonly ManualResetEventSlim wake = new ManualResetEventSlim(false);
    static Thread thread;

    sealed class Entry { public Control host; public Action tick; public volatile bool queued; }

    public static object Subscribe(Control host, Action tick)
    {
        var e = new Entry { host = host, tick = tick };
        lock (gate)
        {
            if (thread == null) { thread = new Thread(Run) { IsBackground = true, Name = "tray vsync" }; thread.Start(); }
            if (!list.Contains(e)) list.Add(e);
            wake.Set();
        }
        return e;
    }

    public static void Unsubscribe(object token)
    {
        if (!(token is Entry e)) return;
        lock (gate) { list.Remove(e); if (list.Count == 0) wake.Reset(); }
    }

    static void Run()
    {
        while (true)
        {
            wake.Wait();
            Entry[] snap;
            lock (gate) { snap = list.ToArray(); if (snap.Length == 0) { wake.Reset(); continue; } }
            if (Native.DwmFlush() != 0) Thread.Sleep(8);
            foreach (var e in snap)
            {
                if (e.queued || e.host == null || e.host.IsDisposed || !e.host.IsHandleCreated) continue;
                e.queued = true;
                try { e.host.BeginInvoke((Action)(() => { try { if (!e.host.IsDisposed) e.tick(); } finally { e.queued = false; } })); }
                catch (InvalidOperationException) { e.queued = false; }
            }
        }
    }
}

/// Colours and typography matching the Studio window's active look (yarn or parts).
sealed class CatMenuTheme
{
    public readonly bool yarn;
    public readonly Color card, accent, ink, text, soft, border, divider, checkedTint, disabled, accentDark, track, thumb;
    public readonly Font font, boldFont;

    static string cachedKey; static CatMenuTheme cached;
    public static CatMenuTheme For(Model model)
    {
        bool yarn = model.set.look != "parts";
        string key = yarn + "|" + Lang.Font;
        if (cached != null && cachedKey == key) return cached;
        cachedKey = key;
        return cached = new CatMenuTheme(yarn);
    }

    CatMenuTheme(bool yarn)
    {
        this.yarn = yarn;
        card = Skin.Rgb(yarn ? "FBF1E6" : "FFFAEC");
        accent = Skin.Rgb(yarn ? "C23A54" : "E5B437");
        accentDark = Skin.Rgb(yarn ? "8E2239" : "B58516");
        ink = Skin.Rgb(yarn ? "FFFFFF" : "111111");
        text = Skin.Rgb(yarn ? "1E1617" : "1F1B12");
        soft = Skin.Rgb(yarn ? "7B4349" : "6E5A2B");
        border = Color.FromArgb(yarn ? 56 : 64, soft);
        divider = Skin.Rgb(yarn ? "E6D3C9" : "E6D9B5");
        checkedTint = Color.FromArgb(yarn ? 32 : 48, accent);
        disabled = Color.FromArgb(115, text);
        track = Color.FromArgb(18, 0, 0, 0);
        thumb = Color.FromArgb(72, soft);
        bool cjk = Lang.Now.code.StartsWith("ja") || Lang.Now.code.StartsWith("zh") || Lang.Now.code.StartsWith("ko");
        font = PickFont(cjk ? Lang.Font : "Segoe UI Semibold, " + Lang.Font, 9.5f);
        boldFont = PickFont(Lang.Font, 9.5f, FontStyle.Bold);
    }

    static Font PickFont(string list, float size, FontStyle style = FontStyle.Regular)
    {
        foreach (var raw in (list ?? "Segoe UI").Split(','))
        {
            string name = raw.Trim();
            if (name == "") continue;
            try
            {
                var f = new Font(name, size, style, GraphicsUnit.Point);
                if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
                f.Dispose();
            }
            catch (ArgumentException) { }
        }
        return new Font(SystemFonts.MenuFont.FontFamily, size, style, GraphicsUnit.Point);
    }
}

sealed class CatColorTable : ProfessionalColorTable
{
    readonly CatMenuTheme t;
    public CatColorTable(CatMenuTheme theme) { t = theme; UseSystemColors = false; }
    public override Color MenuBorder => t.border;
    public override Color MenuItemBorder => Color.Transparent;
    public override Color MenuItemSelected => t.accent;
    public override Color MenuItemSelectedGradientBegin => t.accent;
    public override Color MenuItemSelectedGradientEnd => t.accent;
    public override Color MenuStripGradientBegin => t.card;
    public override Color MenuStripGradientEnd => t.card;
    public override Color ToolStripDropDownBackground => t.card;
    public override Color ImageMarginGradientBegin => t.card;
    public override Color ImageMarginGradientMiddle => t.card;
    public override Color ImageMarginGradientEnd => t.card;
    public override Color SeparatorDark => t.divider;
    public override Color SeparatorLight => Color.Transparent;
}

/// Renders the tray context menu and its submenus with smooth gliding pill highlights and centered text.
sealed class CatMenuRenderer : ToolStripProfessionalRenderer
{
    readonly CatMenuTheme t;
    ToolStripDropDownMenu owner;
    object syncToken;
    float pillY, pillH, pillAlpha;
    float targetY, targetH, targetAlpha;
    bool initialized;
    long fadeStart, lastTick;
    bool fading;

    static readonly PropertyInfo DoubleBuf = typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);
    static double Since(long start) => (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;

    public CatMenuTheme Theme => t;

    public CatMenuRenderer(CatMenuTheme theme) : base(new CatColorTable(theme))
    {
        t = theme;
        RoundedEdges = true;
    }

    public void Attach(ToolStripDropDownMenu menu)
    {
        if (owner == menu) return;
        Detach();
        owner = menu;
        try { DoubleBuf?.SetValue(menu, true, null); } catch { }
        menu.Opened += OnMenuOpened;
        menu.Closed += OnMenuClosed;
        menu.MouseMove += OnMenuMouseMove;
        menu.MouseLeave += OnMenuMouseLeave;
        menu.Disposed += OnMenuDisposed;
    }

    public void Detach()
    {
        StopSync();
        fading = false;
        if (owner == null) return;
        owner.Opened -= OnMenuOpened;
        owner.Closed -= OnMenuClosed;
        owner.MouseMove -= OnMenuMouseMove;
        owner.MouseLeave -= OnMenuMouseLeave;
        owner.Disposed -= OnMenuDisposed;
        foreach (ToolStripItem it in owner.Items)
            if (it is ToolStripMenuItem mi) mi.MouseEnter -= OnItemEnter;
        owner = null;
    }

    void OnMenuOpened(object s, EventArgs e)
    {
        Overlay.ForceRaise = true;
        if (owner == null) return;
        initialized = false;
        pillAlpha = targetAlpha = 0f;
        HookItems(owner);
        StartFade();
    }
    void OnMenuClosed(object s, EventArgs e) { StopSync(); fading = false; }
    void OnMenuMouseMove(object s, MouseEventArgs e) => UpdateTarget();
    void OnMenuMouseLeave(object s, EventArgs e) { targetAlpha = 0f; EnsureTimer(); }
    void OnMenuDisposed(object s, EventArgs e) => Detach();

    void HookItems(ToolStripDropDownMenu menu)
    {
        foreach (ToolStripItem it in menu.Items)
        {
            if (!(it is ToolStripMenuItem mi)) continue;
            mi.MouseEnter -= OnItemEnter;
            mi.MouseEnter += OnItemEnter;
        }
    }

    void OnItemEnter(object sender, EventArgs e) => UpdateTarget();

    void StartFade()
    {
        if (owner == null || owner.IsDisposed) return;
        fading = true;
        fadeStart = lastTick = Stopwatch.GetTimestamp();
        try { owner.Opacity = 0.0; } catch (InvalidOperationException) { fading = false; }
        EnsureTimer();
    }

    void EnsureTimer()
    {
        if (syncToken == null && owner != null && !owner.IsDisposed)
        {
            lastTick = Stopwatch.GetTimestamp();
            syncToken = DisplaySync.Subscribe(owner, OnTick);
        }
    }

    void StopSync()
    {
        if (syncToken != null) { DisplaySync.Unsubscribe(syncToken); syncToken = null; }
    }

    void UpdateTarget()
    {
        if (owner == null || owner.IsDisposed) return;
        ToolStripMenuItem sel = null;
        foreach (ToolStripItem it in owner.Items)
            if (it is ToolStripMenuItem mi && mi.Selected && mi.Enabled) { sel = mi; break; }
        if (sel != null)
        {
            targetY = sel.Bounds.Y + 2f;
            targetH = Math.Max(4f, sel.Bounds.Height - 4f);
            targetAlpha = 1f;
            if (!initialized) { pillY = targetY; pillH = targetH; initialized = true; }
        }
        else targetAlpha = 0f;
        EnsureTimer();
    }

    void OnTick()
    {
        if (owner == null || owner.IsDisposed) { StopSync(); return; }
        float dt = Math.Max(0.001f, Math.Min(0.05f, (float)Since(lastTick)));
        lastTick = Stopwatch.GetTimestamp();
        bool busy = false;
        if (fading)
        {
            double p = Math.Min(1.0, Since(fadeStart) / 0.16);
            double eased = 1.0 - Math.Pow(1.0 - p, 3.0);
            try { owner.Opacity = eased; } catch (InvalidOperationException) { fading = false; }
            if (p >= 1.0) fading = false; else busy = true;
        }
        float k = 1f - (float)Math.Exp(-26.0 * dt);
        float dy = targetY - pillY, dh = targetH - pillH, da = targetAlpha - pillAlpha;
        if (Math.Abs(dy) > 0.25f || Math.Abs(dh) > 0.25f || Math.Abs(da) > 0.012f)
        {
            pillY += dy * k; pillH += dh * k; pillAlpha += da * k;
            busy = true;
            owner.Invalidate(true);
        }
        else
        {
            pillY = targetY; pillH = targetH; pillAlpha = targetAlpha;
            if (pillAlpha <= 0.01f) initialized = false;
            owner.Invalidate(true);
        }
        if (!busy) StopSync();
    }

    internal static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    internal static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    internal static void DrawTick(Graphics g, RectangleF r, Color color, float width)
    {
        using (var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, new[] {
                new PointF(r.X + r.Width * 0.27f, r.Y + r.Height * 0.52f),
                new PointF(r.X + r.Width * 0.44f, r.Y + r.Height * 0.69f),
                new PointF(r.X + r.Width * 0.74f, r.Y + r.Height * 0.34f)
            });
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        var g = e.Graphics;
        using (var b = new SolidBrush(t.card))
            g.FillRectangle(b, e.AffectedBounds);

        // Draw the gliding pill highlight using the full menu client width so it is never clipped.
        if (owner == e.ToolStrip && pillAlpha > 0.01f && pillH > 2f)
        {
            Smooth(g);
            float padX = 7f;
            float fullW = owner.ClientSize.Width;
            var r = new RectangleF(padX, (float)Math.Round(pillY), Math.Max(0f, fullW - padX * 2f), (float)Math.Round(pillH));
            int a = Math.Max(0, Math.Min(255, (int)Math.Round(pillAlpha * 255f)));
            using (var path = RoundRect(r, Math.Min(9f, r.Height * 0.34f)))
            using (var b = new SolidBrush(Color.FromArgb(a, t.accent)))
                g.FillPath(b, path);
        }
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var g = e.Graphics;
        Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, e.AffectedBounds.Width - 1f, e.AffectedBounds.Height - 1f);
        float radius = TrayMenu.HasDwmRounding ? 8f : 0f;
        using (var p = RoundRect(r, radius))
        using (var pen = new Pen(t.border, 1f))
            g.DrawPath(pen, p);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        // Leave transparent so the gliding pill painted in OnRenderToolStripBackground shows continuously.
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (owner == e.ToolStrip) return;
        var item = e.Item as ToolStripMenuItem;
        if (item == null || !item.Selected || !item.Enabled) return;
        var g = e.Graphics;
        Smooth(g);
        float w = Math.Max(0f, item.Owner.ClientSize.Width - item.Bounds.X * 2f - 4f);
        var r = new RectangleF(3f, 2f, w, item.Height - 4f);
        using (var path = RoundRect(r, Math.Min(9f, r.Height * 0.34f)))
        using (var b = new SolidBrush(t.accent))
            g.FillPath(b, path);
    }

    bool IsLit(ToolStripItem item)
    {
        if (owner != item.Owner) return item.Selected && item.Enabled;
        if (pillAlpha < 0.52f || !item.Enabled) return false;
        float itemMid = item.Bounds.Y + item.Bounds.Height * 0.5f;
        float pillMid = pillY + pillH * 0.5f;
        return Math.Abs(itemMid - pillMid) < item.Bounds.Height * 0.42f;
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        if (e.Item.Image != null) return;
        var g = e.Graphics;
        Smooth(g);
        bool hover = IsLit(e.Item);
        float s = Math.Min(16f, Math.Max(12f, e.ImageRectangle.Height - 2f));
        float x = e.ImageRectangle.X + (e.ImageRectangle.Width - s) / 2f;
        float y = (e.Item.Height - s) / 2f;
        using (var fill = new SolidBrush(hover ? t.ink : t.accent))
            g.FillEllipse(fill, x, y, s, s);
        DrawTick(g, new RectangleF(x, y, s, s), hover ? t.accent : t.ink, Math.Max(1.6f, s * 0.13f));
    }

    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
    {
        if (e.Image == null) return;
        var g = e.Graphics;
        Smooth(g);
        var r = new Rectangle(e.ImageRectangle.X, (e.Item.Height - e.ImageRectangle.Height) / 2, e.ImageRectangle.Width, e.ImageRectangle.Height);
        if (!e.Item.Enabled)
        {
            var cm = new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.45f };
            using (var attr = new System.Drawing.Imaging.ImageAttributes())
            {
                attr.SetColorMatrix(cm);
                g.DrawImage(e.Image, r, 0, 0, e.Image.Width, e.Image.Height, GraphicsUnit.Pixel, attr);
            }
            return;
        }
        g.DrawImage(e.Image, r);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        var g = e.Graphics;
        int y = e.Item.Height / 2;
        using (var pen = new Pen(t.divider, 1f))
            g.DrawLine(pen, 14, y, e.Item.Width - 14, y);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        var g = e.Graphics;
        Smooth(g);
        bool hover = IsLit(e.Item);
        Color c = !e.Item.Enabled ? t.disabled : hover ? t.ink : t.soft;
        float d = 3.5f;
        float rightEdge = (owner != null ? owner.ClientSize.Width - e.Item.Bounds.X - 24f : e.Item.Width - 24f);
        float cx = Math.Min(e.ArrowRectangle.X + e.ArrowRectangle.Width * 0.25f - 4f, rightEdge);
        float cy = e.Item.Height * 0.5f;
        using (var pen = new Pen(c, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, new[] { new PointF(cx - d * 0.5f, cy - d), new PointF(cx + d * 0.5f, cy), new PointF(cx - d * 0.5f, cy + d) });
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        bool hover = IsLit(e.Item);
        bool isShortcut = e.Item is ToolStripMenuItem mi && !string.IsNullOrEmpty(mi.ShortcutKeyDisplayString) && e.Text == mi.ShortcutKeyDisplayString;
        if (!e.Item.Enabled) e.TextColor = t.disabled;
        else if (hover) e.TextColor = isShortcut ? Color.FromArgb(220, t.ink) : t.ink;
        else if (isShortcut) e.TextColor = t.soft;
        else e.TextColor = t.text;
        e.TextFont = e.Item is ToolStripMenuItem item && item.Checked && !isShortcut ? t.boldFont : t.font;
        var rect = e.TextRectangle;
        rect.Y = 0;
        rect.Height = e.Item.Height;
        if (!isShortcut) rect.X += 2;
        else rect.X -= 4;
        e.TextRectangle = rect;
        e.TextFormat = (e.TextFormat & ~(TextFormatFlags.Top | TextFormatFlags.Bottom)) | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        base.OnRenderItemText(e);
    }
}

/// Compact, mouse-wheel-scrollable style list with smooth gliding highlight and scroll animation.
sealed class StylePickerPanel : Control
{
    sealed class Entry { public string id, title; public Bitmap thumb; public bool active; }
    readonly List<Entry> entries = new List<Entry>();
    readonly CatMenuTheme t;
    readonly Action<string> onPick;
    object syncToken;
    const int RowH = 36, ThumbPx = 28, PadX = 6, PadY = 6, BarW = 10, MaxVisible = 9;
    float scrollY, targetScrollY, pillContentY, targetPillContentY, pillAlpha, targetPillAlpha;
    long introStart, lastTick; bool introActive;
    int hover = -1; bool dragging, pillInit; int dragOffset;
    static double Since(long start) => (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;

    int ContentH => entries.Count * RowH + PadY * 2;
    int MaxScroll => Math.Max(0, ContentH - Height);
    bool NeedsScroll => ContentH > Height;

    public StylePickerPanel(Model model, CatMenuTheme theme, Action<string> pick)
    {
        t = theme; onPick = pick;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = t.card;
        Cursor = Cursors.Hand;

        int maxText = 110;
        foreach (var s in model.All)
        {
            entries.Add(new Entry { id = s.id, title = s.Title, thumb = Studio.ThumbPicture(s, 56), active = s.id == model.Current.id });
            var sz = TextRenderer.MeasureText(s.Title, t.boldFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            maxText = Math.Max(maxText, sz.Width);
        }
        int visible = Math.Min(Math.Max(1, entries.Count), MaxVisible);
        int width = PadX * 2 + 8 + ThumbPx + 10 + maxText + 18 + (entries.Count > MaxVisible ? BarW + 4 : 0);
        Size = new Size(Math.Max(190, Math.Min(280, width)), visible * RowH + PadY * 2);
        ScrollToSelected(false);
    }

    public void PlayIntro()
    {
        introActive = true;
        introStart = lastTick = Stopwatch.GetTimestamp();
        hover = -1; pillAlpha = targetPillAlpha = 0f; pillInit = false;
        EnsureTimer();
    }

    void EnsureTimer()
    {
        if (syncToken == null && !IsDisposed) { lastTick = Stopwatch.GetTimestamp(); syncToken = DisplaySync.Subscribe(this, OnTick); }
    }

    void StopSync()
    {
        if (syncToken != null) { DisplaySync.Unsubscribe(syncToken); syncToken = null; }
    }

    void OnTick()
    {
        if (IsDisposed) { StopSync(); return; }
        float dt = Math.Max(0.001f, Math.Min(0.05f, (float)Since(lastTick)));
        lastTick = Stopwatch.GetTimestamp();
        bool busy = false;

        if (introActive)
        {
            if (Since(introStart) >= 0.30) introActive = false;
            else busy = true;
        }

        float ks = 1f - (float)Math.Exp(-20.0 * dt);
        float ds = targetScrollY - scrollY;
        if (Math.Abs(ds) > 0.3f) { scrollY += ds * ks; busy = true; }
        else scrollY = targetScrollY;

        float kp = 1f - (float)Math.Exp(-28.0 * dt);
        float dy = targetPillContentY - pillContentY, da = targetPillAlpha - pillAlpha;
        if (Math.Abs(dy) > 0.25f || Math.Abs(da) > 0.012f) { pillContentY += dy * kp; pillAlpha += da * kp; busy = true; }
        else { pillContentY = targetPillContentY; pillAlpha = targetPillAlpha; if (pillAlpha <= 0.01f) pillInit = false; }

        Invalidate();
        if (!busy) StopSync();
    }

    public void ScrollToSelected(bool animate = false)
    {
        int idx = entries.FindIndex(x => x.active);
        if (idx < 0) return;
        int top = PadY + idx * RowH, bot = top + RowH;
        float goal = targetScrollY;
        if (top < goal) goal = Math.Max(0, top - PadY);
        else if (bot > goal + Height) goal = Math.Min(MaxScroll, bot - Height + PadY);
        else if (goal == 0 && idx > MaxVisible / 2) goal = Math.Min(MaxScroll, Math.Max(0, top - Height / 2 + RowH / 2));
        targetScrollY = goal;
        if (!animate) scrollY = goal; else EnsureTimer();
        Invalidate();
    }

    Rectangle ThumbRect()
    {
        if (!NeedsScroll) return Rectangle.Empty;
        int trackH = Height - PadY * 2;
        int th = Math.Max(28, (int)Math.Round(trackH * (Height / (float)ContentH)));
        int ty = PadY + (MaxScroll == 0 ? 0 : (int)Math.Round((trackH - th) * (scrollY / Math.Max(1f, MaxScroll))));
        return new Rectangle(Width - BarW + 1, ty, 5, th);
    }

    int RowAt(Point p)
    {
        if (NeedsScroll && p.X >= Width - BarW - 2) return -1;
        int i = (int)Math.Floor((p.Y + scrollY - PadY) / RowH);
        return i >= 0 && i < entries.Count ? i : -1;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (NeedsScroll)
        {
            targetScrollY = Math.Max(0, Math.Min(MaxScroll, targetScrollY - Math.Sign(e.Delta) * RowH * 2));
            hover = RowAt(e.Location);
            UpdatePillTarget();
            EnsureTimer();
        }
        base.OnMouseWheel(e);
    }

    void UpdatePillTarget()
    {
        if (hover >= 0 && hover < entries.Count)
        {
            targetPillContentY = PadY + hover * RowH + 2f;
            targetPillAlpha = 1f;
            if (!pillInit) { pillContentY = targetPillContentY; pillInit = true; }
        }
        else targetPillAlpha = 0f;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging && NeedsScroll)
        {
            int trackH = Height - PadY * 2, th = ThumbRect().Height;
            float f = Math.Max(0, Math.Min(1, (e.Y - dragOffset - PadY) / (float)Math.Max(1, trackH - th)));
            scrollY = targetScrollY = f * MaxScroll;
            Invalidate();
            return;
        }
        int next = RowAt(e.Location);
        if (next != hover) { hover = next; UpdatePillTarget(); EnsureTimer(); }
        Cursor = (NeedsScroll && e.X >= Width - BarW - 2) ? Cursors.Default : Cursors.Hand;
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hover != -1) { hover = -1; UpdatePillTarget(); EnsureTimer(); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (NeedsScroll && e.X >= Width - BarW - 2)
        {
            var th = ThumbRect();
            if (th.Contains(e.Location)) { dragging = true; dragOffset = e.Y - th.Y; Capture = true; }
            else
            {
                int trackH = Height - PadY * 2;
                float f = Math.Max(0, Math.Min(1, (e.Y - PadY - th.Height / 2f) / Math.Max(1, trackH - th.Height)));
                targetScrollY = f * MaxScroll;
                EnsureTimer();
            }
            return;
        }
        int idx = RowAt(e.Location);
        if (idx >= 0) onPick(entries[idx].id);
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e) { if (dragging) { dragging = false; Capture = false; } base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        CatMenuRenderer.Smooth(g);
        g.Clear(t.card);
        int rightPad = PadX + (NeedsScroll ? BarW + 2 : 0);
        float sy = (float)Math.Round(scrollY);

        // Active pet subtle background tint.
        for (int i = 0; i < entries.Count; i++)
        {
            if (!entries[i].active) continue;
            float y = PadY + i * RowH - sy;
            if (y + RowH < 0 || y > Height) continue;
            var pill = new RectangleF(PadX, y + 2, Width - PadX - rightPad, RowH - 4);
            using (var path = CatMenuRenderer.RoundRect(pill, 9f))
            using (var fill = new SolidBrush(t.checkedTint))
                g.FillPath(fill, path);
        }

        // Gliding hover pill in content space, snapped to whole pixels so scrolling never tears.
        float screenPillY = (float)Math.Round(pillContentY - sy);
        if (pillAlpha > 0.01f)
        {
            var pill = new RectangleF(PadX, screenPillY, Width - PadX - rightPad, RowH - 4);
            int a = Math.Max(0, Math.Min(255, (int)Math.Round(pillAlpha * 255f)));
            using (var path = CatMenuRenderer.RoundRect(pill, 9f))
            using (var fill = new SolidBrush(Color.FromArgb(a, t.accent)))
                g.FillPath(fill, path);
        }

        double elapsed = introActive ? Since(introStart) : 1.0;
        int visIndex = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            float y = PadY + i * RowH - sy;
            if (y + RowH < 0 || y > Height) continue;
            float shift = 0f;
            if (introActive)
            {
                double p = Math.Max(0.0, Math.Min(1.0, (elapsed - visIndex * 0.018) / 0.16));
                double eased = 1.0 - Math.Pow(1.0 - p, 3.0);
                shift = (float)((1.0 - eased) * 12.0);
                visIndex++;
            }
            var en = entries[i];
            float rowCenter = y + RowH * 0.5f;
            float dist = Math.Abs((y + 2f) - screenPillY);
            bool lit = pillAlpha > 0.55f && dist < RowH * 0.4f;
            var imgRect = new Rectangle((int)Math.Round(PadX + 8 + shift), (int)Math.Round(rowCenter - ThumbPx / 2f), ThumbPx, ThumbPx);
            g.DrawImage(en.thumb, imgRect);
            if (en.active)
            {
                float bs = 12f;
                var badge = new RectangleF(imgRect.Right - bs + 2f, imgRect.Bottom - bs + 2f, bs, bs);
                using (var rim = new SolidBrush(lit ? t.accent : t.card))
                    g.FillEllipse(rim, badge.X - 1.2f, badge.Y - 1.2f, badge.Width + 2.4f, badge.Height + 2.4f);
                using (var fill = new SolidBrush(lit ? t.ink : t.accent))
                    g.FillEllipse(fill, badge);
                CatMenuRenderer.DrawTick(g, badge, lit ? t.accent : t.ink, 1.6f);
            }
            var txtRect = new Rectangle(imgRect.Right + 10, (int)Math.Round(y), Width - rightPad - imgRect.Right - 14, RowH);
            TextRenderer.DrawText(g, en.title, en.active ? t.boldFont : t.font, txtRect, lit ? t.ink : t.text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        if (NeedsScroll)
        {
            var th = ThumbRect();
            using (var path = CatMenuRenderer.RoundRect(th, 2.5f))
            using (var fill = new SolidBrush(t.thumb))
                g.FillPath(fill, path);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { StopSync(); foreach (var en in entries) en.thumb?.Dispose(); entries.Clear(); }
        base.Dispose(disposing);
    }
}

/// Applies Cat Cursor's theme, spacing, icons, animations, and Windows 11 rounded corners to tray menus.
static class TrayMenu
{
    public static bool HasDwmRounding { get; } = Environment.OSVersion.Version.Build >= 22000;

    public static void Style(ToolStripDropDownMenu menu, Model model, int iconSize = 22)
    {
        var theme = CatMenuTheme.For(model);
        var existing = menu.Renderer as CatMenuRenderer;
        if (existing == null || existing.Theme != theme)
        {
            existing?.Detach();
            var renderer = new CatMenuRenderer(theme);
            menu.Renderer = renderer;
            renderer.Attach(menu);
        }
        menu.BackColor = theme.card;
        menu.ForeColor = theme.text;
        menu.Font = theme.font;
        menu.Padding = new Padding(4, 6, 4, 6);
        menu.ImageScalingSize = new Size(iconSize, iconSize);
        menu.ShowCheckMargin = false;
        menu.ShowImageMargin = true;
        menu.DropShadowEnabled = true;
        if (menu.IsHandleCreated) Round(menu.Handle);
        else { menu.HandleCreated -= OnHandleCreated; menu.HandleCreated += OnHandleCreated; }
    }

    static void OnHandleCreated(object s, EventArgs e) { if (s is Control c) Round(c.Handle); }

    public static ToolStripMenuItem CreateStyleMenu(Model model, ContextMenuStrip root, Action<Image> keep)
    {
        var theme = CatMenuTheme.For(model);
        var styles = new ToolStripMenuItem(Lang.L("menu.style"), keep != null ? Keep(keep, Still.Head(model.Current, 22)) : Still.Head(model.Current, 22));
        Pad(styles, true);
        var drop = (ToolStripDropDownMenu)styles.DropDown;
        var renderer = new CatMenuRenderer(theme);
        drop.Renderer = renderer;
        drop.BackColor = theme.card;
        drop.ShowCheckMargin = false;
        drop.ShowImageMargin = false;
        drop.Padding = new Padding(2, 2, 2, 2);
        drop.DropShadowEnabled = true;
        renderer.Attach(drop);
        if (drop.IsHandleCreated) Round(drop.Handle);
        else { drop.HandleCreated -= OnHandleCreated; drop.HandleCreated += OnHandleCreated; }

        var picker = new StylePickerPanel(model, theme, id => { root.Close(); model.Select(id); });
        var host = new ToolStripControlHost(picker) { AutoSize = false, Size = picker.Size, Margin = Padding.Empty, Padding = Padding.Empty };
        drop.Items.Add(host);
        drop.Opened += (s, e) => { picker.ScrollToSelected(false); picker.PlayIntro(); };
        return styles;
    }

    static Image Keep(Action<Image> keep, Image img) { keep(img); return img; }

    static void Round(IntPtr hwnd)
    {
        try { int pref = 2; Native.DwmSetWindowAttribute(hwnd, 33, ref pref, 4); }     // DWMWCP_ROUND on Windows 11
        catch (EntryPointNotFoundException) { }
    }

    public static void Pad(ToolStripMenuItem item, bool hasSubmenu = false)
    {
        item.Padding = new Padding(6, 6, hasSubmenu ? 24 : 16, 6);
        item.Margin = new Padding(2, 1, 2, 1);
    }

    /// Tiny round power dot indicating whether the pet is currently on.
    public static Bitmap PowerDot(bool on, Model model, int px)
    {
        var b = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float m = px * 0.24f, w = px - m * 2;
            if (on)
            {
                using (var fill = new SolidBrush(Skin.Rgb(model.set.look != "parts" ? "C23A54" : "E5B437")))
                    g.FillEllipse(fill, m, m, w, w);
            }
            else
            {
                using (var pen = new Pen(Skin.Rgb(model.set.look != "parts" ? "7B4349" : "6E5A2B"), Math.Max(1.6f, px * 0.09f)))
                    g.DrawEllipse(pen, m, m, w, w);
            }
        }
        return b;
    }

    /// Tiny ball of yarn matching Play.cs.
    public static Bitmap YarnIcon(Model model, int px)
    {
        var b = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        using (var clip = new GraphicsPath())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float pad = px * 0.10f, r = px / 2f - pad, cx = px / 2f, cy = px / 2f;
            bool yarn = model.set.look != "parts";
            using (var fill = new SolidBrush(Skin.Rgb(yarn ? "C23A54" : "E5B437")))
                g.FillEllipse(fill, cx - r, cy - r, r * 2, r * 2);
            clip.AddEllipse(cx - r, cy - r, r * 2, r * 2);
            g.SetClip(clip);
            using (var dark = new Pen(Color.FromArgb(62, 0, 0, 0), Math.Max(1.2f, px * 0.075f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var light = new Pen(Color.FromArgb(140, 255, 255, 255), Math.Max(1.1f, px * 0.065f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawBezier(dark, cx - r * 0.3f, cy + r, cx - r * 0.7f, cy + r * 0.1f, cx - r * 0.2f, cy - r * 0.5f, cx - r * 0.1f, cy - r);
                g.DrawBezier(light, cx - r, cy - r * 0.25f, cx - r * 0.1f, cy - r * 0.85f, cx + r * 0.45f, cy - r * 0.4f, cx + r, cy - r * 0.1f);
                g.DrawBezier(light, cx - r, cy + r * 0.25f, cx, cy - r * 0.25f, cx + r * 0.5f, cy + r * 0.1f, cx + r, cy + r * 0.35f);
            }
            g.ResetClip();
            using (var rim = new Pen(Color.FromArgb(46, 0, 0, 0), 1f))
                g.DrawEllipse(rim, cx - r, cy - r, r * 2, r * 2);
        }
        return b;
    }

    /// Tiny circular refresh icon for Check for updates.
    public static Bitmap UpdateIcon(Model model, int px)
    {
        var b = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool yarn = model.set.look != "parts";
            Color stroke = Skin.Rgb(yarn ? "7B4349" : "6E5A2B");
            Color arrow = Skin.Rgb(yarn ? "C23A54" : "E5B437");
            float m = px * 0.2f, w = px - m * 2, lw = Math.Max(1.6f, px * 0.095f);
            using (var pen = new Pen(stroke, lw) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(pen, m, m, w, w, -65, 295);
            float ax = m + w * 0.80f, ay = m + w * 0.14f, s = px * 0.18f;
            using (var pen = new Pen(arrow, lw) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLine(pen, ax - s, ay, ax, ay);
                g.DrawLine(pen, ax, ay - s * 0.95f, ax, ay);
            }
        }
        return b;
    }

    /// Tiny power symbol icon for Quit.
    public static Bitmap QuitIcon(Model model, int px)
    {
        var b = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool yarn = model.set.look != "parts";
            Color ring = Skin.Rgb(yarn ? "7B4349" : "6E5A2B");
            Color stem = Skin.Rgb(yarn ? "C23A54" : "E5B437");
            float m = px * 0.21f, w = px - m * 2, lw = Math.Max(1.6f, px * 0.095f);
            using (var pen = new Pen(ring, lw) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(pen, m, m + px * 0.04f, w, w, -52, 284);
            using (var pen = new Pen(stem, lw) { StartCap = LineCap.Round })
                g.DrawLine(pen, px * 0.5f, px * 0.16f, px * 0.5f, px * 0.48f);
        }
        return b;
    }

    /// Tiny sliders icon for Customize.
    public static Bitmap SlidersIcon(Model model, int px)
    {
        var b = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool yarn = model.set.look != "parts";
            Color line = Skin.Rgb(yarn ? "7B4349" : "6E5A2B");
            Color dot = Skin.Rgb(yarn ? "C23A54" : "E5B437");
            float w = Math.Max(1.5f, px * 0.08f);
            using (var pen = new Pen(line, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var fill = new SolidBrush(dot))
            {
                float x0 = px * 0.16f, x1 = px * 0.84f, r = px * 0.11f;
                float[] ys = { px * 0.32f, px * 0.68f };
                float[] ks = { px * 0.64f, px * 0.36f };
                for (int i = 0; i < 2; i++)
                {
                    g.DrawLine(pen, x0, ys[i], x1, ys[i]);
                    g.FillEllipse(fill, ks[i] - r, ys[i] - r, r * 2, r * 2);
                }
            }
        }
        return b;
    }

    /// Tiny size-dots icon for Size submenu.
    public static Bitmap SizeIcon(Model model, int px)
    {
        var b = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color c = Skin.Rgb(model.set.look != "parts" ? "7B4349" : "6E5A2B");
            using (var fill = new SolidBrush(c))
            {
                float cy = px * 0.52f;
                g.FillEllipse(fill, px * 0.12f, cy - px * 0.08f, px * 0.16f, px * 0.16f);
                g.FillEllipse(fill, px * 0.36f, cy - px * 0.12f, px * 0.24f, px * 0.24f);
                g.FillEllipse(fill, px * 0.66f, cy - px * 0.15f, px * 0.30f, px * 0.30f);
            }
        }
        return b;
    }
}
