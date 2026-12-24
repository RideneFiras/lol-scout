<div align="center">

# 🔍 LoL Scout

**A tiny, no-install OP.GG-style overlay and profile browser for League of Legends.**
Every player's rank, recent form, KDA, duo partners and a build for *this* game on the loading screen. Your profile and match history the rest of the time. No browser, no Overwolf, no 300 MB "companion app".

![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?logo=windows&logoColor=white)
![C#](https://img.shields.io/badge/C%23-.NET%20Framework%204.8-512BD4?logo=dotnet&logoColor=white)
![RAM](https://img.shields.io/badge/RAM-~30%20MB-2ecc71)
![Size](https://img.shields.io/badge/exe-~80%20KB-2ecc71)
![License](https://img.shields.io/badge/license-MIT-blue)

![LoL Scout - my last game](docs/last-game.png)

<sub>Real screenshot from my last ranked game (I'm Hanako#001, the Alistar). Other players' names are hidden.</sub>

</div>

## Why

I play League on an old laptop with 8 GB of RAM. OP.GG, Porofessor, Blitz and the rest are either a browser tab or an Electron/Overwolf app that eats hundreds of MB while the game is running. I only wanted to know **who is in my game**. So LoL Scout is:

- **~28 MB of RAM, 0% CPU while waiting.** It checks once every 4 seconds whether a game is running. That's it.
- **A single ~80 KB `.exe`**, built from three C# files with the compiler that already ships with Windows. No installer, no runtime to download, no account, no API key.
- **Fully local.** It only talks to your own League client on `127.0.0.1`. Nothing is sent anywhere else.

## Features

| | |
|---|---|
| 🪄 **Automatic** | Pops up on its own on the **loading screen** (right after champion select) and hides itself 20 seconds into the game |
| ⌨️ **Hotkey** | `Ctrl + Shift + Space`: in game it shows/hides the overlay, outside a game it opens/closes the profile browser. The desktop icon and the tray icon do the same |
| 🏆 **Rank** | Solo/Duo tier, division, LP, wins/losses and win rate (falls back to Flex if unranked in Solo) |
| 📈 **Recent form** | Last 10 games as win/loss dots, plus average K / D / A and KDA over the last 20 games |
| 🧙 **Champion experience** | How many recent games each player has on the champion they're playing, and their win rate on it |
| ⚖️ **Team average** | Average rank of your team vs the enemy team |
| 🖼️ **Champion icons** | Loaded straight from the local client, so nothing is downloaded |
| 🎯 **Your lane** | The enemies in your lane get an orange outline (as a support: their ADC + support) |
| 👥 **Duo detection** | Players on the same team who played 2+ of their last 20 games together get a matching **DUO** tag |
| 🔥 **Tags** | **HOT** (won last 3), **TILT** (lost last 3), **OTP** (10+ of last 20 games on that champion), **NEW** (hasn't played it recently) |
| ✨ **Summoner spells** | Flash, Exhaust, Cleanse, Heal… next to every champion |
| 🧭 **Roles** | TOP / JGL / MID / ADC / SUP, sorted in lane order when the client knows them |
| 📅 **Your day** | Your wins and losses today, in the footer |
| 🛡️ **Build for this game** | Keeps **your 2 usual core items** on that champion (learned from your games) and suggests 3 situational items for this lobby: armor vs AD, MR vs AP, anti-heal vs healers, attack-speed slows vs auto-attackers. Uses the client's item data, so it follows every patch |
| 📜 **Profile browser** | Outside a game, the same hotkey opens your profile: rank, last-20 stats, top champions and recent games with items. Click a game to see all 10 players, click a player to open their profile |
| 🫥 **Tray app** | Lives in the system tray as a small blue **S**. Left-click to toggle, right-click to exit |

### Profile browser (outside of games)

<p>
<img src="docs/profile.png" width="49%" alt="Profile and recent games"/>
<img src="docs/game.png" width="49%" alt="Game details"/>
</p>

<sub>My profile and recent games, and a game opened from the list (other players' names hidden). Click any player to open their profile.</sub>

### Every feature at once (example lobby)

![LoL Scout - example lobby](docs/lobby-example.png)

<sub>Made-up players for illustration. That's me as the Alistar support: Hanako#001, Diamond IV EUW. Come say hi. 👋</sub>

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

- Player lookups run 3 at a time (Riot throttles bursts), so the whole lobby fills in a few seconds.
- The profile browser only exists while it's open: closing it frees all its data and icons.
- The window never steals focus from the game (`WS_EX_NOACTIVATE`) and isn't shown in the taskbar.
- When the game ends, icons and data are released and it goes back to idle.

## Bonus: PC Check

`tools/PC-Check.ps1` is a one-shot script (no background process) that answers "why are my fans screaming?": the top programs by CPU and RAM, GPU temperature, whether the charger is plugged in, and a plain-English verdict.

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\PC-Check.ps1
```

## Is it safe? Will I get banned?

Short answer: **the risk is very low, the same as using Blitz, Porofessor or Mobalytics, but nobody outside Riot can promise 0%.**

LoL Scout uses two local interfaces:

| Interface | Status |
|---|---|
| **Live Client Data API** (`127.0.0.1:2999`) | Official and documented by Riot for third-party tools |
| **League Client API "LCU"** (`127.0.0.1:<port>`) | The interface the client uses internally. Not officially supported, but Riot has tolerated tools using it for years. Blitz, Porofessor, Mobalytics, U.GG and Deceive are all built on it |

What gets accounts banned, and what LoL Scout **never** does:

- ❌ reading or modifying the game's memory, or injecting code
- ❌ automating gameplay or the client (auto-accept, scripts, macros)
- ❌ revealing hidden information: champion-select names in ranked, or enemy spell / jungle timers
- ❌ spamming Riot's servers (lookups are limited to 3 at a time)

LoL Scout only **reads** information you can already see on the loading screen or on a player's profile in the client. It doesn't touch the game process, so Vanguard has nothing to object to.

> ⚠️ LoL Scout is an unofficial fan project and isn't endorsed by Riot Games. Riot can change its policies at any time. **Use it at your own risk.**

## Roadmap

- [x] Premade / duo detection
- [x] Summoner spells, roles, lane highlight, HOT / TILT / OTP / NEW tags
- [x] Profile browser outside of games (your profile, recent games, click through to other players)
- [x] Build suggestions based on the enemy team comp
- [ ] Main role and champion pool per player
- [ ] Custom League install path
- [ ] Settings for hotkey, position and opacity
- [ ] Pre-built release `.exe`

## License

MIT, see [LICENSE](LICENSE).

---

<sub>LoL Scout isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone officially involved in producing or managing Riot Games properties. Riot Games, and all associated properties are trademarks or registered trademarks of Riot Games, Inc.</sub>
