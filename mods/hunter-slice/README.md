# Hunter Slice - Monster Hunter Wilds Mod

A damage meter overlay in the style of HunterPie.

## Requirements

- [REFramework](https://github.com/praydog/REFramework-nightly/releases) nightly with plugin API 1.16 or newer (ImGui 1.92)

## Features

- Damage, DPS and share of the party damage for every player, with HunterPie's colors and contribution bars
- DPS graph: total damage, DPS or moving average DPS, optionally limited to the last seconds
- Raw attack, elemental attack and affinity next to the weapon icon
- Works in multiplayer and with NPC support hunters
- DPS counted from the quest start, from joining the quest or from the first hit
- Quest timer and deaths in the header
- Hunt history window: every finished quest with result, duration, carts, hunters, damage, DPS, stats and a damage graph
- Your damage breakdown per hunt (physical, element, fixed, status & other), damage by attack and an uptime timeline of your items, songs, skills and ailments, recorded from a native hook on the game's hit marker and memory reads
- The game is read on a separate thread; the game's render thread only draws

## Installation

Extract the zip from GitHub Releases into the game folder (the folder with `MonsterHunterWilds.exe`). It contains:

- `reframework/plugins/HunterSlice.dll`: the plugin
- `reframework/fonts/hunter_slice/`, `reframework/images/hunter_slice/`: font and icons
- `reframework/data/hunter_slice/maps/`: address maps per game version

## Usage

- Settings: REFramework menu → `Script Generated UI` → `Hunter Slice`
- The meter shows up in hunting areas and during quests
- `Move` shows the full panel with test data; drag it with the mouse while the REFramework menu is open
- `Hunt history` opens the history window (visible while the REFramework menu is open); hunts are saved in `reframework/data/hunter_slice/history/`
- Without an address map for the current game version the mod shows a notice and stays inactive
- Settings are saved to `reframework/data/hunter_slice/config.json`

## Development

`pnpm deploy-game` (in this folder) builds the plugin and copies it with fonts, icons and maps into the game. Restart the game afterwards; REFramework loads native plugins only at start. `pnpm run build` creates the release zip in `dist/`.

- The game folder is `~/.local/share/Steam/steamapps/common/MonsterHunterWilds`, or `MHWILDS_DIR`
- Needs the .NET 10 SDK and LLVM (`clang`, `llvm-lib`); on Windows also the Visual Studio C++ build tools
- On Linux the DLL is cross-linked with `lld-link` and the Windows SDK/CRT libraries from [xwin](https://github.com/Jake-Shadle/xwin): `cargo install xwin && xwin --accept-license splat --output ~/.xwin` (or set `WINLIBS_DIR`)
- The build downloads REFramework's `csharp-api.zip` (Hexa.NET.ImGui bindings) and Lua 5.4.3 (linked in to register the settings in REFramework's Lua state); both are pinned by checksum
- Plugin errors appear in the game's `re2_framework_log.txt` with the prefix `[HunterSlice]`

## Credits

The meter logic, layout, icons and address maps are based on [HunterPie](https://github.com/HunterPie/HunterPie) (Apache-2.0). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
