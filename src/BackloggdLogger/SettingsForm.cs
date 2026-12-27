using BackloggdLogger.Core;

namespace BackloggdLogger;

sealed record SettingsChoice(AppSettings Settings, bool PromptsPaused, bool StartWithWindows);

sealed class SettingsForm : ThemedWindow
{
    // The unit after the input ("seconds") is where an invalid value's fix is written, so the
    // window keeps one height.
    sealed class NumberRow(SettingRange range, ThemedInput input, Label unit)
    {
        public SettingRange Range { get; } = range;
        public ThemedInput Input { get; } = input;
        public Label Unit { get; } = unit;
        public int? Value => Range.Parse(Input.Box.Text);

        public void Set(int v) => Input.Box.Text = v.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    readonly AppSettings _initial;
    readonly Action<SettingsChoice> _save;
    readonly TableLayoutPanel _root = Stack();
    // Only the settings scroll on a short screen; the heading and the action row stay in place.
    readonly Panel _scroll = new() { Dock = DockStyle.Fill, BackColor = Theme.Surface, Margin = new Padding(0) };
    readonly ActionBar _actions;
    readonly Hairline _scrollEnd = new() { Dock = DockStyle.Fill, Margin = new Padding(Theme.FocusPad, 0, Theme.FocusPad, 0), Visible = false };
    readonly TableLayoutPanel _grid = new()
    {
        ColumnCount = 3,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Top,
        BackColor = Theme.Surface,
        Margin = new Padding(0),
        Padding = new Padding(0),
    };
    // Each reads on into its number and unit: "Ask when a game starts, for 10 seconds".
    readonly ThemedCheck _askStart = new("Ask when a game starts, for") { AccessibleName = "Ask when a game starts", AlwaysShowFocusWhenFocused = true };
    readonly ThemedCheck _askClose = new("Ask when a game closes, for") { AccessibleName = "Ask when a game closes" };
    readonly ThemedRadio _bottomRight = new("Bottom right");
    readonly ThemedRadio _topRight = new("Top right");
    internal static Func<Screen[]>? ScreensOverride;

    // Screens numbered the way Windows names them (DISPLAY1, DISPLAY2, ...), read again by each window.
    readonly Screen[] _plugged = (ScreensOverride?.Invoke() ?? Screen.AllScreens).OrderBy(s => DisplayNumber(s.DeviceName)).ThenBy(s => s.Bounds.X).ToArray();
    // One radio per screen, in the same order; empty with a single screen.
    readonly ThemedRadio[] _screens;
    // What Save stores. It keeps the name of an unplugged screen until the user picks another.
    string? _screenPick;

    static int DisplayNumber(string device) =>
        int.TryParse(new string(device.Reverse().TakeWhile(char.IsAsciiDigit).Reverse().ToArray()), out var n) ? n : int.MaxValue;
    readonly ThemedCheck _detectEmulators = new("Detect emulators automatically");
    readonly ThemedCheck _detectLaunchers = new(DetectLaunchersText);
    readonly ThemedCheck _journal = new("Add play time to the journal automatically");
    readonly ThemedCheck _blockAds = new(BlockAdsText);
    readonly ThemedCheck _startup = new("Start with Windows");
    readonly ThemedCheck _paused = new("Pause popups");
    readonly ThemedCheck _updates = new("Check for updates");
    readonly NumberRow _startSeconds;
    readonly NumberRow _closeSeconds;
    readonly NumberRow _minSession;
    readonly NumberRow _poll;
    readonly NumberRow _delay;
    readonly ThemedButton _saveButton = new("Save", ButtonKind.Primary);

    public SettingsForm(AppSettings current, bool promptsPaused, bool startWithWindows, Action<SettingsChoice> save,
        Func<Task<Version?>>? checkNow = null, Action? update = null)
    {
        _initial = current;
        _save = save;
        Text = "Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(500, 600);

        AddRow(_root, Heading("Settings", Theme.S4));

        _grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        Group("Popups", first: true);
        _startSeconds = Number(_askStart, "Start question stays for", SettingRanges.StartPopup);
        _closeSeconds = Number(_askClose, "Close question stays for", SettingRanges.ClosePopup);
        _askStart.CheckedChanged += (_, _) => SyncAsk();
        _askClose.CheckedChanged += (_, _) => SyncAsk();
        var corner = Flow(_bottomRight, _topRight);
        corner.AccessibleName = "Corner";
        Labeled(RowLabel("Corner"), corner);
        _screens = _plugged.Length > 1 ? _plugged.Select((s, i) => new ThemedRadio(ScreenText(i, s.Primary))).ToArray() : Array.Empty<ThemedRadio>();
        if (_screens.Length > 0)
        {
            var screens = Flow(_screens);
            screens.AccessibleName = "Screen";
            screens.WrapContents = true;
            var label = RowLabel("Screen");
            Labeled(label, screens);
            screens.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            // Beside the first row when three or more screens wrap.
            label.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            label.Margin = label.Margin with { Top = (Theme.RowHeight - Theme.Body.Height * 96 / DeviceDpi) / 2 };
        }
        for (var i = 0; i < _screens.Length; i++)
        {
            var s = _plugged[i];
            // The main screen is stored as no pick, so popups follow it if Windows makes another screen main.
            _screens[i].CheckedChanged += (sender, _) => { if (((ThemedRadio)sender!).Checked) _screenPick = s.Primary ? null : s.DeviceName; };
        }

        Group("Detection");
        _minSession = Number("Ignore sessions under", SettingRanges.MinSession);
        _poll = Number("Check for games every", SettingRanges.Poll);
        _delay = Number("Wait before saving to Backloggd", SettingRanges.WindowDelay);
        Wide(_detectEmulators);
        Wide(_detectLaunchers);

        Group("Backloggd");
        Wide(_journal);
        Wide(Caption(JournalCaption, Theme.FocusPad + ChoicePaint.Box + ChoicePaint.TextGap, Theme.S2));
        Wide(_blockAds);

        Group("App");
        Wide(_startup);
        Wide(_paused);
        Wide(checkNow is null ? _updates : Updates(checkNow, update));

        Group("About");
        Wide(About());

        _scroll.Controls.Add(_grid);
        AddRow(_root, _scroll, fill: true);
        AddRow(_root, _scrollEnd);

        var reset = new ThemedButton("Reset to defaults", ButtonKind.Secondary);
        // Every default except Start with Windows, which belongs to Windows.
        reset.Click += (_, _) =>
        {
            Fill(new AppSettings());
            _paused.Checked = false;
        };
        var cancel = new ThemedButton("Cancel", ButtonKind.Secondary);
        cancel.Click += (_, _) => Close();
        _saveButton.Click += (_, _) => TrySave();
        var left = new FlowLayoutPanel { WrapContents = false, BackColor = Theme.Surface, Margin = new Padding(0) };
        left.Controls.Add(reset);
        var right = Footer(_saveButton, cancel);
        right.Margin = new Padding(0);
        right.Dock = DockStyle.None;
        _actions = new ActionBar(left, right) { Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S5 - Theme.FocusPad, 0, 0) };
        AddRow(_root, _actions);

        Controls.Add(_root);
        AcceptButton = _saveButton;
        CancelButton = cancel;
        ActiveControl = _askStart;

        Fill(current);
        _paused.Checked = promptsPaused;
        _startup.Checked = startWithWindows;
        EndBuild();
    }

    public const string CheckingText = "Checking...";

    // Numbered the way Windows numbers them; the main one says so.
    public static string ScreenText(int index, bool primary) => $"Screen {index + 1}{(primary ? " (main)" : "")}";
    public const string CheckFailedText = "Couldn't check for updates.\nTry again later.";

    public static string CheckedText(Version? latest) =>
        latest is null ? "You have the latest version." : $"Version {latest.ToString(3)} is available.";

    // Check for updates with a check the user asks for beside it, answered on the same row. The button stays enabled
    // while it runs, so the keyboard focus stays on it. Once a newer version is found it installs that one.
    FlowLayoutPanel Updates(Func<Task<Version?>> check, Action? update)
    {
        var button = new ThemedButton(CheckNowText, ButtonKind.Secondary) { SizeTexts = new[] { CheckNowText, UpdateText } };
        // The longest answer takes two lines, which fit the row's height.
        var status = new ThemedLabel("", Theme.Body, Theme.TextMuted, StatusWidth) { Live = true };
        var checking = false;
        button.Click += async (_, _) =>
        {
            if (checking) return;
            if (button.Text == UpdateText)
            {
                update?.Invoke();
                return;
            }
            checking = true;
            status.ForeColor = Theme.TextMuted;
            status.Text = CheckingText;
            string text;
            var failed = false;
            var newer = false;
            try
            {
                var latest = await check();
                newer = latest is not null;
                text = CheckedText(latest);
            }
            catch (Exception ex)
            {
                Log.Write("update", "check failed: " + ex.Message);
                text = CheckFailedText;
                failed = true;
            }
            checking = false;
            if (IsDisposed) return;
            status.ForeColor = failed ? Theme.Danger : Theme.TextMuted;
            status.Text = text;
            button.AccessibleDescription = text;
            if (newer && update is not null) button.Text = button.AccessibleName = UpdateText;
        };
        var row = Flow(_updates, button, status);
        foreach (Control c in row.Controls) c.Anchor = AnchorStyles.None;
        return row;
    }

    const string CheckNowText = "Check now";
    const string UpdateText = "Update";
    const int StatusWidth = 200;

    public const string RepoUrl = "https://github.com/ceeprus/backloggd-auto-import";
    public const string XUrl = "https://x.com/Ceeprus";

    // Name and version with the links on the left, the app's picture on the right.
    static TableLayoutPanel About()
    {
        var about = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        about.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        about.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var name = Flow(new ThemedLabel("Backloggd Logger", Theme.Body, Theme.Text), new ThemedLabel(VersionText, Theme.Caption, Theme.TextSubtle));
        foreach (Control c in name.Controls) c.Anchor = AnchorStyles.Bottom;
        var text = Flow(name, Flow(Link("GitHub", RepoUrl), Link("X (@Ceeprus)", XUrl)));
        text.FlowDirection = FlowDirection.TopDown;
        name.Margin = Inset(Theme.S1);
        about.Controls.Add(text, 0, 0);
        about.Controls.Add(new SmoothPicture
        {
            Image = AppAssets.Avatar,
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(48, 48),
            BackColor = Theme.Surface,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(Theme.S3, 0, Theme.FocusPad, 0),
            AccessibleName = "Backloggd Logger icon",
        }, 1, 0);
        return about;
    }

    // The 48 px avatar is scaled down from a bigger picture: bicubic keeps it sharp.
    sealed class SmoothPicture : PictureBox
    {
        protected override void OnPaint(PaintEventArgs pe)
        {
            pe.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            pe.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            base.OnPaint(pe);
        }
    }

    internal static Action<string>? OpenUrlOverride;

    static ThemedLink Link(string text, string url)
    {
        var link = new ThemedLink(text, url) { BackColor = Theme.Surface };
        link.LinkActivated += (_, _) => OpenUrl(url);
        return link;
    }

    internal static void OpenUrl(string url)
    {
        try { if (OpenUrlOverride is { } open) open(url); else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write("errors", "open link: " + ex.Message); }
    }

    public static string VersionText => "Version " + (typeof(SettingsForm).Assembly.GetName().Version?.ToString(3) ?? "unknown");

    public const string DetectLaunchersText = "Detect Epic, GOG and Battle.net games";

    public const string BlockAdsText = "Block ads in the Backloggd window";

    public const string JournalCaption = "Sent after you close the game. Turns on Sync sessions for that log.";

    void Group(string title, bool first = false)
    {
        if (!first)
            Wide(new Hairline { Dock = DockStyle.Fill, Margin = new Padding(Theme.FocusPad, Theme.S2, Theme.FocusPad, Theme.S2) });
        Wide(new ThemedLabel(title, Theme.BodyStrong, Theme.Text) { Margin = Inset(Theme.S1) });
    }

    static ThemedLabel Caption(string text, int left, int bottom) => new(text, Theme.Caption, Theme.TextSubtle)
    {
        Margin = new Padding(left, 0, Theme.FocusPad, bottom),
    };

    static ThemedLabel RowLabel(string text) => new(text, Theme.Body, Theme.Text) { Margin = Inset() };

    static FlowLayoutPanel Flow(params Control[] items)
    {
        var f = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            BackColor = Theme.Surface,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        for (var i = 0; i < items.Length; i++)
        {
            items[i].Margin = new Padding(0, 0, i == items.Length - 1 ? 0 : Theme.S3, 0);
            f.Controls.Add(items[i]);
        }
        return f;
    }

    void Wide(Control c)
    {
        var row = _grid.RowCount++;
        _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _grid.Controls.Add(c, 0, row);
        _grid.SetColumnSpan(c, 3);
    }

    void Labeled(Control label, Control control, Control? after = null)
    {
        var row = _grid.RowCount++;
        _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        label.Margin = new Padding(label.Margin.Left, 0, Theme.S3, 0);
        label.Anchor = AnchorStyles.Left;
        control.Anchor = AnchorStyles.Left;
        _grid.Controls.Add(label, 0, row);
        _grid.Controls.Add(control, 1, row);
        if (after is null) _grid.SetColumnSpan(control, 2);
        else
        {
            after.Anchor = AnchorStyles.Left;
            _grid.Controls.Add(after, 2, row);
        }
    }

    NumberRow Number(string label, SettingRange range) => Number(RowLabel(label), label, range);

    NumberRow Number(Control label, string name, SettingRange range)
    {
        var input = new ThemedInput($"{name}, {Unit}") { FixedWidth = Theme.NumberInputWidth };
        input.Box.MaxLength = 4;
        input.Box.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsAsciiDigit(e.KeyChar)) e.Handled = true; };
        input.Margin = new Padding(Theme.FocusPad, Theme.S1 / 2, Theme.S2, Theme.S1 / 2);
        var unit = new ThemedLabel(Unit, Theme.Body, Theme.TextMuted) { Live = true };
        Labeled(label, input, unit);

        var n = new NumberRow(range, input, unit);
        // Typing only clears the message: the "1" of "15" is no mistake yet.
        input.Box.TextChanged += (_, _) => ShowError(n, null);
        input.Box.Leave += (_, _) => ShowError(n, range.Check(input.Box.Text));
        input.Step = d =>
        {
            n.Set(int.TryParse(input.Box.Text, out var v) ? range.Clamp(range.Contains(v) ? v + d : v) : range.Min);
            input.Box.SelectionStart = input.Box.TextLength;
        };
        return n;
    }

    const string Unit = "seconds";

    IEnumerable<NumberRow> Numbers => new[] { _startSeconds, _closeSeconds, _minSession, _poll, _delay };

    static void ShowError(NumberRow n, string? message)
    {
        n.Unit.ForeColor = message is null ? Theme.TextMuted : Theme.Danger;
        n.Unit.Text = message ?? Unit;
        n.Input.Box.AccessibleDescription = message;
        n.Input.Invalid = message is not null;
    }

    // How long a question stays means nothing while it is never asked. A field that can't be reached must not hold
    // Save back either, so a bad number in it goes back to the saved one.
    void SyncAsk()
    {
        foreach (var (n, on, saved) in new[] { (_startSeconds, _askStart.Checked, _initial.StartPopupSeconds), (_closeSeconds, _askClose.Checked, _initial.ClosePopupSeconds) })
        {
            if (!on && n.Value is null) n.Set(saved);
            n.Input.Enabled = n.Unit.Enabled = on;
        }
    }

    void Fill(AppSettings s)
    {
        _askStart.Checked = s.AskOnStart;
        _askClose.Checked = s.AskOnClose;
        _startSeconds.Set(s.StartPopupSeconds);
        _closeSeconds.Set(s.ClosePopupSeconds);
        _bottomRight.Checked = s.PopupCorner == PopupCorner.BottomRight;
        _topRight.Checked = s.PopupCorner == PopupCorner.TopRight;
        var picked = Array.FindIndex(_plugged, x => x.DeviceName == s.PopupScreen);
        if (picked < 0) picked = Array.FindIndex(_plugged, x => x.Primary);
        for (var i = 0; i < _screens.Length; i++) _screens[i].Checked = i == picked;
        _screenPick = s.PopupScreen;
        _minSession.Set(s.MinSessionSeconds);
        _poll.Set(s.PollSeconds);
        _delay.Set(s.WindowDelayAfterGameSeconds);
        _detectEmulators.Checked = s.DetectEmulators;
        _detectLaunchers.Checked = s.DetectLauncherGames;
        _journal.Checked = s.AutoAddJournalTime;
        _blockAds.Checked = s.BlockAds;
        _updates.Checked = s.CheckForUpdates;
        SyncAsk();
    }

    public void SyncApp(bool? promptsPaused = null, bool? startWithWindows = null)
    {
        if (promptsPaused is { } p) _paused.Checked = p;
        if (startWithWindows is { } s) _startup.Checked = s;
    }

    void TrySave()
    {
        foreach (var n in Numbers) ShowError(n, n.Range.Check(n.Input.Box.Text));
        if (Numbers.FirstOrDefault(n => n.Value is null) is { } bad)
        {
            bad.Input.Box.Focus();
            bad.Input.Box.Select(bad.Input.Box.TextLength, 0);
            return;
        }
        var settings = _initial with
        {
            AskOnStart = _askStart.Checked,
            AskOnClose = _askClose.Checked,
            StartPopupSeconds = _startSeconds.Value!.Value,
            ClosePopupSeconds = _closeSeconds.Value!.Value,
            PopupCorner = _topRight.Checked ? PopupCorner.TopRight : PopupCorner.BottomRight,
            PopupScreen = _screenPick,
            MinSessionSeconds = _minSession.Value!.Value,
            PollSeconds = _poll.Value!.Value,
            WindowDelayAfterGameSeconds = _delay.Value!.Value,
            DetectEmulators = _detectEmulators.Checked,
            DetectLauncherGames = _detectLaunchers.Checked,
            AutoAddJournalTime = _journal.Checked,
            BlockAds = _blockAds.Checked,
            CheckForUpdates = _updates.Checked,
        };
        _save(new SettingsChoice(settings, _paused.Checked, _startup.Checked));
        Close();
    }

    // As tall as the content, but never taller than the working area: there the settings scroll.
    void FitHeight(Rectangle area)
    {
        var fixedPart = ClientSize.Height - _scroll.Height;
        var h = fixedPart + _grid.GetPreferredSize(new Size(_scroll.Width, 0)).Height;
        var max = area.Height - (Height - ClientSize.Height);
        var w = ClientSize.Width;
        if (h > max)
        {
            // The scrollbar sits at the window's edge in room of its own, so nothing beside or below it moves.
            var bar = SystemInformation.VerticalScrollBarWidth;
            _scroll.AutoScroll = true;
            Theme.DarkControl(_scroll.Handle);
            w += bar - _root.Padding.Right;
            _root.Padding = _root.Padding with { Right = 0 };
            _actions.Margin = _actions.Margin with { Right = bar };
            _scrollEnd.Margin = _scrollEnd.Margin with { Right = _scrollEnd.Margin.Right + bar };
            _scrollEnd.Visible = true;
            h = max;
        }
        if (h != ClientSize.Height || w != ClientSize.Width) ClientSize = new Size(w, h);
    }

    protected override void OnLoad(EventArgs e)
    {
        FitHeight(Screen.FromHandle(Handle).WorkingArea);
        base.OnLoad(e);
    }
}
