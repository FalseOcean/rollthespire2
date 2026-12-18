# Ordinary search data

Each package comes from the reviewed game assembly for that exact version, loaded by the headless Godot runner with an in-memory save. The resource pack supplies localization. The runner checks the loaded module identity, SHA-256, and the captured semantic and unlock-universe fingerprint. The 0.113.0 binary has its own capture and matches the registered 0.113.1 fingerprint.

On PowerShell 7, run from the repository root with paths to the local Godot .NET executable and game pack. Use a separate temporary directory for each game version.

```powershell
./tools/OrdinarySearchData/Generate.ps1 -GodotExe $godot -GamePck $pck -GameAssemblyDirectory $gameAssemblies -Output ./Infrastructure/Snapshots/OrdinarySearchData -Cache $temporaryDirectory
```

Rebuild the generator after writing the resources. Repeat the command with `-VerifyOnly -Embedded` to exercise the bytes embedded in the product DLL. The cache holds the native process logs and the copied assembly used for verification.

For each available character, the generator observes A0 through A10 and every seat in one to four players with native all-unlocked inputs. Each character and mode has one JSON template and lossless replacements for differing values. Multiplayer uses each seat's personal authority and the full-unlock union for the shared world. Verification compares mixed rosters with native party capture, exercises both event-transform target policies and checks the first-shop request in Production Exact. In 0.114.0 and 0.115.0 it also checks real merchant inventory before and after a temporary colorless pool filter in the isolated process. The runtime capture must see the filtered pool while the packaged search keeps its original result.

## Ordered card pools

A successful Generate.ps1 run writes `ordered-cards.json` to the supplied cache directory. Use a fresh cache for each run and check for `OrdinarySearchPassed` in its log. This offline report records the reviewed game assembly hash, exact version, semantic fingerprint, raw positions from `ModelDb.AllCardPools` and the ordered single-player and multiplayer lists from the game's full-unlock API. It also records basic transformation candidates. Membership order and duplicate positions matter. Compare the arrays in order when reviewing a new capture.

The generator checks the package's header membership and every personal seat against these native lists, including the cross-character, transform and merchant projections. It checks each seat's full-unlock evidence and both authored target policies. A disagreement reports the affected source or the first divergent position. Recheck the game's projection rule before changing a comparison. A new game build still needs reviewed version and semantic evidence. A report alone cannot enable it.

The product reads only its exact-version embedded resources. It shares read-only card lists within one package's character and player-mode template. Equal projections share a list only after full ordered record comparison. A seat with a pool or progress replacement uses the original template-plus-deltas reader. A missing list stays missing. The cache survives changes of ascension within the template and expires with the loaded package. It never takes input from a live compatibility session. The package format and saved search identities are unchanged.

Run the offline template and fallback checks with `dotnet run --project tests/functional/Rt2FunctionalChecks -c Release -p:Rt2ModsDir= -- --compatibility-reference`.

For the native shop checks, if Godot selects CoreCLR 10 and Harmony reports an unsupported runtime, set `DOTNET_ROOT` and `DOTNET_ROOT_X64` for the verification process to a .NET 9 installation without .NET 10. Use `-SkipBuild` after compiling the generator. The shop check passed on 9.0.16.

## Shipped versions

The generator writes each resource independently with Brotli `CompressionLevel.SmallestSize`. Repacking the same captured inputs with the same encoder (.NET 9.0.16 for this set) reproduces the bytes. For a compression-only change, compare the decompressed bytes of every file, including timestamps, before updating the digests.

The data digest is SHA-256 over the concatenated Brotli resource bytes for that version in case-insensitive ordinal filename order. A new native capture records its own capture timestamps. The generator checks the semantic and gameplay inputs against the shipped package independently of those timestamps.

| Game | Native sts2.dll SHA-256 | Data SHA-256 |
| --- | --- | --- |
| 0.111.0 | `0861BFA1DF347538D932F22D580E75420F08082792EB914E53B4882764ACDBE9` | `7eec3ea7cbcae6bb50f304900f1ab02fdcf5b21272df35d67149c33406ec338e` |
| 0.111.1 | `3FB1FA1BF0249087B706A5D0F062A60579E2F5B08DF4EE477DDD6F2607F654D5` | `9afe328c95bfa464286be63751ed30348df97782213cbbb4c198b5de52180f8a` |
| 0.113.0 | `A6CC282C52B96AD2E01D5692B1144B33AA8E3BA4E969582F648ECB13B2F751D7` | `98e96f4d65c1e061590378dcfdcb62e04fdbda04245ce3100cd57834110c2b7b` |
| 0.113.1 | `62ECBE91093E1FA862DE4329AAC865209DCB297804CAF0F0520D92D8C0B4A9C3` | `d40d904b9c1468d4803fe0fc741a40c61b9bff820fe689ef6658efbe340a9a9f` |
| 0.114.0 | `DDCEB87905B6096DEB7BE975922E24A53992453675DF26DF545B1C46B1826C5D` | `47e993333fed7eaa3517fc77a543ed8257849252cac22ded5ebf6efc72c7c295` |
| 0.115.0 | `395DC11003EA6ABED934D9CE13CEC62C151715B30399A0D7805978A4E3BDBBF0` | `7abdabe92757a325eac8f620cfee0a473e82e3983081d0f313fba8a03826e69a` |

Every other exact version returns unavailable. The two 0.111 builds each contain five native characters. The four later builds each contain six. All 74 resources together occupy 2,543,144 bytes.
