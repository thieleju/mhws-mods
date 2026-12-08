# Hunter Slice - Monster Hunter Wilds Mod

A overlay in the style of HunterPie's damage meter

## Requirements

- [REFramework](https://github.com/praydog/REFramework-nightly/releases) nightly build with the C# API (`csharp-api.zip` from the same release, extracted into the game folder)
- [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0), required by the REFramework C# API. On Linux/Proton it has to be installed in the game's prefix.
- [reframework-d2d](https://github.com/cursey/reframework-d2d/releases)

## Features

- Damage, DPS and share of the party damage for every player, with HunterPie's colors and contribution bars
- DPS graph: total damage, DPS, or moving average DPS. It can be limited to the last seconds.
- Raw attack, elemental attack and affinity next to the weapon icon
- Works in multiplayer and with NPC support hunters
- DPS can be counted from the quest start, from joining the quest, or from the first hit
- Deaths and quest timer in the header

## Installation

- Download the zip from GitHub Releases and extract it into the game folder (the folder that contains `MonsterHunterWilds.exe`)
- The zip contains:
  - `reframework/autorun/hunter_slice.lua` and `reframework/autorun/hunter_slice/`: overlay and settings
  - `reframework/plugins/managed/HunterSlice.dll`: memory scan, loaded by REFramework on game start
  - `reframework/fonts/hunter_slice/` and `reframework/images/hunter_slice/`: font and icons
  - `reframework/data/hunter_slice/maps/`: address maps

## Usage

- Settings are in the REFramework menu under `Hunter Slice`
- The meter shows up in hunting areas during a quest. `Move` lets you drag it with the mouse.
- Size, opacity and player colors are under `Appearance`
- If the game version has no address map, the mod shows a notice and stays inactive until an update adds one
- Settings are saved automatically to `reframework/data/hunter_slice/config.json`

## Development

- `pnpm run link` replaces the mod files in the game folder with symlinks into this repository. Lua, fonts, images and maps are then edited here directly. To reload the Lua scripts, use `Reset scripts` in the REFramework menu.
- `csharp/watch.sh` rebuilds on every save of `csharp/src/*.cs` and writes the merged plugin to the game's `reframework/plugins/source/HunterSlice.cs`. REFramework reloads it in the running game.
- The game folder defaults to `~/.local/share/Steam/steamapps/common/MonsterHunterWilds`. You can override it with `MHWILDS_DIR`.
- `pnpm run build` creates the release zip in `dist/`. It compiles the plugin (Release) against the pinned REFramework `csharp-api.zip` from `scripts/build-plugin.js` and needs the .NET 10 SDK. Do not install the zip into the development game folder: the DLL and the hot-reload source `plugins/source/HunterSlice.cs` would both run.

## Credits

The meter logic, layout, icons and address maps are based on [HunterPie](https://github.com/HunterPie/HunterPie) (Apache-2.0). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
