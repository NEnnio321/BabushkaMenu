# Babushka Menu v2.7 for Red Life

A single-player trainer for Red Life. Press **F1** in game to open the menu.

## Install (easy way)
1. Close Red Life.
2. Download **BabushkaMenuSetup.exe** and run it.
   - If Windows says "Windows protected your PC", click **More info → Run anyway**. The exe isn't code-signed yet.
   - Click **Yes** when it asks for admin rights. It needs them to write into the Steam folder.
3. It finds Red Life through Steam by itself. If it doesn't, click **Change…** and pick the folder that contains `Red Life.exe`.
4. Leave **MelonLoader** and **Babushka Menu** switched on and click **Install**.
5. Click **Launch game**. **The first start takes a few minutes** while MelonLoader sets up. That's normal.
6. In game, press **F1**.

You also need the .NET 6 runtime. The installer tells you if it's missing and links to it.

## Install (manual way)
1. Install [MelonLoader 0.7.3](https://github.com/LavaGang/MelonLoader/releases) (x64) into the Red Life folder.
2. Start the game once, wait until it's fully loaded, then close it.
3. Put **BabushkaMenu.dll** into `Red Life\Mods`.

## How to use it
- **F1** or **Esc** opens and closes the menu. Your mouse is free while it's open and the game ignores your clicks.
- Drag the window by its top bar. The tabs on the left are Player, Money, Items, Vehicle, Tuning, World, Teleport, People, Police, Debug and Settings.
- Click a switch to turn a cheat on or off. Drag a slider to change how strong it is.
- **Items** tab: search anything the village shop or the factory sells and click **Spawn** (×1, ×5 or ×10). It appears right in front of you.
- **Tuning** tab (sit in a car): ignition timing, carb mixture screw, Weber carbs and turbo boost, with live knock / ping / roughness.
- A small list in the top-left shows which cheats are on while the menu is closed.

**Hotkeys** (menu closed):

| Key | What it does |
|---|---|
| F2 | +10,000 ₽ |
| F3 | Freeze needs |
| F4 | Infinite fuel |
| F5 | Engine boost |
| F6 | Repair car |
| F7 | Freeze time |
| F8 | +1 hour |
| F9 | Villagers like you |
| F10 / F11 | Save spot / teleport to last spot |
| Insert | Noclip |
| PgUp | Freecam |
| Home | Copy your position |
| End | Teleport to where you look |
| N (hold) | Nitro |

## Co-op
Babushka Menu is **solo only**. It switches itself off in online sessions. To play co-op, open the installer and turn **Mods on** off first, and turn it back on afterwards.

## Uninstall
Run the installer and click **Uninstall** twice. Files go to the Recycle Bin, and your other mods and settings are kept.

## Good to know
- Back up your save first: `%USERPROFILE%\AppData\LocalLow\Black Sea Studios\Red Life`
- Red Life is in Early Access. A game update can break things until the mod is updated.
- Unofficial fan project, not affiliated with Black Sea Studios. MelonLoader is made by LavaGang.
