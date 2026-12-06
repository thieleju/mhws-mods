# Quick Quest Counter - Monster Hunter Wilds Mod

Watches the lobby quest board in the background and shows new quests as cards on your HUD. Pick a card with the D-pad and hold a shortcut to join it, without opening the quest counter.

## Requirements

- Requires [REFramework](https://www.nexusmods.com/monsterhunterwilds/mods/93)

## Features

- Scans the lobby quests every few seconds while you are not in a quest
- Quick join: hold the shortcut to join the selected quest; a bar on the card shows the hold progress
- Cards that fill up show "Full" for a moment and then disappear
- Filters: only quests that have not departed yet, hide password-protected quests, minimum host HR
- Separate controller and keyboard shortcuts, set up in the REFramework menu

## Installation

- Download from GitHub Releases and place `quick_quest_counter.lua` and the `quick_quest_counter` directory under `reframework/autorun`

## Usage

- Settings are in the REFramework menu under `Quick Quest Counter`
- Default shortcuts:
  - Show / hide cards: L2 + R2 or Ctrl + H
  - Quick join (hold): Options/Menu or Ctrl + J
- Shortcuts: click `Bind` next to Controller or Keyboard, press the combination and release it; `Cancel` stops binding, `Clear` removes it
- When `Enabled` is off, the mod stops scanning, hides the cards and hides its other options
- `Lobby quests` lists every quest found in the last scan, `Developer options` holds the scan interval and status information
- Settings are saved automatically to `reframework/data/quick_quest_counter/config.json`

## How it works

The mod runs the same lobby quest search the quest counter uses (`app.NetworkRequestManager.searchSession`) and reads the results when the search callback arrives. The cards are copies of a chat HUD card (`app.GUI020100`), filled with the quest data. Quick join hands the selected search result to the game's own accept function (`app.GUIManager.acceptQuestFromSearchResult`), so the game still checks whether you can join.
