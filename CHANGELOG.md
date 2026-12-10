# Changelog

What changed in each release of Unity Shipyard, newest first, written as its release notes. Changes waiting for the next release go under **Unreleased**.

## Unreleased

### 📦 What's new
- **🔀 Diff with the build before.** Each build in the list now shows how much of what ships changed since the build before it, and in how many files, for example `🔀 78.8 MB changed in 6 of 184 files · vs 1.4.1`. Click the line to list only the files that changed, most changed first: what was added, removed, and how many megabytes of each changed file are new.
- **Measured like a Steam patch.** The old file is cut into 1 MB chunks, and the new file is scanned with a rolling checksum for those chunks wherever they moved, the way SteamPipe is understood to patch. What is left is about what a player downloads, before Steam compresses it.
- **Computed once.** The diff is made right after each build, against the build before it with the same tags (obfuscated with obfuscated), and kept beside the build in `ship_diff.json`. Its total goes into the build's ShipLog record (`diffFrom`, `diffBytes`, `diffFiles`). Each build also keeps the chunk sums of its files in `ship_manifest.txt`, so it can still be compared after the older build is deleted.
- **Older builds too.** Builds made before this version show `▶ 🔀 compare with …`: a click compares them in the background, without blocking the editor.

### 🐞 Fixes
- **Build order.** The build list is sorted by the hour in each build's code. A build moved to another drive used to jump to the top, because the move copies its folder and the copy is dated by the move.

## 1.0.1

### 📦 What's new
- Install from the Unity Package Manager by git URL: `https://github.com/k10czar/UnityShipyard.git#v1.0.1`

The code is the same as 1.0.0.
