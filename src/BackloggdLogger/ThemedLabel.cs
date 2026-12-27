using System.Drawing;
using System.Runtime.InteropServices;

namespace BackloggdLogger;

// Text in a window or popup. Drawn with TextRenderer instead of a Label's own painting, so "&" shows as itself, a word
// too long for the line breaks inside the word instead of being cut off, and the first glyph's ink starts on the
// control's left edge, in line with the boxes and buttons below, instead of 3 to 6 px right of it.
// Still a Label, so the self-check and accessibility read its Text like any label's.
sealed class ThemedLabel : Label
{
    const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;

    int _shift;

    // For text that changes by itself: a screen reader says the new text.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Live
    {
        get => LiveSetting != System.Windows.Forms.Automation.AutomationLiveSetting.Off;
        init => LiveSetting = value ? System.Windows.Forms.Automation.AutomationLiveSetting.Polite : System.Windows.Forms.Automation.AutomationLiveSetting.Off;
    }

    // Wraps at maxWidth, or at the width the layout offers when it is 0.
    public ThemedLabel(string text, Font font, Color color, int maxWidth = 0)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        UseMnemonic = false;
        Font = font;
        ForeColor = color;
        Margin = new Padding(0);
        if (maxWidth > 0) MaximumSize = new Size(maxWidth, 0);
        Text = text;
        AutoSize = true;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        // A layout asks with 0 or 1 for "no limit".
        var wrap = proposedSize.Width > 1 ? proposedSize.Width : int.MaxValue;
        if (MaximumSize.Width > 0) wrap = Math.Min(wrap, MaximumSize.Width);
        var size = TextRenderer.MeasureText(Text, Font, new Size(wrap, int.MaxValue), Flags);
        return new Size(Math.Min(wrap, size.Width), Math.Max(size.Height, Text.Length == 0 ? Font.Height : 0));
    }

    // The text with its middle taken out until it fits in maxLines at that width, so a title keeps its start and what
    // it says after a name ("closed, 1h 35m").
    public static string Shorten(string text, Font font, int width, int maxLines)
    {
        int HeightOf(string s) => TextRenderer.MeasureText(s, font, new Size(width, int.MaxValue), Flags).Height;
        var max = HeightOf(string.Join('\n', Enumerable.Repeat("x", maxLines)));
        if (HeightOf(text) <= max) return text;
        // Cut between whole characters: a surrogate pair or a letter with its accents stays together.
        var at = System.Globalization.StringInfo.ParseCombiningCharacters(text);
        var tailAt = at.Length - Math.Min(40, at.Length / 2);
        var tail = text[at[tailAt]..].TrimStart();
        string Cut(int head) => text[..at[head]].TrimEnd() + "..." + tail;
        int fits = 0, tooLong = tailAt;
        while (tooLong - fits > 1)
        {
            var mid = (fits + tooLong) / 2;
            if (HeightOf(Cut(mid)) <= max) fits = mid; else tooLong = mid;
        }
        return Cut(fits);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        _shift = -LeftBearing(Text, Font);
        Invalidate();
        base.OnTextChanged(e);
        if (Live && IsHandleCreated) AccessibilityObject.RaiseLiveRegionChanged();
    }

    // The room given up by the shift comes back on the right, so no line wraps that didn't when measured.
    protected override void OnPaint(PaintEventArgs e) =>
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(_shift, 0, Width - _shift, Height), Enabled ? ForeColor : Theme.TextDisabled, Flags);

    [StructLayout(LayoutKind.Sequential)]
    struct Abc
    {
        public int A;
        public uint B;
        public int C;
    }

    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll", EntryPoint = "GetCharABCWidthsW")]
    static extern bool GetCharAbcWidths(IntPtr hdc, uint first, uint last, [Out] Abc[] widths);

    // The first glyph's left side bearing in whole pixels (0 to 3), 0 when GDI can't tell. Only positive bearings
    // are taken back, so the ink never moves past the right edge the text was measured for.
    // shortcut: only the first line is aligned; wrapped lines keep their own bearing (0-1 px), fine for popup text.
    static int LeftBearing(string text, Font font)
    {
        if (text.Length == 0 || char.IsSurrogate(text[0])) return 0;
        try
        {
            using var g = Graphics.FromHwnd(IntPtr.Zero);
            var hdc = g.GetHdc();
            var hfont = font.ToHfont();
            var old = SelectObject(hdc, hfont);
            try
            {
                var abc = new Abc[1];
                return GetCharAbcWidths(hdc, text[0], text[0], abc) ? Math.Clamp(abc[0].A, 0, 3) : 0;
            }
            finally
            {
                SelectObject(hdc, old);
                DeleteObject(hfont);
                g.ReleaseHdc(hdc);
            }
        }
        catch (Exception) { return 0; }
    }
}
