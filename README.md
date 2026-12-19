# 🚀 Unity Shipyard

An editor window that builds, checks and ships a Unity game to Steam. It builds the active build profile, keeps what should not ship out of the uploaded folder, uploads with steamcmd and records every build.

[![Download the latest release](https://img.shields.io/github/v/release/k10czar/UnityShipyard?style=for-the-badge&label=%E2%AC%87%20Download&color=2ea44f)](https://github.com/k10czar/UnityShipyard/releases/latest)

Open it from **K10 → 🚀 Shipyard → 🚀 Open**. Its settings are also in **Project Settings → 🛠️ K10 → 🚀 Shipyard**, grouped by where each is saved: the project (committed), this clone, this computer (every project on it), and the extensions' options.

<a href="Documentation~/shipyard-window.png"><img src="Documentation~/shipyard-window.png" align="right" width="340" alt="The Shipyard window, showing a made-up game: checks, Steam settings, an upload in progress, the builds on this machine and the upload history"></a>

## What it does

- **Checklist.** Every condition a build needs (and the extra ones an upload needs) is shown as passed or failed, each with what to do to fix it.
- **Build.** Builds the active build profile into its own folder, `<output>/<code>_<profile>_<tags>/build/`. Then it moves what must not ship into `debug/` beside it: debug symbols (`.pdb`), Unity's "DontShip"/"DoNotShip" folders (the IL2CPP C++ and `GameAssembly.pdb`) and `steam_appid.txt`. `build/` is left with exactly what goes to Steam, and nothing is copied. Keep `debug/` to read native crash reports of that version.
- **Release commit.** On a branch with ShipLog commits enabled, a successful build commits its JSON, pending standalone version bump, and pending shared Shipyard settings captured at build start. The optional build tag points to that commit, and Git pushes both refs atomically. A detached checkout can still build the stored version.
- **Build code.** Each build gets a code such as `26120118KD-a1b-DT15`. It holds the hour (`YYMMDDHH`), two letters of the computer's name, the commit, and `DT<n>` when `n` tracked files were changed but not committed. Codes sort by time. The code and the version go into `StreamingAssets/build_info.txt`, which the game can read at run time. Unity's own Build button stamps builds too.
- **Version.** Bump major, minor or patch from the window (Player Settings → Version). **Raise patch** (on by default, kept per clone) raises the patch on every Shipyard build; a failed or cancelled build gives the number back.
- **Git tag.** Optionally tags each build's commit as `build/<version>-<code>`.
- **Upload.** Uploads a build to your Steam depot with steamcmd, through a generated app build script. It can set the build live on a branch other than `default`, and the window shows the progress.
- **No password in Unity.** You log in to steamcmd once in a terminal, where the password and Steam Guard code are typed. steamcmd then reuses that cached login.
- **ShipLog.** Every build, upload, move and deletion is written as a record in `ShipLog/`. Commit it, and every clone knows which builds exist and what went to Steam. Records can be committed and pushed automatically.
- **Layout.** Two panes split by a line you can drag: on top the next build, its settings, checks and upload history (in one to three columns as the window widens), with the Build buttons always in sight below them; under them the builds, in their own scroll.
- **Many builds at once.** Tick builds (shift-click for a range) or pick a preset from **Select** (not uploaded, on backup, all but the newest 3...). The toolbar above the list then moves their debug files or the whole builds to the backup, brings debug files back, or deletes them, asking once. The ShipLog records of a batch go in one commit.
- **Builds on this machine.** Lists builds with their metrics: total time, player build, Addressables, shader compile time, size. From there you can play a build (▶️, with `SteamAppId` set for Steamworks), upload it, move it to a backup folder or delete it. Its debug files have their own line: move them to `<backup>/ShipDebug/` and back, or delete them and keep what ships. Builds made by older versions, which stored what ships twice (`build/` and `ship/`), are slimmed to the current layout with 🧹. A move to another drive is journaled and checked with SHA-256. If it is interrupted, it resumes where it stopped and never loses a file.
- **Diff with the build before.** Each build shows how much of what ships changed since the build before it (the same tags first, obfuscated with obfuscated), and in how many files; a click lists only the changed files, most changed first, with each one's changed size. It is measured the way SteamPipe is understood to patch: the old file is cut into 1 MB chunks, and the new file is scanned with a rolling checksum for those chunks wherever they moved, so what is left is about what a player downloads (before Steam compresses it). The diff is computed once, right after the build, and kept beside it (`ship_diff.json`), with its total in the ShipLog record. Each build also keeps the chunk sums of its files (`ship_manifest.txt`), so it can be compared after the older build is deleted. Builds made before are compared on a click, in the background.
- **Shader report.** `shaders.txt` beside each build shows where the shader compile time went (CPU time and variants per shader), read from the editor log.

<br clear="right">

## Requirements

- Unity 6 or newer (it uses Build Profiles).
- Windows (steamcmd.exe, Windows depot).
- [steamcmd](https://developer.valvesoftware.com/wiki/SteamCMD) and a Steamworks app with a depot.
- git on the PATH, for build codes, tags and the ShipLog (optional: without git, codes have no commit part).

The core has no dependency besides Unity's editor.

## Install

In Unity, **Window → Package Manager → + → Install package from git URL**:

```
https://github.com/k10czar/UnityShipyard.git#v1.0.1
```

Or add it to your project's `Assets/`, for example as a git submodule (use one of the two, not both):

```
git submodule add https://github.com/k10czar/UnityShipyard.git Assets/Plugins/K10/Shipyard
```

Then open **K10 → 🚀 Shipyard → 🚀 Open** and fill in the Steam card.

## Settings

| Where | What | Shared by |
|---|---|---|
| `ProjectSettings/Shipyard.asset` | AppID, depot, branch, executable name, the scripting define a profile needs to upload | Everyone on the project (commit it) |
| `UserSettings/Shipyard.asset` | Output folder, last build, git tag, ShipLog and raise-patch options | This clone only |
| `%APPDATA%/K10/Shipyard.json` | steamcmd path, Steam account, base backup folder | Every project and Unity editor on this computer |

## Extensions

Each optional part lives in its own assembly and switches on by itself when its tool is in the project:

- **Addressables** (`K10.Shipyard.Addressables.Editor`): compiled only when `com.unity.addressables` is installed. Checks that the ship folder holds the Addressables settings, catalog and bundles (`StreamingAssets/aa`), and adds the Addressables content build time to the build's metrics.
- **Obfuscator** (`K10.Shipyard.Obfuscator.Editor`): active only when Obfuscator Pro (GuardingPearSoftware) is in `Assets/GUPS/`. It references none of its assemblies: it works through the obfuscator's settings file and reflection. It adds:
  - an obfuscated or plain mode per build;
  - a stable name map kept from build to build, so patches stay small and one map reads every crash report;
  - a check that `[SerializeReference]` fields and their classes carry `[DoNotRename]`;
  - a copy of the map and log beside each build, never in what ships.
- **Health Metrics** (`K10.Shipyard.HealthMetrics.Editor`): active only when [Unity Health Metrics](https://github.com/k10czar/UnityHealthMetrics) is in the project. A build that defines `HEALTH_METRICS` is tagged and badged `metrics`, and uploading it warns by default. Below **Build Profiles**, select **Ignore Health Metrics upload warning** to skip that warning for new and existing builds while this profile is active. The choice is local to this project, profile and Steam destination (account, app, depot and branch). **Upload without asking** and other warnings still apply independently.

You can write your own: implement `IShipyardExtension` in an editor assembly that references `K10.Shipyard.Editor`. It is found through `TypeCache`, and it can add build options, checks, steps before and after the player build, checks of the ship folder, badges and upload warnings.

## Screenshot

The picture above shows a made-up game, "Unity Game", with fake builds, uploads and settings. Nothing in it comes from a real project, clone or computer. After changing the window, take it again with **K10 → 🚀 Shipyard → 📸 README screenshot**. It opens a floating window on that mock, fits it to its content and overwrites `Documentation~/shipyard-window.png`. Unity ignores folders ending in `~`, so the picture is not imported into projects. The mock lives in `Core/ShipyardMock.cs`.

## License

[MIT](LICENSE)
