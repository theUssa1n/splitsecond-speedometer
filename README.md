# Split/Second Speedometer

A digital speedometer for **Split/Second** (PC), drawn by the game's own HUD.

> **Works with the community "DC" build only** (the retail exe with the ark unpacked into loose files).
> Other builds, Steam included, are not supported. On an exe it does not recognise, the mod simply stays off.
### Single Player
<img width="720" height="405" alt="singleplayer" src="https://github.com/user-attachments/assets/251e0384-d6ee-4499-ae5d-9a444f2a2bdb" />

### Split Screen
<img width="720" height="405" alt="splitscreen" src="https://github.com/user-attachments/assets/a1c1501c-575a-42fd-addf-4979d4cf08b6" />

## Download

Ready-made files are on the **[Releases page](https://github.com/theUssa1n/splitsecond-speedometer/releases/latest)**. You do not need to build anything.

| File | What it is |
| --- | --- |
| `speedo_setup.exe` | prepares the game's HUD files (run it once) |
| `speedo.asi` | **the mod** - use this one. It writes no log and no text file |
| `speedo_debug.asi` | the same mod, but it writes `speedo.log` and `speedo_summary.txt` so a problem can be investigated. Use it **instead of** `speedo.asi` only when asked to, or to make a bug report |

The source for all three is in this repository: [`mod/`](mod) (the `.asi` files) and [`setup/`](setup) (the setup tool). `mod/` also contains `speedo_dev`, an experimental build with an in-game panel that the author uses to find the best position of the number for each camera. It is **not** part of the releases.

---

## In plain words

**What you get.** While you race, your speed is shown as a number on the HUD, in MPH or KM/H. Press **M** to switch.

**It is its own HUD element.** The number is not painted over the screen by an overlay, and it is not squeezed into one of the game's existing readouts. It is a small, separate piece of the HUD movie, with its own text fields, that the setup adds to the game. The game renders it like everything else on the HUD, so it scales with your resolution and sits on the same layer as the rest of the HUD. The other HUD elements are never edited, replaced or merged with it. If you remove the mod, the setup's backups bring the HUD back exactly as it was.

**The mod only supplies the number.** The plugin reads your car's speed every few milliseconds and hands the text to that element. It does not draw anything itself.

**Each camera has its own place.** Chase, bumper, bonnet, and both split-screen layouts need the number in different spots. The positions are stored in the game's own HUD config files (`.params`), one entry per camera in every game mode, and the mod picks the one for the camera you are using. A camera can also be switched off by setting its entry to `false`.

**The setup only adds things.** It finds every game mode, checks whether the speed element is already there, tells you which files are *ready to apply*, and then adds its own entries and its own HUD clip. Nothing the game ships is rewritten. Originals are kept as `.bak` files and *Restore* puts them back.

### Install

1. Download the three files from the [Releases page](https://github.com/theUssa1n/splitsecond-speedometer/releases/latest).
2. Put **`speedo_setup.exe`** next to `SplitSecond.exe`, run it, press **Install**.
3. Install an ASI loader: [Ultimate ASI Loader](https://github.com/ThirteenAG/Ultimate-ASI-Loader) (32-bit), renamed to `dinput8.dll` or `xinput1_3.dll` (the game accepts only these two names), next to `SplitSecond.exe`.
4. Put **`speedo.asi`** next to the loader (or in its `scripts` / `plugins` folder, depending on the loader's settings).
5. Start the game. The speed appears in a race. **M** toggles MPH / KM/H (saved in `speedo.ini`).

Run the setup first. Without it the mod has nowhere to put the number. Never load `speedo.asi` and `speedo_debug.asi` together.

### Something is wrong?

Swap `speedo.asi` for `speedo_debug.asi` (same folder, remove the other), start a race, reproduce the problem, quit the game, and send `speedo.log` and `speedo_summary.txt` (they appear next to the `.asi`) with a short description. The summary page already says whether the game build was recognised, which hooks installed, which game mode and camera sections were read, and what was last sent to the HUD.

---

## Technical details

### Supported build

The mod uses hard-coded addresses of the DC build's exe. On load it checks that the exe sits at `0x400000` and that the string `SetTargetPlayerName` is at the expected address. If either check fails it installs no hooks, scans nothing, writes nothing, and logs the reason to `speedo.log` (`idle: ...`). The setup, for its part, accepts only a loose-file install: it needs `Deferred\GameModeHUDs` and refuses a folder that contains `Resident.ark`.

### The mod (`mod/`)

On `DLL_PROCESS_ATTACH` the mod starts its own thread, so nothing heavy runs under the loader lock. That thread:

1. detects the build (above);
2. creates a temporary Direct3D 9 device on a hidden window and copies the device vtable;
3. initialises MinHook, loads `speedo.ini`, and starts a scanner thread.

Hooks:

| Target | Purpose |
| --- | --- |
| `IDirect3DDevice9::EndScene` (vtable index 42) | once per frame: race-state check, `M` key, speed update (at most every ~4 ms) |
| `sub_7CDD20` (per-mode HUD parameter reader) | get the six camera sections and the mode name; read `Enable Speed Element` and `Speed Element X/Y` from that mode's `.params` |
| `sub_4DE530` (GFx command queue for element positions) | work out the active camera by matching each section's coordinate signature |
| `kernel32!CreateFileA` | learn which `.params` file the game has just opened |

Each frame, inside a race, for every local player:

- The car's speed is read from the game's car array (MPH, converted to KM/H if selected), made non-negative and truncated to an integer, no rounding up.
- The mod calls three ActionScript functions of the HUD movie through the game's `InvokeActionScript`: `SetSpeedPositionOverride(x, y)` first, then `SetSpeed(text)`, then `SpeedStyle()`. The position goes first so `SetSpeed` never copies a position from another element.
- If the active camera has no valid entry, or `Enable Speed Element` is `false`, it calls `SpeedHide()`.

The functions are defined by the setup's injected code, and they address only the clip `mc_speed`. The game's other HUD instances are not touched, even though the call goes through the script context of an existing HUD element (the game exposes `InvokeActionScript` there).

**Logging.** Logging is decided at compile time. `speedo.asi` is built without it: it contains no code that creates a log or any other text file (its only file is `speedo.ini`, the MPH/KM/H choice). `speedo_debug.asi` is built with `SPEEDO_LOGGING` and writes two files next to itself:

- `speedo.log`: the events of the current run (truncated at every start): build detection and idle reasons, hook installation, each race entered, the game mode and `.params` file in use, the sections parsed, element discovery and rescans.
- `speedo_summary.txt`: a one-page snapshot, rewritten on entering or leaving a race and every 3 seconds during one: mod build time, recognised build, hook status, unit, game mode, `.params` path, number of HUD elements, every camera section (found / valid / enabled / X / Y), the last active camera, the last text and position sent, and counters (updates, hides, races, rescans, stale elements).

Safety: memory reads are wrapped in SEH, hooks are placed only at addresses that are actually executable code, element pointers are re-validated every frame (a stale one forces a rescan), and the `M` key is polled with `GetAsyncKeyState` in the same frame, so there is no `WndProc` hook and the game's input is untouched.

`speedo.ini` (created on first run, next to the `.asi`):

```ini
; 0 = miles (MPH), 1 = kilometres (KM/H)
speedunit=0
```

### The setup (`setup/`)

A single-window .NET Framework 4.8 app (already part of Windows 10/11, nothing to install), custom drawn in the same dark style as SplitSecondTrainer. It follows one path for the HUD configs and one for the HUD movie.

**Finding the game.** It looks for `Deferred` next to the exe, then `Deferred\GameModeHUDs` and `Deferred\UI\HUD\DialsInfo.gfx`. You can also pick the folder with *Browse*.

**`.params` files.** Every `*.params` in `GameModeHUDs` is parsed. Section headers look like `/RaceSetupHUD/Chase:` and keys like `'Key' = value (0.0, 1.0);`. In the camera sections (`Chase`, `Bonnet`, `Bumper`, `TruckChase`, `Splitscreen Horizontal`, `Splitscreen Vertical`; a game mode simply has the ones it has, for example no split-screen in Demolition and Tutorial, and none of the DC modes checked contains `TruckChase`) it checks for `Enable Speed Element`, `Speed Element X` and `Speed Element Y`. If any is missing the file is *ready to apply*; if all are present it is *installed*; a mode with no camera section is skipped. On *Install* only the missing lines are inserted, at the position the game's own serialiser would use (alphabetical), with the file's own line endings. Files are read and written byte-exactly (Latin-1 round trip), written through a temporary file, and backed up once as `<file>.bak`, never overwritten by later runs. Existing X/Y values are kept unless *Overwrite existing positions* is on; the enable flag is never overwritten, so a manual `false` stays.

**`DialsInfo.gfx`.** The HUD movie is not replaced. The setup parses its tag list and appends only its own tags:

- a name-only font stub (`PositecBold-Italic`),
- two text fields, `shadowTxt` and `readTxt`,
- the clip `HUD_speedClip` (the black glow around the number is a `GlowFilter` baked into `readTxt`),
- one `DoAction` that attaches the clip as `Dials_Info.mc_speed` and defines `SetSpeed`, `SetSpeedPositionOverride`, `SpeedStyle`, `SpeedHide` and `SpeedEnsure`,
- one `ExportAssets` entry (`HUD_speedClip`).

The definitions are inserted right after the largest root `DoAction`, the export before the first root placement tag. Every original tag stays byte-for-byte identical; only the file-length field in the header changes. Before writing, it checks that the movie is uncompressed, that the ids it needs (111, 300, 301, 112) are free, that the element is not already there, and it re-parses its own output. The glow blur is set in code (`GfxInjector.DefaultGlow`, 16 px; the first version used 12) and is adjusted in place if an installed copy differs.

**Safe by construction.** *Scan* never writes. *Restore* copies the `.bak` files back. A second *Install* changes nothing.

**Positions** live in [`setup/src/Core/Rules.cs`](setup/src/Core/Rules.cs). Elements of the HUD movie do not depend on screen resolution, so one set of values serves every resolution and every game mode. They were tuned in-game with the dev build below.

### Dev build: tuning positions

`speedo_dev.asi` is an experimental build: the same mod plus a Dear ImGui panel (it also writes the debug log). It is for the author's tuning work and is **not published in the Releases**. Use it *instead of* `speedo.asi`, never both. Numpad keys need NumLock on.

| Key | Action |
| --- | --- |
| `F9` | show / hide the panel (the game's cursor re-centring is blocked while it is open) |
| `F8` | export `speedo_export.txt` (resolution included) |
| Num 4 / 6 / 8 / 2 | move left / right / up / down (Ctrl+Arrows also work but can steer the car) |
| Num 5 | cycle step size (0.001 / 0.005 / 0.025) |
| Num 7 / 9 | lock the section being edited (previous / next) |
| Num 1 | back to automatic camera detection |
| Num 3 | enable / disable the element in the current section |
| Num . | show a fixed `288` so the position is easy to judge |

In a race press Num . and tune Chase, Bonnet, Bumper, then both split-screen layouts. If *Detected camera* does not match the real camera, lock the section by hand. Press `F8`, copy the values into `Rules.cs`, rebuild the setup. The panel changes only position and on/off (the text size is part of the movie). Changes are also saved to `speedo_dev.ini`.

---

## Building

**Mod** (`mod/`): Visual Studio 2022 (C++ desktop workload, toolset `v143`), Windows 10 SDK, and the DirectX SDK (June 2010) at its default path (set in the `.vcxproj` files; change it there if yours differs). Platform **Win32** only, since the game is 32-bit. `SplitSecondSpeedometer.sln` holds the three projects; each has its own intermediate folder, so building them one after another is safe.

| Project | Output (Release, Win32) | Defines | Log files |
| --- | --- | --- | --- |
| `speedo.vcxproj` | `mod\Release\speedo.asi` | - | never |
| `speedo_debug.vcxproj` | `mod\Release\speedo_debug.asi` | `SPEEDO_LOGGING` | `speedo.log`, `speedo_summary.txt` |
| `speedo_dev.vcxproj` | `mod\Release\speedo_dev.asi` | `SPEEDO_DEV` (implies logging) | yes |

```bat
msbuild SplitSecondSpeedometer.sln /p:Configuration=Release /p:Platform=x86
```

All logging code sits behind `#ifdef SPEEDO_LOGGING`, and the dev panel behind `#ifdef SPEEDO_DEV`; the main project defines neither and does not compile `dev_panel.cpp` or ImGui. The `Debug` configurations are plain unoptimised builds (`speedo_debug` and `speedo_dev` also add verbose per-event logging there).

**Setup** (`setup/`): `dotnet build -c Release setup\SpeedoSetup.csproj`, or open the project in Visual Studio 2022. Output: `setup\bin\Release\net48\speedo_setup.exe`, with nothing embedded but the code.

**Tests** (setup logic, no UI; Mono works): 

```sh
cd setup
mcs -out:tests.exe tests/CoreTests.cs src/Core/*.cs
SPEEDO_SAMPLE=/path/to/parent-of-Deferred mono tests.exe
```

They cover the `.params` editor (insertion order, line endings, idempotence, overwrite, restore), folder scan/apply/backup, build detection, and the GFX injection, including a check that every original tag survives byte-identical. Pointing `SPEEDO_SAMPLE` at a folder that contains a real `Deferred` adds the same checks on your own files.

## Making a release (maintainers)

1. Build Release / Win32 for `speedo` and `speedo_debug`, and `dotnet build -c Release setup\SpeedoSetup.csproj`.
2. Attach exactly three files to the GitHub release: `speedo_setup.exe`, `speedo.asi`, `speedo_debug.asi`. Do **not** attach `speedo_dev.asi`.
3. Sanity check on the release candidate: run the game with `speedo.asi` only and confirm that no `speedo.log` / `speedo_summary.txt` appear next to it; with `speedo_debug.asi` both must appear.

## Troubleshooting

| Symptom | Likely cause |
| --- | --- |
| Nothing shows | Swap in `speedo_debug.asi` and read `speedo.log`: `idle: ...` says why (unknown build, forced ASLR, MinHook failure). `speedo_summary.txt` shows what was recognised. |
| Game loads, no speed | The setup was not run, or the loader is not named `dinput8.dll` / `xinput1_3.dll`. |
| Speed in some cameras only | That mode's `.params` lack the entries for the camera, or its `Enable Speed Element` is `false`. |
| Setup says "Not a DC build" | Not a loose-file install (no `Deferred\GameModeHUDs`), or `Resident.ark` is present. |
| Setup cannot write | Close the game; run the setup as administrator if the game lives under `Program Files`. |

## Credits and license

MIT, see [`LICENSE`](LICENSE). [MinHook](https://github.com/TsudaKageyu/minhook) and [Dear ImGui](https://github.com/ocornut/imgui) keep their own licenses in `mod/third_party/`.
