using System.Runtime.InteropServices;
using BackloggdLogger.Core;

namespace BackloggdLogger;

sealed class JournalSync : IDisposable
{
    readonly AppState _state;
    readonly JournalScheduler _scheduler;
    readonly StatusSaves _statuses;
    readonly List<(string GameId, StatusPick Pick, StatusNotice Notice)> _statusNotices = new();
    readonly Func<bool> _playRunning;
    readonly Func<bool> _windowOpen;
    readonly Action<GameRecord, IReadOnlyList<PlayDay>> _gaveUp;
    readonly Action<string> _changed;
    readonly Action? _paused;
    bool _pausedTold;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 5000 };
    bool _running;
    bool _disposed;

    internal Func<bool> ScreenBusy { get; set; } = () => Fullscreen.IsBusy() || Fullscreen.ForegroundCoversMonitor();

    internal Func<bool> AppInFront { get; set; } = ForegroundIsOurs;

    internal Func<bool> Ready { get; set; } = () => StorageCaps.Finished;

    internal Func<JournalJob, Func<bool>, Func<int, string?, bool>, Task<JournalOutcome>> Runner { get; set; }

    internal Func<StatusJob, Func<bool>, Task<JournalOutcome>> StatusRunner { get; set; }

    internal Func<EditorCookieSaved, Task<bool>> CookieRestorer { get; set; }

    readonly Func<bool> _saveChecked;

    internal Action<GameRecord, StatusPick>? StatusSaved { get; set; }

    internal Action<GameRecord, StatusPick>? StatusFailed { get; set; }

    internal Action<GameRecord, StatusPick>? StatusExpired { get; set; }

    internal bool Paused { get; private set; }

    public JournalSync(AppState state, Action save, Func<bool> saveChecked, Func<bool> playRunning, Func<bool> windowOpen,
        Action<GameRecord, IReadOnlyList<PlayDay>> gaveUp, Action<string> changed, Action? paused = null)
    {
        _state = state;
        _scheduler = new JournalScheduler(state, save, saveChecked);
        _statuses = new StatusSaves(state, save);
        _saveChecked = saveChecked;
        Runner = RunHiddenAsync;
        StatusRunner = RunStatusHiddenAsync;
        CookieRestorer = RestoreLeftCookieAsync;
        _paused = paused;
        _playRunning = playRunning;
        _windowOpen = windowOpen;
        _gaveUp = gaveUp;
        _changed = changed;
        _timer.Tick += (_, _) => _ = TickAsync();
        _timer.Start();
    }

    internal bool Running => _running;

    internal bool Due => _scheduler.Due;

    public void Kick()
    {
        _scheduler.Kick();
        _statuses.Kick();
    }

    public PickKept KeepPick(string gameId, StatusPick pick) => _statuses.Keep(gameId, pick);

    public void KickStatus() => _statuses.Kick();

    public StatusPick? TakeOverPick(string gameId) => _statuses.TakeOver(gameId);

    bool ShouldStopStatus() => _disposed || Paused || Gate().Blocked;

    JournalGate Gate() => new(_playRunning(), ScreenBusy(), _windowOpen(), AppInFront());

    bool ShouldStop() => _disposed || Paused || !_state.Settings.AutoAddJournalTime || Gate().Blocked;

    internal async Task TickAsync()
    {
        if (_running || _disposed) return;
        if (_warm is { WasActivated: true })
        {
            Paused = true;
            Log.Write("journal", "the kept journal window got focus; no more journal runs until the app starts again");
            CloseWarm();
        }
        if (_state.EditorCookieToRestore is { } left && _cookieTries < MaxCookieTries && Ready() && !Gate().Blocked)
        {
            await RestoreCookieAsync(left);
            return;
        }
        if (_statusNotices.Count > 0 && !Gate().Blocked) TellStatus();
        foreach (var old in _statuses.Expire())
        {
            Log.Write("journal", $"{old.Id} Mark as {old.PendingPick?.Describe()} waited over a day; not saved, the user is told");
            _statusNotices.Add((old.Id, old.PendingPick!, StatusNotice.Expired));
        }
        if (!Paused && _statuses.Due && Ready() && _statuses.Next(Gate()) is { } statusJob)
        {
            await RunStatusAsync(statusJob);
            return;
        }
        if (!_scheduler.Due || Paused || !_state.Settings.AutoAddJournalTime)
        {
            CloseWarm();
            if (!Gate().Blocked) Tell();
            return;
        }
        if (!Ready()) return;
        var job = _scheduler.Next(Gate());
        if (job is null)
        {
            CloseWarm();
            return;
        }
        var chain = false;
        _running = true;
        try
        {
            JournalOutcome outcome;
            try { outcome = await Runner(job, ShouldStop, (target, session) => _scheduler.Prepare(job, target, session)); }
            catch (Exception ex)
            {
                Log.Write("journal", $"{job.GameId} {job.Date:yyyy-MM-dd} run failed: {ex.Message}");
                outcome = JournalOutcome.Failed("error");
            }
            if (_disposed) return;
            CheckSignedOut(outcome);
            if (outcome.Activated || outcome.Step == "activated")
            {
                Paused = true;
                Log.Write("journal", "the hidden window got focus; no more journal runs until the app starts again");
            }
            if (_scheduler.Finish(job, outcome))
                Log.Write("journal", $"{job.GameId} {job.Date:yyyy-MM-dd} not added after {Journal.MaxTries} tries");
            try { _changed(job.GameId); }
            catch (Exception ex) { Log.Write("errors", "journal changed: " + ex); }
            chain = GoesOn(outcome);
        }
        finally { _running = false; }
        if (chain) _ = NextSoonAsync();
    }

    bool GoesOn(JournalOutcome outcome) =>
        !_disposed && !Paused && !outcome.Activated && outcome.Kind is JournalOutcomeKind.Saved or JournalOutcomeKind.Already or JournalOutcomeKind.Covered;

    async Task NextSoonAsync()
    {
        await Task.Delay(ChainDelayMs);
        if (_disposed) return;
        try { await TickAsync(); }
        catch (Exception ex) { Log.Write("errors", "journal tick: " + ex); }
    }

    const int ChainDelayMs = 100;

    public Action? SignedOut { get; set; }

    bool _toldSignedOut;

    public void SignInAsked() => _toldSignedOut = true;

    void CheckSignedOut(JournalOutcome outcome)
    {
        if (outcome.Step != "signed out" || _toldSignedOut) return;
        _toldSignedOut = true;
        SignedOut?.Invoke();
    }

    const int MaxCookieTries = 3;
    int _cookieTries;

    async Task RestoreCookieAsync(EditorCookieSaved left)
    {
        CloseWarm();
        _running = true;
        var done = false;
        try
        {
            done = await CookieRestorer(left);
            if (done)
            {
                _state.EditorCookieToRestore = null;
                _saveChecked();
                Log.Write("journal", $"put back the editor cookie a cut-off run left switched ({(left.Existed ? left.Value : "absent")})");
            }
        }
        catch (Exception ex) { Log.Write("journal", "editor cookie put back failed: " + ex.Message); }
        finally
        {
            _running = false;
            if (!done && ++_cookieTries >= MaxCookieTries)
                Log.Write("journal", $"editor cookie not put back after {MaxCookieTries} tries; it stays written down for the next start");
        }
    }

    void Hook(JournalWindow window)
    {
        window.BrowserReady = CloseWarm;
        window.CookieLeftSwitched = _state.EditorCookieToRestore;
        window.CookieStore = saved =>
        {
            _state.EditorCookieToRestore = saved;
            return _saveChecked();
        };
    }

    async Task RunStatusAsync(StatusJob job)
    {
        var chain = false;
        _running = true;
        try
        {
            JournalOutcome outcome;
            try { outcome = await StatusRunner(job, ShouldStopStatus); }
            catch (Exception ex)
            {
                Log.Write("journal", $"{job.GameId} Mark as run failed: {ex.Message}");
                outcome = JournalOutcome.Failed("error");
            }
            if (_disposed) return;
            CheckSignedOut(outcome);
            if (outcome.Activated || outcome.Step == "activated")
            {
                Paused = true;
                Log.Write("journal", "the hidden window got focus; no more runs until the app starts again");
            }
            chain = GoesOn(outcome);
            var notice = _statuses.Finish(job, outcome);
            if (notice != StatusNotice.None) _statusNotices.Add((job.GameId, job.Pick, notice));
            if (notice == StatusNotice.GaveUp) Log.Write("journal", $"{job.GameId} Mark as {job.Pick.Describe()} not saved; the user is told");
            try { _changed(job.GameId); }
            catch (Exception ex) { Log.Write("errors", "journal changed: " + ex); }
            if (outcome.Kind == JournalOutcomeKind.Saved) _scheduler.Kick();
        }
        finally { _running = false; }
        if (chain) _ = NextSoonAsync();
    }

    void Tell()
    {
        TellStatus();
        TellJournal();
    }

    void TellStatus()
    {
        foreach (var (gameId, pick, notice) in _statusNotices.ToList())
        {
            _statusNotices.Remove((gameId, pick, notice));
            if (!_state.Games.TryGetValue(gameId, out var g)) continue;
            var tell = notice switch { StatusNotice.Saved => StatusSaved, StatusNotice.Expired => StatusExpired, _ => StatusFailed };
            try { tell?.Invoke(g, pick); }
            catch (Exception ex) { Log.Write("errors", "mark as notice: " + ex); }
        }
    }

    void TellJournal()
    {
        if (Paused && !_pausedTold)
        {
            _pausedTold = true;
            try { _paused?.Invoke(); }
            catch (Exception ex) { Log.Write("errors", "journal paused notice: " + ex); }
        }
        foreach (var notice in _scheduler.TakeNotices())
        {
            Log.Write("journal", $"{notice.Game.Id} told the user about {string.Join(", ", notice.Days.Select(d => $"{d.Date:yyyy-MM-dd} {d.PendingMinutes}m"))}");
            try { _gaveUp(notice.Game, notice.Days); }
            catch (Exception ex) { Log.Write("errors", "journal notice: " + ex); }
        }
    }

    async Task<JournalOutcome> RunHiddenAsync(JournalJob job, Func<bool> shouldStop, Func<int, string?, bool> prepare)
    {
        var window = new JournalWindow();
        Hook(window);
        window.ShowHidden();
        try { return await window.RunAsync(job, shouldStop, prepare); }
        finally { KeepWarm(window); }
    }

    async Task<JournalOutcome> RunStatusHiddenAsync(StatusJob job, Func<bool> shouldStop)
    {
        var window = new JournalWindow();
        Hook(window);
        window.ShowHidden();
        try { return await window.RunStatusAsync(job, shouldStop); }
        finally { KeepWarm(window); }
    }

    // A finished run's window, left open on about:blank until the next run's window is up or the pass ends. It keeps
    // the WebView2 browser process alive, so the next day's browser view starts in a running process instead of a
    // new one. Every run still gets a window and a page of its own: nothing of a run is reused.
    JournalWindow? _warm;

    void KeepWarm(JournalWindow window)
    {
        CloseWarm();
        if (_disposed || Paused || window.WasActivated || window.IsDisposed)
        {
            Close(window);
            return;
        }
        _warm = window;
    }

    void CloseWarm()
    {
        var w = _warm;
        _warm = null;
        if (w is not null) Close(w);
    }

    static void Close(JournalWindow window)
    {
        try
        {
            window.Close();
            window.Dispose();
        }
        catch (Exception ex) { Log.Write("errors", "journal window close: " + ex.Message); }
    }

    static async Task<bool> RestoreLeftCookieAsync(EditorCookieSaved saved)
    {
        using var window = new JournalWindow();
        window.ShowHidden();
        try { return await window.RestoreLeftCookieAsync(saved); }
        finally { window.Close(); }
    }

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    static bool ForegroundIsOurs()
    {
        var w = GetForegroundWindow();
        if (w == IntPtr.Zero) return false;
        GetWindowThreadProcessId(w, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        CloseWarm();
    }
}
