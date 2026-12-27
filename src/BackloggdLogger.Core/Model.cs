using System.Globalization;
using System.Text.Json.Serialization;

namespace BackloggdLogger.Core;

public enum GameStatus { Unknown, Playing, Finished, Dropped, Never }

public sealed class GameRecord
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? Slug { get; set; }

    public string? BackloggdTitle { get; set; }
    public GameStatus Status { get; set; }
    public DateOnly? PendingStart { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public StatusPick? PendingPick { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int PickTries { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PickGaveUp { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public DateTime PendingPickAt { get; set; }

    public void DropPick()
    {
        PendingPick = null;
        PickTries = 0;
        PickGaveUp = false;
        PendingPickAt = default;
    }
    public int LastSessionMinutes { get; set; }
    public string? ExePath { get; set; }

    public string? EmulatorExe { get; set; }

    public string? LauncherExe { get; set; }

    public bool? TreatAsEmulator { get; set; }

    public EmulatorKind? EmulatorKindOverride { get; set; }

    [JsonIgnore]
    public bool IsEmulator => ExePath is not null && (TreatAsEmulator ?? EmulatorByName());

    string? _byNameFor;
    bool _byName;

    bool EmulatorByName()
    {
        var exe = ExePath!;
        if (!string.Equals(_byNameFor, exe, StringComparison.Ordinal))
        {
            _byName = EmulatorTitles.Detect(Path.GetFileName(exe)) is not null;
            _byNameFor = exe;
        }
        return _byName;
    }

    public bool Asked { get; set; }

    public bool AskAgain { get; set; }

    public DateTime AddedAt { get; set; }

    public void FillAddedAt(DateTime? fallback)
    {
        if (AddedAt != DateTime.MinValue) return;
        if (_sessions.Count > 0) AddedAt = _sessions.Min(s => s.Date).ToDateTime(TimeOnly.MinValue);
        else if (fallback is { } f) AddedAt = f;
    }

    List<PlayDay> _sessions = new();

    public List<PlayDay> Sessions
    {
        get => _sessions;
        set => _sessions = value ?? new();
    }

    [JsonIgnore]
    public int TotalMinutes => _sessions.Sum(s => s.Minutes);

    public void SetMatch(string slug, string? title)
    {
        if (title is not null) BackloggdTitle = title;
        else if (slug != Slug) BackloggdTitle = null;
        Slug = slug;
    }

    public void AddPlay(DateOnly date, int minutes, bool forJournal = false)
    {
        if (minutes <= 0) return;
        var i = _sessions.FindIndex(s => s.Date >= date);
        PlayDay day;
        if (i >= 0 && _sessions[i].Date == date) day = _sessions[i];
        else
        {
            day = new PlayDay { Date = date };
            _sessions.Insert(i < 0 ? _sessions.Count : i, day);
        }
        day.Minutes += minutes;
        if (!forJournal) day.PushedMinutes += minutes;
    }

    [JsonIgnore]
    public IReadOnlyList<PlayDay> PendingJournal => _sessions.Where(d => d.PendingMinutes > 0 && !d.GaveUp).ToList();

    [JsonIgnore]
    public int SentJournalMinutes => _sessions.Sum(s => s.SentMinutes);
}

public sealed class PlayDay
{
    public DateOnly Date { get; set; }
    public int Minutes { get; set; }

    public int PushedMinutes { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SentMinutes { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int JournalTries { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int? TriedTotal { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int TriedMinutes { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? TriedSession { get; set; }

    // A run found no session it could add to (an empty day, several sessions). The first time can
    // be a calendar that had not loaded yet, so only a second such run gives up.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UnsupportedOnce { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ToldMinutes { get; set; }

    [JsonIgnore]
    public int PendingMinutes => Math.Max(0, Minutes - PushedMinutes);

    [JsonIgnore]
    public bool GaveUp => JournalTries >= Journal.MaxTries;
}

public static class PlayHistory
{
    public static int Minutes(TimeSpan duration) => (int)Math.Round(duration.TotalMinutes, MidpointRounding.AwayFromZero);

    public static IEnumerable<(DateOnly Day, int Minutes)> ByDay(DateTime start, TimeSpan duration)
    {
        var end = start + duration;
        var done = 0;
        for (var day = start.Date; day < end; day = day.AddDays(1))
        {
            var upTo = Minutes((day.AddDays(1) < end ? day.AddDays(1) : end) - start);
            yield return (DateOnly.FromDateTime(day), upTo - done);
            done = upTo;
        }
    }
}

public enum PopupCorner { BottomRight, TopRight }

public sealed record AppSettings
{
    public int MinSessionSeconds { get; init; } = 30;
    public int StartPopupSeconds { get; init; } = 10;
    public int ClosePopupSeconds { get; init; } = 10;
    public bool AskOnStart { get; init; } = true;
    public bool AskOnClose { get; init; } = true;
    public int WindowDelayAfterGameSeconds { get; init; } = 10;
    public int PollSeconds { get; init; } = 2;
    public PopupCorner PopupCorner { get; init; } = PopupCorner.BottomRight;

    public string? PopupScreen { get; init; }

    public bool AutoAddJournalTime { get; init; } = true;

    public bool BlockAds { get; init; }

    public bool CheckForUpdates { get; init; } = true;

    public bool DetectEmulators { get; init; } = true;

    public bool DetectLauncherGames { get; init; } = true;

    public TrackedListView TrackedList { get; init; } = new();

    public AppSettings Normalized() => this with
    {
        TrackedList = (TrackedList ?? new()).Normalized(),
        MinSessionSeconds = SettingRanges.MinSession.Clamp(MinSessionSeconds),
        StartPopupSeconds = SettingRanges.StartPopup.Clamp(StartPopupSeconds),
        ClosePopupSeconds = SettingRanges.ClosePopup.Clamp(ClosePopupSeconds),
        WindowDelayAfterGameSeconds = SettingRanges.WindowDelay.Clamp(WindowDelayAfterGameSeconds),
        PollSeconds = SettingRanges.Poll.Clamp(PollSeconds),
        PopupCorner = Enum.IsDefined(PopupCorner) ? PopupCorner : PopupCorner.BottomRight,
    };
}

public enum TrackedColumn { Icon, Name, Status, TimePlayed, Added, Backloggd, Source }

[Flags]
public enum TrackedColumns
{
    None = 0,
    Icon = 1 << TrackedColumn.Icon,
    Name = 1 << TrackedColumn.Name,
    Status = 1 << TrackedColumn.Status,
    TimePlayed = 1 << TrackedColumn.TimePlayed,
    Added = 1 << TrackedColumn.Added,
    Backloggd = 1 << TrackedColumn.Backloggd,
    Source = 1 << TrackedColumn.Source,
}

public sealed record TrackedListView
{
    const TrackedColumns All = TrackedColumns.Icon | TrackedColumns.Name | TrackedColumns.Status | TrackedColumns.TimePlayed
        | TrackedColumns.Added | TrackedColumns.Backloggd | TrackedColumns.Source;

    public bool ShowEmulators { get; init; }

    public TrackedColumns HiddenColumns { get; init; }

    public TrackedColumns ChosenColumns { get; init; }

    const TrackedColumns HiddenByDefault = TrackedColumns.Status;

    public TrackedColumn SortColumn { get; init; } = TrackedColumn.Added;

    public bool SortDescending { get; init; } = true;

    public static TrackedColumns Bit(TrackedColumn c) => (TrackedColumns)(1 << (int)c);

    public bool Shows(TrackedColumn c) =>
        (HiddenColumns & Bit(c)) == 0 && ((ChosenColumns & Bit(c)) != 0 || (HiddenByDefault & Bit(c)) == 0);

    public TrackedListView Hide(TrackedColumn c) =>
        c == TrackedColumn.Name ? this : this with { HiddenColumns = HiddenColumns | Bit(c), ChosenColumns = ChosenColumns | Bit(c) };

    public TrackedListView Show(TrackedColumn c) => this with { HiddenColumns = HiddenColumns & ~Bit(c), ChosenColumns = ChosenColumns | Bit(c) };

    public static bool CanSort(TrackedColumn c) => c != TrackedColumn.Icon && Enum.IsDefined(c);

    public TrackedListView Normalized() => this with
    {
        HiddenColumns = HiddenColumns & All & ~TrackedColumns.Name,
        ChosenColumns = ChosenColumns & All,
        SortColumn = CanSort(SortColumn) ? SortColumn : TrackedColumn.Added,
    };
}

public readonly record struct SettingRange(int Min, int Max)
{
    public bool Contains(int v) => v >= Min && v <= Max;

    public int Clamp(int v) => Math.Clamp(v, Min, Max);

    public string Hint => $"Use {Min} to {Max} seconds.";

    public int? Parse(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) && Contains(v) ? v : null;

    public string? Check(string? text) => Parse(text) is null ? Hint : null;
}

public static class SettingRanges
{
    public static readonly SettingRange MinSession = new(10, 600);
    public static readonly SettingRange StartPopup = new(5, 120);
    public static readonly SettingRange ClosePopup = new(5, 120);
    public static readonly SettingRange WindowDelay = new(0, 120);
    public static readonly SettingRange Poll = new(1, 30);
}

public sealed class AppState
{
    public Dictionary<string, GameRecord> Games { get; set; } = new();
    public bool PromptsPaused { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LiveSession>? Running { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? UpdateNotified { get; set; }

    public bool JournalBaselined { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public EditorCookieSaved? EditorCookieToRestore { get; set; }

    public void UpgradeJournal()
    {
        if (!JournalBaselined)
        {
            foreach (var g in Games.Values)
                foreach (var d in g.Sessions)
                    d.PushedMinutes = Math.Max(d.PushedMinutes, d.Minutes);
            Settings = Settings with { AutoAddJournalTime = true };
            JournalBaselined = true;
        }
        RetryAfterUpgrade();
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int JournalVersion { get; set; }

    void RetryAfterUpgrade()
    {
        if (JournalVersion >= Journal.FormatVersion) return;
        foreach (var g in Games.Values)
            foreach (var d in g.Sessions.Where(d => d.Minutes > d.PushedMinutes && d.TriedTotal is null))
            {
                d.JournalTries = 0;
                d.UnsupportedOnce = false;
            }
        JournalVersion = Journal.FormatVersion;
    }

    MissedPopups _missed = new();

    public MissedPopups MissedPopups
    {
        get => _missed;
        set => _missed = value ?? new();
    }

    public MissedPopup? RecordMissed(MissedPopup popup, DateTime now)
    {
        if (PromptsPaused && popup.Kind != MissedKind.Notice) return null;
        if (popup.GameId is { } id && (!Games.TryGetValue(id, out var g) || g.Status == GameStatus.Never)) return null;
        _missed.Add(popup, now);
        return popup;
    }

    public void PruneMissed(DateTime now) => _missed.Prune(Games, now);

    AppSettings _settings = new();

    public AppSettings Settings
    {
        get => _settings;
        set => _settings = (value ?? new()).Normalized();
    }
}

public static class GameIds
{
    public static string Steam(uint appId) => $"steam:{appId}";

    // Steam reports a non-Steam shortcut it launched by the shortcut's id, which always has the
    // high bit set; real app ids never do.
    public static bool IsSteamShortcut(uint appId) => (appId & 0x80000000) != 0;
    public static string Exe(string path) => "exe:" + path.ToLowerInvariant();
    public static bool IsSteam(string id) => id.StartsWith("steam:", StringComparison.Ordinal);

    public static string Epic(string appName) => "epic:" + appName;
    public static string Gog(string gameId) => "gog:" + gameId;
    public static bool IsEpic(string id) => id.StartsWith("epic:", StringComparison.Ordinal);
    public static bool IsGog(string id) => id.StartsWith("gog:", StringComparison.Ordinal);
    public static string BattleNet(string uid) => "bnet:" + uid;
    public static bool IsBattleNet(string id) => id.StartsWith("bnet:", StringComparison.Ordinal);

    public static string? Launcher(string id) => IsEpic(id) ? "Epic" : IsGog(id) ? "GOG" : IsBattleNet(id) ? "Battle.net" : null;

    // A Windows path never contains '|'.
    public static string Emulator(string exePath, string gameName) => $"emu:{exePath.ToLowerInvariant()}|{NormalizeName(gameName)}";

    public static bool IsEmulatorGame(string id) => id.StartsWith("emu:", StringComparison.Ordinal);

    public static string? EmulatorExe(string id)
    {
        if (!IsEmulatorGame(id)) return null;
        var bar = id.IndexOf('|');
        return bar < 0 ? null : id["emu:".Length..bar];
    }

    public static string NormalizeName(string name)
    {
        var chars = name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray();
        return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

public enum PlayedStatus { Played, Completed, Retired, Shelved, Abandoned }

public sealed record LogRequest(string GameId, PlayedStatus? Status, bool? Playing, bool? Backlog, bool? Wishlist, DateOnly? StartedOn, DateOnly? FinishedOn)
{
    public static LogRequest OpenOnly(string id) => new(id, null, null, null, null, null, null);
    public static LogRequest Start(string id, DateOnly startedOn) => new(id, null, true, null, null, startedOn, null);
    public static LogRequest AddFinished(string id, DateOnly startedOn, DateOnly today) =>
        new(id, PlayedStatus.Completed, false, null, null, startedOn, today);

    public bool IsStartShape =>
        Playing == true && StartedOn is not null && Status is null && Backlog is null && Wishlist is null && FinishedOn is null;
}

public enum PromptAnswer { Yes, NotNow, Never, Skip, AddPlaying, AddFinished, Unseen, OpenLog }

public enum Shelf { Playing, Backlog, Wishlist }

public sealed class MarkAsChoice
{
    readonly bool[] _on = { true, false, false };
    readonly bool[] _touched = new bool[3];

    bool _playingOffByStatus;

    public PlayedStatus? Status { get; private set; }

    public bool IsOn(Shelf s) => _on[(int)s];

    public bool? Sent(Shelf s)
    {
        if (_touched[(int)s]) return _on[(int)s];
        if (s == Shelf.Playing && _playingOffByStatus && Status is not null) return false;
        return null;
    }

    public bool Changed => Status is not null || !_on[0] || _on[1] || _on[2];

    bool AnyShelfPressed => _touched.Contains(true);

    public bool CanSave => Changed || AnyShelfPressed;

    public void Pick(PlayedStatus s)
    {
        if (Status == s)
        {
            Status = null;
            if (_playingOffByStatus && !_touched[0]) _on[0] = true;
            _playingOffByStatus = false;
            return;
        }
        Status = s;
        if (_on[0])
        {
            _on[0] = false;
            if (!_touched[0]) _playingOffByStatus = true;
        }
    }

    public void Toggle(Shelf s)
    {
        _on[(int)s] = !_on[(int)s];
        _touched[(int)s] = true;
    }
}
