using System.Text.Json;
using System.Text.RegularExpressions;
using BackloggdLogger.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace BackloggdLogger;

sealed partial class LogWindow : ThemedWindow
{
    [GeneratedRegex(@"^/games/([^/]+)/?$")]
    private static partial Regex GamePath();

    static bool IsSlug([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? s) => Journal.IsSlug(s);

    internal static bool IsBackloggd(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.Host is "backloggd.com" or "www.backloggd.com";

    internal static bool IsBackloggd(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && IsBackloggd(u);

    static readonly string Script = LoadScript("prefill.js");
    static readonly string MatchScript = LoadScript("match.js");

    readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Surface };
    public const string OpeningText = "Opening Backloggd...";

    readonly EmptyState _loading = new(Theme.Surface) { Message = OpeningText };
    // One height in every state: a 32 px button row, 12 above and below, and the 1 px line.
    public const int BarHeight = Theme.ButtonHeight + 2 * Theme.S3 + 1;

    readonly TableLayoutPanel _bar = new()
    {
        Dock = DockStyle.Top,
        AutoSize = false,
        Height = BarHeight,
        ColumnCount = 2,
        RowCount = 1,
        Visible = false,
        BackColor = Theme.Surface,
        Padding = new Padding(Theme.S3, Theme.S3 - Theme.FocusPad, Theme.S3 - Theme.FocusPad, Theme.S3 - Theme.FocusPad + 1),
    };
    readonly BarLabel _barText = new()
    {
        Dock = DockStyle.Fill,
        ForeColor = Theme.Text,
        Font = Theme.Body,
        Margin = new Padding(0, 0, Theme.S3, 0),
    };

    // The bar's message on one line. A message too long for it gives up the end of the name it quotes, so the
    // instruction after the name stays in view; the tooltip then has it in full. "&" is drawn as itself.
    sealed class BarLabel : Label
    {
        const TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding
            | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

        readonly ToolTip _tip = Theme.DarkToolTip();

        public BarLabel()
        {
            UseMnemonic = false;
            AutoSize = false;
            LiveSetting = System.Windows.Forms.Automation.AutomationLiveSetting.Polite;
        }

        bool Fits(string text) => TextRenderer.MeasureText(text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width <= ClientSize.Width;

        internal bool Cut => !Fits(Text);

        // The text as drawn.
        internal string Shown
        {
            get
            {
                var from = Text.IndexOf('"') + 1;
                var to = Text.LastIndexOf('"');
                if (from == 0 || to <= from || Fits(Text)) return Text;
                string With(int n) => Text[..(from + (char.IsHighSurrogate(Text[from + n - 1]) ? n - 1 : n))].TrimEnd() + "..." + Text[to..];
                int fits = 1, over = to - from;
                while (over - fits > 1)
                {
                    var mid = (fits + over) / 2;
                    if (Fits(With(mid))) fits = mid; else over = mid;
                }
                return With(fits);
            }
        }

        protected override void OnPaint(PaintEventArgs e) => TextRenderer.DrawText(e.Graphics, Shown, Font, ClientRectangle, ForeColor, Flags);

        void SyncTip() => _tip.SetToolTip(this, Cut ? Text : "");

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            SyncTip();
            Invalidate();
            if (IsHandleCreated) AccessibilityObject.RaiseLiveRegionChanged();
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); SyncTip(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tip.Dispose();
            base.Dispose(disposing);
        }
    }
    readonly FlowLayoutPanel _barButtons = new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        WrapContents = false,
        Anchor = AnchorStyles.Right,
        BackColor = Theme.Surface,
        Margin = new Padding(0),
    };
    readonly ThemedButton _retry = new("Retry", ButtonKind.Secondary) { Visible = false };
    readonly ThemedButton _openFolder = new("Open folder", ButtonKind.Secondary) { Visible = false };
    readonly ThemedButton _notListed = new("Not on Backloggd", ButtonKind.Secondary) { Visible = false };
    readonly ThemedButton _getWebView = new("Get WebView2", ButtonKind.Secondary) { Visible = false };
    readonly ThemedButton _change = new("Change game", ButtonKind.Secondary) { Visible = false };
    readonly ThemedButton _finish = new("Use this game", ButtonKind.Primary) { Visible = false };
    readonly System.Windows.Forms.Timer _noticeTimer = new() { Interval = 8000 };
    string? _notice;
    // What the bar says when no notice covers it; empty when it has only shown notices.
    string _message = "";
    // The buttons its message has. Once shown the bar stays, so the page under it never jumps.
    Control[] _buttons = Array.Empty<Control>();
    bool _loaded;
    bool _initFailed;
    // The page on screen is the browser's own error page, not Backloggd.
    bool _loadFailed;

    readonly LogRequest? _request;
    readonly GameRecord? _game;
    readonly Action<string, string?> _slugFound;
    readonly Action _notOnBackloggd;
    readonly Action<string?, bool, bool> _saved;
    bool _prefilled;
    bool _done;
    bool _picking;
    bool _pickSawSearch;
    bool _matchInjected;
    bool _matchFailed;
    string? _formGameId;
    string? _landedSlug;
    string? _matchSlug;
    string? _matchTitle;
    string? _matchYear;
    readonly bool _matchMode;
    readonly IReadOnlyList<SearchCandidate> _candidates = Array.Empty<SearchCandidate>();
    readonly string _pickQuery = "";
    int _candidate;
    readonly System.Diagnostics.Stopwatch _searchClock = new();
    const int SearchBudgetMs = 20000;
    const int CandidateWaitMs = 8000;
    bool _using;

    // Time since the window was made, for the step timings written to prefill.log.
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    readonly List<string> _marks = new();
    string? _loggingLabel;

    void Mark(string step)
    {
        if (_request is not null && _marks.Count < 40) _marks.Add($"{step} {_clock.ElapsedMilliseconds}");
    }

    public const string WebView2Page = "https://developer.microsoft.com/microsoft-edge/webview2/";

    public LogWindow(LogRequest? request, GameRecord? game, Action<string, string?> slugFound, Action notOnBackloggd, Action<string?, bool, bool> saved)
    {
        _request = request;
        _game = game;
        _slugFound = slugFound;
        _notOnBackloggd = notOnBackloggd;
        _saved = saved;
        _matchMode = request is null && game is not null;
        if (game is not null)
        {
            var c = GameNames.SearchPlan(game.DisplayName);
            _candidates = c.Count > 0 ? c : new[] { new SearchCandidate(game.DisplayName, false) };
            var pick = GameNames.PickQuery(game.DisplayName);
            _pickQuery = pick.Length > 0 ? pick : game.DisplayName;
        }

        Text = game is null ? "Backloggd" : $"{game.DisplayName} - Backloggd";
        ClientSize = new Size(960, 780);
        MinimumSize = new Size(640, 480);

        foreach (var b in BarOrder)
        {
            b.Margin = new Padding(Theme.S2 - Theme.FocusPad * 2, 0, 0, 0);
            _barButtons.Controls.Add(b);
        }
        _bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _bar.Controls.Add(_barText, 0, 0);
        _bar.Controls.Add(_barButtons, 1, 0);
        _bar.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 0, _bar.Height - 1, _bar.Width, _bar.Height - 1);
        };
        Controls.Add(_loading);
        Controls.Add(_web);
        Controls.Add(_bar);
        _web.SizeChanged += (_, _) => _loading.Bounds = _web.Bounds;
        _web.LocationChanged += (_, _) => _loading.Bounds = _web.Bounds;

        _getWebView.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(WebView2Page) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write("errors", "open WebView2 page: " + ex); }
        };
        _openFolder.Click += (_, _) => TrayContext.ShowInFolder(Path.Combine(Paths.Logs, "errors.log"));
        _retry.Click += (_, _) =>
        {
            // The bar says Opening Backloggd... until the page tells it more; the page area stays plain.
            ShowBar(OpeningText);
            if (_initFailed)
            {
                _initFailed = false;
                if (!_loaded)
                {
                    _loading.Message = "";
                    _loading.Visible = true;
                }
                // A failure after the browser view was set up only needs the page again.
                if (_web.CoreWebView2 is null)
                {
                    _ = SafeInitAsync();
                    return;
                }
            }
            _prefilled = false;
            _formGameId = null;
            _candidate = 0;
            _searchClock.Reset();
            _matchInjected = false;
            _matchFailed = false;
            _web.CoreWebView2?.Navigate(_picking ? PickUrl() : TargetUrl());
        };
        _finish.Click += async (_, _) => await UseThisGameAsync();
        _notListed.Click += (_, _) => { _notOnBackloggd(); Close(); };
        _change.Click += (_, _) =>
        {
            _picking = true;
            _pickSawSearch = false;
            _prefilled = false;
            _formGameId = null;
            ShowBar("Pick the right game or edition.", notListed: true);
            _web.CoreWebView2?.Navigate(PickUrl());
        };
        _noticeTimer.Tick += (_, _) => EndNotice();
        Load += async (_, _) => await SafeInitAsync();
        // A log or match window says what it is doing in the bar from the start, so the bar never
        // pushes the page down later.
        if (request is not null || _matchMode)
        {
            _loading.Message = "";
            ShowBar(OpeningText);
        }
        EndBuild();
    }

    protected override bool CloseOnEscape => false;

    void Loaded()
    {
        if (_loadFailed) return;
        // A browse window has nothing more to say once its page is up after a Retry; the bar stays.
        if (_request is null && !_matchMode && _message == OpeningText) ShowBar("");
        if (_loaded) return;
        _loaded = true;
        _loading.Visible = false;
    }

    internal static string LoadScript(string name)
    {
        using var s = typeof(LogWindow).Assembly.GetManifestResourceStream("BackloggdLogger." + name)!;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    async Task SafeInitAsync()
    {
        try
        {
            await InitAsync();
        }
        catch (Exception ex)
        {
            Log.Write("errors", "log window init failed: " + ex);
            if (IsDisposed) return;
            // The bar carries the message and its buttons; the page area stays plain.
            _loading.Message = "";
            ShowInitFailed(ex);
        }
    }

    string TargetUrl()
    {
        if (_game is null) return "https://backloggd.com/";
        if (_matchMode) return PickUrl();
        if (_request is null) return "https://backloggd.com/";
        if (!IsSlug(_game.Slug)) return SearchUrl(_candidate);
        return $"https://backloggd.com/games/{_game.Slug}/";
    }

    static string SearchUrlFor(string query) => "https://backloggd.com/search/games/" + Uri.EscapeDataString(query) + "/";

    string SearchUrl(int candidate) => SearchUrlFor(_candidates[Math.Clamp(candidate, 0, _candidates.Count - 1)].Query);

    string PickUrl() => SearchUrlFor(_pickQuery);

    int SearchTimeLeft() => SearchBudgetMs - (int)_searchClock.ElapsedMilliseconds;

    // The title the search match found for slug ("Hollow Knight (2017)"), or null.
    string? MatchLabel(string slug) => slug == _matchSlug ? Label(_matchTitle, _matchYear) : null;

    internal static string? Label(string? title, string? year)
    {
        title = title?.Trim();
        year = year?.Trim();
        if (string.IsNullOrEmpty(title)) return null;
        return string.IsNullOrEmpty(year) ? title : $"{title} ({year})";
    }

    public static string LoggingText(string label) => $"Logging {label}.";

    // On a page with neither a game nor results, such as the home page a sign-in ends on.
    public static string SearchText(string name) => $"Search for \"{name}\" to log it, or press Retry.";

    public static string UseText(string name) => $"Match \"{name}\" to this game?";

    // Each search candidate is one step, so a long search shows it is moving on.
    public static string FindingText(string name, int step, int count) =>
        count > 1 ? $"Finding \"{name}\" on Backloggd ({step} of {count})..." : $"Finding \"{name}\" on Backloggd...";

    // A game page's title is its h1 and its release year ("Hollow Knight", "2017"); the tab title
    // reads "Hollow Knight (2017)" and is the fallback.
    const string PageTitleScript =
        "(() => { const h = document.querySelector('.game-title-section h1'); const y = document.querySelector('.game-subtitle a.game-year, a.game-year'); " +
        "return JSON.stringify({ title: h ? h.textContent : null, year: y ? y.textContent : null, doc: document.title || null }); })()";

    [GeneratedRegex(@"^(.+?) \((\d{4})\)$")]
    private static partial Regex DocTitle();

    internal static string? PageLabel(string? h1, string? year, string? docTitle)
    {
        if (Label(h1, year is { } y && Regex.IsMatch(y.Trim(), @"^\d{4}$") ? y : null) is { } fromPage) return fromPage;
        var m = DocTitle().Match(docTitle?.Trim() ?? "");
        return m.Success ? Label(m.Groups[1].Value, m.Groups[2].Value) : null;
    }

    // The title of the game page that is open now, or null when it can't be read.
    async Task<string?> PageTitleAsync()
    {
        try
        {
            if (_web.CoreWebView2 is null) return null;
            var raw = await _web.CoreWebView2.ExecuteScriptAsync(PageTitleScript);
            var json = JsonSerializer.Deserialize<string>(raw);
            if (json is null) return null;
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? Read(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return PageLabel(Read("title"), Read("year"), Read("doc"));
        }
        catch (Exception ex)
        {
            Log.Write("errors", $"page title read failed for {_game?.Id}: {ex.Message}");
            return null;
        }
    }

    static bool _loaderSet;

    // The single-file exe extracts WebView2Loader.dll to %TEMP%\.net once and never again; temp
    // cleaners (Storage Sense) delete it there and every browser view then fails with
    // "Dll was not found". Keep our own copy in the data folder and load it from there.
    static void UseOwnLoader()
    {
        if (_loaderSet) return;
        try
        {
            using var s = typeof(LogWindow).Assembly.GetManifestResourceStream("BackloggdLogger.WebView2Loader.dll")!;
            var bytes = new byte[s.Length];
            s.ReadExactly(bytes);
            var dir = Path.Combine(Paths.Root, "bin");
            var path = Path.Combine(dir, "WebView2Loader.dll");
            if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(path + ".tmp", bytes);
                File.Move(path + ".tmp", path, overwrite: true);
            }
            CoreWebView2Environment.SetLoaderDllFolderPath(dir);
            _loaderSet = true;
        }
        catch (Exception ex)
        {
            // The extracted copy still works while a cleaner has not removed it.
            Log.Write("errors", "own WebView2 loader copy failed, using the bundled one: " + ex.Message);
        }
    }

    // A browser process the previous app left behind (an update restart) can hold the profile for a moment:
    // try a few times before giving up. A missing runtime fails at once.
    internal static async Task StartBrowserAsync(WebView2 web)
    {
        UseOwnLoader();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var env = await CoreWebView2Environment.CreateAsync(null, Paths.WebViewData);
                await web.EnsureCoreWebView2Async(env);
                return;
            }
            catch (Exception ex) when (attempt < 3 && ex is not WebView2RuntimeNotFoundException && !web.IsDisposed)
            {
                Log.Write("errors", $"browser view start try {attempt} failed, retrying: {ex.Message}");
                await Task.Delay(2000);
            }
        }
    }

    async Task InitAsync()
    {
        await StartBrowserAsync(_web);
        Mark("environment");
        Mark("view");
        var core = _web.CoreWebView2;
        // The log box is opened as soon as the page's DOM is ready, not after every image and
        // script on the page has loaded (NavigationCompleted, often seconds later).
        core.DOMContentLoaded += (_, _) => { Mark("dom"); Loaded(); TrackLanding(); _ = CheckPageAsync(0); };
        core.NavigationCompleted += (_, e) =>
        {
            Mark("loaded");
            // An answer in the 400s is still a page of Backloggd's (a removed game, a check that it isn't a robot).
            if (!e.IsSuccess && e.HttpStatusCode is 0 or >= 500 && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) LoadFailed(e.WebErrorStatus.ToString());
            Loaded();
            TrackLanding();
            _ = CheckPageAsync(0);
        };
        // The browser's own error page also gets a DOMContentLoaded, so it is known as one before that.
        core.ContentLoading += (_, e) => { if (e.IsErrorPage) LoadFailed("error page"); };
        core.NavigationStarting += (_, _) =>
        {
            if (!_loadFailed) return;
            _loadFailed = false;
            ShowBar(OpeningText);
        };
        // A new document gets DOMContentLoaded; a page that changes its address in place (Turbo)
        // gets no such event, so it is checked once its content has been swapped in.
        core.SourceChanged += (_, e) => { TrackLanding(); if (!e.IsNewDocument) _ = CheckPageAsync(1000); };
        core.WebMessageReceived += OnMessage;
        core.WebResourceResponseReceived += OnResponse;
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (IsBackloggd(e.Uri)) core.Navigate(e.Uri);
        };
        await SiteFixes.AttachAsync(core);
        if (BlockAds) _ads = await AdBlock.AttachAsync(core);

        Mark("navigate");
        core.Navigate(TargetUrl());
    }

    // Set before the window is shown, from the Block ads setting; a change applies to the next
    // window. Off: nothing is blocked or hidden, and prefill.log gets no "blocked" line.
    internal bool BlockAds;

    AdBlock? _ads;

    void LoadFailed(string why)
    {
        if (_loadFailed || IsDisposed) return;
        _loadFailed = true;
        Log.Write("prefill", $"{_game?.Id ?? "browse"} page did not load: {why}");
        // Whatever was filled in or searched went with the page, so the next one starts over.
        _prefilled = false;
        _formGameId = null;
        _matchInjected = false;
        ShowBar(LoadFailedText, retry: true);
    }

    public const string LoadFailedText = "Couldn't open Backloggd. Check your connection, then press Retry.";

    async Task CheckPageAsync(int delayMs)
    {
        if (_loadFailed) return;
        if (_matchMode)
        {
            await CheckMatchModeAsync(delayMs);
            return;
        }
        if (_request is null || _game is null || _prefilled) return;
        try
        {
            if (delayMs > 0) await Task.Delay(delayMs);
            if (IsDisposed || _loadFailed || _prefilled || _web.CoreWebView2 is null) return;

            var uri = new Uri(_web.CoreWebView2.Source);
            if (!IsBackloggd(uri)) return;
            if (uri.AbsolutePath.StartsWith("/users/sign_in", StringComparison.OrdinalIgnoreCase))
            {
                ShowBar("Sign in to Backloggd, then press Retry.", retry: true);
                return;
            }

            var m = GamePath().Match(uri.AbsolutePath);
            var isSearch = uri.AbsolutePath.StartsWith("/search/games/", StringComparison.OrdinalIgnoreCase);
            if (!m.Success || !IsSlug(m.Groups[1].Value))
            {
                if (_picking)
                {
                    if (isSearch) _pickSawSearch = true;
                    ShowBar("Pick the right game or edition.", notListed: true);
                }
                else if (!IsSlug(_game.Slug))
                {
                    if (_matchFailed) ShowBar($"Couldn't find \"{_game.DisplayName}\". Pick the game from the results.", notListed: true);
                    else if (isSearch)
                    {
                        if (!_matchInjected)
                        {
                            _matchInjected = true;
                            ShowBar(FindingText(_game.DisplayName, _candidate + 1, _candidates.Count));
                            try
                            {
                                if (!_searchClock.IsRunning) _searchClock.Start();
                                var c = _candidates[_candidate];
                                var wait = Math.Clamp(SearchTimeLeft(), 1000, CandidateWaitMs);
                                await _web.CoreWebView2.ExecuteScriptAsync(
                                    MatchScript.Replace("__OPTS__", JsonSerializer.Serialize(new { name = c.Query, exact = c.Exact, wait })));
                            }
                            catch (Exception ex)
                            {
                                _matchInjected = false;
                                Log.Write("errors", $"match inject failed for {_game.Id}: {ex}");
                                if (!IsDisposed) ShowBar($"Couldn't search for \"{_game.DisplayName}\". Pick the game from the results.", retry: true, notListed: true);
                            }
                        }
                    }
                    else ShowBar(SearchText(_game.DisplayName), retry: true, notListed: true);
                }
                return;
            }

            var slug = m.Groups[1].Value;
            if (_picking && !_pickSawSearch) return;
            var store = !IsSlug(_game.Slug) || _picking;
            _picking = false;
            _prefilled = true;
            var label = MatchLabel(slug) ?? await PageTitleAsync();
            if (IsDisposed) return;
            // A game matched before titles were kept gets its title now.
            if (store || (label is not null && slug == _game.Slug && _game.BackloggdTitle is null)) _slugFound(slug, label);
            _loggingLabel = label ?? (slug == _game.Slug ? _game.BackloggdTitle : null) ?? slug;
            ShowBar(OpeningText);
            Mark("prefill");
            var opts = JsonSerializer.Serialize(new
            {
                status = _request.Status?.ToString().ToLowerInvariant(),
                playing = _request.Playing,
                backlog = _request.Backlog,
                wishlist = _request.Wishlist,
                started = _request.StartedOn is { } s ? Format.BackloggdDate(s) : null,
                finished = _request.FinishedOn is { } f ? Format.BackloggdDate(f) : null
            });
            await _web.CoreWebView2.ExecuteScriptAsync(Script.Replace("__OPTS__", opts));
        }
        catch (Exception ex)
        {
            _prefilled = false;
            Log.Write("errors", $"prefill failed for {_game.Id}: {ex}");
            if (!IsDisposed) ShowBar(PrefillFailed, retry: true, change: true);
        }
    }

    async Task CheckMatchModeAsync(int delayMs)
    {
        try
        {
            if (delayMs > 0) await Task.Delay(delayMs);
            if (IsDisposed || _loadFailed || _web.CoreWebView2 is null || _game is null) return;
            var uri = new Uri(_web.CoreWebView2.Source);
            if (!IsBackloggd(uri)) return;
            if (uri.AbsolutePath.StartsWith("/users/sign_in", StringComparison.OrdinalIgnoreCase))
            {
                ShowBar("Sign in to Backloggd, then press Retry.", retry: true);
                return;
            }
            var m = GamePath().Match(uri.AbsolutePath);
            if (m.Success && IsSlug(m.Groups[1].Value))
            {
                ShowBar(UseText(_game.DisplayName), finish: true);
                return;
            }
            ShowBar($"Pick the right game for \"{_game.DisplayName}\".", notListed: true);
        }
        catch (Exception ex)
        {
            Log.Write("errors", $"match mode check failed for {_game?.Id}: {ex}");
        }
    }

    string? PageSlug() =>
        IsBackloggd(_web.CoreWebView2?.Source) && CurrentPath() is { } p && GamePath().Match(p.TrimEnd('/')) is { Success: true } m && IsSlug(m.Groups[1].Value) ? m.Groups[1].Value : null;

    // Stores the open page as the match, with its title (null when it can't be read, so no slug is kept as a title).
    async Task UseThisGameAsync()
    {
        if (_using || _game is null || PageSlug() is not { } slug) return;
        _using = true;
        try
        {
            var title = await PageTitleAsync();
            // The user went on to another page meanwhile: its own check asks again.
            if (IsDisposed || PageSlug() != slug) return;
            _slugFound(slug, title);
            Log.Write("prefill", $"{_game.Id} match mode saved slug {slug}{(title is null ? "" : $" as {title}")}");
            Close();
        }
        catch (Exception ex)
        {
            Log.Write("errors", $"couldn't save the match for {_game.Id}: {ex}");
        }
        finally { _using = false; }
    }

    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            if (_loadFailed || !IsBackloggd(e.Source)) return;
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeProp)) return;
            var type = typeProp.GetString();
            if (type == "match")
            {
                if (_matchMode || _picking || _game is null || IsSlug(_game.Slug)) return;
                var slug = root.TryGetProperty("slug", out var sp) && sp.ValueKind == JsonValueKind.String ? sp.GetString() : null;
                if (!IsSlug(slug))
                {
                    if (root.TryGetProperty("error", out var err)) Log.Write("errors", $"match failed for {_game.Id}: {err}");
                    var empty = root.TryGetProperty("empty", out var ep) && ep.ValueKind == JsonValueKind.True;
                    var tried = _candidates[_candidate];
                    Log.Write("prefill", $"{_game.Id} no {(tried.Exact ? "exact " : "")}match for candidate {_candidate + 1}/{_candidates.Count} \"{tried.Query}\"{(empty ? ", no results" : "")}");
                    if (_candidate + 1 < _candidates.Count && SearchTimeLeft() > 1000)
                    {
                        _candidate++;
                        _matchInjected = false;
                        ShowBar(FindingText(_game.DisplayName, _candidate + 1, _candidates.Count));
                        _web.CoreWebView2.Navigate(SearchUrl(_candidate));
                        return;
                    }
                    _matchFailed = true;
                    ShowBar($"Couldn't find \"{_game.DisplayName}\". Pick the game from the results.", notListed: true);
                    return;
                }
                Log.Write("prefill", $"{_game.Id} matched {slug} with candidate {_candidate + 1}/{_candidates.Count} \"{_candidates[_candidate].Query}\"");
                _matchSlug = slug;
                _matchTitle = root.TryGetProperty("title", out var tp) && tp.ValueKind == JsonValueKind.String ? tp.GetString() : null;
                _matchYear = root.TryGetProperty("year", out var yp) && yp.ValueKind == JsonValueKind.String ? yp.GetString() : null;
                _slugFound(slug, MatchLabel(slug));
                _web.CoreWebView2.Navigate($"https://backloggd.com/games/{Uri.EscapeDataString(slug)}/");
                return;
            }
            if (type == "logform")
            {
                if (root.TryGetProperty("gameId", out var lg) && lg.ValueKind == JsonValueKind.String) _formGameId = lg.GetString();
                return;
            }
            if (type == "needLogin")
            {
                _prefilled = false;
                ShowBar("Sign in to Backloggd, then press Retry.", retry: true, change: true);
                return;
            }
            if (type != "prefill") return;

            if (root.TryGetProperty("gameId", out var gp) && gp.ValueKind == JsonValueKind.String && gp.GetString() is { Length: > 0 } fid) _formGameId = fid;
            if (!root.TryGetProperty("missing", out var arr) || arr.ValueKind != JsonValueKind.Array) return;
            var missing = arr.EnumerateArray().Select(x => x.GetString()).ToList();
            Mark("filled");
            var timing = root.TryGetProperty("timing", out var tm) && tm.ValueKind == JsonValueKind.Object ? tm.GetRawText() : "{}";
            Log.Write("prefill", $"{_game?.Id} timing ms since the window opened: {string.Join(", ", _marks)}; in the page: {timing}");
            if (missing.Count == 0)
            {
                ShowBar(LoggingText(_loggingLabel ?? _game?.DisplayName ?? ""), change: true);
                return;
            }
            Log.Write("prefill", $"{_game?.Id} {_web.CoreWebView2.Source} missing: {string.Join(", ", missing)}");
            ShowBar(PrefillFailed, retry: true, change: true);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            Log.Write("errors", "bad web message: " + ex.Message);
        }
    }

    public const string PrefillFailed = "Couldn't fill in your log. Fill it in by hand, or press Retry.";

    public const string InitFailed = "Couldn't show Backloggd. Install WebView2, then press Retry.";

    // Any other start failure: what went wrong is in errors.log, which Open folder shows.
    public const string InitErrorText = "Couldn't show Backloggd. Press Retry, or see the error file.";

    const string ReadBackScript =
        "(() => { const modal = document.querySelector('#journal-game-modal'); " +
        "return JSON.stringify({ found: !!modal, status: (modal && modal.querySelector('input#status')?.value) || null, " +
        "playing: !!(modal && modal.querySelector('#playing_toggle_checkbox')?.checked) }); })()";

    async Task<(bool Found, string? Status, bool Playing)> ReadBackAsync()
    {
        try
        {
            var raw = await _web.CoreWebView2.ExecuteScriptAsync(ReadBackScript);
            var json = JsonSerializer.Deserialize<string>(raw);
            if (json is null) return (false, null, false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var found = root.TryGetProperty("found", out var fp) && fp.ValueKind == JsonValueKind.True;
            var status = root.TryGetProperty("status", out var sp) && sp.ValueKind == JsonValueKind.String ? sp.GetString() : null;
            var playing = root.TryGetProperty("playing", out var pp) && pp.ValueKind == JsonValueKind.True;
            return (found, status, playing);
        }
        catch (Exception ex)
        {
            Log.Write("errors", $"save read-back failed for {_game?.Id}: {ex.Message}");
            return (false, null, false);
        }
    }

    async void OnResponse(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        if (_request is null || _done) return;
        if (e.Request.Method is not ("POST" or "PUT" or "PATCH")) return;
        var m = JournalRequest.SaveEndpoint().Match(e.Request.Uri);
        if (!m.Success) return;
        if (e.Response.StatusCode is < 200 or >= 300) return;
        var idMatches = _formGameId is not null
            ? m.Groups[2].Value == _formGameId
            : _game is not null && CurrentPath() == $"/games/{_game.Slug}/";
        if (!idMatches)
        {
            Log.Write("saves", $"ignored {_game?.Id} {e.Request.Method} {e.Request.Uri} form={_formGameId}");
            return;
        }
        _done = true;
        Log.Write("saves", $"{_game?.Id} {e.Request.Method} {e.Request.Uri} {e.Response.StatusCode}");
        var (found, status, playing) = await ReadBackAsync();
        Log.Write("saves", found
            ? $"{_game?.Id} read-back status={status ?? "null"} playing={playing}"
            : $"{_game?.Id} read-back found no log box, using the request");
        try { _saved(status, playing, found); }
        catch (Exception ex) { Log.Write("errors", "saved callback: " + ex); }
        if (!IsDisposed) BeginInvoke(new Action(Close));
    }

    void TrackLanding()
    {
        var m = GamePath().Match(CurrentPath() is { } p ? p.TrimEnd('/') : "");
        var slug = m.Success ? m.Groups[1].Value : null;
        if (slug is not null && slug != _landedSlug) _formGameId = null;
        _landedSlug = slug;
    }

    string? CurrentPath()
    {
        var src = _web.CoreWebView2?.Source;
        return Uri.TryCreate(src, UriKind.Absolute, out var u) ? (u.AbsolutePath.EndsWith('/') ? u.AbsolutePath : u.AbsolutePath + "/") : null;
    }

    // The exception itself is in errors.log (SafeInitAsync wrote it), never in the bar.
    void ShowInitFailed(Exception ex)
    {
        _initFailed = true;
        if (ex is WebView2RuntimeNotFoundException)
        {
            ShowBar(InitFailed, retry: true);
            SetButtons(_getWebView, _retry);
        }
        else
        {
            ShowBar(InitErrorText, retry: true);
            SetButtons(_retry, _openFolder);
        }
    }

    void ShowBar(string text, bool retry = false, bool notListed = false, bool change = false, bool finish = false)
    {
        _message = text;
        if (_notice is null) _barText.Text = text;
        SetButtons(new Control?[] { retry ? _retry : null, notListed ? _notListed : null, change ? _change : null, finish ? _finish : null }.OfType<Control>().ToArray());
        _bar.Visible = true;
    }

    ThemedButton[] BarOrder => new[] { _getWebView, _retry, _openFolder, _notListed, _change, _finish };

    void SetButtons(params Control[] shown)
    {
        _buttons = shown;
        if (_notice is null) ShowButtons(shown);
    }

    // WinForms can reorder a panel's children when a hidden one is first shown, so the fixed order is set again.
    void ShowButtons(Control[] shown)
    {
        var order = BarOrder;
        foreach (var b in order) b.Visible = shown.Contains(b);
        for (var i = 0; i < order.Length; i++) _barButtons.Controls.SetChildIndex(order[i], i);
    }

    // A notice is about another window, so the bar's buttons step aside while it shows and come back
    // with the bar's own message, which may have changed meanwhile.
    public void Notice(string text)
    {
        ShowButtons(Array.Empty<Control>());
        _notice = text;
        _barText.Text = text;
        _bar.Visible = true;
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    // A bar that only showed for the notice keeps it: it stays true until this window closes, and
    // the bar never hides.
    void EndNotice()
    {
        _noticeTimer.Stop();
        if (_notice is null) return;
        _notice = null;
        if (_message.Length == 0) return;
        _barText.Text = _message;
        ShowButtons(_buttons);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (_ads is { } ads) Log.Write("prefill", $"{_game?.Id ?? "browse"} blocked {ads.Blocked} ad requests");
        _noticeTimer.Dispose();
        base.OnFormClosed(e);
    }
}
