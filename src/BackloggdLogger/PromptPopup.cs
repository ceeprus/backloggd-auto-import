using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using BackloggdLogger.Core;

namespace BackloggdLogger;

sealed record MarkAsSelection(PlayedStatus? Status, bool? Playing, bool? Backlog, bool? Wishlist);

// Every metric below is at 96 DPI and scaled by the popup's DeviceDpi (the popup has no AutoScale).
sealed class PromptPopup : Form
{
    public const int PopupWidth = 440;
    const int Gap = 12;
    const int Pad = Theme.S4;
    const int AvatarSize = 48;
    const int AvatarGap = Theme.S3;
    const int BarHeight = 2;
    const int PadLeft = Pad + AvatarSize + AvatarGap;
    const int ChipGap = Theme.S2;
    const int CloseSize = 28;
    // The close glyph's centre sits this far from the popup's top and right edges.
    const int CloseCentre = 20;
    const int CloseGlyph = 10;
    const int ChevronSize = 12;
    const int ChevronGap = Theme.S2;
    const int WS_EX_TOPMOST = 0x00000008;
    const int WS_EX_TRANSPARENT = 0x00000020;
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WS_EX_NOACTIVATE = 0x08000000;
    const int GWL_EXSTYLE = -20;
    const int WM_MOUSEACTIVATE = 0x0021;
    const int MA_NOACTIVATE = 3;
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOZORDER = 0x0004;
    const uint SWP_NOACTIVATE = 0x0010;
    const int CS_DROPSHADOW = 0x00020000;
    const double MaxOpacity = 0.99;
    const int TitleLines = 3;
    internal const string NeverLabel = "Never ask again";
    // Fluent timing: enter slides 16 px in over 250 ms (Decelerate) while it fades in over 167 ms (Easy); exit
    // fades fast over 150 ms and slides 8 px toward the screen edge; restacking slides over 250 ms; Mark as grows over
    // 167-250 ms by distance. A slide or resize turned around mid-way goes on from the speed it has.
    const int EnterMs = 250;
    const int EnterFadeMs = 167;
    const int EnterOffset = 16;
    const int ExitMs = 150;
    const int ExitOffset = 8;
    const int SlideMs = 250;
    const int ResizeMinMs = 167;
    const int ResizeMaxMs = 250;
    const int BusyProbeMs = 250;
    static readonly IntPtr HWND_TOPMOST = new(-1);
    static readonly TimeSpan ResumeMin = TimeSpan.FromSeconds(3);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    static extern bool RedrawWindow(IntPtr hWnd, ref RECT update, IntPtr region, uint flags);

    const uint RDW_INVALIDATE = 0x0001;
    const uint RDW_ALLCHILDREN = 0x0080;
    const uint RDW_UPDATENOW = 0x0100;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    static extern bool SystemParametersInfo(uint action, uint param, ref bool value, uint winIni);

    const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

    // Windows "Animation effects" (Accessibility > Visual effects). Off: popups fade but never slide or grow.
    // Read at the start of each animation, so a change applies to the next one.
    static bool WindowsAnimates()
    {
        if (AnimatesOverride is { } fixedValue) return fixedValue();
        var on = true;
        return !SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref on, 0) || on;
    }

    // Placed popups in stack order from the corner, and popups waiting for room in arrival order.
    static readonly List<PromptPopup> Open = new();
    static readonly List<PromptPopup> Waiting = new();
    static long _arrivals;

    // Lets the UI self-check lay the stack out in a screen of its choosing. Never set by the app.
    internal static Func<Rectangle>? WorkingAreaOverride;

    // The same for the "Animation effects" setting.
    internal static Func<bool>? AnimatesOverride;

    // The device name of the screen picked in Settings.
    internal static Func<string?>? ScreenName;

    static Rectangle WorkingArea => WorkingAreaOverride?.Invoke() ?? PickedScreen(ScreenName?.Invoke()).WorkingArea;

    internal static Screen PickedScreen(string? name) =>
        Screen.AllScreens.FirstOrDefault(s => s.DeviceName == name) ?? Screen.PrimaryScreen!;

    static readonly Color Back = Theme.Surface;

    readonly FlowLayoutPanel _layout;
    readonly PopupCorner _corner;
    readonly bool _notice;
    readonly long _arrival = ++_arrivals;
    readonly float _scale;

    // One compositor-paced pump drives every moving part. Each animation reads its own clock, so the motion stays
    // even when frames arrive late.
    readonly Theme.FramePump _pump;
    readonly System.Windows.Forms.Timer _keepOnTop = new() { Interval = 500 };

    // An animation's clock. It starts at its first frame, so that frame is drawn at t = 0 instead of jumping ahead by
    // however long the first frame took to arrive. Popups that restack together share one, so their gaps hold still.
    sealed class Clock(long start = 0)
    {
        long _start = start;

        public double Ms
        {
            get
            {
                if (_start == 0) _start = Stopwatch.GetTimestamp();
                return Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
            }
        }

        // Linear progress over ms, done at once for a zero duration (animation effects off).
        public double T(double ms) => ms <= 0 ? 1 : Math.Min(1, Ms / ms);

        // A clock that starts where this one read ms.
        public Clock From(double ms) => new(_start + (long)(ms * Stopwatch.Frequency / 1000));
    }

    // A number on its way to another: Decelerate from rest. Sent somewhere else mid-way, it goes on from its last frame
    // with the speed it had, instead of stopping dead and starting over.
    sealed class Glide
    {
        Clock _clock = new();
        double _from;
        double _ms;
        double? _push;
        double _seen;
        double _speed;

        public bool Running { get; private set; }
        public double Value { get; private set; }
        public double To { get; private set; }

        // room: how far a turn around may still carry on the old way.
        public void Go(double from, double to, double ms, double room, Clock clock)
        {
            var moving = Running && _speed != 0;
            _from = Value = Running ? Value : from;
            _clock = moving ? _clock.From(_seen) : clock;
            _push = moving ? Theme.Ease.LimitPush(_from, to, _speed * ms, room) : null;
            To = to;
            _ms = ms;
            _seen = 0;
            if (!moving) _speed = 0;
            Running = true;
        }

        public void Step()
        {
            var ms = _clock.Ms;
            var t = _ms <= 0 ? 1 : Math.Min(1, ms / _ms);
            var value = _push is { } push ? Theme.Ease.Continue(_from, To, push, t) : _from + (To - _from) * Theme.Ease.Decelerate(t);
            if (ms > _seen) _speed = (value - Value) / (ms - _seen);
            _seen = ms;
            Value = value;
            if (t >= 1) Stop();
        }

        // Moves the whole glide, so it keeps its progress and speed.
        public void Shift(double by)
        {
            _from += by;
            Value += by;
            To += by;
        }

        public void Stop()
        {
            Running = false;
            _speed = 0;
        }
    }

    Clock _enterClock = new();
    bool _entering;
    int _enterPx;
    // Horizontal offset from the final x: the enter slide, then the exit slide.
    int _dx;

    readonly bool _hasCountdown;
    readonly Stopwatch _countdownClock = new();
    TimeSpan _lastCountdownTick;
    TimeSpan _lastProbe = TimeSpan.FromMilliseconds(-BusyProbeMs);
    TimeSpan _remaining;
    TimeSpan _total;
    bool _hovered;
    bool _countdownStopped;
    bool _shown;
    // The countdown end (in fractional px) the bar was last painted at; -1 before the first paint.
    double _barPainted = -1;

    readonly Glide _resize = new();
    Action? _afterResize;
    int _collapsedHeight;
    bool _measured;

    readonly Glide _slide = new();

    Clock _fadeClock = new();
    double _fadeFrom;
    int _exitFromDx;
    int _exitPx;
    bool _closing;

    // The avatar scaled once for this popup's DPI and clipped to the control radius.
    Bitmap? _avatar;

    bool _sawBusy;
    readonly Func<bool>? _busyProbe;
    readonly Action<bool>? _onTimedOut;
    readonly Action<bool>? _onEnded;
    bool _ended;
    Point _final;
    bool _placed;
    bool _dwmRounded;
    bool _expanded;
    readonly ChipButton? _openLogButton;
    readonly MarkAsButton? _markAsButton;
    readonly MarkAsPanel? _markAsPanel;
    readonly Action<MarkAsSelection>? _keepPick;
    bool _answered;

    public PromptPopup(string title, string body, IReadOnlyList<(string Label, Action? OnClick)> buttons, TimeSpan? timeout,
        Func<bool>? busyProbe = null, Action<bool>? onTimedOut = null, Action<MarkAsSelection?>? openLog = null,
        PopupCorner corner = PopupCorner.BottomRight, bool notice = false, Action<bool>? onEnded = null,
        Action<MarkAsSelection>? keepPick = null)
    {
        _keepPick = keepPick;
        _busyProbe = busyProbe;
        _onTimedOut = onTimedOut;
        _onEnded = onEnded;
        _corner = corner;
        _notice = notice;
        _scale = DeviceDpi / 96f;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        // Topmost comes from the window style and RaiseAboveGame, not the TopMost property: with that set, showing
        // the form takes the keyboard focus from a window of the app that is in front.
        StartPosition = FormStartPosition.Manual;
        BackColor = Back;
        ForeColor = Theme.Text;
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        Opacity = 0;
        Font = Theme.Body;
        Padding = new Padding(Px(PadLeft), Px(Pad), Px(Pad), Px(Pad));
        AccessibleName = title;
        AccessibleDescription = body;

        var chips = new List<Control>();
        var labels = new List<string>();
        if (openLog is not null)
        {
            _openLogButton = new ChipButton("Open log", ButtonKind.Primary, _scale) { TabStop = false };
            _openLogButton.Click += (_, _) =>
            {
                if (_closing) return;
                var choice = Picked ? _markAsPanel!.Selection : null;
                _answered = true;
                try { openLog(choice); }
                finally { End(byUser: true); BeginFade(); }
            };
            chips.Add(_openLogButton);
            labels.Add(_openLogButton.Text);
            _markAsButton = new MarkAsButton("Mark as", _scale) { TabStop = false };
            _markAsButton.Click += (_, _) => { if (!_closing) ToggleMarkAs(); };
            chips.Add(_markAsButton);
            labels.Add(_markAsButton.Text);
        }
        for (var i = 0; i < buttons.Count; i++)
        {
            var (label, onClick) = buttons[i];
            // The accent goes to a first button that does something; Close alone is no primary action.
            var kind = label == NeverLabel ? ButtonKind.Ghost : openLog is null && i == 0 && onClick is not null ? ButtonKind.Primary : ButtonKind.Secondary;
            var b = new ChipButton(label, kind, _scale) { TabStop = false };
            b.Click += (_, _) =>
            {
                if (_closing) return;
                _answered = true;
                try { onClick?.Invoke(); }
                finally { End(byUser: true); BeginFade(); }
            };
            chips.Add(b);
            labels.Add(label);
        }
        for (var i = 0; i < chips.Count; i++) chips[i].Margin = new Padding(0, 0, i == chips.Count - 1 ? 0 : Px(ChipGap), 0);
        Width = WidthFor(_scale, Theme.ButtonFont, labels, openLog is not null);

        var hit = Px(CloseSize);
        var close = new CloseButton(_scale)
        {
            Size = new Size(hit, hit),
            Location = new Point(Width - Px(CloseCentre) - hit / 2, Px(CloseCentre) - hit / 2),
            TabStop = false,
            AccessibleName = "Close",
        };
        close.Click += (_, _) => CloseByUser();

        _layout = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            BackColor = Back,
        };
        var inner = Width - Padding.Horizontal;
        // The header and title stop a gap short of the close button's hit area.
        var beside = close.Left - Px(Theme.S2) - Padding.Left;
        _layout.Controls.Add(new ThemedLabel("Backloggd Logger", Theme.Caption, Theme.TextSubtle, beside)
        {
            BackColor = Back,
            Margin = new Padding(0, 0, 0, Px(Theme.S1)),
        });
        _layout.Controls.Add(new ThemedLabel(ThemedLabel.Shorten(title, Theme.PopupTitle, beside, TitleLines), Theme.PopupTitle, Theme.Text, beside)
        {
            AccessibleName = title,
            BackColor = Back,
            Margin = new Padding(0, 0, 0, Px(body.Length > 0 ? Theme.S1 : Theme.S3)),
        });
        if (body.Length > 0)
        {
            _layout.Controls.Add(new ThemedLabel(body, Theme.Body, Theme.TextMuted, inner)
            {
                BackColor = Back,
                Margin = new Padding(0, 0, 0, Px(Theme.S3)),
            });
        }

        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0),
            BackColor = Back,
        };
        foreach (var c in chips) row.Controls.Add(c);
        _layout.Controls.Add(row);
        if (openLog is not null)
        {
            _markAsPanel = new MarkAsPanel(_scale) { Width = inner, Visible = false, Margin = new Padding(0, Px(Theme.S2), 0, 0) };
            _markAsPanel.Height = _markAsPanel.GetPreferredSize(Size.Empty).Height;
            _markAsPanel.Changed += ShowPrimary;
            _markAsPanel.Save += () => { _savePressed = true; CloseByUser(); };
            _layout.Controls.Add(_markAsPanel);
        }

        Controls.Add(_layout);
        Controls.Add(close);
        close.BringToFront();
        _layout.MouseDown += (_, _) => StopCountdown();
        StopCountdownOnMouseDown(_layout);

        _pump = new Theme.FramePump(this, OnFrame);
        _keepOnTop.Tick += (_, _) => RaiseAboveGame();

        if (timeout is { } t)
        {
            _hasCountdown = true;
            _remaining = t;
            _total = t;
        }
    }

    int Px(int v) => (int)Math.Round(v * _scale);

    // A choice in the open list that Save keeps and Open log takes along.
    bool Picked => _expanded && _markAsPanel is { } panel && panel.Choice.CanSave;

    bool _savePressed;

    // One accent button at a time: Save while there is a choice to save, Open log otherwise.
    void ShowPrimary() => _openLogButton!.Kind = Picked ? ButtonKind.Secondary : ButtonKind.Primary;

    void CloseByUser()
    {
        End(byUser: true);
        BeginFade();
    }

    // Says once how the popup ended: by the user, or without an answer. A changed Mark as choice is kept whenever
    // it ends with Save, the x or no answer; Skip, Never ask again and Open log keep nothing.
    void End(bool byUser)
    {
        if (_ended) return;
        _ended = true;
        if (!_answered && _keepPick is not null && Picked && (_savePressed || _markAsPanel!.Choice.Changed))
        {
            try { _keepPick(_markAsPanel!.Selection); }
            catch (Exception ex) { Log.Write("errors", "popup keep pick: " + ex); }
        }
        try { _onEnded?.Invoke(byUser); }
        catch (Exception ex) { Log.Write("errors", "popup ended: " + ex); }
    }

    static int Scaled(int v, float scale) => (int)Math.Round(v * scale);

    static Size ChipSize(string text, Font font, float scale) => Theme.ButtonSize(text, font, scale, 0, Theme.PopupButtonPadding);

    static Size MarkAsSize(string text, Font font, float scale)
    {
        var s = ChipSize(text, font, scale);
        return new Size(s.Width + Scaled(ChevronGap + ChevronSize, scale), s.Height);
    }

    // 440 at 96 DPI scaled, or wider when the scaled buttons need more room on their one row.
    internal static int WidthFor(float scale, Font buttonFont, IReadOnlyList<string> labels, bool markAs)
    {
        var row = 0;
        for (var i = 0; i < labels.Count; i++)
            row += (markAs && i == 1 ? MarkAsSize(labels[i], buttonFont, scale) : ChipSize(labels[i], buttonFont, scale)).Width;
        row += Scaled(ChipGap, scale) * Math.Max(0, labels.Count - 1);
        return Math.Max(Scaled(PopupWidth, scale), Scaled(PadLeft, scale) + row + Scaled(Pad, scale));
    }

    internal bool HasCountdown => _hasCountdown;

    internal bool IsNotice => _notice;

    internal bool IsWaiting => Waiting.Contains(this);

    internal bool CountdownRunning => _hasCountdown && _shown && _placed && !_countdownStopped && !_closing;

    // Where the countdown line ends for the time left right now, in fractional px; 0 once the countdown is stopped.
    double CountdownEnd =>
        _total > TimeSpan.Zero ? Width * Math.Clamp(_remaining.TotalMilliseconds / _total.TotalMilliseconds, 0, 1) : 0;

    // Width of the countdown line rounded to whole px.
    internal int CountdownWidth => (int)Math.Round(CountdownEnd);

    // 2 px at 96 DPI, 3 at 125%: away from zero, as the focus rings round.
    int BarPx => (int)Math.Round(BarHeight * _scale, MidpointRounding.AwayFromZero);

    Rectangle BarRect => new(0, Height - BarPx, Width, BarPx);

    // A frame that throws would throw again on every next one: it is logged once, the pump stops, and a popup on its
    // way out goes at once.
    bool OnFrame()
    {
        try { return Step(); }
        catch (Exception ex)
        {
            Log.Write("errors", "popup animation: " + ex);
            if (_closing && !IsDisposed) Close();
            return false;
        }
    }

    // One frame of every running animation; false once nothing moves, which stops the pump.
    bool Step()
    {
        if (IsDisposed) return false;
        // Read before stepping: the frame that ends a slide still has to put the window at its end.
        var moving = _entering || _slide.Running;
        if (_entering) StepEnter();
        if (_slide.Running) _slide.Step();
        if (moving) PlaceWindow();
        if (_resize.Running) StepResize();
        if (CountdownRunning) StepCountdown();
        if (_closing) StepExit();
        if (IsDisposed) return false;
        var animating = _entering || _slide.Running || _resize.Running || _closing;
        _pump.Slow = !animating;
        return animating || CountdownRunning;
    }

    void Animate()
    {
        if (!IsDisposed) _pump.Start();
    }

    // Repaints only the bar columns between the last painted end and the new one; nothing when the end moved less
    // than one alpha step of the last column.
    void InvalidateBar()
    {
        var now = CountdownEnd;
        if (_barPainted < 0)
        {
            Invalidate(BarRect);
            return;
        }
        if (Math.Abs(now - _barPainted) * 255 < 1) return;
        var from = (int)Math.Floor(Math.Min(now, _barPainted));
        var to = (int)Math.Ceiling(Math.Max(now, _barPainted));
        Invalidate(new Rectangle(from, BarRect.Y, to - from + 1, BarRect.Height));
    }

    void StepCountdown()
    {
        var now = _countdownClock.Elapsed;
        var dt = now - _lastCountdownTick;
        _lastCountdownTick = now;
        if (!_sawBusy && _busyProbe is { } probe && (now - _lastProbe).TotalMilliseconds >= BusyProbeMs)
        {
            _lastProbe = now;
            try { _sawBusy = probe(); }
            catch { }
        }
        if (Bounds.Contains(Cursor.Position))
        {
            _hovered = true;
            return;
        }
        if (_hovered)
        {
            _hovered = false;
            // At least 3 s after the cursor leaves; the total grows with it, so the line goes on
            // from the same width instead of jumping back.
            if (_remaining < ResumeMin && _remaining > TimeSpan.Zero)
            {
                _total = TimeSpan.FromTicks((long)(_total.Ticks * (ResumeMin.TotalMilliseconds / _remaining.TotalMilliseconds)));
                _remaining = ResumeMin;
            }
        }
        _remaining -= dt;
        if (_remaining <= TimeSpan.Zero)
        {
            _remaining = TimeSpan.Zero;
            try { _onTimedOut?.Invoke(_sawBusy); }
            catch (Exception ex) { Log.Write("errors", "popup timeout: " + ex); }
            End(byUser: false);
            BeginFade();
        }
        else InvalidateBar();
    }

    void StopCountdownOnMouseDown(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            c.MouseDown += (_, _) => StopCountdown();
            StopCountdownOnMouseDown(c);
        }
    }

    void StopCountdown()
    {
        if (_countdownStopped || _closing) return;
        _countdownStopped = true;
        _countdownClock.Stop();
        _total = TimeSpan.Zero;
        Invalidate(BarRect);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        StopCountdown();
        base.OnMouseDown(e);
    }

    void ToggleMarkAs()
    {
        if (_markAsPanel is null || _markAsButton is null) return;
        StopCountdown();
        _expanded = !_expanded;
        _markAsButton.Expanded = _expanded;
        ShowPrimary();
        if (_expanded)
        {
            _markAsPanel.Visible = true;
            ResizeTo(MakeRoom(MeasureHeight()), null);
        }
        else ResizeTo(_collapsedHeight, () => _markAsPanel.Visible = false);
    }

    int MeasureHeight() =>
        Math.Max(_layout.GetPreferredSize(new Size(Width - Padding.Horizontal, 0)).Height + Padding.Vertical, Px(Pad) * 2 + Px(AvatarSize));

    // Starts from the current height, so a second click mid-way turns the resize around instead of jumping,
    // never past the height it was going to. Duration grows with the distance: 167 ms plus 0.4 ms per 96-DPI px, at
    // most 250 ms.
    void ResizeTo(int height, Action? after)
    {
        _afterResize = after;
        var distance = Math.Abs(height - Height) / _scale;
        var ms = WindowsAnimates() ? Math.Clamp(ResizeMinMs + 0.4 * distance, ResizeMinMs, ResizeMaxMs) : 0;
        _resize.Go(Height, height, ms, Math.Abs(_resize.To - _resize.Value), new Clock());
        Animate();
    }

    void StepResize()
    {
        _resize.Step();
        SetHeight((int)Math.Round(_resize.Value));
        if (_resize.Running) return;
        var after = _afterResize;
        _afterResize = null;
        after?.Invoke();
        BringBack(_corner);
    }

    // The stack: popups of one corner sit in a column from it, 12 px apart, never overlapping or leaving the working
    // area. For room, the oldest notices are dismissed first, then popups wait and come back in order.

    bool StacksUp => _corner == PopupCorner.BottomRight;

    // The height the stack has to plan for: a popup that is growing counts at its final height.
    int PlannedHeight => _resize.Running ? Math.Max(Height, (int)_resize.To) : Height;

    int Room => WorkingArea.Height - 2 * Px(Gap);

    static List<PromptPopup> Stack(PopupCorner corner) =>
        Open.Where(p => p._corner == corner && !p._closing && !p.IsDisposed).ToList();

    int TopFor(int near, int height)
    {
        var area = WorkingArea;
        return StacksUp ? area.Bottom - Px(Gap) - near - height : area.Top + Px(Gap) + near;
    }

    static void Arrange(PopupCorner corner, bool animate)
    {
        var near = 0;
        var clock = new Clock();
        foreach (var p in Stack(corner))
        {
            p.MoveTo(p.TopFor(near, p.Height), animate, clock);
            near += p.Height + p.Px(Gap);
        }
    }

    int CurrentY => _slide.Running ? (int)Math.Round(_slide.Value) : _final.Y;

    // An animated move slides from where the popup is now (retargeting a slide already running); a move that
    // doesn't animate shifts a running slide with it instead of snapping it to its end.
    void MoveTo(int y, bool animate, Clock clock)
    {
        var x = WorkingArea.Right - Px(Gap) - Width;
        if (!IsHandleCreated || !Visible)
        {
            _slide.Stop();
            _final = new Point(x, y);
            Location = new Point(x + _dx, y);
            return;
        }
        if (_slide.Running && _final == new Point(x, y)) return;
        if (animate)
        {
            if (CurrentY != y && WindowsAnimates())
            {
                // Turned around, it never carries on past the gap to its neighbour.
                _slide.Go(CurrentY, y, SlideMs, Px(Gap), clock);
                _final = new Point(x, y);
                Animate();
                return;
            }
            // Already there, or animation effects are off.
            _slide.Stop();
            _final = new Point(x, y);
            PlaceWindow();
            return;
        }
        Shift(y);
        _final = new Point(x, _final.Y);
        PlaceWindow();
    }

    // Moves the final place to y; a running slide moves by the same amount, so it keeps its progress.
    void Shift(int y)
    {
        _slide.Shift(y - _final.Y);
        _final = new Point(_final.X, y);
    }

    void PlaceWindow()
    {
        if (IsHandleCreated && !IsDisposed)
            SetWindowPos(Handle, IntPtr.Zero, _final.X + _dx, CurrentY, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    // Keeps the edge at the popup's corner still (bottom for bottom right, top for top right); the
    // popups beyond it move with the growth.
    void SetHeight(int height)
    {
        if (height == Height || !IsHandleCreated || IsDisposed) return;
        var old = Height;
        var near = 0;
        foreach (var p in Stack(_corner))
        {
            if (p == this) break;
            near += p.Height + p.Px(Gap);
        }
        Shift(TopFor(near, height));
        SetWindowPos(Handle, IntPtr.Zero, _final.X + _dx, CurrentY, Width, height, SWP_NOZORDER | SWP_NOACTIVATE);
        Arrange(_corner, animate: false);
        PaintStrip(old, height);
    }

    // Paints the rows a resize uncovers (and the bottom edge it moves) in this frame, children included, so the
    // grown window never shows an unpainted strip until the next paint message.
    void PaintStrip(int from, int to)
    {
        var rect = new RECT
        {
            Left = 0,
            Top = Math.Max(0, Math.Min(from, to) - BarPx - 1),
            Right = Width,
            Bottom = Math.Max(from, to),
        };
        RedrawWindow(Handle, ref rect, IntPtr.Zero, RDW_INVALIDATE | RDW_ALLCHILDREN | RDW_UPDATENOW);
    }

    void Measure()
    {
        if (_measured) return;
        _measured = true;
        Height = _collapsedHeight = MeasureHeight();
    }

    // Puts the popup at the far end of its corner's column, dismissing the oldest notices when
    // that is what it takes. False when even then there is no room.
    bool TryPlace()
    {
        while (true)
        {
            var stack = Stack(_corner);
            var used = stack.Sum(p => p.PlannedHeight + p.Px(Gap));
            if (stack.Count == 0 || used + Height <= Room)
            {
                Open.Add(this);
                _placed = true;
                Arrange(_corner, animate: true);
                return true;
            }
            if (stack.FirstOrDefault(p => p._notice) is not { } notice) return false;
            notice.BeginFade(reflow: false);
        }
    }

    // Frees room for this popup to grow to target; returns the height it may grow to.
    int MakeRoom(int target)
    {
        var changed = false;
        while (true)
        {
            var stack = Stack(_corner);
            var total = stack.Sum(p => (p == this ? target : p.PlannedHeight) + p.Px(Gap)) - Px(Gap);
            if (total <= Room) break;
            if (stack.FirstOrDefault(p => p != this && p._notice) is { } notice)
            {
                notice.BeginFade(reflow: false);
                changed = true;
                continue;
            }
            var i = stack.IndexOf(this);
            var other = i < stack.Count - 1 ? stack[^1] : i > 0 ? stack[i - 1] : null;
            if (other is null)
            {
                target = Math.Max(Height, Room);
                break;
            }
            other.Hold();
            changed = true;
        }
        if (changed) Arrange(_corner, animate: true);
        return target;
    }

    void Hold()
    {
        Open.Remove(this);
        _placed = false;
        _countdownClock.Stop();
        _entering = false;
        _slide.Stop();
        _dx = 0;
        Waiting.Add(this);
        Waiting.Sort((a, b) => Math.Sign(a._arrival - b._arrival));
        Hide();
    }

    // A waiting notice stays waiting while a question that arrived after it waits too: the question
    // would dismiss it to make room the moment it came back, so it would only flash.
    static void BringBack(PopupCorner corner)
    {
        if (Open.Any(p => p._corner == corner && p._resize.Running && !p.IsDisposed)) return;
        var skipped = false;
        var placed = false;
        foreach (var w in Waiting.Where(w => w._corner == corner).ToList())
        {
            if (w.IsDisposed || w._closing)
            {
                Waiting.Remove(w);
                continue;
            }
            if (w._notice && Waiting.Any(q => q._corner == corner && !q._notice && q._arrival > w._arrival && !q.IsDisposed && !q._closing))
            {
                skipped = true;
                continue;
            }
            if (!w.TryPlace()) return;
            Waiting.Remove(w);
            w.Show();
            placed = true;
        }
        // The questions are in: a skipped notice may come back now if there is room left.
        if (skipped && placed) BringBack(corner);
    }

    protected override void SetVisibleCore(bool value)
    {
        if (value && !Visible)
        {
            if (!_placed)
            {
                Measure();
                var queued = Waiting.Any(w => w != this && w._corner == _corner && w._arrival < _arrival && !w.IsDisposed);
                if (_closing || queued || !TryPlace())
                {
                    if (!_closing && !Waiting.Contains(this))
                    {
                        Waiting.Add(this);
                        Waiting.Sort((a, b) => Math.Sign(a._arrival - b._arrival));
                    }
                    return;
                }
                Waiting.Remove(this);
            }
            if (_shown)
            {
                Opacity = 0;
                base.SetVisibleCore(true);
                StartEnter();
                return;
            }
        }
        base.SetVisibleCore(value);
    }

    // Closes every popup, waiting ones too. Used by the UI self-check between its sections.
    internal static void CloseAll()
    {
        foreach (var w in Waiting.ToList()) w.Dispose();
        Waiting.Clear();
        foreach (var p in Open.ToList()) p.Close();
    }

    void StartEnter()
    {
        RaiseAboveGame();
        _entering = true;
        _enterPx = WindowsAnimates() ? Px(EnterOffset) : 0;
        _dx = _enterPx;
        PlaceWindow();
        _enterClock = new Clock();
        if (CountdownRunning) _countdownClock.Start();
        Animate();
    }

    // Slides in from 16 px toward the screen edge (none with animation effects off) while it fades in.
    void StepEnter()
    {
        var ms = _enterClock.Ms;
        _dx = (int)Math.Round(_enterPx * (1 - Theme.Ease.Decelerate(ms / EnterMs)));
        Opacity = MaxOpacity * Theme.Ease.Easy(ms / EnterFadeMs);
        if (ms < (_enterPx > 0 ? EnterMs : EnterFadeMs)) return;
        _dx = 0;
        Opacity = MaxOpacity;
        _entering = false;
    }

    void BeginFade(bool reflow = true)
    {
        if (_closing) return;
        _closing = true;
        _entering = false;
        // A popup outside the stack can't resize in place, so it goes at the height it has.
        _resize.Stop();
        _afterResize = null;
        _countdownClock.Stop();
        _fadeFrom = Opacity;
        _exitFromDx = _dx;
        _exitPx = WindowsAnimates() ? Px(ExitOffset) : 0;
        _fadeClock = new Clock();
        // The popups that slide into its place pass over it.
        _keepOnTop.Stop();
        foreach (var p in Stack(_corner)) p.RaiseAboveGame();
        // It takes no clicks, so nothing it still covers is out of reach.
        if (IsHandleCreated)
            SetWindowLongPtr(Handle, GWL_EXSTYLE, (IntPtr)(GetWindowLongPtr(Handle, GWL_EXSTYLE).ToInt64() | WS_EX_TRANSPARENT));
        Animate();
        if (!reflow) return;
        Arrange(_corner, animate: true);
        BringBack(_corner);
    }

    // Fades out fast ((1 - t)^2, most of it early) while it slides 8 px toward the screen edge, fastest at
    // first: later on it is too faint for the slide to be seen.
    void StepExit()
    {
        var t = _fadeClock.T(ExitMs);
        Opacity = _fadeFrom * (1 - t) * (1 - t);
        _dx = _exitFromDx + (int)Math.Round(_exitPx * Theme.Ease.Decelerate(t));
        PlaceWindow();
        if (t < 1.0) return;
        _pump.Stop();
        Close();
    }

    protected override bool ShowWithoutActivation => true;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEACTIVATE)
        {
            m.Result = (IntPtr)MA_NOACTIVATE;
            return;
        }
        base.WndProc(ref m);
    }

    class NoFocusButton : Button
    {
        protected bool Hot;
        protected bool Pressed;

        public NoFocusButton()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            BackColor = Back;
        }

        protected override bool ShowFocusCues => false;
        protected override void OnMouseEnter(EventArgs e) { Hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hot = false; Pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (Theme.DragPress(this, e, ref Hot, ref Pressed)) Invalidate(); base.OnMouseMove(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { Pressed = true; Invalidate(); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; Invalidate(); base.OnMouseUp(e); }
    }

    sealed class ChipButton : NoFocusButton
    {
        ButtonKind _kind;
        readonly float _scale;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public ButtonKind Kind
        {
            get => _kind;
            set { _kind = value; Invalidate(); }
        }

        public ChipButton(string text, ButtonKind kind, float scale)
        {
            _kind = kind;
            _scale = scale;
            Text = text;
            Font = Theme.ButtonFont;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            AccessibleName = text;
        }

        public override Size GetPreferredSize(Size proposedSize) => ChipSize(Text, Font, _scale);

        protected override void OnPaint(PaintEventArgs e) =>
            Theme.PaintButton(e.Graphics, ClientRectangle, Back, _kind, Text, Font, true, Hot, Pressed, false, 0, Scaled(Theme.ControlRadius, _scale));
    }

    // The 10 px close glyph in text-subtle in a 28 px hit area; hover fills it raised (like a ghost button) and turns
    // the glyph to text, press fills it surface-alt.
    sealed class CloseButton(float scale) : NoFocusButton
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Back);
            if (Hot)
            {
                Theme.Crisp(g);
                var body = new RectangleF(0, 0, Width, Height);
                var radius = Scaled(Theme.ControlRadius, scale);
                using var path = Theme.Round(body, radius);
                using var brush = new SolidBrush(Pressed ? Theme.SurfaceAlt : Theme.Raised);
                g.FillPath(brush, path);
                Theme.ContrastEdge(g, body, radius, Hot, Pressed);
            }
            Theme.DrawGlyph(g, Theme.GlyphClose, Scaled(CloseGlyph, scale), Hot ? Theme.Text : Theme.TextSubtle, ClientRectangle);
        }
    }

    sealed class MarkAsButton : NoFocusButton
    {
        readonly float _scale;
        bool _expanded;

        public MarkAsButton(string text, float scale)
        {
            _scale = scale;
            Text = text;
            Font = Theme.ButtonFont;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            AccessibleName = text;
            AccessibleRole = AccessibleRole.ButtonDropDown;
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Expanded
        {
            get => _expanded;
            set { _expanded = value; AccessibleDescription = value ? "Expanded" : "Collapsed"; Invalidate(); }
        }

        public override Size GetPreferredSize(Size proposedSize) => MarkAsSize(Text, Font, _scale);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Back);
            Theme.Crisp(g);
            // Expanded reads as held (highlight). A brighter fill would be too light for the text, so hovering it then
            // adds an edge.
            var body = new RectangleF(0, 0, Width, Height);
            var radius = Scaled(Theme.ControlRadius, _scale);
            using (var path = Theme.Round(body, radius))
            using (var brush = new SolidBrush(Pressed ? Theme.SurfaceAlt : _expanded || Hot ? Theme.Highlight : Theme.Raised))
                g.FillPath(brush, path);
            if (_expanded && Hot && !Pressed) Theme.DrawEdge(g, body, radius, Theme.TextSubtle);
            Theme.ContrastEdge(g, body, radius, Hot, Pressed);
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.Left;
            var gap = Scaled(ChevronGap, _scale);
            var chevron = Scaled(ChevronSize, _scale);
            var tw = TextRenderer.MeasureText(g, Text, Font, Size.Empty, flags).Width;
            var x = (Width - tw - gap - chevron) / 2;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, tw + 1, Height), Theme.Text, flags);
            Theme.DrawGlyph(g, _expanded ? Theme.GlyphChevronUp : Theme.GlyphChevronDown, chevron, Theme.Text,
                new Rectangle(x + tw + gap, 0, chevron, Height));
        }
    }

    sealed class MarkAsPanel : Control
    {
        const int SectionGap = Theme.S2;
        const int RowHeight = Theme.RowHeight;
        const int RowGap = Theme.S1;
        const int ToggleHeight = Theme.ButtonHeight;
        const int ToggleGap = Theme.S2;
        const int Square = Theme.StatusSquare;
        const int Inset = Theme.S3;
        const int IconSize = 14;
        const int IconGap = Theme.S2;
        const int NameGap = Theme.S2;
        const int CheckSize = 12;
        const int CheckGap = Theme.S2;
        const int ToggleCount = 3;
        static readonly char[] ToggleGlyphs = { Theme.GlyphPlay, Theme.GlyphLibrary, Theme.GlyphGift };

        static readonly (PlayedStatus Status, string Name, string Description, Color Color)[] Statuses =
        {
            (PlayedStatus.Played, "Played", "Nothing specific", Theme.StatusPlayed),
            (PlayedStatus.Completed, "Completed", "Beat your main objective", Theme.StatusCompleted),
            (PlayedStatus.Retired, "Retired", "No ending to reach", Theme.StatusRetired),
            (PlayedStatus.Shelved, "Shelved", "May pick up later", Theme.StatusShelved),
            (PlayedStatus.Abandoned, "Abandoned", "Staying unfinished", Theme.StatusAbandoned),
        };

        static readonly string[] ToggleNames = { "Playing", "Backlog", "Wishlist" };
        const string SaveLabel = "Save";

        // Items in order: the statuses, the toggles, Save.
        static readonly int SaveItem = Statuses.Length + ToggleCount;
        static readonly int ItemCount = SaveItem + 1;

        readonly MarkAsChoice _choice = new();
        readonly float _scale;
        int _hot = -1;
        int _pressed = -1;

        public MarkAsPanel(float scale)
        {
            _scale = scale;
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            BackColor = Back;
            AccessibleName = "Mark as";
            AccessibleRole = AccessibleRole.Grouping;
        }

        // The choice changed, and the user pressed Save (only while there is a change to save).
        public event Action? Changed;
        public event Action? Save;

        int S(int v) => Scaled(v, _scale);

        public MarkAsChoice Choice => _choice;

        public MarkAsSelection Selection => new(_choice.Status, _choice.Sent(Shelf.Playing), _choice.Sent(Shelf.Backlog), _choice.Sent(Shelf.Wishlist));

        int RowsTop => 1 + S(SectionGap);

        int TogglesTop => RowsTop + Statuses.Length * S(RowHeight) + (Statuses.Length - 1) * S(RowGap) + S(SectionGap) + 1 + S(SectionGap);

        int SaveTop => TogglesTop + S(ToggleHeight) + S(SectionGap) + 1 + S(SectionGap);

        public override Size GetPreferredSize(Size proposedSize) => new(Width, SaveTop + S(ToggleHeight));

        Rectangle ItemRect(int i)
        {
            if (i < Statuses.Length) return new Rectangle(0, RowsTop + i * (S(RowHeight) + S(RowGap)), Width, S(RowHeight));
            if (i == SaveItem) return new Rectangle(0, SaveTop, Width, S(ToggleHeight));
            // Each edge rounds on its own, so the widths differ by at most a pixel.
            var t = i - Statuses.Length;
            var step = Width + S(ToggleGap);
            var x = t * step / ToggleCount;
            return new Rectangle(x, TogglesTop, (t + 1) * step / ToggleCount - S(ToggleGap) - x, S(ToggleHeight));
        }

        int ItemAt(Point p)
        {
            for (var i = 0; i < ItemCount; i++)
                if (ItemRect(i).Contains(p)) return i;
            return -1;
        }

        void Choose(int i)
        {
            if (i == SaveItem)
            {
                if (_choice.CanSave) Save?.Invoke();
                return;
            }
            if (i < Statuses.Length) _choice.Pick(Statuses[i].Status);
            else _choice.Toggle((Shelf)(i - Statuses.Length));
            Invalidate();
            Changed?.Invoke();
            AccessibilityNotifyClients(AccessibleEvents.StateChange, i);
        }

        protected override AccessibleObject CreateAccessibilityInstance() => new PanelAccess(this);

        // The drawn items as children, so a screen reader or voice control can name and use them.
        sealed class PanelAccess : ControlAccessibleObject
        {
            readonly ItemAccess[] _items;

            public PanelAccess(MarkAsPanel panel) : base(panel) =>
                _items = Enumerable.Range(0, ItemCount).Select(i => new ItemAccess(panel, this, i)).ToArray();

            public override int GetChildCount() => _items.Length;
            public override AccessibleObject? GetChild(int index) => index >= 0 && index < _items.Length ? _items[index] : null;
        }

        sealed class ItemAccess(MarkAsPanel panel, AccessibleObject parent, int i) : AccessibleObject
        {
            bool On => i < Statuses.Length ? panel._choice.Status == Statuses[i].Status : i < SaveItem && panel._choice.IsOn((Shelf)(i - Statuses.Length));

            public override string? Name =>
                i < Statuses.Length ? $"{Statuses[i].Name}, {Statuses[i].Description}" : i < SaveItem ? ToggleNames[i - Statuses.Length] : SaveLabel;
            public override AccessibleRole Role =>
                i < Statuses.Length ? AccessibleRole.RadioButton : i < SaveItem ? AccessibleRole.CheckButton : AccessibleRole.PushButton;
            public override AccessibleStates State =>
                On ? AccessibleStates.Checked : i == SaveItem && !panel._choice.CanSave ? AccessibleStates.Unavailable : AccessibleStates.None;
            public override Rectangle Bounds => panel.RectangleToScreen(panel.ItemRect(i));
            public override AccessibleObject? Parent => parent;
            public override string? DefaultAction => i == SaveItem ? "Press" : On ? "Uncheck" : "Check";
            public override void DoDefaultAction() => panel.Choose(i);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var hit = ItemAt(e.Location);
            if (hit != _hot) { _hot = hit; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hot = -1;
            _pressed = -1;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _hot = _pressed = ItemAt(e.Location); Invalidate(); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                var hit = ItemAt(e.Location);
                if (hit >= 0 && hit == _pressed) Choose(hit);
                _pressed = -1;
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Back);
            using (var line = new SolidBrush(Theme.Border))
            {
                g.FillRectangle(line, 0, 0, Width, 1);
                g.FillRectangle(line, 0, TogglesTop - S(SectionGap) - 1, Width, 1);
                g.FillRectangle(line, 0, SaveTop - S(SectionGap) - 1, Width, 1);
            }
            for (var i = 0; i < Statuses.Length; i++) PaintRow(g, i);
            for (var t = 0; t < ToggleCount; t++) PaintToggle(g, t);
            var save = ItemRect(SaveItem);
            // PaintButton clears what it is given to paint on.
            g.SetClip(save);
            Theme.PaintButton(g, save, Back, ButtonKind.Primary, SaveLabel, Theme.ButtonFont, _choice.CanSave, _hot == SaveItem, PressedOn(SaveItem), false, 0, S(Theme.ControlRadius));
            g.ResetClip();
        }

        // Dragged off the item, a press does nothing, so it doesn't look held either.
        bool PressedOn(int i) => _pressed == i && _hot == i;

        const TextFormatFlags LabelFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.Left;

        // Names are short and always drawn in full, measured against the room they really have.
        internal Rectangle NameRect(Graphics g, int i)
        {
            var r = ItemRect(i);
            var x = r.X + S(Inset) + S(Square) + S(NameGap);
            var room = Math.Max(0, r.Right - S(Inset) - x);
            var w = TextRenderer.MeasureText(g, Statuses[i].Name, Theme.Body, new Size(room, r.Height), LabelFlags).Width;
            return new Rectangle(x, r.Y, Math.Min(w + 1, room), r.Height);
        }

        internal Rectangle ToggleLabelRect(Graphics g, int t)
        {
            var r = ItemRect(Statuses.Length + t);
            var room = Math.Max(0, r.Width - S(IconSize) - S(IconGap));
            var w = Math.Min(TextRenderer.MeasureText(g, ToggleNames[t], Theme.ButtonFont, new Size(room, r.Height), LabelFlags).Width + 1, room);
            var x = r.X + (r.Width - S(IconSize) - S(IconGap) - w) / 2;
            return new Rectangle(x + S(IconSize) + S(IconGap), r.Y, w, r.Height);
        }

        // Right of the description, where the selected row's check sits; kept free on every row so the
        // descriptions end in one column.
        Rectangle CheckRect(Rectangle row) => new(row.Right - S(Inset) - S(CheckSize), row.Y, S(CheckSize), row.Height);

        void PaintRow(Graphics g, int i)
        {
            var (status, name, description, color) = Statuses[i];
            var r = ItemRect(i);
            var selected = _choice.Status == status;
            var pressed = PressedOn(i);
            var hot = _hot == i;
            var filled = pressed || selected || hot;
            var radius = S(Theme.ControlRadius);
            Theme.Crisp(g);
            if (filled)
            {
                using var path = Theme.Round(r, radius);
                using var brush = new SolidBrush(pressed ? Theme.SurfaceAlt : selected ? Theme.Highlight : Theme.Raised);
                g.FillPath(brush, path);
            }
            else Theme.DrawEdge(g, r, radius, Theme.Border);
            if (selected && hot && !pressed) Theme.DrawEdge(g, r, radius, Theme.TextSubtle);
            if (filled) Theme.ContrastEdge(g, r, radius, hot, pressed);
            g.SmoothingMode = SmoothingMode.None;
            var square = new Rectangle(r.X + S(Inset), r.Y + (r.Height - S(Square)) / 2, S(Square), S(Square));
            // Some status colours are too close to the fills; every one stands out on the surface.
            if (filled)
                using (var brush = new SolidBrush(Back))
                    g.FillRectangle(brush, Rectangle.Inflate(square, S(1), S(1)));
            using (var brush = new SolidBrush(color))
                g.FillRectangle(brush, square);
            var nameRect = NameRect(g, i);
            TextRenderer.DrawText(g, name, Theme.Body, nameRect, Theme.Text, LabelFlags);
            var descX = nameRect.Right + S(NameGap);
            var check = CheckRect(r);
            TextRenderer.DrawText(g, description, Theme.Caption, new Rectangle(descX, r.Y, Math.Max(0, check.X - S(CheckGap) - descX), r.Height),
                selected || pressed ? Theme.TextMuted : Theme.TextSubtle,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
            // The selection is never colour alone.
            if (selected) Theme.DrawGlyph(g, Theme.GlyphCheck, S(CheckSize), Theme.Text, check);
        }

        void PaintToggle(Graphics g, int t)
        {
            var i = Statuses.Length + t;
            var r = ItemRect(i);
            var on = _choice.IsOn((Shelf)t);
            var pressed = PressedOn(i);
            var hot = _hot == i;
            var fill = on
                ? pressed ? Theme.AccentPressed : hot ? Theme.AccentHover : Theme.Accent
                : pressed ? Theme.SurfaceAlt : hot ? Theme.Highlight : Theme.Raised;
            var fore = on ? Theme.OnAccent : Theme.Text;
            Theme.Crisp(g);
            using (var path = Theme.Round(r, S(Theme.ControlRadius)))
            using (var brush = new SolidBrush(fill))
                g.FillPath(brush, path);
            if (on && hot && !pressed) Theme.DrawEdge(g, r, S(Theme.ControlRadius), Theme.HighContrast ? Theme.OnAccent : Theme.Link);
            else Theme.ContrastEdge(g, r, S(Theme.ControlRadius), hot, pressed);
            var label = ToggleLabelRect(g, t);
            // On is never colour alone.
            Theme.DrawGlyph(g, on ? Theme.GlyphCheck : ToggleGlyphs[t], S(IconSize), fore, new Rectangle(label.X - S(IconGap) - S(IconSize), r.Y, S(IconSize), r.Height));
            TextRenderer.DrawText(g, ToggleNames[t], Theme.ButtonFont, label, fore, LabelFlags);
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _dwmRounded = Theme.RoundCorners(Handle, Theme.DWMWCP_ROUND);
        if (_dwmRounded) Theme.BorderColor(Handle, Theme.Border);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(Back);
        var avatar = Avatar();
        var at = new Rectangle(Px(Pad), Px(Pad), avatar.Width, avatar.Height);
        if (e.ClipRectangle.IntersectsWith(at))
        {
            // Already at its drawn size: a 1:1 copy, no resampling per paint.
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(avatar, at);
            g.PixelOffsetMode = PixelOffsetMode.Default;
        }
        if (!_dwmRounded)
        {
            using var pen = new Pen(Theme.Border);
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
        // Linear: whole columns in text-subtle, then the last column at the fraction it is covered, so the end
        // glides instead of stepping a pixel at a time.
        var end = CountdownEnd;
        var bar = BarRect;
        if (e.ClipRectangle.IntersectsWith(bar)) _barPainted = end;
        var full = (int)end;
        if (full > 0)
        {
            using var brush = new SolidBrush(Theme.TextSubtle);
            g.FillRectangle(brush, 0, bar.Y, full, bar.Height);
        }
        var alpha = (int)Math.Round((end - full) * 255);
        if (alpha > 0 && full < Width)
        {
            using var brush = new SolidBrush(Color.FromArgb(alpha, Theme.TextSubtle));
            g.FillRectangle(brush, full, bar.Y, 1, bar.Height);
        }
    }

    Bitmap Avatar()
    {
        if (_avatar is not null) return _avatar;
        var size = Px(AvatarSize);
        var source = AppAssets.Avatar;
        using var scaled = new Bitmap(size, size);
        using (var g = Graphics.FromImage(scaled))
        using (var wrap = new System.Drawing.Imaging.ImageAttributes())
        {
            // TileFlipXY: the edge pixels sample themselves instead of a transparent fringe.
            wrap.SetWrapMode(WrapMode.TileFlipXY);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(source, new Rectangle(0, 0, size, size), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, wrap);
        }
        var clipped = new Bitmap(size, size);
        using (var g = Graphics.FromImage(clipped))
        using (var brush = new TextureBrush(scaled))
        using (var path = Theme.Round(new RectangleF(0, 0, size, size), Px(Theme.ControlRadius)))
        {
            Theme.Crisp(g);
            g.FillPath(brush, path);
        }
        return _avatar = clipped;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Measure();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _keepOnTop.Start();
        _shown = true;
        if (CountdownRunning) _lastCountdownTick = TimeSpan.Zero;
        StartEnter();
        // It never takes the focus, so a screen reader is told that it is there.
        AccessibilityObject.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.Other,
            System.Windows.Forms.Automation.AutomationNotificationProcessing.All, $"{AccessibleName}. {AccessibleDescription}");
    }

    void RaiseAboveGame()
    {
        if (IsHandleCreated && !IsDisposed && Visible)
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    // A popup that waited for room and was never shown has no close event.
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            End(byUser: false);
            // A held popup was shown once, so its keep-on-top timer still runs and would keep the form alive.
            _pump.Dispose();
            _keepOnTop.Dispose();
            _avatar?.Dispose();
            _avatar = null;
        }
        base.Dispose(disposing);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _pump.Stop();
        _keepOnTop.Stop();
        _keepOnTop.Dispose();
        var placed = Open.Remove(this);
        Waiting.Remove(this);
        _placed = false;
        End(byUser: false);
        base.OnFormClosed(e);
        if (!placed) return;
        Arrange(_corner, animate: true);
        BringBack(_corner);
    }
}
