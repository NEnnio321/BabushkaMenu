[![Babushka Menu, download the latest release](assets/banner.png)](../../releases/latest)

# Babushka Menu

A single-player trainer for **Red Life** (Black Sea Studios), made as a [MelonLoader](https://github.com/LavaGang/MelonLoader) mod.
Press **F1** in game for a clickable liquid-glass menu.

> **Solo only.** The trainer switches itself off when you join someone, when someone joins you, or while connecting.
> For co-op, turn mods off first (the installer has a switch for it).
>
> Unofficial fan project, **not affiliated with or endorsed by Black Sea Studios**. Use at your own risk and back up your save
> (`%USERPROFILE%\AppData\LocalLow\Black Sea Studios\Red Life`).

## Screenshots

<p align="center"><img src="assets/screenshots/player-tab.png" width="620" alt="Babushka Menu, Player tab"></p>

## Features

| Tab | What's in it |
|---|---|
| Player | Freeze needs, walk speed, super jump, fly, noclip, freecam, low gravity, FOV |
| Money | Balance, quick add (+1K … +1M), custom amount, never run out |
| Items | Spawn anything the village shop or factory sells (search, ×1/×5/×10) |
| Vehicle | Infinite fuel, no wear, parts never break, auto repair, engine power, nitro, super grip, speedometer, flip, bring nearest car |
| World | Set / freeze / speed up time, time presets, slow motion, weather, moon gravity |
| Teleport | Saved spots (rename, copy, delete), fixed places, last car, teleport to where you look |
| People | Everyone likes you, villager name tags (ESP) |
| Police | Never pulled over, no new charges, nobody reports you, bribes always work |
| Debug | Live coordinates, copy position, what you're looking at, go to coordinates |

Hotkeys with the menu closed: F2 money, F3 needs, F4 fuel, F5 engine boost, F6 repair, F7 freeze time, F8 +1 hour,
F9 villagers, F10 save spot, F11 last spot, Insert noclip, PgUp freecam, Home copy position, End teleport to look point, N nitro.

## Install

Step-by-step guide: [INSTALL.md](INSTALL.md)


**Easy:** run `BabushkaMenuSetup.exe` from the Releases page. It finds the game through Steam, installs MelonLoader 0.7.3
from LavaGang's GitHub, and copies the trainer into `Mods`. It can also uninstall and switch mods off for co-op.
The exe isn't code-signed, so Windows SmartScreen may warn you (More info → Run anyway).

**Manual:**
1. Install [MelonLoader 0.7.3](https://github.com/LavaGang/MelonLoader/releases) (x64) into the Red Life folder.
2. Start the game once and let MelonLoader finish setting up, then close it.
3. Put `BabushkaMenu.dll` into `Red Life\Mods`.

Needs the .NET 6 runtime (MelonLoader uses it).

## Building

See [BUILDING.md](BUILDING.md).

## Credits

- [MelonLoader](https://github.com/LavaGang/MelonLoader) by LavaGang (Apache-2.0), which also brings HarmonyX and Il2CppInterop.
- Red Life belongs to Black Sea Studios. This repo contains none of the game's code or assets.

## License

[MIT](LICENSE)
