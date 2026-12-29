using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Skin = global::Style;

/// Colours matching the Studio window's active look (yarn or parts).
sealed class CatMenuTheme
{
    public readonly bool yarn;
    public readonly Color card, accent, ink, text, soft, border, divider, checkedTint, disabled, accentDark;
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
        font = PickFont(Lang.Font, 9.5f);
        boldFont = new Font(font, FontStyle.Bold);
    }

    static Font PickFont(string list, float size)
    {
        foreach (var raw in (list ?? "Segoe UI").Split(','))
        {
            string name = raw.Trim();
            if (name == "") continue;
            try { return new Font(name, size, FontStyle.Regular, GraphicsUnit.Point); }
            catch (ArgumentException) { }
        }
        return SystemFonts.MenuFont;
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

/// Renders the tray context menu and its submenus to match Cat Cursor's rounded pill UI.
sealed class CatMenuRenderer : ToolStripProfessionalRenderer
{
    readonly CatMenuTheme t;
    public CatMenuTheme Theme => t;

    public CatMenuRenderer(CatMenuTheme theme) : base(new CatColorTable(theme))
    {
        t = theme;
        RoundedEdges = true;
    }

    static GraphicsPath RoundRect(RectangleF r, float radius)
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

    static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using (var b = new SolidBrush(t.card))
            e.Graphics.FillRectangle(b, e.AffectedBounds);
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
        using (var b = new SolidBrush(t.card))
            e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var item = e.Item as ToolStripMenuItem;
        if (item == null) return;
        bool hover = item.Selected && item.Enabled;
        bool activeThumb = !hover && item.Checked && item.Enabled && item.Image != null;
        if (!hover && !activeThumb) return;

        var g = e.Graphics;
        Smooth(g);
        int padX = 6, padY = 2;
        var r = new RectangleF(padX, padY, item.Width - padX * 2, item.Height - padY * 2);
        using (var path = RoundRect(r, Math.Min(9f, r.Height * 0.34f)))
        using (var b = new SolidBrush(hover ? t.accent : t.checkedTint))
            g.FillPath(b, path);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        if (e.Item.Image != null) return;     // thumbnails show their own badge in OnRenderItemImage
        var g = e.Graphics;
        Smooth(g);
        bool hover = e.Item.Selected && e.Item.Enabled;
        float s = Math.Min(16f, Math.Max(12f, e.ImageRectangle.Height - 2f));
        float x = e.ImageRectangle.X + (e.ImageRectangle.Width - s) / 2f;
        float y = e.ImageRectangle.Y + (e.ImageRectangle.Height - s) / 2f;
        using (var fill = new SolidBrush(hover ? t.ink : t.accent))
            g.FillEllipse(fill, x, y, s, s);
        DrawTick(g, new RectangleF(x, y, s, s), hover ? t.accent : t.ink, Math.Max(1.6f, s * 0.13f));
    }

    static void DrawTick(Graphics g, RectangleF r, Color color, float width)
    {
        using (var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, new[] {
                new PointF(r.X + r.Width * 0.27f, r.Y + r.Height * 0.52f),
                new PointF(r.X + r.Width * 0.44f, r.Y + r.Height * 0.69f),
                new PointF(r.X + r.Width * 0.74f, r.Y + r.Height * 0.34f)
            });
    }

    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
    {
        if (e.Image == null) return;
        var g = e.Graphics;
        Smooth(g);
        var r = e.ImageRectangle;
        bool hover = e.Item.Selected && e.Item.Enabled;
        bool active = e.Item is ToolStripMenuItem mi && mi.Checked;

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
        if (active)
        {
            float bs = Math.Max(10f, r.Height * 0.42f);
            var badge = new RectangleF(r.Right - bs + 2f, r.Bottom - bs + 2f, bs, bs);
            using (var rim = new SolidBrush(hover ? t.accent : t.card))
                g.FillEllipse(rim, badge.X - 1.2f, badge.Y - 1.2f, badge.Width + 2.4f, badge.Height + 2.4f);
            using (var fill = new SolidBrush(hover ? t.ink : t.accent))
                g.FillEllipse(fill, badge);
            DrawTick(g, badge, hover ? t.accent : t.ink, Math.Max(1.3f, bs * 0.14f));
        }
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
        bool hover = e.Item.Selected && e.Item.Enabled;
        Color c = !e.Item.Enabled ? t.disabled : hover ? t.ink : t.soft;
        float cx = e.ArrowRectangle.X + e.ArrowRectangle.Width * 0.45f;
        float cy = e.ArrowRectangle.Y + e.ArrowRectangle.Height * 0.5f;
        float d = 3.5f;
        using (var pen = new Pen(c, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, new[] { new PointF(cx - d * 0.5f, cy - d), new PointF(cx + d * 0.5f, cy), new PointF(cx - d * 0.5f, cy + d) });
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        bool hover = e.Item.Selected && e.Item.Enabled;
        bool isShortcut = e.Item is ToolStripMenuItem mi && !string.IsNullOrEmpty(mi.ShortcutKeyDisplayString) && e.Text == mi.ShortcutKeyDisplayString;
        if (!e.Item.Enabled) e.TextColor = t.disabled;
        else if (hover) e.TextColor = isShortcut ? Color.FromArgb(215, t.ink) : t.ink;
        else if (isShortcut) e.TextColor = t.soft;
        else e.TextColor = t.text;
        if (e.Item is ToolStripMenuItem item && item.Checked && !isShortcut)
            e.TextFont = t.boldFont;
        else
            e.TextFont = t.font;
        var rect = e.TextRectangle;
        rect.X += isShortcut ? -4 : 2;
        if (isShortcut) rect.Width += 2;
        e.TextRectangle = rect;
        base.OnRenderItemText(e);
    }
}

/// Applies Cat Cursor's theme, spacing, icons, and Windows 11 rounded corners to tray menus.
static class TrayMenu
{
    public static bool HasDwmRounding { get; } = Environment.OSVersion.Version.Build >= 22000;

    public static void Style(ToolStripDropDownMenu menu, Model model, int iconSize = 22)
    {
        var theme = CatMenuTheme.For(model);
        menu.Renderer = new CatMenuRenderer(theme);
        menu.BackColor = theme.card;
        menu.ForeColor = theme.text;
        menu.Font = theme.font;
        menu.Padding = new Padding(4, 6, 4, 6);
        menu.ImageScalingSize = new Size(iconSize, iconSize);
        menu.ShowCheckMargin = false;
        menu.ShowImageMargin = true;
        menu.DropShadowEnabled = true;
        if (menu.IsHandleCreated) Round(menu.Handle);
        else menu.HandleCreated += (s, e) => Round(menu.Handle);
    }

    static void Round(IntPtr hwnd)
    {
        try { int pref = 2; Native.DwmSetWindowAttribute(hwnd, 33, ref pref, 4); }     // DWMWCP_ROUND on Windows 11
        catch (EntryPointNotFoundException) { }
    }

    public static void Pad(ToolStripMenuItem item, bool hasSubmenu = false)
    {
        item.Padding = new Padding(6, 5, hasSubmenu ? 14 : 10, 5);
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
