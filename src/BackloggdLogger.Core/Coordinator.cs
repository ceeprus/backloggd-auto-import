namespace BackloggdLogger.Core;

public interface IPrompter
{
    void AskStart(GameRecord g, DateTime startedAt);
    void AskAfterClose(GameRecord g, TimeSpan played, DateTime startedAt);
    void AskStatus(GameRecord g, TimeSpan played);
    void Notify(string text);
    void NotifyQueued(GameRecord g);
}

public interface ILogOpener
{
    void Open(LogRequest request);
}

public sealed class Coordinator(AppState state, Action save, IPrompter prompter, ILogOpener opener, Func<DateOnly> today, Func<DateTime>? now = null)
{
    DateTime Now() => now?.Invoke() ?? DateTime.Now;

    public event Action<string>? Changed;

    public event Action<string>? JournalDue;

    void Raise(string id) => Raise(Changed, id);

    static void Raise(Action<string>? handlers, string id)
    {
        if (handlers is null) return;
        foreach (var h in handlers.GetInvocationList())
        {
            try { ((Action<string>)h)(id); }
            catch (Exception) { }
        }
    }

    GameRecord Ensure(string id, Func<string, string> nameOf, out bool changed)
    {
        changed = false;
        if (!state.Games.TryGetValue(id, out var g))
        {
            g = new GameRecord { Id = id, DisplayName = nameOf(id), EmulatorExe = GameIds.EmulatorExe(id), AddedAt = Now() };
            state.Games[id] = g;
            save();
            changed = true;
        }
        else if (g.DisplayName.StartsWith("Steam app ", StringComparison.Ordinal))
        {
            var name = nameOf(id);
            if (!string.IsNullOrWhiteSpace(name) && !name.StartsWith("Steam app ", StringComparison.Ordinal))
            {
                g.DisplayName = name;
                save();
                changed = true;
            }
        }
        return g;
    }

    public void DetectEmulators(IEnumerable<string> exePaths)
    {
        if (!state.Settings.DetectEmulators) return;
        var added = new List<string>();
        foreach (var path in exePaths)
        {
            var id = GameIds.Exe(path);
            if (state.Games.ContainsKey(id) || state.Games.Values.Any(g => string.Equals(g.ExePath, path, StringComparison.OrdinalIgnoreCase))) continue;
            if (EmulatorTitles.Detect(Path.GetFileName(path)) is not { } kind) continue;
            state.Games[id] = new GameRecord { Id = id, DisplayName = EmulatorTitles.Name(kind), ExePath = path.ToLowerInvariant(), Asked = true, AddedAt = Now() };
            added.Add(id);
        }
        if (added.Count == 0) return;
        save();
        foreach (var id in added) Raise(id);
    }

    public void Handle(SessionEvent e, Func<string, string> nameOf)
    {
        var g = Ensure(e.GameId, nameOf, out var changed);
        var journal = false;
        if (g.IsEmulator)
        {
            if (changed) Raise(g.Id);
            return;
        }
        try
        {
            switch (e)
            {
                case GameStarted s:
                    if (g.AskAgain)
                    {
                        g.AskAgain = g.Asked = false;
                        save();
                        changed = true;
                    }
                    // Always ask at start: a loading game often reports a busy screen.
                    if (PromptPolicy.OnStart(g, state.PromptsPaused, state.Settings.AskOnStart) == StartPrompt.AskAdd)
                    {
                        prompter.AskStart(g, s.StartedAt);
                        g.Asked = true;
                        save();
                        changed = true;
                    }
                    break;

                case GameStopped s:
                    g.LastSessionMinutes = PlayHistory.Minutes(s.Duration);
                    foreach (var (day, minutes) in PlayHistory.ByDay(s.StartedAt, s.Duration))
                        g.AddPlay(day, minutes, forJournal: state.Settings.AutoAddJournalTime);
                    save();
                    changed = true;
                    journal = true;
                    switch (PromptPolicy.OnClose(g, state.PromptsPaused, state.Settings.AskOnClose))
                    {
                        case ClosePrompt.AskAddAfterClose:
                            prompter.AskAfterClose(g, s.Duration, s.StartedAt);
                            g.Asked = true;
                            save();
                            break;
                        case ClosePrompt.AskStatus:
                            prompter.AskStatus(g, s.Duration);
                            break;
                    }
                    break;
            }
        }
        finally
        {
            if (changed) Raise(g.Id);
            if (journal) Raise(JournalDue, g.Id);
        }
    }

    public void Answer(string gameId, PromptAnswer answer, DateOnly sessionStart)
    {
        if (!state.Games.TryGetValue(gameId, out var g)) return;
        if (answer is PromptAnswer.Skip or PromptAnswer.Never) g.DropPick();
        var request = Actions.Apply(g, answer, sessionStart, today());
        state.PruneMissed(Now());
        save();
        try
        {
            if (request is not null) opener.Open(request);
            if (answer == PromptAnswer.Yes) prompter.NotifyQueued(g);
        }
        finally { Raise(g.Id); }
    }

    public void MarkAs(string gameId, PlayedStatus? status, bool? playing, bool? backlog, bool? wishlist)
    {
        if (!state.Games.TryGetValue(gameId, out var g)) return;
        opener.Open(Actions.MarkAs(g, status, playing, backlog, wishlist, today()));
    }

    public void Saved(string gameId, string? status, bool playingOn)
    {
        if (!state.Games.TryGetValue(gameId, out var g)) return;
        g.DropPick();
        Actions.OnSavedState(g, status, playingOn);
        save();
        Raise(g.Id);
        Raise(JournalDue, g.Id);
    }

    public void SavedFallback(string gameId, LogRequest request)
    {
        if (!state.Games.TryGetValue(gameId, out var g)) return;
        g.DropPick();
        Actions.OnSavedFallback(g, request);
        save();
        Raise(g.Id);
        Raise(JournalDue, g.Id);
    }
}
