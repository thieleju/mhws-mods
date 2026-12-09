# Third-party notices

## HunterPie

Hunter Slice reimplements parts of HunterPie in C#: the damage meter logic, the overlay layout and colors, and the memory layout of the game. It also ships icons rendered from HunterPie's icon resources and HunterPie's address maps (`reframework/data/hunter_slice/maps/`).

- Project: https://github.com/HunterPie/HunterPie
- License: Apache License 2.0, https://www.apache.org/licenses/LICENSE-2.0

The ported code and resources were changed to fit REFramework: the scan runs as a REFramework plugin, and the overlay is drawn with REFramework's ImGui.

## Work Sans

The font files in `reframework/fonts/hunter_slice/` are Work Sans by the Work Sans Project Authors, licensed under the SIL Open Font License 1.1. The full license text is in `reframework/fonts/hunter_slice/OFL-WorkSans.txt`.

## Hexa.NET.ImGui

`HunterSlice.dll` contains Hexa.NET.ImGui and HexaGen.Runtime (C# bindings for Dear ImGui) by the HexaEngine authors.

- Project: https://github.com/HexaEngine/Hexa.NET.ImGui
- License: MIT License

## .NET

`HunterSlice.dll` is compiled with .NET NativeAOT and contains parts of the .NET runtime and libraries by the .NET Foundation and contributors.

- Project: https://github.com/dotnet/runtime
- License: MIT License, https://github.com/dotnet/runtime/blob/main/LICENSE.TXT

## Lua

The native plugin contains the Lua 5.4.3 core, compiled from the official sources (https://www.lua.org), to register its settings in REFramework's Lua state.

Copyright © 1994–2021 Lua.org, PUC-Rio.

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
