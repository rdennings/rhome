# rhome

[![Join the rhome Discord](https://img.shields.io/badge/Discord-Join%20the%20community-5865F2?logo=discord&logoColor=white&style=for-the-badge)](https://discord.gg/Uq87sx6szh)

**A Pokémon bank for emulator and ROM-hack players.** Keep the Pokémon from every game you play in one personal collection, then bring the ones you want into your next adventure.

> **Status: early development.** Test builds for Android are on [Releases](https://github.com/rdennings/rhome/releases) (pre-releases), and work is on milestone M3, the last one before the MVP. Expect rough edges, and keep backups of saves you care about. The plan is in [docs/PLAN.md](docs/PLAN.md). "rhome" is a working name; the planning docs still call it romHome.

## What it does (planned)

- **Reads your save files** from the official Pokémon games you play on emulators.
- **Moves Pokémon** between a game and your bank in a split view, like Pokémon HOME. Nothing changes until you press Save, and your game save is backed up before every write.
- **Never loses data.** When a Pokémon visits a game that can't hold everything it has (newer moves, ribbons, hidden abilities), the bank keeps it and restores it when the Pokémon comes back.
- **Treats arrivals properly.** A Pokémon moved into a game is registered in the Pokédex and set up as if it was caught or traded there.
- **Living dex and boxes.** Name and organize boxes; see your whole collection as a National Dex.

See [docs/SCOPE.md](docs/SCOPE.md) for the full product vision.

## Roadmap

| Milestone | What |
|---|---|
| **MVP** (M0–M3) | Android. All GBA and DS games: Gen 3 (Ruby, Sapphire, Emerald, FireRed, LeafGreen), Gen 4 (Diamond, Pearl, Platinum, HeartGold, SoulSilver), Gen 5 (Black, White, Black 2, White 2). |
| v1.1 | 3DS and Switch games; Gen 1/2 one-way import |
| v1.2 | Linux release, watched save folders, box groups, dex layers |
| v1.3 | Accounts and cloud sync |
| v1.4 | Web viewer and shareable showcase |
| v2 | ROM hacks |

Windows and Mac follow the Linux release. Details and reasoning in [docs/PLAN.md](docs/PLAN.md).

## Tech

- **C# / .NET** with [PKHeX.Core](https://github.com/kwsch/PKHeX) for save and Pokémon formats
- **Avalonia UI** for Android now, Linux and other platforms later
- A UI-free, platform-free core so the app can follow emulation to any platform

The [`prototypes/`](prototypes/) folder holds the Python scripts that proved save reading and transfers work, including in-game tests on real emulators. They're reference material, not the app.

## Install

rhome runs on Android 7 or later. It's built and tested on the Ayn Thor with the melonDS and RetroArch emulators; other devices and emulators may work but haven't been checked.

**Before you start:** rhome writes Pokémon into your game saves. It backs every save up before it writes, but writing a save always carries some risk. Think before moving Pokémon into a save you'd hate to lose, and don't import data into games on official hardware. The authors aren't responsible for lost or corrupted saves (see [Legal](#legal)).

### From Releases (recommended)

1. Open the latest [release](https://github.com/rdennings/rhome/releases) and download `rhome-X.Y.Z.apk` from its **Assets**.
2. Install it, either:
   - **on the device:** open the APK from your browser's downloads or a file manager. Android asks you to allow installs from that app the first time; allow it for that app only. It may also warn that the app is from an unknown or unverified developer, because rhome isn't on the Play Store.
   - **from a computer** with [adb](https://developer.android.com/tools/adb) and USB debugging on: `adb install -r rhome-X.Y.Z.apk`. This also works when the device won't install the APK itself (on the Thor it did while Android's "apps from unverified developers" setting was off).

### Updating

Install the new release's APK **over** the old one, the same way (`adb install -r` keeps the app's data). Every release is signed with the same key, so this keeps your bank.

**Never uninstall rhome to update it.** Uninstalling deletes the app's storage, and with it your bank and rhome's backups. If Android ever says it can't install over the existing app, stop and back up your data first (see [Your data](#your-data)).

### First-run setup

rhome works on the saves your emulators already use, where they already are. The first launch shows the warning above once (tap **I understand**; it's under **Settings** if you want to read it again), then walks you through three steps, once:

1. **Find emulators:** checks which emulators rhome knows (melonDS and RetroArch for now) are installed.
2. **Give access:** for each emulator folder, tap **Give access**. The system folder picker opens in the right place; tap **Use this folder**, then **Allow**. For melonDS this includes your ROM folder, because melonDS saves next to the ROMs. Using an emulator rhome doesn't know? **Pick a save file** by hand instead.
3. **First scan:** rhome looks through those folders and works out each game from the save itself. Tap **Done** and your games are in **My saves**.

My saves lists **Gen 3** games (Ruby, Sapphire, Emerald, FireRed, LeafGreen) for now. Gen 4 and Gen 5 saves are beta: turn them on under **Settings → Beta features**. A save rhome can't use stays in the list with the reason: it's damaged, it can't be read, or its file name points to a ROM hack (rhome doesn't work with hacks yet).

After that, each launch only checks the saves it already knows. Tap **Scan now** after you start a new game, and **Settings → Set up again** after installing another emulator.

### Your data

Everything rhome keeps is in `Android/data/io.github.rdennings.rhome/files/` on the device:

| | |
|---|---|
| `bank.json` | your bank: plain JSON, every Pokémon with every format it has lived in |
| `backups/saves/` | each game save as it was before rhome wrote it (the last 10 per save, or what you set in **Settings**) |
| `backups/bank/` | the bank as it was before each change (the last 10, or what you set in **Settings**) |
| `setup.json`, `saves.json` | the folders from setup and the saves found; safe to lose after a reinstall |
| `settings.json` | how many backups to keep, which beta features are on, and that you've read the disclaimer |
| `sprites/` | sprites downloaded from PokeAPI; rhome fetches them again if they're gone |

**Export your bank** from **Settings → Export bank** in My saves: the system picker saves it as one plain JSON file (the same format as `bank.json`) anywhere you like, a cloud drive included. **Import bank** reads one back. It checks the file first, asks before replacing your bank, and keeps the old one in `backups/bank/`. Export before switching devices or reinstalling.

Android 11 and later hide `Android/data/` from most file managers. To copy everything, backups included, to a computer: `adb pull /sdcard/Android/data/io.github.rdennings.rhome/files rhome-backup`.

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). From the repo root:

```bash
dotnet test --solution Rhome.Portable.slnf
```

That builds everything except the Android app (the core in `src/Rhome.Core`, file access in `src/Rhome.FileSystem`, the shared UI in `src/Rhome.App`, and the tools) and runs the tests in `tests/`. It's what CI runs on Linux.

### Android app

`src/Rhome.Android` also needs the `android` workload (`dotnet workload install android`), a JDK (17 or 21) and the Android SDK:

```bash
dotnet publish src/Rhome.Android -c Release -p:AndroidSdkDirectory=$HOME/Library/Android/sdk
adb install -r src/Rhome.Android/bin/Release/net10.0-android/publish/io.github.rdennings.rhome-Signed.apk
```

A build from source is signed with your own debug key, not rhome's release key, so **it can't update a Releases install, and a release can't update it**: Android refuses until the app is uninstalled, which deletes the bank. Pick one or the other on a device, and [back up your data](#your-data) before switching.

CI builds the APK for every pull request and attaches it to every push to `main` (under the run's **Artifacts**). Those builds are signed with a throwaway debug key that changes every run, so they're for testing only, with the same caveat. With everything installed, `dotnet test --solution Rhome.slnx` builds the whole solution.

### Releases

Releases are GitHub pre-releases, not store releases. Pushing a tag like `v0.1.1` builds and publishes a release ([release.yml](.github/workflows/release.yml)). The tag sets the version name, and the version code is derived from it (`v1.2.3` → 1002003), so a higher tag always installs over a lower one. The workflow needs the `RHOME_KEYSTORE_BASE64` and `RHOME_KEYSTORE_PASSWORD` secrets, and checks the signature against the `RHOME_CERT_SHA256` variable. The maintainer can sign a local build with the release key by setting `RHOME_KEYSTORE` (the keystore's path) and `RHOME_KEYSTORE_PASSWORD` before `dotnet publish`.

### Command line

`tools/Rhome.Cli` drives the core without a UI: look at a save, and move Pokémon between saves and the bank. Every change is shown first, then applied all at once, after backing up the save and the bank; `--dry-run` only shows it.

```bash
alias rhome='dotnet run --project tools/Rhome.Cli --'
rhome save show Platinum.sav                       # what a save holds; reads only
rhome import Platinum.sav party:1                  # party slot 1 into the bank
rhome bank list                                    # the bank, and which Pokémon are out where
rhome withdraw 1:1 Emerald.srm                     # bank box 1 slot 1 into Emerald's first empty box slot
rhome import Emerald.srm box:1:2                   # back again: rhome recognizes it and merges its progress
rhome withdraw 1:1 Platinum.sav --moves last       # home, with the moves it last had in Platinum
rhome bank move 1:1 2:5                            # rearrange the bank
```

The bank is `rhome/bank.json` in your local app data folder unless you pass `--bank`, and backups go to `backups/` next to it (`--backups`, `--keep`). Work on copies of your saves while rhome is this young.

## Community

Come say hi, ask questions or share ideas on the [rhome Discord](https://discord.gg/Uq87sx6szh). Activity from this repo is posted there too.

## Contributing

Contributions and ideas are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) first; the short version is to open an issue or discussion before starting on anything big.

## Legal

rhome is a fan project. It is **not affiliated with, endorsed by, or sponsored by** Nintendo, Game Freak, Creatures Inc., or The Pokémon Company. Pokémon and all related names are trademarks of their respective owners.

rhome does **not** include or distribute ROMs, BIOS files, or game assets, and never uploads your ROMs. Use it with games you own.

Pokémon sprites aren't in this repo or the app either. rhome loads them the first time it shows them, from a pinned commit of [PokeAPI/sprites](https://github.com/PokeAPI/sprites) through jsDelivr, and keeps them on your device. **Download sprites for my games** under Settings fetches them all at once for offline use. The images are © The Pokémon Company, Nintendo and Game Freak. Thanks to the PokeAPI contributors who collected them. `src/Rhome.App/Sprites/sprites.json` says which file shows each Pokémon; it holds numbers and file names only, and `tools/Rhome.SpriteTable` writes it (its header says how to bump the commit).

Writing data into a save always carries risk. rhome is built for emulators; importing data into games on official hardware is not recommended, and the authors are not responsible for lost or corrupted saves or any action taken against your account.

## License

[GPL-3.0](LICENSE). rhome builds on PKHeX.Core, which is GPLv3, and some prototype code is ported from PKHeX.
