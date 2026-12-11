# Ordinary search data

Each package comes from the reviewed game assembly for that exact version, loaded by the headless Godot runner with an in-memory save. The resource pack supplies localization. The runner checks the loaded module identity, SHA-256, and the captured semantic and unlock-universe fingerprint. The 0.113.0 binary has its own capture and matches the registered 0.113.1 fingerprint.

On PowerShell 7, run from the repository root with paths to the local Godot .NET executable and game pack. Use a separate temporary directory for each game version.

```powershell
./tools/OrdinarySearchData/Generate.ps1 -GodotExe $godot -GamePck $pck -GameAssemblyDirectory $gameAssemblies -Output ./Infrastructure/Snapshots/OrdinarySearchData -Cache $temporaryDirectory
```

Rebuild the generator after writing the resources. Repeat the command with `-VerifyOnly -Embedded` to exercise the bytes embedded in the product DLL. The cache holds the native process logs and the copied assembly used for verification.

For each available character, the generator observes A0 through A10 and every seat in one to four players with native all-unlocked inputs. Each character and mode has one JSON template and lossless replacements for differing values. Multiplayer uses each seat's personal authority and the full-unlock union for the shared world. Verification compares mixed rosters with native party capture, exercises both event-transform target policies and checks the first-shop request in Production Exact. In 0.114.0 it also checks real merchant inventory before and after a temporary colorless pool filter in the isolated process.

## Shipped versions

The data digest is SHA-256 over the concatenated Brotli resource bytes for that version in case-insensitive ordinal filename order. A new native capture records its own capture timestamps. The generator checks the semantic and gameplay inputs against the shipped package independently of those timestamps.

| Game | Native sts2.dll SHA-256 | Data SHA-256 |
| --- | --- | --- |
| 0.111.0 | `0861BFA1DF347538D932F22D580E75420F08082792EB914E53B4882764ACDBE9` | `4d54ee88495e8ec2d60020674cad9b1458c7b608d9f624f571351454d22a4b5a` |
| 0.111.1 | `3FB1FA1BF0249087B706A5D0F062A60579E2F5B08DF4EE477DDD6F2607F654D5` | `d3b70f58d19e3da17b72aa8feaa7584c061d65081b2b7f9d3d69b0286871295a` |
| 0.113.0 | `A6CC282C52B96AD2E01D5692B1144B33AA8E3BA4E969582F648ECB13B2F751D7` | `ecc8c050b615e301c5bbdbc663d13474b7e15a41ca59951d500b995112a54930` |
| 0.113.1 | `62ECBE91093E1FA862DE4329AAC865209DCB297804CAF0F0520D92D8C0B4A9C3` | `d92efe7e7c5d72cdb4aec3d0d27474c46e014cdd5f368bbf7fdeeb6787ea1771` |
| 0.114.0 | `DDCEB87905B6096DEB7BE975922E24A53992453675DF26DF545B1C46B1826C5D` | `9ab46cf5384d04f006c2165933a04cc442df723e3d0dbfde4aa76a7e54b33f4b` |
| 0.115.0 | `395DC11003EA6ABED934D9CE13CEC62C151715B30399A0D7805978A4E3BDBBF0` | `22cca95a63ecccc7872222acc8b341b7154b08f0eddf1b95ec12692386e9994c` |

Every other exact version returns unavailable. The two 0.111 builds each contain five native characters. The four later builds each contain six. All 74 resources together occupy 3,172,904 bytes.
