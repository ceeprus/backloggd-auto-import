using System.Drawing;

namespace BackloggdLogger;

// A text link in the app's colours: Body in Link, underlined on hover, 24 tall with the 2 px focus ring
// in its focus padding, TextMuted while pressed. Click, Enter or Space raises LinkActivated once per press; Enter
// never reaches the window's AcceptButton.
sealed class ThemedLink : Control
{
    static readonly Font Underlined = new(Theme.Body, Theme.Body.Style | FontStyle.Underline);

    const int WM_KEYDOWN = 0x0100;

    bool _hot;
    bool _pressed;

    public event EventHandler? LinkActivated;

    // The focus ring shows from the start on the control a window opens with, not only after a key.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool AlwaysShowFocusWhenFocused { get; set; }

    public ThemedLink(string text, string? description = null)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.StandardClick, true);
        SetStyle(ControlStyles.StandardDoubleClick, false);
        Text = text;
        AccessibleName = text;
        AccessibleDescription = description;
        AccessibleRole = AccessibleRole.Link;
        Font = Theme.Body;
        ForeColor = Theme.Link;
        Cursor = Cursors.Hand;
        TabStop = true;
        AutoSize = true;
        Margin = new Padding(0);
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var t = TextRenderer.MeasureText(Text, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        var pad = Theme.Px(this, Theme.FocusPad);
        return new Size(t.Width + pad * 2, Math.Max(Theme.Px(this, 24), t.Height + pad * 2));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Surface);
        var pad = Theme.Px(this, Theme.FocusPad);
        var body = Rectangle.Inflate(ClientRectangle, -pad, -pad);
        TextRenderer.DrawText(g, Text, _hot && Enabled ? Underlined : Font, body, !Enabled ? Theme.TextDisabled : _pressed ? Theme.TextMuted : ForeColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoClipping);
        if (Focused && (ShowFocusCues || AlwaysShowFocusWhenFocused))
            Theme.DrawFocusRing(g, body, Theme.Px(this, Theme.ControlRadius), pad);
    }

    void Activate()
    {
        if (Enabled) LinkActivated?.Invoke(this, EventArgs.Empty);
    }

    // Enter is the link's own key, so the form's AcceptButton never sees it.
    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) == Keys.Enter && (keyData & Keys.Modifiers) == 0 || base.IsInputKey(keyData);

    // A held Enter repeats, also one first pressed on the control that had the focus before: only a new press counts.
    protected override void WndProc(ref Message m)
    {
        const long wasDown = 1 << 30;
        if (m.Msg == WM_KEYDOWN && (Keys)m.WParam == Keys.Enter && (m.LParam & wasDown) != 0) return;
        base.WndProc(ref m);
    }

    void Press(bool down)
    {
        if (_pressed == down) return;
        _pressed = down;
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space && e.Modifiers == 0) Press(true);
        if (e.KeyCode == Keys.Enter && e.Modifiers == 0) { e.Handled = e.SuppressKeyPress = true; Activate(); }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space && _pressed) { e.Handled = true; Press(false); Activate(); }
        base.OnKeyUp(e);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) Activate();
        base.OnMouseClick(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (CanSelect) Focus();
            Press(true);
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e) { Press(false); base.OnMouseUp(e); }

    // Without this a screen reader's "activate" does nothing.
    protected override AccessibleObject CreateAccessibilityInstance() => new LinkAccessible(this);

    sealed class LinkAccessible(ThemedLink link) : ControlAccessibleObject(link)
    {
        public override string DefaultAction => "Open";

        public override void DoDefaultAction() => link.Activate();
    }

    protected override void OnTextChanged(EventArgs e) { AccessibleName = Text; Invalidate(); base.OnTextChanged(e); }
    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (Theme.DragPress(this, e, ref _hot, ref _pressed)) Invalidate(); base.OnMouseMove(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { _pressed = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { _hot = _pressed = false; Invalidate(); base.OnEnabledChanged(e); }
}
