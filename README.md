# Backloggd Logger

Logs the PC games you play to your [Backloggd](https://backloggd.com) account, with the time you spent in each.

<img src="docs/img/mark-as.png" width="440" alt="Hades closed after 1h 35m, with Completed picked in the Mark as list">

It sits in the Windows tray and notices when a game starts or closes. Each day's play time goes into that game's journal by itself. When you close a game, a popup lets you mark it as completed or shelved without opening the site.

Steam, Epic, GOG, Battle.net and emulator games are found for you. Anything else can be added while it runs.

| Every game and its play time | Popups you missed wait for you |
|---|---|
| ![The Tracked games window with a list of games and hours played](docs/img/tracked-games.png) | ![The Missed popups window with four unanswered popups](docs/img/missed-popups.png) |

## Install

1. Download `BackloggdLogger.exe` from the [latest release](https://github.com/ceeprus/backloggd-auto-import/releases/latest) and keep it somewhere permanent.
2. Run it. If Windows shows "Windows protected your PC", press **More info**, then **Run anyway**.
3. Click the tray icon, choose **Open Backloggd window** and sign in.

It runs on Windows 10 and 11. To have it start with your PC, turn on **Start with Windows** in the tray menu.

## What it changes on Backloggd

It saves three things without asking: each day's play time in the journal, **Sync sessions** turned on for that log, and the status you pick under **Mark as**.

For a new game, the popup opens its log with the dates filled in, and you press Save there yourself. Your ratings, reviews, likes and notes are never touched.

## Build

Needs the .NET 10 SDK and the WebView2 Runtime.

```
dotnet test
dotnet publish src/BackloggdLogger -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

## License

[MIT](LICENSE)
