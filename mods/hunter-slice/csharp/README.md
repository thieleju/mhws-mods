# hunter_slice C# backend

The memory scan runs on its own thread as a REFramework.NET plugin.

## Setup
- **REFramework:** a nightly build with `csharp-api.zip`, both in the game folder
- **Windows .NET 10 runtime:** installed in the Proton prefix
- **Linux .NET SDK 10:** in `~/.dotnet`, used only for IntelliSense and compile checks
- **Generated proxies:** start the game once so REFramework writes the typed proxies (`app.*`, `via.*`, `ace.*`) to `reframework/plugins/managed/generated/`. The project references them from the game folder.

## Workflow
1. Run `./watch.sh`, or the VS Code task "hunter_slice: watch".
2. Every save builds the project. A successful build runs `../scripts/merge-cs.js`, which writes the merged plugin to the game's `reframework/plugins/source/HunterSlice.cs`.
3. REFramework reloads the plugin in the running game. Compile errors appear in `re2_framework_log.txt`.

The game folder defaults to `~/.local/share/Steam/steamapps/common/MonsterHunterWilds`. Set `MHWILDS_DIR` to use another one.

## Structure
- `src/` holds the plugin sources, small helper classes live next to the class that uses them. Every file starts with its `using` directives, followed by the file-scoped `namespace HunterSlice;`.
- REFramework compiles every `.cs` file in `plugins/source` as its own assembly. For that reason `merge-cs.js` merges all files into one, with `#line` directives so errors still name the original file and line.
- **C# side:** reads the game memory through `ReadProcessMemory` on its own process and runs the HunterPie logic. It writes the results to `reframework/data/hunter_slice/live/`: `state.json` when something changed (at least once a second), `plot.json` when a plot changed and `debug.json` once a second.
- **Lua side** (`reframework/autorun/hunter_slice*`): reads those files, draws the overlay with d2d and writes `config.json`, which the backend picks up.

## Rules of the runtime compiler
- C# 12, no `unsafe`
- A thread of our own that uses REFramework objects must call `API.LocalFrameGC()`
- `[PluginExitPoint]` must stop the thread
