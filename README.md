# RolltheSpire2

English · [简体中文](https://github.com/FalseOcean/rollthespire2/blob/main/README.zh-CN.md)

RolltheSpire2 (RT2) is an in-game mod for Slay the Spire 2 that lets you search for seeds and preview random outcomes.

[Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3755166888) · [Download the latest release](https://github.com/FalseOcean/rollthespire2/releases/latest)

On Windows, the same installation supports stable **0.111.1** and public beta **0.115.0**. RT2 automatically selects the rules for your game version.

## Seed search

Combine filters to find a seed for the run you want to play.

- Filter by Neow's opening gifts, Ancients, shops, combat rewards, events, bosses, maps, relics and card transformations.
- Search solo or with 2–4 players. Set individual filters for each player or load the party from your current lobby.
- RT2 automatically chooses CPU or GPU acceleration based on your filters and hardware.
- See estimated odds and search times, and keep searching in the background.
- Save and share search presets.

**Simple** mode shows common filters. **Pro** mode offers additional filters and settings. Switch at any time. Your filters stay active in both modes.

## Seed analysis

Enter a seed or open a search result to preview opening choices, maps, Ancients, events, shops, relics and combat rewards.

You can change some of your choices to see how they affect later outcomes.

## In-run predictions

RT2 uses the current state of your run to preview the results of actions that involve randomness.

Choose separate settings for solo and multiplayer under **Operation predictions**. Multiplayer previews are off by default.

- **Off** hides action previews.
- **Fair** previews actions you can retry by reloading the current room. In multiplayer, the host reloads the room.
- **Full** shows all supported action previews.

The Crystal Sphere assistant also helps you plan which tiles to reveal based on the rewards you want and the gold you can spend.

## Encyclopedia

RT2 includes an encyclopedia covering seeds, random number generation, card rewards, relic generation, events and other game mechanics.

The interface and the [latest encyclopedia](https://github.com/FalseOcean/rollthespire2/tree/main/Texts) support 16 languages. RT2 follows the game language by default. You can choose another language in Settings. The new translations were produced with AI assistance. Earlier editions remain available in English and Simplified Chinese.

[English encyclopedia](https://github.com/FalseOcean/rollthespire2/tree/main/Texts/en/Encyclopedia) · [中文百科](https://github.com/FalseOcean/rollthespire2/tree/main/Texts/zh/Encyclopedia)

## Compatibility

RT2 primarily supports the unmodded game. Seed search and analysis offer two environments.

- **Vanilla · all unlocked** uses the unmodded rules for your game version with all content unlocked. Use this to find seeds to share.
- **Live content** reads your current game content and accounts for save progress, custom modifiers and other mods where possible.

Search and Analysis share the same environment setting. Each environment keeps its own search filters.

In-run predictions always use the current state of your run.

Game updates and mods that change random number generation, card pools, events or reward rules can affect search results and predictions.

## Installation and use

### Steam Workshop

1. Open the [RolltheSpire2 Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3755166888) and select **Subscribe**.
2. Wait for Steam to finish downloading the mod, then start the game. If the game is already running, restart it.
3. Open **Mods** on the main menu and enable **RolltheSpire2**. Restart the game if prompted.
4. Return to the main menu and select **RolltheSpire2** in the upper left.

### Manual installation from GitHub (Windows)

1. Close the game. Open the [latest release](https://github.com/FalseOcean/rollthespire2/releases/latest) and download `RolltheSpire2-<version>.zip` under **Assets**. Skip the ZIP ending in `-source` and the **Source code** archives.
2. In your Steam library, right-click Slay the Spire 2 and select **Manage → Browse local files**.
3. Find the `mods` folder in the game directory. Create it if necessary.
4. Extract the ZIP and move the enclosed `RolltheSpire2` folder into `mods`.

Check that the files are in the following locations.

```text
Slay the Spire 2/
└── mods/
    └── RolltheSpire2/
        ├── RolltheSpire2.dll
        └── RolltheSpire2.json
```

5. Launch the game, open **Mods** on the main menu and enable **RolltheSpire2**.
6. Restart the game if prompted. Open RT2 from the upper left of the main menu.

### Updating and uninstalling

Steam updates Workshop installations automatically. Unsubscribe to uninstall.

For a manual installation, close the game and replace the old `RolltheSpire2` folder under `mods` with the new one. To uninstall, remove that folder.

**Keep only one copy of RT2 installed.** Remove the previous installation before switching between Steam Workshop and GitHub.

### Getting started

- Open RT2 from the upper left of the main menu. Choose a character, ascension level and filters, then select **Start**.
- Simple mode looks for 30 naturally generated 12-character seeds. In Pro mode, open **Search settings** in the upper right of Search to adjust the target count and order, or select **Extended** to include 13- and 14-character seeds.
- Select the gear in the upper right of RT2 to change the starting seed, CPU or GPU settings, background search, language and in-run predictions.
- Enable **Show tools button** to access the Crystal Sphere assistant and current seed details from the dice icon in the upper right during a run.
- Select the logo or title in the upper left of RT2 to read the release notes and developer notes.

## Before you use RT2

- Multiplayer predictions use lobby seats to identify players. Reload the lobby if players or seats change.
- Earlier actions can change later random outcomes.
- Equivalent speed and scan counts account for your chosen seed range. The estimated time per result is an average. Actual wait times vary.
- Available features may vary between solo and multiplayer runs and across game environments.
- Lossy map filtering can skip seeds that would have matched your filters.

## Feedback

If the game crashes, a search fails or slows down unexpectedly, or a prediction is incorrect, please let us know.

If a result doesn't match your filters, open it in Analysis from your results or search history. Use the report option on the left to include the seed and original filters. For other problems, open **Feedback** at the top of RT2.

- For a private report, export the ZIP, review its contents and email it to [rollthespire2@outlook.com](mailto:rollthespire2@outlook.com). The bundle stays on your device until you send it. It can include your description, logs and filters.
- [GitHub Issues](https://github.com/FalseOcean/rollthespire2/issues/new) are public. Share only details and steps you want others to see. Keep the full ZIP private.

## Build from source

You need the **.NET 9 SDK** and a local Slay the Spire 2 installation. See [BUILDING.md](BUILDING.md) for dependencies, build commands, and output locations.

## Acknowledgements

- Thanks to **James Zhou (@JamesZhou233)** for GPU execution and data transfer ideas and comparisons that helped improve batch submission and buffer reuse. [PR #4](https://github.com/FalseOcean/rollthespire2/pull/4)
- Thanks to **Egoistic 今宵 (@shion0528)** for CPU/GPU filtering and opening simulation implementations and validation that helped improve batch prefiltering and computation reuse. [Research release](https://github.com/shion0528/rollthespire2/releases/tag/v1.3.5-resource.17)

## License

Unless otherwise noted, RT2's original source code and accompanying project documentation are licensed under [MPL-2.0](LICENSE). Game and third-party materials retain their respective rights and licenses. See [Third-party sources and notices](THIRD_PARTY_NOTICES.md).

This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

RT2 is an unofficial, fan-made mod and is not affiliated with Mega Crit.
