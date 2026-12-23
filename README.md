<div align="center">

# 🔍 LoL Scout

**A tiny, no-install OP.GG-style overlay for League of Legends.**
See every player's rank, win rate, recent form and KDA on the loading screen, without opening a browser, Overwolf or a 300 MB "companion app".

![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?logo=windows&logoColor=white)
![C#](https://img.shields.io/badge/C%23-.NET%20Framework%204.8-512BD4?logo=dotnet&logoColor=white)
![RAM](https://img.shields.io/badge/RAM-~28%20MB-2ecc71)
![Size](https://img.shields.io/badge/exe-~30%20KB-2ecc71)
![License](https://img.shields.io/badge/license-MIT-blue)

![LoL Scout - example lobby](docs/lobby-example.png)

</div>

## Why

I play League on an old laptop with 8 GB of RAM. OP.GG, Porofessor, Blitz and the rest are either a browser tab or an Electron/Overwolf app that eats hundreds of MB while the game is running. I only wanted to know **who is in my game**. So LoL Scout is:

- **~28 MB of RAM, 0% CPU while waiting.** It checks once every 4 seconds whether a game is running. That's it.
- **A single ~30 KB `.exe`**, built from one C# file with the compiler that already ships with Windows. No installer, no runtime to download, no account, no API key.
- **Fully local.** It only talks to your own League client on `127.0.0.1`. Nothing is sent anywhere else.

## Features

| | |
|---|---|
| 🪄 **Automatic** | Pops up on its own on the **loading screen** (right after champion select) and hides itself 20 seconds into the game |
| ⌨️ **Hotkey** | `Ctrl + Shift + Space` shows/hides it at any time in game. Clicking the window also hides it |
| 🏆 **Rank** | Solo/Duo tier, division, LP, wins/losses and win rate (falls back to Flex if unranked in Solo) |
| 📈 **Recent form** | Last 10 games as win/loss dots, plus average K / D / A and KDA over the last 20 games |
| 🧙 **Champion experience** | How many recent games each player has on the champion they're playing, and their win rate on it |
| ⚖️ **Team average** | Average rank of your team vs the enemy team |
| 🖼️ **Champion icons** | Loaded straight from the local client, so nothing is downloaded |
| 🫥 **Tray app** | Lives in the system tray as a small blue **S**. Left-click to toggle, right-click to exit |

### Real data from my account

![LoL Scout - my account](docs/my-account.png)

*Hanako#001, Diamond IV EUW. Come say hi.* 👋

## Install

Requirements: Windows 10/11 and League installed in the default `C:\Riot Games\League of Legends`.

```powershell
git clone https://github.com/RideneFiras/lol-scout.git
cd lol-scout
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

`install.ps1` compiles `LolScout.exe`, adds it to Windows startup, puts a toggle shortcut on your desktop and starts it.

Only want the exe? Run `build.bat` and double-click `LolScout.exe`.

> Tip: set League to **Borderless** (Settings → Video → Window Mode) so the overlay can appear over the game and Alt+Tab works.

## How it works

```
League of Legends.exe starts (loading screen)
        │
        ▼
LoL Scout reads the client's lockfile  ──►  League Client API (LCU, https://127.0.0.1:<port>)
        │                                     • /lol-gameflow/v1/session          → the 10 players + champions
        │                                     • /lol-ranked/v1/ranked-stats/{id}  → rank, LP, W/L
        │                                     • /lol-match-history/...             → last 20 games
        │                                     • /lol-game-data/assets/...          → champion icons
        ▼
Live Client Data API (https://127.0.0.1:2999)  → fallback player list + game timer (auto-hide)
        │
        ▼
Custom-drawn WinForms window (no WebView, no browser)
```

- Player lookups run in parallel, so the whole lobby fills in a few seconds.
- The window never steals focus from the game (`WS_EX_NOACTIVATE`) and isn't shown in the taskbar.
- When the game ends, icons and data are released and it goes back to idle.

## Bonus: PC Check

`tools/PC-Check.ps1` is a one-shot script (no background process) that answers "why are my fans screaming?": the top programs by CPU and RAM, GPU temperature, whether the charger is plugged in, and a plain-English verdict.

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\PC-Check.ps1
```

## Fair play

LoL Scout only shows information Riot already makes visible once the game is loading (names, ranks, match history). It does **not** reveal hidden names in champion select, doesn't read or modify game memory, and doesn't automate anything. It only reads the same local client APIs that the official client and approved companion apps use.

## Roadmap

- [ ] Main role and champion pool per player
- [ ] Premade / duo detection
- [ ] Custom League install path
- [ ] Settings for hotkey, position and opacity
- [ ] Pre-built release `.exe`

## License

MIT, see [LICENSE](LICENSE).

---

<sub>LoL Scout isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone officially involved in producing or managing Riot Games properties. Riot Games, and all associated properties are trademarks or registered trademarks of Riot Games, Inc.</sub>
