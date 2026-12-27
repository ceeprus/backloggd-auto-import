# Backloggd Logger

Windows tray app. Logs the games you play on [Backloggd](https://backloggd.com) and adds your play time to the journal.

## Install

1. Download `BackloggdLogger.exe` from [Releases](https://github.com/ceeprus/backloggd-auto-import/releases/latest).
2. Run it. If Windows shows "Windows protected your PC", press **More info** > **Run anyway**.
3. Optional: tray > **Start with Windows**.

## Use

1. Tray > **Open Backloggd window** and sign in.
2. Play. Steam, Epic, GOG, Battle.net and emulator games are detected. Add anything else with tray > **Track a running game...**
3. When a game closes, a popup asks what to do:
   - New game: **Playing** or **Finished** opens its log with the dates filled in.
   - Game you already log: **Open log** opens it. **Mark as** sets its status, Playing, Backlog or Wishlist without opening it.

## Saved without asking

- Each day's play time, in the game's journal
- **Sync sessions**, turned on for that log
- Your **Mark as** choice

Rating, review, likes and notes are never touched.

## Build

Needs the .NET 10 SDK and the WebView2 Runtime.

```
dotnet test
dotnet publish src/BackloggdLogger -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

## License

[MIT](LICENSE)
