using System.Text.Json.Serialization;

namespace BackloggdLogger.Core;

public enum MissedKind { Start, AfterClose, Status, Notice }

public enum MissedAction { None, OpenLog, OpenFolder, OpenUrl, SignIn }

public sealed class MissedPopup
{
    public string Id { get; set; } = "";
    public string? GameId { get; set; }
    public MissedKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime At { get; set; }

    public DateOnly? SessionStart { get; set; }

    public MissedAction Action { get; set; }

    public string? ActionPath { get; set; }

    [JsonIgnore]
    public string What => Kind switch
    {
        MissedKind.Start => "Add as Playing?",
        MissedKind.AfterClose => "Add to Backloggd?",
        MissedKind.Status => Body,
        _ => GameId is not null && Body.Length > 0 ? Body : Title,
    };

    internal bool IsUpdate => Action == MissedAction.OpenUrl;

    internal bool Replaces(MissedPopup other) =>
        Kind == other.Kind && GameId == other.GameId && (Kind != MissedKind.Notice || Title == other.Title || IsUpdate && other.IsUpdate);
}

public sealed class MissedPopups
{
    public const int Cap = 50;
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    List<MissedPopup> _items = new();

    public List<MissedPopup> Items
    {
        get => _items;
        set => _items = value ?? new();
    }

    [JsonIgnore]
    public int Count => _items.Count;

    public event Action? Changed;

    public MissedPopup? Find(string id) => _items.Find(m => m.Id == id);

    internal void Add(MissedPopup popup, DateTime now)
    {
        if (popup.Id.Length == 0) popup.Id = Guid.NewGuid().ToString("N");
        popup.At = now;
        _items.RemoveAll(m => m.Replaces(popup));
        _items.Add(popup);
        Trim(now);
        Changed?.Invoke();
    }

    public bool Remove(string id)
    {
        if (_items.RemoveAll(m => m.Id == id) == 0) return false;
        Changed?.Invoke();
        return true;
    }

    public void Clear()
    {
        if (_items.Count == 0) return;
        _items.Clear();
        Changed?.Invoke();
    }

    public void DropInstalledUpdate(Version current)
    {
        var gone = _items.RemoveAll(m => m.IsUpdate && Releases.Newer(m.Title.Split(' ').FirstOrDefault(w => Version.TryParse(w, out _)), current) is null);
        if (gone > 0) Changed?.Invoke();
    }

    internal void Prune(IReadOnlyDictionary<string, GameRecord> games, DateTime now)
    {
        var before = _items.Count;
        _items.RemoveAll(m => m.GameId is { } id && (!games.TryGetValue(id, out var g) || g.Status == GameStatus.Never));
        Trim(now);
        if (_items.Count != before) Changed?.Invoke();
    }

    void Trim(DateTime now)
    {
        _items.RemoveAll(m => now - m.At > MaxAge);
        var sorted = _items.OrderByDescending(m => m.At).Take(Cap).ToList();
        _items.Clear();
        _items.AddRange(sorted);
    }
}
