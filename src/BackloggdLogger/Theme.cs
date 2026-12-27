using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace BackloggdLogger;

enum ButtonKind { Primary, Secondary, Danger, Ghost }

static partial class Theme
{
    // Windows High Contrast, read once: the tokens below become the user's own colours, and every fill that carries
    // a state gets an edge. The switch lets the UI self-check render it; the app never sets it.
    public static readonly bool HighContrast = SystemInformation.HighContrast || AppContext.TryGetSwitch("BackloggdLogger.HighContrast", out var forced) && forced;

    static Color Token(string hex, Color contrast) => HighContrast ? contrast : Hex(hex);

    public static readonly Color Surface = Token("#16181c", SystemColors.Window);
    public static readonly Color SurfaceAlt = Token("#242832", SystemColors.Window);
    public static readonly Color Raised = Token("#30394c", SystemColors.Window);
    public static readonly Color Highlight = Token("#3f4b64", SystemColors.Window);
    public static readonly Color Border = Token("#3b414e", SystemColors.WindowText);
    public static readonly Color BorderStrong = Token("#6b7a96", SystemColors.WindowText);
    public static readonly Color Text = Token("#FFFFFF", SystemColors.WindowText);
    public static readonly Color TextMuted = Token("#cbd4dc", SystemColors.WindowText);
    public static readonly Color TextSubtle = Token("#a3aeb8", SystemColors.WindowText);
    public static readonly Color Accent = Token("#D63370", SystemColors.Highlight);
    public static readonly Color AccentHover = Token("#CF2F6B", SystemColors.Highlight);
    public static readonly Color AccentPressed = Token("#BF2860", SystemColors.Highlight);
    public static readonly Color Focus = Token("#839df9", SystemColors.Highlight);
    public static readonly Color Danger = Token("#FF7B72", SystemColors.WindowText);
    // Backloggd's bright pink. Also the selection pill and the hover edge of accent fills, where a darker pink can't be told apart.
    public static readonly Color Link = Token("#fc6399", SystemColors.HotTrack);
    // Text and marks on an accent fill.
    public static readonly Color OnAccent = Token("#FFFFFF", SystemColors.HighlightText);
    // Disabled labels, disabled button text and disabled menu items; captions stay TextSubtle.
    public static readonly Color TextDisabled = Token("#7f8995", SystemColors.GrayText);

    public static readonly Color StatusPlayed = Token("#ea377a", SystemColors.WindowText);
    public static readonly Color StatusCompleted = Token("#43b94f", SystemColors.WindowText);
    public static readonly Color StatusRetired = Token("#4b7bd4", SystemColors.WindowText);
    public static readonly Color StatusShelved = Token("#e69b3e", SystemColors.WindowText);
    public static readonly Color StatusAbandoned = Token("#ea4747", SystemColors.WindowText);

    // Installed family names, read once: the Segoe UI Variable optical sizes ship with Windows 11 only.
    // GDI truncates face names at 31 characters, hence "Semibol" and "Semib".
    static readonly HashSet<string> Installed = InstalledFamilies();

    public static readonly Font Caption = UiFont("Segoe UI Variable Small", "Segoe UI", 9f);
    public static readonly Font CaptionStrong = UiFont("Segoe UI Variable Small Semibol", "Segoe UI Semibold", 9f);
    public static readonly Font Body = UiFont("Segoe UI Variable Text", "Segoe UI", 10.5f);
    public static readonly Font BodyStrong = UiFont("Segoe UI Variable Text Semibold", "Segoe UI Semibold", 10.5f);
    public static readonly Font PopupTitle = UiFont("Segoe UI Variable Text Semibold", "Segoe UI Semibold", 12f);
    // Window and dialog headings.
    public static readonly Font Title = UiFont("Segoe UI Variable Display Semib", "Segoe UI Semibold", 15f);
    public static readonly Font ButtonFont = Body;

    public static readonly string GlyphFamily = Installed.Contains("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    // Segoe Fluent Icons code points that exist (E88C does not).
    public const char GlyphClose = '\uE8BB';
    public const char GlyphChevronDown = '\uE70D';
    public const char GlyphChevronUp = '\uE70E';
    public const char GlyphChevronRight = '\uE76C';
    public const char GlyphPlay = '\uE768';
    public const char GlyphLibrary = '\uE8F1';
    public const char GlyphGift = '\uE719';
    public const char GlyphCheck = '\uE73E';

    public const int ControlRadius = 4;
    public const int WindowRadius = 8;
    public const int S1 = 4;
    public const int S2 = 8;
    public const int S3 = 12;
    public const int S4 = 16;
    public const int S5 = 24;
    public const int ButtonHeight = 32;
    public const int InputHeight = 32;
    public const int RowHeight = 32;
    public const int PickerRowHeight = 44;
    public const int MenuItemHeight = 32;
    public const int IconSize = 20;
    public const int IconColumn = 36;
    public const int DialogWidth = 400;
    public const int NumberInputWidth = 64;
    public const int SpinWidth = 24;
    public const int StatusSquare = 8;
    public const int ButtonPadding = 12;
    public const int PopupButtonPadding = 8;
    public const int FocusPad = 3;

    static HashSet<string> InstalledFamilies()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var fonts = new System.Drawing.Text.InstalledFontCollection();
            foreach (var family in fonts.Families) names.Add(family.Name);
        }
        catch (Exception) { }
        return names;
    }

    static Font UiFont(string variable, string fallback, float points) => new(Installed.Contains(variable) ? variable : fallback, points);

    static readonly Dictionary<int, Font> GlyphFonts = new();
    static readonly int SystemDpi = SystemDpiNow();

    static int SystemDpiNow()
    {
        using var probe = new Control();
        return probe.DeviceDpi;
    }

    // The icon font at a pixel size (already scaled), one instance per size.
    public static Font GlyphFont(int sizePx)
    {
        sizePx = Math.Max(1, sizePx);
        if (!GlyphFonts.TryGetValue(sizePx, out var font))
            GlyphFonts[sizePx] = font = new Font(GlyphFamily, sizePx * 72f / SystemDpi);
        return font;
    }

    // One icon glyph centred in rect (TextRenderer centring lands within half a pixel of the ink centre).
    // Greyscale smoothing: ClearType puts orange and blue fringes on thin diagonal strokes.
    public static void DrawGlyph(Graphics g, char glyph, int sizePx, Color color, Rectangle rect)
    {
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        TextRenderer.DrawText(g, glyph.ToString(), GlyphFont(sizePx), rect, color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoClipping);
        g.TextRenderingHint = hint;
    }

    // A list row's fill inside one of its cells. Under High Contrast the fills are one colour, so an edge around the
    // row carries the state.
    public static void PaintRowFill(Graphics g, Rectangle cell, Rectangle row, bool selected, bool hot)
    {
        using (var brush = new SolidBrush(selected ? Highlight : hot ? Raised : SurfaceAlt)) g.FillRectangle(brush, cell);
        if (!HighContrast || !(selected || hot)) return;
        var state = g.Save();
        g.SetClip(cell, CombineMode.Intersect);
        using (var pen = new Pen(selected ? Focus : BorderStrong)) g.DrawRectangle(pen, row.X, row.Y, row.Width - 1, row.Height - 1);
        g.Restore(state);
    }

    // The list selection marker: a bright pink pill 3x16 (radius 1.5), 4 from the row's left edge, centred.
    public static void PaintSelectionPill(Graphics g, Rectangle row, float scale = 1f)
    {
        var w = Math.Max(2, (int)Math.Round(3 * scale, MidpointRounding.AwayFromZero));
        var h = Math.Min(row.Height, (int)Math.Round(16 * scale));
        var pill = new Rectangle(row.X + (int)Math.Round(4 * scale), row.Y + (row.Height - h) / 2, w, h);
        var state = g.Save();
        Crisp(g);
        using (var path = Round(pill, w / 2f))
        using (var brush = new SolidBrush(HighContrast ? Accent : Link))
            g.FillPath(brush, path);
        g.Restore(state);
    }

    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWA_CAPTION_COLOR = 35;
    public const int DWMWCP_ROUND = 2;
    public const int DWMWCP_ROUNDSMALL = 3;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);

    static Color Hex(string h) => ColorTranslator.FromHtml(h);

    public static int Px(Control c, int v) => (int)Math.Round(v * c.DeviceDpi / 96f);

    public static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    public static bool Dwm(IntPtr hwnd, int attr, int value)
    {
        try { return DwmSetWindowAttribute(hwnd, attr, ref value, sizeof(int)) == 0; }
        catch (Exception) { return false; }
    }

    public static bool RoundCorners(IntPtr hwnd, int preference) => Dwm(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, preference);

    public static void BorderColor(IntPtr hwnd, Color c) => Dwm(hwnd, DWMWA_BORDER_COLOR, ColorRef(c));

    public static void DarkTitleBar(IntPtr hwnd)
    {
        if (HighContrast) return;
        Dwm(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
        Dwm(hwnd, DWMWA_CAPTION_COLOR, ColorRef(Surface));
    }

    public static void DarkControl(IntPtr hwnd, string theme = "DarkMode_Explorer")
    {
        if (HighContrast) return;
        try { SetWindowTheme(hwnd, theme, null); }
        catch (Exception) { }
    }

    // Antialiased shapes with pixel edges on whole pixels: fills of integer rects are sharp, and a
    // 1px stroke is crisp on a rect inset by 0.5.
    public static void Crisp(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // A 1px edge just inside a rounded fill.
    // Windows sends no leave message while the mouse is held down, so a press dragged off a button follows the
    // pointer here: off it the button looks at rest (letting go does nothing), back on it pressed again.
    public static bool DragPress(Control c, MouseEventArgs e, ref bool hot, ref bool pressed)
    {
        if (e.Button != MouseButtons.Left || !c.Capture) return false;
        var inside = c.ClientRectangle.Contains(e.Location);
        if (hot == inside && pressed == inside) return false;
        hot = pressed = inside;
        return true;
    }

    public static void DrawEdge(Graphics g, RectangleF body, float radius, Color color, bool ellipse = false)
    {
        var r = new RectangleF(body.X + 0.5f, body.Y + 0.5f, body.Width - 1, body.Height - 1);
        using var path = ellipse ? EllipsePath(r) : Round(r, Math.Max(0.5f, radius - 0.5f));
        using var pen = new Pen(color);
        g.DrawPath(pen, path);
    }

    // The edge an owner-drawn control needs under High Contrast, where every fill is one colour; pressed is 2px, so it
    // differs from hover. Draws nothing otherwise.
    public static void ContrastEdge(Graphics g, RectangleF body, float radius, bool hot, bool pressed)
    {
        if (!HighContrast) return;
        DrawEdge(g, body, radius, hot || pressed ? Focus : BorderStrong);
        if (pressed) DrawEdge(g, RectangleF.Inflate(body, -1, -1), radius - 1, Focus);
    }

    public static GraphicsPath EllipsePath(RectangleF r)
    {
        var path = new GraphicsPath();
        path.AddEllipse(r);
        return path;
    }

    public static Size ButtonSize(string text, Font font, float scale, int pad, int sidePadding = ButtonPadding)
    {
        var t = TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        return new Size(t.Width + (int)Math.Round(sidePadding * 2 * scale) + pad * 2, (int)Math.Round(ButtonHeight * scale) + pad * 2);
    }

    public static void PaintButton(Graphics g, Rectangle client, Color parentBack, ButtonKind kind, string text, Font font,
        bool enabled, bool hot, bool pressed, bool focusRing, int pad, float radius)
    {
        g.Clear(parentBack);
        Crisp(g);
        var body = Rectangle.Inflate(client, -pad, -pad);
        Color fill;
        // Under High Contrast the fills are one colour, so an edge draws the button and its state.
        var border = !HighContrast ? Color.Empty : enabled && (hot || pressed) ? Focus : enabled ? BorderStrong : TextDisabled;
        Color fore;
        if (!enabled)
        {
            fill = SurfaceAlt;
            fore = TextDisabled;
        }
        else
        {
            switch (kind)
            {
                case ButtonKind.Primary:
                    fill = pressed ? AccentPressed : hot ? AccentHover : Accent;
                    if (hot && !pressed) border = HighContrast ? OnAccent : Link;
                    fore = OnAccent;
                    break;
                case ButtonKind.Danger:
                    fill = pressed ? SurfaceAlt : Raised;
                    if ((hot || pressed) && !HighContrast) border = Danger;
                    fore = Danger;
                    break;
                case ButtonKind.Ghost:
                    fill = pressed ? SurfaceAlt : hot ? Raised : parentBack;
                    fore = TextMuted;
                    break;
                default:
                    fill = pressed ? SurfaceAlt : hot ? Highlight : Raised;
                    fore = Text;
                    break;
            }
        }
        using (var path = Round(body, radius))
        using (var brush = new SolidBrush(fill))
            g.FillPath(brush, path);
        if (!border.IsEmpty) DrawEdge(g, body, radius, border);
        if (HighContrast && enabled && pressed) DrawEdge(g, RectangleF.Inflate(body, -1, -1), radius - 1, kind == ButtonKind.Primary ? OnAccent : border);
        TextRenderer.DrawText(g, text, font, body, fore,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        if (focusRing) DrawFocusRing(g, body, radius, pad);
    }

    // The outer focus stroke for a focus padding of pad: 2 px at 96 DPI (pad 3), whole pixels at any scale,
    // and always leaving at least 1 px for the inner stroke.
    public static int FocusRingWidth(int pad) => Math.Clamp((int)Math.Round(pad * 2 / 3f, MidpointRounding.AwayFromZero), 1, Math.Max(1, pad - 1));

    // The inner focus stroke (Surface) between the outer ring and the control: 1 px at 96 DPI, whole pixels.
    public static int FocusInnerWidth(int pad) => Math.Max(1, Math.Min((int)Math.Round(pad / 3f, MidpointRounding.AwayFromZero), pad - FocusRingWidth(pad)));

    // The focus visual around body, filling the focus padding pad: a Focus ring on the padding's outer edge
    // and a Surface stroke inside it, so the ring reads on any fill. Each pen runs width/2 in from its outer
    // edge, so every edge lands on a whole pixel. ellipse draws it round (radio buttons).
    public static void DrawFocusRing(Graphics g, RectangleF body, float radius, int pad, bool ellipse = false, Color? ring = null)
    {
        var outer = FocusRingWidth(pad);
        var inner = FocusInnerWidth(pad);
        var state = g.Save();
        Crisp(g);
        Stroke(ring ?? Focus, outer, pad - outer / 2f);
        Stroke(Surface, inner, pad - outer - inner / 2f);
        g.Restore(state);

        void Stroke(Color color, int width, float offset)
        {
            if (offset < width / 2f - 0.01f) return;
            var r = RectangleF.Inflate(body, offset, offset);
            using var path = ellipse ? EllipsePath(r) : Round(r, Math.Max(0.5f, radius + offset));
            using var pen = new Pen(color, width);
            g.DrawPath(pen, path);
        }
    }

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromDC(IntPtr hdc);

    // TextBoxControl breaks a path or name too long for one line instead of cutting it.
    const TextFormatFlags TipFlags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;

    // Owner-drawn tooltip in the app's colours: Caption text, padding 8x6, at most 320 wide (DPI-scaled
    // from the control it belongs to), small rounded corners where DWM offers them.
    public static ToolTip DarkToolTip()
    {
        var tip = new ToolTip { OwnerDraw = true, InitialDelay = 500, ReshowDelay = 100, AutoPopDelay = short.MaxValue };
        var rounded = IntPtr.Zero;
        static int Scaled(Control? c, int v) => c is null ? v : Px(c, v);
        tip.Popup += (_, e) =>
        {
            var c = e.AssociatedControl;
            var text = tip.GetToolTip(c);
            var max = Scaled(c, 320) - Scaled(c, 8) * 2;
            var t = TextRenderer.MeasureText(text, Caption, new Size(max, int.MaxValue), TipFlags);
            e.ToolTipSize = new Size(Math.Min(t.Width, max) + Scaled(c, 8) * 2, t.Height + Scaled(c, 6) * 2);
        };
        tip.Draw += (_, e) =>
        {
            var g = e.Graphics;
            var c = e.AssociatedControl;
            IntPtr hwnd;
            var hdc = g.GetHdc();
            try { hwnd = WindowFromDC(hdc); }
            finally { g.ReleaseHdc(hdc); }
            if (hwnd != IntPtr.Zero && hwnd != rounded && RoundCorners(hwnd, DWMWCP_ROUNDSMALL))
            {
                BorderColor(hwnd, BorderStrong);
                rounded = hwnd;
            }
            using (var brush = new SolidBrush(Raised)) g.FillRectangle(brush, e.Bounds);
            if (rounded != hwnd || hwnd == IntPtr.Zero)
                using (var pen = new Pen(BorderStrong)) g.DrawRectangle(pen, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
            var pad = new Rectangle(e.Bounds.X + Scaled(c, 8), e.Bounds.Y + Scaled(c, 6), e.Bounds.Width - Scaled(c, 8) * 2, e.Bounds.Height - Scaled(c, 6) * 2);
            TextRenderer.DrawText(g, e.ToolTipText, Caption, pad, Text, TipFlags);
        };
        return tip;
    }
}

sealed class ThemedButton : Button
{
    bool _hot;
    bool _pressed;

    public ButtonKind Kind { get; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool AlwaysShowFocusWhenFocused { get; set; }

    // Space between the text and the button's edge at 96 DPI (12 in windows).
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int SidePadding { get; init; } = Theme.ButtonPadding;

    // Other texts the button shows at times: it is as wide as the widest, so changing the text
    // never moves the buttons beside it.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string[] SizeTexts { get; init; } = Array.Empty<string>();

    public ThemedButton(string text, ButtonKind kind)
    {
        Kind = kind;
        Text = text;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Font = Theme.ButtonFont;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = new Padding(0);
        AccessibleName = text;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var size = Theme.ButtonSize(Text, Font, DeviceDpi / 96f, Theme.Px(this, Theme.FocusPad), SidePadding);
        foreach (var t in SizeTexts)
        {
            var other = Theme.ButtonSize(t, Font, DeviceDpi / 96f, Theme.Px(this, Theme.FocusPad), SidePadding);
            if (other.Width > size.Width) size.Width = other.Width;
        }
        return size;
    }

    protected override void OnPaint(PaintEventArgs e) =>
        Theme.PaintButton(e.Graphics, ClientRectangle, Parent?.BackColor ?? Theme.Surface, Kind, Text, Font,
            Enabled, _hot, _pressed, Focused && (ShowFocusCues || AlwaysShowFocusWhenFocused), Theme.Px(this, Theme.FocusPad), Theme.Px(this, Theme.ControlRadius));

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (Theme.DragPress(this, e, ref _hot, ref _pressed)) Invalidate(); base.OnMouseMove(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space) { _pressed = true; Invalidate(); }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space) { _pressed = false; Invalidate(); }
        base.OnKeyUp(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        _hot = false;
        _pressed = false;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { _pressed = false; Invalidate(); base.OnLostFocus(e); }
}

sealed class CueTextBox : TextBox
{
    const int WM_PAINT = 0x000F;
    const int WM_PRINTCLIENT = 0x0318;
    const int EM_SETMARGINS = 0x00D3;
    const int EC_LEFTMARGIN = 1;
    const int EC_RIGHTMARGIN = 2;

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Cue { get; set; } = "";

    public CueTextBox()
    {
        BorderStyle = BorderStyle.None;
        BackColor = Theme.SurfaceAlt;
        ForeColor = Theme.Text;
        Font = Theme.Body;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SendMessage(Handle, EM_SETMARGINS, (IntPtr)(EC_LEFTMARGIN | EC_RIGHTMARGIN), IntPtr.Zero);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        Invalidate();
        base.OnTextChanged(e);
    }

    // The cue is drawn over the empty box after it paints, and after it prints into a bitmap
    // (WM_PRINTCLIENT), so a captured window shows it too. A disabled box's own text is drawn over the same way, because
    // Windows paints it in a grey too dark to read here.
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg is not (WM_PAINT or WM_PRINTCLIENT)) return;
        var over = TextLength == 0 ? Cue : Enabled ? "" : Text;
        if (over.Length == 0) return;
        using var g = m.Msg == WM_PRINTCLIENT ? Graphics.FromHdc(m.WParam) : Graphics.FromHwnd(Handle);
        if (TextLength > 0) g.Clear(BackColor);
        TextRenderer.DrawText(g, over, Font, ClientRectangle, Enabled ? Theme.TextSubtle : Theme.TextDisabled, BackColor,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

sealed class ThemedInput : Control
{
    public CueTextBox Box { get; } = new();

    bool _invalid;

    // An invalid value gets a danger edge; the message under the field says what to type.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Invalid
    {
        get => _invalid;
        set { if (_invalid == value) return; _invalid = value; Invalidate(); }
    }

    // A fixed width at 96 DPI (scaled when measured), or 0 to take the width the layout offers.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int FixedWidth { get; set; }

    // Set for a number: up and down arrows at the right edge, and the Up and Down keys, call it with +1 or -1.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<int>? Step { get; set; }

    int ArrowsWidth => Step is null ? 0 : Theme.Px(this, Theme.SpinWidth);

    // A filter: a clear button at the right edge while it has text, and Esc empties it before Esc closes the window.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Clearable { get; init; }

    internal Rectangle ClearBounds
    {
        get
        {
            if (!Clearable || Box.TextLength == 0) return Rectangle.Empty;
            var side = Theme.Px(this, Theme.S5);
            return new Rectangle(Width - Theme.Px(this, Theme.S1) - side, (Height - side) / 2, side, side);
        }
    }

    bool _clearHot;
    bool _clearHeld;

    bool _hot;
    // The spin half under the pointer and the one held down: +1 up, -1 down, 0 none.
    int _spinHot;
    int _spinHeld;
    // Holding a spin half steps once, again after 400 ms, then every 50 ms while the pointer stays on it.
    readonly System.Windows.Forms.Timer _repeat = new();

    public ThemedInput(string accessibleName, string cue = "")
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Theme.SurfaceAlt;
        Box.Cue = cue;
        Box.AccessibleName = accessibleName;
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Box.MouseEnter += (_, _) => TrackHot();
        Box.MouseLeave += (_, _) => TrackHot();
        Box.TextChanged += (_, _) => { if (Clearable) Invalidate(); };
        Box.KeyDown += (_, e) =>
        {
            if (Step is null || e.KeyCode is not (Keys.Up or Keys.Down)) return;
            Step(e.KeyCode == Keys.Up ? 1 : -1);
            e.Handled = e.SuppressKeyPress = true;
        };
        _repeat.Tick += (_, _) =>
        {
            _repeat.Interval = 50;
            if (_spinHeld != 0 && SpinAt(PointToClient(Cursor.Position)) == _spinHeld) Step?.Invoke(_spinHeld);
        };
        Controls.Add(Box);
        TabStop = false;
        AutoSize = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _repeat.Dispose();
        base.Dispose(disposing);
    }

    public override Size GetPreferredSize(Size proposedSize) =>
        new((FixedWidth > 0 ? Theme.Px(this, FixedWidth) : Math.Max(proposedSize.Width, Theme.Px(this, 120))) + ArrowsWidth,
            Math.Max(Theme.Px(this, Theme.InputHeight), Box.PreferredHeight + Theme.Px(this, 8)));

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var x = Theme.Px(this, 10);
        Box.SetBounds(x, (Height - Box.Height) / 2, Math.Max(1, Width - x * 2 - ArrowsWidth - (Clearable ? Theme.Px(this, Theme.S5) : 0)), Box.Height);
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData != Keys.Escape || !Clearable || Box.TextLength == 0) return base.ProcessDialogKey(keyData);
        Box.Clear();
        return true;
    }

    int SpinAt(Point p) => Step is null || p.X < Width - ArrowsWidth || p.X >= Width || p.Y < 0 || p.Y >= Height ? 0 : p.Y < Height / 2 ? 1 : -1;

    // Hover is the pointer anywhere over the field, the text box included.
    void TrackHot()
    {
        var p = PointToClient(Cursor.Position);
        var hot = ClientRectangle.Contains(p);
        var spin = SpinAt(p);
        var clear = ClearBounds.Contains(p);
        if (hot == _hot && spin == _spinHot && clear == _clearHot) return;
        _hot = hot;
        _clearHot = clear;
        _spinHot = spin;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { TrackHot(); base.OnMouseEnter(e); }
    protected override void OnMouseMove(MouseEventArgs e) { TrackHot(); base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { TrackHot(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        var spin = e.Button == MouseButtons.Left ? SpinAt(e.Location) : 0;
        if (spin != 0)
        {
            _spinHeld = spin;
            Invalidate();
            Step?.Invoke(spin);
            _repeat.Interval = 400;
            _repeat.Start();
        }
        if (e.Button == MouseButtons.Left && ClearBounds.Contains(e.Location))
        {
            _clearHeld = true;
            Invalidate();
        }
        Box.Focus();
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        var clear = _clearHeld && ClearBounds.Contains(e.Location);
        EndHold();
        if (clear) Box.Clear();
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e) { EndHold(); base.OnMouseCaptureChanged(e); }

    void EndHold()
    {
        _repeat.Stop();
        if (_spinHeld == 0 && !_clearHeld) return;
        _spinHeld = 0;
        _clearHeld = false;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Surface);
        Theme.Crisp(g);
        var r = Theme.Px(this, Theme.ControlRadius);
        using (var path = Theme.Round(new RectangleF(0, 0, Width, Height), r))
        using (var brush = new SolidBrush(Theme.SurfaceAlt))
            g.FillPath(brush, path);
        if (Step is not null) PaintSpin(g);
        if (!ClearBounds.IsEmpty) PaintClear(g, r);
        if (Box.Focused)
        {
            // Focused and invalid keeps the danger colour in the ring, so focus never hides the error.
            var ring = Theme.Px(this, 2);
            using var path = Theme.Round(new RectangleF(ring / 2f, ring / 2f, Width - ring, Height - ring), r - ring / 2f);
            using var pen = new Pen(_invalid ? Theme.Danger : Theme.Focus, ring);
            g.DrawPath(pen, path);
        }
        else
        {
            using var path = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), r - 0.5f);
            using var pen = new Pen(!Enabled ? Theme.Border : _invalid ? Theme.Danger : _hot ? Theme.TextSubtle : Theme.BorderStrong);
            g.DrawPath(pen, path);
        }
    }

    // As a popup's x: Raised under the pointer, Highlight while held.
    void PaintClear(Graphics g, int radius)
    {
        var at = ClearBounds;
        if (_clearHot)
        {
            using (var path = Theme.Round(at, radius))
            using (var brush = new SolidBrush(_clearHeld ? Theme.Highlight : Theme.Raised))
                g.FillPath(brush, path);
            if (Theme.HighContrast) Theme.DrawEdge(g, at, radius, Theme.Focus);
        }
        Theme.DrawGlyph(g, Theme.GlyphClose, Theme.Px(this, 10), _clearHot ? Theme.Text : Theme.TextSubtle, at);
    }

    // Two halves, each a target of its own: Raised on hover, Highlight while held, radius 4 inset 2.
    void PaintSpin(Graphics g)
    {
        var inset = Theme.Px(this, 2);
        var left = Width - ArrowsWidth;
        var mid = Height / 2;
        var radius = Theme.Px(this, Theme.ControlRadius);
        var glyph = Theme.Px(this, 10);
        foreach (var dir in new[] { 1, -1 })
        {
            var half = dir == 1
                ? new Rectangle(left, inset, ArrowsWidth - inset, mid - inset)
                : new Rectangle(left, mid, ArrowsWidth - inset, Height - mid - inset);
            var fill = _spinHeld == dir ? Theme.Highlight : _spinHot == dir && _spinHeld == 0 ? Theme.Raised : Color.Empty;
            if (!fill.IsEmpty && half.Width > 0 && half.Height > 0)
            {
                using var path = Theme.Round(half, Math.Min(radius, half.Height / 2f));
                using var brush = new SolidBrush(fill);
                g.FillPath(brush, path);
            }
            Theme.DrawGlyph(g, dir == 1 ? Theme.GlyphChevronUp : Theme.GlyphChevronDown, glyph, Enabled ? Theme.TextMuted : Theme.TextDisabled, half);
        }
    }
}

sealed class FramePanel : Panel
{
    readonly Control _watched;

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

    const int LVM_GETHEADER = 0x101F;

    int HeaderBottom() => _watched.IsHandleCreated && SendMessage(_watched.Handle, LVM_GETHEADER, 0, 0) is var header && header != 0 && GetClientRect(header, out var r)
        ? _watched.Top + r.Bottom : 0;

    public FramePanel(Control watched)
    {
        _watched = watched;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.SurfaceAlt;
        // AutoScale scales it with the window.
        Padding = new Padding(2);
        watched.GotFocus += (_, _) => Invalidate();
        watched.LostFocus += (_, _) => Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_watched.Focused && _watched.Visible)
        {
            var ring = Theme.Px(this, 2);
            using var brush = new SolidBrush(Theme.Focus);
            g.FillRectangle(brush, 0, 0, Width, ring);
            g.FillRectangle(brush, 0, Height - ring, Width, ring);
            g.FillRectangle(brush, 0, 0, ring, Height);
            g.FillRectangle(brush, Width - ring, 0, ring, Height);
        }
        else
        {
            // The padding strip beside the list's header takes the header's fill, so no line shows between them.
            if (_watched is ListView { HeaderStyle: not ColumnHeaderStyle.None } && _watched.Visible)
                using (var header = new SolidBrush(Theme.Surface)) g.FillRectangle(header, 0, 0, Width, HeaderBottom());
            using var pen = new Pen(Theme.BorderStrong);
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }
}

sealed class EmptyState : Control
{
    readonly Label _text;

    public ThemedButton? Action { get; }

    public EmptyState(Color back, string? actionText = null)
    {
        SetStyle(ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = back;
        _text = new Label
        {
            AutoSize = true,
            ForeColor = Theme.TextMuted,
            BackColor = back,
            LiveSetting = System.Windows.Forms.Automation.AutomationLiveSetting.Polite,
            Font = Theme.Body,
            TextAlign = ContentAlignment.MiddleCenter,
            UseMnemonic = false,
        };
        Controls.Add(_text);
        if (actionText is not null)
        {
            Action = new ThemedButton(actionText, ButtonKind.Secondary);
            Controls.Add(Action);
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Message
    {
        get => _text.Text;
        set { _text.Text = value; AccessibleName = value; PerformLayout(); }
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var maxW = Math.Max(Theme.Px(this, 120), Width - Theme.Px(this, 48));
        _text.MaximumSize = new Size(maxW, 0);
        var ts = _text.GetPreferredSize(new Size(maxW, 0));
        var gap = Theme.Px(this, Theme.S3);
        var bs = Action is { Visible: true } ? Action.GetPreferredSize(Size.Empty) : Size.Empty;
        var total = ts.Height + (bs.IsEmpty ? 0 : gap + bs.Height);
        var y = Math.Max(0, (Height - total) / 2);
        _text.SetBounds((Width - ts.Width) / 2, y, ts.Width, ts.Height);
        Action?.SetBounds((Width - bs.Width) / 2, y + ts.Height + gap, bs.Width, bs.Height);
    }

    // Layout that ran while hidden saw the button as invisible and gave it no size.
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) PerformLayout();
    }
}

class ThemedWindow : Form
{
    protected ThemedWindow()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Surface;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        Icon = AppAssets.AppIcon;
        KeyPreview = true;
        StartPosition = FormStartPosition.CenterScreen;
    }

    protected void EndBuild()
    {
        ResumeLayout(false);
        PerformLayout();
    }

    protected virtual bool CloseOnEscape => true;

    protected int Px(int v) => Theme.Px(this, v);

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData == Keys.Escape && CloseOnEscape && CancelButton is null)
        {
            Close();
            return true;
        }
        return base.ProcessDialogKey(keyData);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
        if (Theme.RoundCorners(Handle, Theme.DWMWCP_ROUND)) Theme.BorderColor(Handle, Theme.Border);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (StartPosition != FormStartPosition.CenterScreen) return;
        var area = Screen.FromHandle(Handle).WorkingArea;
        if (Width > area.Width || Height > area.Height)
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
    }

    protected static TableLayoutPanel Stack()
    {
        var t = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            BackColor = Theme.Surface,
            Padding = new Padding(Theme.S4 - Theme.FocusPad, Theme.S4, Theme.S4 - Theme.FocusPad, Theme.S4 - Theme.FocusPad),
            Margin = new Padding(0),
        };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return t;
    }

    protected static void AddRow(TableLayoutPanel t, Control c, bool fill = false)
    {
        t.RowCount++;
        t.RowStyles.Add(fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        t.Controls.Add(c, 0, t.RowCount - 1);
    }

    // The list windows' title row: the title centred in a fixed 32, 12 above the next row. It starts a focus ring's
    // width higher than the title does, so a button beside the title sits on the same 32.
    protected static void AddTitleRow(TableLayoutPanel root, string text)
    {
        root.Padding = root.Padding with { Top = Theme.S4 - Theme.FocusPad };
        var title = Heading(text);
        title.Anchor = AnchorStyles.Left;
        title.Margin = new Padding(Theme.FocusPad, Theme.FocusPad, Theme.FocusPad, Theme.S3);
        AddRow(root, title);
        root.RowStyles[^1] = new RowStyle(SizeType.Absolute, Theme.FocusPad + Theme.RowHeight + Theme.S3);
    }

    // A window's header is its heading alone; a dialog's heading has its message under it, 4 below.
    protected static Label Heading(string text, int bottom = Theme.S1) => new ThemedLabel(text, Theme.Title, Theme.Text)
    {
        Margin = new Padding(Theme.FocusPad, 0, Theme.FocusPad, bottom),
    };

    protected static Label Line(string text, Color color, int bottom) => new ThemedLabel(text, Theme.Body, color)
    {
        Dock = DockStyle.Fill,
        Margin = new Padding(Theme.FocusPad, 0, Theme.FocusPad, bottom),
    };

    protected static Padding Inset(int bottom = 0) => new(Theme.FocusPad, 0, Theme.FocusPad, bottom);

    protected static FlowLayoutPanel Footer(params Control[] rightToLeft)
    {
        var f = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            Margin = new Padding(0, Theme.S3 - Theme.FocusPad, 0, 0),
            Padding = new Padding(0),
        };
        // Laid out right to left, but Tab goes left to right as the buttons read.
        for (var i = 0; i < rightToLeft.Length; i++)
        {
            rightToLeft[i].Margin = new Padding(i == rightToLeft.Length - 1 ? 0 : Theme.S2 - Theme.FocusPad * 2, 0, 0, 0);
            rightToLeft[i].TabIndex = rightToLeft.Length - 1 - i;
            f.Controls.Add(rightToLeft[i]);
        }
        return f;
    }
}

sealed class ThemedMenu : ContextMenuStrip
{
    public bool DwmRounded { get; private set; }

    public ThemedMenu()
    {
        Renderer = new DarkMenuRenderer();
        Font = Theme.Body;
        BackColor = Theme.Surface;
        ForeColor = Theme.Text;
        // The hover pill is inset 4 at the sides; the same above the first item and below the last.
        Padding = new Padding(0, Theme.S1, 0, Theme.S1);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DwmRounded = Theme.RoundCorners(Handle, Theme.DWMWCP_ROUND);
        if (DwmRounded) Theme.BorderColor(Handle, Theme.Border);
    }

    public void FitItemHeights() => FitItemHeights(Items, Theme.Px(this, Theme.MenuItemHeight));

    // Items at least MenuItemHeight (32) tall, in submenus too.
    static void FitItemHeights(ToolStripItemCollection items, int target)
    {
        foreach (ToolStripItem item in items)
        {
            if (item is not ToolStripMenuItem menuItem) continue;
            if (menuItem.HasDropDownItems) FitItemHeights(menuItem.DropDownItems, target);
            var h = item.GetPreferredSize(Size.Empty).Height;
            if (h >= target) continue;
            var add = target - h;
            var p = item.Padding;
            item.Padding = new Padding(p.Left, p.Top + add / 2, p.Right, p.Bottom + add - add / 2);
        }
    }

    // A submenu in the same colors, corners and renderer as the menu.
    public static ToolStripMenuItem Submenu(string text)
    {
        var item = new ToolStripMenuItem(text) { DropDown = new ThemedDropDown() };
        return item;
    }
}

sealed class ThemedDropDown : ToolStripDropDownMenu
{
    public bool DwmRounded { get; private set; }

    public ThemedDropDown()
    {
        Renderer = new DarkMenuRenderer();
        Font = Theme.Body;
        BackColor = Theme.Surface;
        ForeColor = Theme.Text;
        // The hover pill is inset 4 at the sides; the same above the first item and below the last.
        Padding = new Padding(0, Theme.S1, 0, Theme.S1);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DwmRounded = Theme.RoundCorners(Handle, Theme.DWMWCP_ROUND);
        if (DwmRounded) Theme.BorderColor(Handle, Theme.Border);
    }
}

// A menu item for a destructive action: its text is danger, as on a Danger button.
sealed class DangerMenuItem(string text) : ToolStripMenuItem(text);

sealed class DarkMenuColors : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground => Theme.Surface;
    public override Color ImageMarginGradientBegin => Theme.Surface;
    public override Color ImageMarginGradientMiddle => Theme.Surface;
    public override Color ImageMarginGradientEnd => Theme.Surface;
    public override Color MenuBorder => Theme.Border;
    public override Color MenuItemBorder => Theme.Raised;
    public override Color MenuItemSelected => Theme.Raised;
    public override Color MenuItemSelectedGradientBegin => Theme.Raised;
    public override Color MenuItemSelectedGradientEnd => Theme.Raised;
    public override Color MenuItemPressedGradientBegin => Theme.Raised;
    public override Color MenuItemPressedGradientMiddle => Theme.Raised;
    public override Color MenuItemPressedGradientEnd => Theme.Raised;
    public override Color SeparatorDark => Theme.Border;
    public override Color SeparatorLight => Theme.Border;
    public override Color CheckBackground => Theme.Surface;
    public override Color CheckSelectedBackground => Theme.Raised;
    public override Color CheckPressedBackground => Theme.Raised;
}

sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    public DarkMenuRenderer() : base(new DarkMenuColors()) => RoundedEdges = false;

    // Text is centred in the item, and drawn here because the base class paints disabled text in the system grey.
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        // The key at the right edge comes through here too.
        var color = !e.Item.Enabled ? Theme.TextDisabled : e.Text != e.Item.Text ? Theme.TextMuted : e.Item is DangerMenuItem ? Theme.Danger : Theme.Text;
        TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont ?? e.Item.Font, new Rectangle(e.TextRectangle.X, 0, e.TextRectangle.Width, e.Item.Height), color,
            e.TextFormat & ~(TextFormatFlags.Bottom | TextFormatFlags.HidePrefix) | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) =>
        Theme.DrawGlyph(e.Graphics, Theme.GlyphCheck, (int)Math.Round(12 * Scale(e.Item)), e.Item.Enabled ? Theme.Text : Theme.TextDisabled,
            new Rectangle(e.ImageRectangle.X, 0, e.ImageRectangle.Width, e.Item.Height));

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        if (e.Item is null) return;
        Theme.DrawGlyph(e.Graphics, Theme.GlyphChevronRight, (int)Math.Round(10 * Scale(e.Item)), e.Item.Enabled ? Theme.TextMuted : Theme.TextDisabled, e.ArrowRectangle);
    }

    static float Scale(ToolStripItem item) => (item.Owner?.DeviceDpi ?? 96) / 96f;

    // Hover and keyboard selection: a Raised pill, radius 4, inset 4 from the menu's sides, as in
    // Windows 11 menus. Disabled items get none.
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (e.Item.IsOnDropDown is false) { base.OnRenderMenuItemBackground(e); return; }
        if (!e.Item.Enabled || !(e.Item.Selected || e.Item.Pressed)) return;
        var s = Scale(e.Item);
        var inset = (int)Math.Round(4 * s);
        var r = new Rectangle(inset, 0, e.Item.Width - inset * 2, e.Item.Height);
        if (r.Width <= 0 || r.Height <= 0) return;
        var g = e.Graphics;
        var state = g.Save();
        Theme.Crisp(g);
        using (var path = Theme.Round(r, (float)Math.Round(Theme.ControlRadius * s)))
        using (var brush = new SolidBrush(Theme.Raised))
            g.FillPath(brush, path);
        if (Theme.HighContrast) Theme.DrawEdge(g, r, (float)Math.Round(Theme.ControlRadius * s), Theme.Focus);
        g.Restore(state);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        var r = e.Item.ContentRectangle;
        var y = r.Top + r.Height / 2;
        var inset = (int)Math.Round(4 * Scale(e.Item));
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawLine(pen, r.Left + inset, y, r.Right - inset, y);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is ThemedMenu { DwmRounded: true } or ThemedDropDown { DwmRounded: true }) return;
        base.OnRenderToolStripBorder(e);
    }
}

// Checkbox and radio in the app's colors: off is an input-style box with a strong edge, on is accent with an
// OnAccent mark, disabled an outline with disabled text. Pressed darkens either. Keys work as in the native controls.
static class ChoicePaint
{
    public const int Box = 16;
    public const int TextGap = 8;
    public const int Height = 32;
    public const int Dot = 6;

    public static Size Preferred(Control c, string text)
    {
        var t = TextRenderer.MeasureText(text, c.Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        var pad = Theme.Px(c, Theme.FocusPad);
        return new Size(pad + Theme.Px(c, Box) + Theme.Px(c, TextGap) + t.Width + pad, Theme.Px(c, Height));
    }

    public static void Paint(Graphics g, Control c, bool round, bool on, bool hot, bool pressed, bool focus)
    {
        g.Clear(c.Parent?.BackColor ?? Theme.Surface);
        Theme.Crisp(g);
        var pad = Theme.Px(c, Theme.FocusPad);
        var size = Theme.Px(c, Box);
        var box = new Rectangle(pad, (c.Height - size) / 2, size, size);
        var radius = Theme.Px(c, Theme.ControlRadius);
        GraphicsPath Shape(RectangleF r) => round ? Theme.EllipsePath(r) : Theme.Round(r, radius);

        Color fill, edge = Color.Empty, mark = Theme.OnAccent, fore = Theme.Text;
        if (!c.Enabled)
        {
            fill = c.Parent?.BackColor ?? Theme.Surface;
            edge = Theme.Border;
            mark = Theme.TextDisabled;
            fore = Theme.TextDisabled;
        }
        else if (on)
        {
            fill = pressed ? Theme.AccentPressed : hot ? Theme.AccentHover : Theme.Accent;
            if (hot && !pressed) edge = Theme.HighContrast ? Theme.OnAccent : Theme.Link;
        }
        else
        {
            fill = pressed ? Theme.Highlight : hot ? Theme.Raised : Theme.SurfaceAlt;
            edge = Theme.HighContrast && (hot || pressed) ? Theme.Focus : Theme.BorderStrong;
        }
        using (var path = Shape(box))
        using (var brush = new SolidBrush(fill))
            g.FillPath(brush, path);
        if (!edge.IsEmpty) Theme.DrawEdge(g, box, radius, edge, round);
        if (Theme.HighContrast && pressed && c.Enabled) Theme.DrawEdge(g, RectangleF.Inflate(box, -1, -1), radius - 1, on ? Theme.OnAccent : Theme.Focus, round);
        if (on && round)
        {
            // Whole-pixel dot, centred by integer halves so its edges never blur.
            var d = Math.Min(size, Theme.Px(c, Dot));
            using var brush = new SolidBrush(mark);
            g.FillEllipse(brush, box.X + (size - d) / 2, box.Y + (size - d) / 2, d, d);
        }
        else if (on)
        {
            using var pen = new Pen(mark, Math.Max(1.6f, size / 9f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, new[]
            {
                new PointF(box.X + size * 0.24f, box.Y + size * 0.52f),
                new PointF(box.X + size * 0.43f, box.Y + size * 0.70f),
                new PointF(box.X + size * 0.77f, box.Y + size * 0.32f),
            });
        }
        if (focus) Theme.DrawFocusRing(g, box, radius, pad, round);
        var x = box.Right + Theme.Px(c, TextGap);
        TextRenderer.DrawText(g, c.Text, c.Font, new Rectangle(x, 0, Math.Max(0, c.Width - x), c.Height), fore,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}

sealed class ThemedCheck : CheckBox
{
    bool _hot;
    bool _pressed;

    // The focus ring shows from the start on the control a window opens with, not only after a key.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool AlwaysShowFocusWhenFocused { get; set; }

    public ThemedCheck(string text)
    {
        Text = text;
        AccessibleName = text;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        Font = Theme.Body;
        AutoSize = true;
        Margin = new Padding(0);
    }

    public override Size GetPreferredSize(Size proposedSize) => ChoicePaint.Preferred(this, Text);

    protected override void OnPaint(PaintEventArgs e) => ChoicePaint.Paint(e.Graphics, this, false, Checked, _hot, _pressed, Focused && (ShowFocusCues || AlwaysShowFocusWhenFocused));

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (Theme.DragPress(this, e, ref _hot, ref _pressed)) Invalidate(); base.OnMouseMove(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { _pressed = true; Invalidate(); } base.OnKeyDown(e); }
    protected override void OnKeyUp(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { _pressed = false; Invalidate(); } base.OnKeyUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { _pressed = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { _hot = false; _pressed = false; Invalidate(); base.OnEnabledChanged(e); }
}

sealed class ThemedRadio : RadioButton
{
    bool _hot;
    bool _pressed;

    // The focus ring shows from the start on the control a window opens with, not only after a key.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool AlwaysShowFocusWhenFocused { get; set; }

    public ThemedRadio(string text)
    {
        Text = text;
        AccessibleName = text;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        Font = Theme.Body;
        AutoSize = true;
        Margin = new Padding(0);
    }

    public override Size GetPreferredSize(Size proposedSize) => ChoicePaint.Preferred(this, Text);

    protected override void OnPaint(PaintEventArgs e) => ChoicePaint.Paint(e.Graphics, this, true, Checked, _hot, _pressed, Focused && (ShowFocusCues || AlwaysShowFocusWhenFocused));

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (Theme.DragPress(this, e, ref _hot, ref _pressed)) Invalidate(); base.OnMouseMove(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { _pressed = true; Invalidate(); } base.OnKeyDown(e); }
    protected override void OnKeyUp(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { _pressed = false; Invalidate(); } base.OnKeyUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { _pressed = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { _hot = false; _pressed = false; Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
}

sealed class Hairline : Control
{
    public Hairline()
    {
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Theme.Border;
        AccessibleRole = AccessibleRole.Separator;
        AccessibleName = "";
        Height = 1;
    }

    public override Size GetPreferredSize(Size proposedSize) => new(Math.Max(1, proposedSize.Width), 1);
}
