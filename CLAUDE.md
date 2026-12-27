# Upshift: notes for Claude

## What it is

Upshift is a Windows desktop app. It finds the games on the PC, shows which upscalers each one ships with (DLSS, FSR,
XeSS, TSR…), suggests what suits the graphics card, and installs the official OptiScaler release into a game, with
a backup of every file it touches, a manifest of every change, an exact uninstall, updates with undo, and repair.
It's free and unofficial (not affiliated with the OptiScaler team, NVIDIA, AMD or Intel); everything it installs is
downloaded from each project's own GitHub releases.

## Stack

- WinUI 3, unpackaged (`WindowsPackageType None`, self-contained), .NET 8 (`net8.0-windows10.0.19041.0`), x64 only.
- **Windows App SDK 1.8 (1.8.260921001). Stay on 1.8, not 2.x.** (1.6 crashed with heap corruption, 0xc0000374.)
  - Referenced as its components at the metapackage's pinned versions: WinUI, Foundation, InteractiveExperiences,
    DWrite, Base. Not the metapackage, AI, ML, Widgets or Runtime: the Runtime package makes a self-contained build
    unpack the whole framework MSIX (onnxruntime, DirectML…). This cut the published app from 211.6 to 164.1 MB.
- Packages: CommunityToolkit.Mvvm 8.3.2, SharpCompress 1.0.0 (OptiScaler ships as .7z), System.Management 8.0.0,
  Velopack 1.2.158.

## Build (x64)

Run from the folder containing `Upshift.sln`:

```
"C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" Upshift.sln /p:Configuration=Debug /p:Platform=x64 /m /nologo /v:m
```

Output: `src\Upshift.App\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\Upshift.exe`. The build must finish with no
errors and no warnings.

- **Release packages:** `powershell -ExecutionPolicy Bypass -File build\package.ps1 -OutDir <dir> -PublishDir <dir>`
  (defaults `releases\` and `publish\`, both git-ignored; use the scratchpad when testing). It runs `dotnet publish`
  (Release x64, self-contained, not single-file), then `vpk pack` (Velopack, pinned in `dotnet-tools.json`), and
  leaves `Upshift-Setup-x64.exe`, `Upshift-Portable-x64.zip`, `Upshift.App-<v>-full.nupkg`, `releases.win.json` and
  `release-notes.md`.
  - `EnableMsixTooling` must stay `true` in `Upshift.App.csproj`. Without it, `dotnet publish` leaves out
    `Upshift.pri` and the compiled XAML, and the published app crashes at start in `Microsoft.UI.Xaml.dll`
    (0xc000027b).
- If the user has Visual Studio debugging Upshift, the Debug output is locked. Build to another folder with
  `"/p:OutDir=<project>\src\Upshift.App\bin\x64\Verify\"`, and delete that folder afterwards, after asking.
- **Smart App Control is on.** It has blocked a freshly built `Upshift.dll` in that other folder ("An Application
  Control policy has blocked this file", Code Integrity event 3077). On 2026-09-28 it allowed the first
  `Upshift-Setup-x64.exe`, then blocked the rebuilt one. Never change that setting or work around a block; tell the
  user.
  - 2026-10-03: the "1.0.1 crashes at startup" report (exit code 0xe0434352, faulting module KERNELBASE.dll, every
    time, from Visual Studio) was this block, not a code bug. Each of the user's crashes had a Code Integrity 3077
    event for the Debug `Upshift.dll` at the same second. With a debugger attached there's no ".NET Runtime" 1026
    event, so the user saw only "Application Error".
  - The next build (with the crash log) was allowed and ran from the exe, from Visual Studio and from a test
    installer.
  - **To tell the two apart:** look for 3077 events in Microsoft-Windows-CodeIntegrity/Operational at the time of
    the crash. If there are none, read `logs\crash.log`.
- **Crash log:** `Services/CrashLog.cs`, installed first thing in `Program.Main`. It records unhandled exceptions
  (AppDomain, XAML `UnhandledException`, unobserved tasks, and start-up failures in `Main` / `OnLaunched`) in
  `%LocalAppData%\Upshift\logs\crash.log`, falling back to `%TEMP%\Upshift-crash.log`.
  - It can't catch a code-integrity block: that stops Upshift.dll from loading before any of Upshift's code runs.
  - `Upshift.exe --crash-test` fails on purpose in `OnLaunched` to check the log works.
- **Installer tests:** run `build\package.ps1 -TestPackId Upshift.App.Test` so the test Setup installs to
  `%LocalAppData%\Upshift.App.Test`.
  - The regular Setup finds the user's real installed Upshift (through the sandbox) and offers to update it. Don't:
    edits to existing files may land in the real install while new files land in Claude's copy.
  - `-TestPackId` refuses to run with `-Tag`.
  - A test install from 2026-10-03 (1.0.1) is in Claude's sandboxed `%LocalAppData%\Upshift.App.Test`, not visible
    to the user.

## Project layout and key files

- `src/Upshift.Core`: all logic, no UI.
  - `Discovery/`: game sources (Steam, Epic, GOG, Xbox, EA, Ubisoft, Battle.net, Heroic, itch.io, installed
    programs, drive scan).
  - `Detection/`: `GameAnalyzer` (exe choice, API, engine, anti-cheat, upscaler DLLs); `UpscalerList` ("Upscalers
    in this game"); `Fingerprints`.
  - `Catalog/`:
    - `catalog.json` (embedded resource) holds components with pinned versions and asset patterns, `installable`,
      `bundledIn`, `groupWith`, DLSS presets, `dlssVersionNames`, `guides` ("Which one should I pick?" text), FSR 4
      support, wiki sources and artwork sources.
    - `upscalerFiles` in `catalog.json`: the signers per family, and one source per DLL. Each source gives the file,
      its own version (not the SDK's), minVersion/belowVersion for the game files it may replace, component, tag,
      and `repoPath` or `archivePath`. The notes there explain which swaps are allowed and why.
    - `RemoteCatalog` loads a newer catalog from the online address: `AppSettings.DefaultCatalogUrl` (the raw
      `catalog.json` on `main` of PCVGS-CA/Upshift) unless the `catalogUrl` setting names another. It's used from
      the next start when valid and newer; otherwise the built-in copy is used. **Bump `"updated"` in catalog.json
      whenever it changes**, or installed copies won't pick the change up. Since 1.3.0 the file is `catalog.v2.json`; `catalog.json` is frozen for 1.1/1.2.
    - `DlssNames` turns a DLSS version into its name, e.g. "310.9.1 (DLSS 4.5)".
  - `Components/`:
    - `GitHubClient` reads the releases API with an ETag cache and handles the rate limit.
    - `ComponentStore` downloads and verifies releases (size, SHA-256 digest, or git blob hash) into
      `components\{id}-{tag}` and keeps the 2 most recent.
      - `ComponentStore.UpscalerFiles.cs` fetches single upscaler DLLs into `components\upscaler-files\{id}-{tag}\`.
        DLSS and FidelityFX DLLs come straight from the repo (git blob hash); XeSS comes out of the release zip,
        which is deleted afterwards.
      - Each DLL must have the catalog's version and a valid vendor signature.
    - `UpdateChecker` works out Stable (pinned) and Beta (newest), ordered by publish date.
  - `Install/`:
    - `OptiScalerInstaller.cs`: install, uninstall, configure (ini), and the manifest classes.
    - `OptiScalerUpdates.cs`: update with ini merge, undo, repair, and `Verify` (used by scans).
    - `OptiScalerChanges.cs`: the "Changes Upshift made to this game" list.
    - `OptiScalerOptions.cs`: upscaler, frame generation and DLSS model choices.
    - `UpscalerFiles.cs`: updating the DLSS / FSR / XeSS DLLs games ship, and restoring the originals.
      - `Items` gives each file's state: game file, update available, updated by Upshift, game restored its old
        file, changed since, or OptiScaler's copy.
      - `Update` checks everything first: same name, the file already there, inside the game, 64-bit, newer,
        vendor signature, hash. It then backs up each original once and rolls back on failure.
      - `Restore` puts the originals back, checked by SHA-256.
    - `SignatureCheck.cs`: WinVerifyTrust (no online revocation) plus the signer's O/CN against the catalog's list.
    - `IniFile.cs`.
  - `Launch/GameLauncher.cs`: Play through each store; never elevated.
  - `Wiki/`: PCGamingWiki (MediaWiki API, 30-day cache) and the OptiScaler wiki (compatibility list and game pages).
  - `Services/`: library cache, settings, data migration, and `AppLocations`. `AppLocations` holds the Velopack
    package id `Upshift.App`, `ExeDir` (from `Environment.ProcessPath`, never `AppContext.BaseDirectory`) and the
    check that the program and data folders never overlap.
- **Version:** set only in `Directory.Build.props`. `CHANGELOG.md` needs a matching `## [x.y.z]` section, which
  becomes the release notes.
- **Release workflow:** `.github/workflows/release.yml` runs on a `v*.*.*` tag push. It checks the tag against the
  version, runs `build\package.ps1`, and runs `gh release create` with the Setup, the portable zip, this version's
  nupkg(s) and `releases.win.json`.
- **Program folder (installed):** `%LocalAppData%\Upshift.App` (`current\`, `packages\`, `Update.exe`). There's a
  Start menu shortcut, no desktop shortcut, and the uninstall entry is at `HKCU\...\Uninstall\Upshift.App`. The
  portable zip has `Upshift.exe` (a Velopack stub), `Update.exe`, `.portable` and `current\`.
- `src/Upshift.App`: WinUI app.
  - `Program.cs`: the entry point (`DISABLE_XAML_GENERATED_MAIN`). It runs Velopack first (skipped for `--apply`),
    including the uninstall hook that asks whether to delete the data folder (No by default, closes itself after
    25 s). It also refuses to start if the program folder and data folder overlap.
  - `AppServices.cs`: shared services. `AppInfo` holds the version (informational version), `RepoUrl` and
    `AssetsDir`.
  - `Services/AppUpdates.cs`: Upshift's own updates (Velopack `GithubSource` on `AppInfo.RepoUrl`). It checks at
    start-up when "Check for updates automatically" is on, and from Settings > About. It downloads only on
    "Restart to update", and not while an install or game update is running.
  - `Services/InstallRunner.cs`: runs installs in-process, or through a UAC helper (`Upshift.exe --apply plan.json`)
    for folders like Program Files.
  - `Services/GameUpdates.cs`: update, undo and repair for games, plus the start-up check. `RunExclusiveAsync` is
    the one-change-at-a-time gate that upscaler updates share.
  - `Services/UpscalerUpdates.cs`: upscaler file update, restore and re-apply for the Library and the Updates page,
    the DLSS candidates, and the "DLSS downloaded" event behind the Library notice.
  - `Views/`: Library (details pane, Play, options, suggestions, changes), Updates (compact rows, "Used now" /
    "Used in a later version"), Settings.
- **In each game folder** Upshift writes only the OptiScaler files, the upscaler DLLs it updates, and `.upshift\`:
  - In the exe folder (OptiScaler):
    - `manifest.json`: what was added or replaced, hashes, sizes, ini changes, last update and repair.
    - `backup<stamp>\`: the game's original files.
    - `undo<stamp>\`: the copy for "Undo last update".
    - `repair<stamp>\`: safety copies of files repair replaced.
  - In the game's install folder (upscaler files, which can sit anywhere in the game):
    - `upscaler-files.json`: each file Upshift updated, its original hash, version and size, and Upshift's copy.
    - `originals\<relative path>`: the game's original of each.
    - OptiScaler's uninstall leaves these two alone when both records share a folder.
  - Older installs use `.pcvgs\`, which is moved to `.upshift\` on the next change.
- **App data:** `%LocalAppData%\Upshift`.
  - Files: `settings.json` (also `HiddenGames`), `library.json`, `launch-options.json`, `wiki-cache.json`.
  - Folders: `components\` (plus `components\github-cache\`), `artwork\`, `optiscaler-wiki\`, `user-files\`,
    `pending\` (UAC plans) and `logs\install-yyyy-MM-dd.log` (every install, update, undo and repair).
  - Data from the old name (`%LocalAppData%\PCVGS\UpscalerManager`) is migrated once.

## Standing rules

- **Don't stop for small decisions.** Pick sensible defaults and list what you chose at the end.
- **Ask first** before touching files outside the project folder, deleting anything, or changing how the app
  installs into games.
- **Game folders:** only modify The Witcher 3 and Silent Hill 2 (and other games only with the user's OK for that
  test), and only for testing. Before any test, check the
  folder is in the expected state (the user installs things between sessions) and stop if it isn't. Record hashes of
  every file before and after, and compare them.
  - Witcher 3: `C:\Program Files\GOG Galaxy\Games\The Witcher 3 Wild Hunt GOTY\bin\x64_dx12`, and the game root's
    `.upshift\` for upscaler files.
  - Silent Hill 2: `C:\Program Files\GOG Galaxy\Games\Silent Hill 2\SHProto\Binaries\Win64`, plus
    `SHProto\Plugins\DLSS|XeSS\Binaries\ThirdParty\Win64` and the root's `.upshift\` for upscaler files.
  - GOG's folders are writable without admin here, so these tests don't go through the UAC helper.
- **Never download or bundle `nvngx_dlssnr.dll` or the FSR 4.0.2c INT8 file (`amdxcffx64.dll`).** The user supplies
  them in Settings.
- **Games with anti-cheat stay blocked:** no install, update or repair.
- Games are never launched with admin rights; the main window never runs as admin.
- Report results honestly, including anything untested or failed.

## Environment quirks

- Source files use LF line endings. Write with the Write/Edit tools, or Python in binary mode.
- Bash heredocs mangle backslashes and apostrophes, so put scripts in files first.
- PowerShell `Get-Content`/`WriteAllText` can corrupt UTF-8.
- This machine's Python can't see some folders in `%LocalAppData%`; check with PowerShell.
- UI testing works with UI Automation scripts: select, invoke, set combos and boxes, screenshot with PrintWindow.
  Controls built in code need `AutomationProperties.Name` to be found.
- **Claude's shell runs inside the Claude desktop app's MSIX package, so `%LocalAppData%` is virtualized** (found
  2026-10-03). What Claude's shell, Python and any Upshift it launches see as `%LocalAppData%\Upshift` is a private
  copy: writes land in `%LocalAppData%\Packages\Claude_pzs8sxrjxfjjc\LocalCache\Local\Upshift`, and reads of
  files Claude never wrote fall through to the real folder.
  - The user's own Upshift writes to the real `%LocalAppData%\Upshift`, which Claude can't see where its copy
    has the same file. Claude's copy froze around 2026-09-29 14:36; the user's logs, library and saved settings since
    are only in the real folder.
  - This, not "two windows overwriting library.json", explains the stale library and the missing Silent Hill 2 log
    line noted below.
  - Running something outside the package (e.g. through explorer.exe) was refused by Claude Code's permission
    check; don't try to get around it. Game folders and `C:\Projects` are not virtualized, so game-folder results are
    real.

## Done so far

- **Phase 1:** game discovery, detection and exe choice, cover art (Steam, GOG, Epic, Steam store, SteamGridDB),
  PCGamingWiki merged into "Upscalers in this game", OptiScaler wiki "Suggestions for this game", recommendations
  per GPU, the rename from PCVGS to Upshift (icons, data move, `.upshift`), and "Find it for me" for user files.
- **Phase 2 step 1:**
  - OptiScaler install and uninstall with backups and a manifest, plus the UAC helper.
  - Options: upscaler, frame generation, DLSS model and FSR 4 INT8.
- **Phase 2 step 2:**
  - Updates page with GitHub checks (ETag cache, rate-limit message, auto check every 6 hours, "Check now").
    Stable/Beta, "Keep updated", version picker, compact rows, and bundled items (fakenvapi, dlssg-to-fsr3)
    read from OptiScaler's release notes.
  - Game updates with ini merge, "Undo last update" (tested exact on Witcher 3), repair, the "Update" badge and the
    "Updates available" filter.
- **Extras:**
  - Play button through each store, with launch options and a hover play icon.
  - "Which one should I pick?" guides.
  - DLSS marketing names everywhere.
  - "Updated by Upshift" rows with a chip arrow.
  - A dated "Changes Upshift made to this game" list.
  - README.md and .gitignore.
- **Phase 2 step 3 (2026-09-28): upscaler files.**
  - **Research:**
    - DLSS v310.9.1 has `nvngx_dlss/dlssd/dlssg.dll` in `lib/Windows_x86_64/rel`.
    - FidelityFX's signed DLLs are in the repo: v1.1.4 `PrebuiltSignedDLL/` (FSR 3.1.4, 1.0.1.41314) and v2.3.0
      `Kits/FidelityFX/signedbin/` (loader 2.3.0, upscaler 4.1.1, frame generation 4.0.1).
    - XeSS SDK zips: 1.3.1 has `libxess` 1.3.1.32; 2.1.1 and 3.0.2 have `libxess` and `libxess_dx11` 2.0.2.68;
      3.0.2 has `libxess_fg` 1.3.1.78 and `libxell` 1.3.2.10.
    - None of them contain a 32-bit DLL or `amdxcffx64.dll`.
  - **Swaps allowed:**
    - DLSS Super Resolution 2.0+ and Ray Reconstruction 3.5+ → 310.9.1.
    - FSR 3.1 API DLLs 1.0.x → 3.1.4.
    - SDK 2.x DLLs → 2.3.0.
    - XeSS within its major file version, and XeSS 1.x only from 1.3.
  - **Swaps not offered:**
    - FSR 3.1 → SDK 2.x: it needs the upscaler DLL added.
    - XeSS 1.x → 2.x: Intel says a major version may break.
    - DLSS Frame Generation: it's paired with Streamline.
    - DLSS 1.x and FSR 2.
  - **UI:**
    - The DLSS bar and "Upscaler files" section, per-file Update, Update all, Restore original files, Re-apply.
    - "Update DLSS to unlock" in the DLSS model list, and the Library notice after a DLSS download.
    - The "Upscaler update" badge and the "Upscaler update available" filter.
    - "Update DLSS in all games" on the Updates page.
    - Corrected "who changed this file" wording, and the chip arrow only for Upshift's updates.
  - **Also:**
    - Plain-English DLSS model help.
    - Launchers (REDlauncher…) filtered out of the Library.
    - "Hide from library" and "Show hidden games".
    - The smaller Windows App SDK footprint.
  - **Fixes after the user's testing:**
    - **Live versions:** `Items` and `RefreshVersions` read every copy's version from disk, never the scan cache.
      The user's session had shown stale versions: its `library.json` writes never landed, cause unknown.
    - **Up to date:** already-current copies are skipped as "Already up to date", never an error dialog.
    - **OptiScaler's files:** `OptiScalerOwner` also covers an OptiScaler installed by hand, and `Update` refuses
      its files.
    - **Hand changes:** the first original is never replaced; a copy changed outside Upshift goes to
      `.upshift\set-aside\<stamp>\` before Upshift replaces or restores it.
    - **Section layout:** collapsed, titled "Upscaler files (advanced)", with a summary.
    - **Specific badges:**
      - The card badge says "DLSS update", "XeSS update" or "DLSS + FSR + XeSS updates" (it wraps on the card). Its
        tooltip lists each file as current → new.
      - The filter label names the technologies ("DLSS+FSR+XeSS updates"); its tooltip lists the games.
      - A release that isn't downloaded yet says "XeSS 3.0.2 available (downloads when you update)"; Update
        downloads it.
    - **Fresh cards:** `GameAnalyzer.RefreshQuick` runs when every card is built. It re-reads DLL versions, the mods
      next to the exe (the OptiScaler badge) and changed files, so cards don't depend on `library.json`.
      - Two Upshift windows at once each keep their own library in memory and overwrite `library.json`. The user's
        sessions at 20:27 and 20:51 on 2026-09-28 ran alongside Claude's, and their cache writes didn't last.
  - **Tested on both games** (hash snapshots `G0`–`G5` in the scratchpad):
    - Update, then Restore exact: 0 of 2,897 entries differed from before.
    - Update again. The Witcher 3 also went through a simulated "game put its old file back" → warning → Re-apply.
    - Silent Hill 2 also did DLSS + XeSS 1.3.0.28 → 1.3.1.32 → restore exact, before the final DLSS-only update.
    - Re-test after the fixes (snapshots `H0`, `H1`):
      - Each game has one `nvngx_dlss.dll`: The Witcher 3's `bin\x64_dx12` and Silent Hill 2's
        `SHProto\Plugins\DLSS\…`, both 310.9.1.
      - Both games' 18 OptiScaler files match their record and the v0.9.4 release.
      - The Witcher 3's hand-change case: 3.7.0 copied in by hand → detected on scan → Update (3.1.1 kept as the
        original, 3.7.0 set aside) → Restore exact to 3.1.1 → Update.
- **DLSS 5 (2026-09-28):**
  - **Forks:**
    - DLSSNR (`Dagherbou/OptiScaler_DLSSNR` v0.2.0-dlssnr, NVIDIA; replaced by Skynizz's build on 2026-10-14, see
      test.5 below): `OptiScaler.dll/.ini`, the forwarder
      `nvngx.dll_dlssnr.dll`, and DLLs under `OptiScaler\`. It ships no `nvngx_dlssnr.dll`, and needs driver 616.56+.
    - AMD-NR (`3zwr1/AMD-NR---OptiScaler` Alpha0.3.2): the same layout plus `LmxxfNrRuntime.dll/.pak`. Its danielblnc
      runtime comes from the separate `amd-nr-runtime` zip. It ships no `amdxcffx64.dll`.
  - **Settings, all `[DlssNr]`** (checked in the fork's `Config.cpp` and `DlssNr_Menu.cpp` at v0.2.0-dlssnr):
    - `Enabled`.
    - `ToggleKey`: a Windows virtual-key code, read as an int and written decimal; −1/auto means unbound for
      DLSSNR, Home 0x24 for AMD-NR. Upshift has a "Set key…" picker and "Default".
    - `TransferStrength`: the fork's menu calls it "Detail strength" (slider 0-2, Reset 1.0). The fork's log shows
      it loaded, e.g. Silent Hill 2's `DlssNr.TransferStrength: 0.75`.
    - `ColourStrength`: "Colour strength" (slider 0-4 in the fork, 0-2 in Upshift, Reset 1.0).
    - `WorkingScale`: model resolution (50-100% in Upshift). Upshift's Reset buttons write `auto`.
    - `WhitePointSource` (0 paper white, 1 the game's exposure (default), 2 a scanned buffer): for games without
      exposure, the fork's menu says "paper white is in use. Try the scan instead". Upshift shows that as a tip, and
      mentions when `OptiScaler.log` shows `ExposureScan::Adopt` candidates.
    - AMD-NR also has `NrBackend = daniel | lmxxf`. It ships commented out, so it's allow-listed in
      `IsAddableIniKey`.
  - **Switching:**
    - `InstallOperation.SwitchBuild` runs `Update` in switch mode. It keeps the previous undo copy, saves a return
      point in `.upshift\switch<stamp>\` (files, `OptiScaler.ini`, `manifest.json`, `manifest.original.json`,
      `ini-after-switch.ini`), adds the user's DLSS 5 file and sets `NrBackend`.
    - `SwitchBack` restores the return point byte for byte (the manifest from `manifest.original.json`), then
      carries over settings changed while switched that the regular build also has.
    - "Undo last update" is off while switched. `manifest.Switch` is left out of the JSON when null.
  - **Core logic:** `Core/Install/Dlss5.cs` handles the file check (signature + `knownNvidiaNrFiles`), the rule
    sentence per card, the NVIDIA driver number (the last 5 digits of the Windows version's last two parts), the
    blockers and warnings, and the hotkey text.
  - **App:**
    - The UI is `Views/Dlss5View.cs`.
    - The pretend card is `AppServices.PretendGpu`. It's session-only and set from Settings > Developer options,
      which show only when Settings is opened with Shift held. Installs refuse while it's set.
    - Removing the DLSS 5 file asks to switch back the games using it (`GameUpdates.GamesUsingDlss5File`).
  - **Tested on The Witcher 3** with a dummy DLL Claude compiled (4 KB, unsigned, version 0.0.0.1; never
    launched):
    - The switch kept all 12 settings, and the toggle and sliders wrote `Enabled`, `TransferStrength` and
      `WorkingScale`.
    - After switching back, a second full cycle and Remove → Yes, the folder is exact against its pre-cycle snapshot
      (D2 = D3 = D4, 0 differences).
    - Against D0 the only difference is `manifest.json`'s timestamp (hash identical), from the first switch made
      before the byte-exact manifest fix.
    - Previews were taken for RTX 5080, RTX 3070, RX 9070 XT, RX 7900 XTX, RX 6800 and Arc B580 (`p1`–`p6` PNGs in
      the scratchpad).
  - **Not tested:**
    - AMD-NR installs (no AMD card here; its 516 MB + 106 MB downloads never ran).
    - Removing the DLSS 5 file with "No".
    - Switching through the UAC helper.
    - Repair of an AMD-NR install (repair only knows the main zip's files, not the runtime's).
- **Installer and self-updates (2026-09-28):**
  - Velopack 1.2.158: installer, portable zip, uninstall question, and self-updates from GitHub Releases.
  - "Check for app updates" and "Restart to update" in Settings > About, plus an "Update for Upshift" bar in the
    main window.
  - Version 1.0.0 set in `Directory.Build.props`. `CHANGELOG.md` and the release workflow added.
  - `Environment.ProcessPath` for the app's own folder.
  - The workflow has never run, and no tag or release exists yet. The user will publish the first one.
- **Git:**
  - Branch `main`, committed as "Upshift: phase 1 and 2 so far", then "Add project notes" (CLAUDE.md).
  - The commit identity is set for this repo only: `PCVGS <335109779+PCVGS-CA@users.noreply.github.com>`. No global
    identity is set on this PC.
  - `.gitattributes` keeps LF endings (`* text=auto eol=lf`), whatever `core.autocrlf` says.
  - Remote `origin` is the private GitHub repo `PCVGS-CA/Upshift` (https://github.com/PCVGS-CA/Upshift), created by
    the user from Visual Studio.
  - Push to `origin main` only at the end of each finished and tested step, or when the user asks. **Never
    force-push.**
    - The one exception, already used: on 2026-09-29 the user allowed a single history rewrite and force-push to
      remove their Windows user name from CLAUDE.md in every commit. It was done with `git filter-branch
      --index-filter` (only the CLAUDE.md blob changed; every other file and the final tree are identical), and
      the old commits were pruned locally. That permission is used up.
    - The pre-rewrite history is backed up as a git bundle: `%USERPROFILE%\Documents\Upshift-history-backup-20260929.bundle`.
    - Never write the user name into the repo: use `%USERPROFILE%`, `%LocalAppData%` or `%USERNAME%` in paths.
  - License: MIT, "Copyright (c) 2026 PCVGS" (`LICENSE`).
- **1.0 release prep (2026-09-29):**
  - MIT `LICENSE`; Settings > About ends with the license line and the as-is disclaimer ("Made by PCVGS,
    pcvgs.com"); the README ends with the same.
  - The online catalog is on by default (see `RemoteCatalog` above). While the repo is private the raw URL returns
    404, so every install uses the built-in catalog until the repo is public.
  - README: Download (Releases page), First launch (SmartScreen: More info > Run anyway), 3 screenshots in
    `docs/screenshots` (library, details, updates), Reporting a problem, License.
  - Issue templates in `.github/ISSUE_TEMPLATE`: Bug report, Game not detected / wrong info, plus a link to
    OptiScaler's own issues.
  - CHANGELOG 1.0.0 shortened to a user-facing list.
  - Final check, all passed: Release x64 build with no warnings, `build\package.ps1`, Setup installs and the app
    starts with the existing 21 games and settings, uninstall with "No" leaves `%LocalAppData%\Upshift` and both game
    folders hash-identical, and the portable zip runs (1.0.0). Smart App Control didn't block anything this time.
  - No tag or release exists yet; the user will publish it.
- **Current game state** (2026-09-28, after the step 3 test):
  - Witcher 3 has OptiScaler v0.9.4 (updated from v0.9.3), with an undo copy in `.upshift\undo20260927-225122`.
    - DLSS was updated by Upshift: 3.1.1 → 310.9.1, with the original in the root's `.upshift\originals\`.
    - Its OptiScaler.ini has `Dx12Upscaler=dlss`, set at 18:12 that day by an Upshift session that wasn't
      Claude's (pid 18620).
    - DLSS model M (set by the user, 20:37).
    - The hand-change test's set-aside copy was deleted with the user's OK; `.upshift` holds only `originals` and
      the record.
  - Silent Hill 2 has OptiScaler v0.9.4, reinstalled by Claude on 2026-10-03 in the 1.0.1 test with the user's
    settings restored (DLSS upscaler, model M, frame generation off). It was on the DLSS 5 build (DLSSNR v0.2.0,
    with DLSS 5 turned off) before the test; switching back is one click in its DLSS 5 section.
    - DLSS (`SHProto\Plugins\DLSS\…`) was updated by Upshift: 3.7.0 → 310.9.1.
    - XeSS in `Plugins\XeSS` was updated by the user through Upshift: 1.3.0.28 → 1.3.1.32.
    - Both originals are in the root's `.upshift\originals\`, and DLSS model M is set.
  - RoboCop: Rogue City (changed for a test with the user's OK on 2026-09-28):
    - The user installed OptiScaler v0.9.4 there and updated DLSS 3.7.20 → 310.9.1 through Upshift.
    - Claude updated the game's own XeSS `libxess.dll` 2.0.0.18 → 2.0.2.68 and left it updated. The original is in
      the root `.upshift\originals\`, and its folder snapshots are R0 and R1.
    - Two XeSS updates remain there: `libxell` and `libxess_fg`.
  - Resident Evil Requiem (not a test game) was changed by the user through Upshift on 2026-09-28, with no OptiScaler
    there:
    - DLSS and Ray Reconstruction 310.3.0 → 310.9.1.
    - Its own FSR SDK 2.1 and XeSS 2 files → 2.3.0 / 2.0.2.
    - Originals are backed up in its root `.upshift\`.

- **1.0.1 (2026-10-03), bug fixes:**
  - **Uninstall** saves the game's OptiScaler.ini to `%LocalAppData%\Upshift\saved-settings\<game>\` (as
    `OptiScaler-<stamp>.ini` plus a `.json` saying where it came from; `Core/Install/SavedSettings.cs`) and then
    removes it even when the in-game menu changed it. It also removes OptiScaler's logs and anything inside the
    folders the install created, including those listed in a DLSS 5 switch's `manifest.original.json`, and
    `D3D12_Optiscaler` / `Licenses` / `OptiScaler` when they end up empty.
  - **Install** offers "Restore my previous OptiScaler settings" (on by default): the newest of the saved copy and a
    leftover ini. It restores values that differ from the fresh default, skipping the old version's plain defaults
    when that version is still downloaded, and records each restored value as an IniChange.
  - **A leftover OptiScaler.ini** is no longer a blocker (`InstallPreview.Leftovers`). "Remove it and continue"
    backs it up to the saved settings and removes it; a failed install puts it back. The elevated helper only
    accepts saved-settings paths under the data folder.
  - **Repair:** a file the install *added* that something else replaced becomes a Replaced entry with that copy as
    the backup, so uninstall puts it back (before, the repair safety copy was deleted with `.upshift`).
  - **Updates page:** rows keep handles to their controls (`RowState`). Downloads write progress into the row's
    status line, buttons are off meanwhile, `RefreshRowInPlace` updates texts at the end, and automatic refreshes
    wait (`_rebuildPending`) until nothing runs. The "Update selected" game and DLSS sections do the same.
  - **Library:** `RefreshCard(gameId)` swaps one card in place after an install, uninstall, settings change,
    update or exe change (`GameUpdates.LibraryChanged` now passes the game id). Filters that change in the
    background use `ReapplyFilterInPlace`. Hiding removes just that card, and a full rescan scrolls the selected
    game back into view.
  - **FSR 4:** one "Use FSR 4 on this card" switch. RDNA 2 uses the user's 4.0.2c file when added, otherwise the
    built-in one with a note; other cards use the built-in one. "Using:" shows only on AMD cards with the file
    available. The options panel follows the pretend card (`EffectiveGpu`) but never writes while one is set. The
    pretend list now has an RX 6600 and an RTX 4070.
  - **Tested:**
    - 18 checks in the scratch harness on a throwaway folder.
    - Silent Hill 2 uninstall (50 files → the game's own 8, all unchanged; the ini saved byte for byte) and
      reinstall with restore: all 12 of the user's values back, plus the two DLSS 5 build's log defaults, which are
      skipped on purpose.
    - Library scroll and selection kept through option changes, and the selected game in view after a rescan.
    - Downloading OptiScaler v0.9.2 on the Updates page: the same row and picker throughout, still expanded,
      buttons off.
    - The FSR 4 switch for a pretend RX 6600 (with and without a dummy file in Claude's data copy, removed after),
      a pretend RTX 4070, and on/off on the real RTX 4070 (ini back byte for byte).
- **1.0.2 (2026-10-04), not released:**
  - **Blank Start menu icon:** caused by a test install run from Claude's sandbox (`-TestPackId`), whose
    Velopack shortcut in the real `%AppData%\…\Start Menu\Programs\Upshift.lnk` pointed into the sandbox. Fixes:
    - `package.ps1` fails a release without the icon in every place, and test packs make no shortcuts.
    - `Core/Services/Shortcuts.cs` (raw-buffer IPropertyStore, see the comment) plus `App/Services/Shortcuts.cs`.
      These create or repair `Upshift.lnk` on install and update, and check it at start-up, only for the real
      `%LocalAppData%\Upshift.App` install.
    - **Never run a real installer from Claude's shell:** shortcuts land in the real Start menu, the files in the
      sandbox.
  - **FSR 4.1.1b:**
    - New user file `UserFileKind.Fsr411bInt8`. AMD-signed copies are refused; "Find it for me" searches only
      Downloads, Desktop and Documents.
    - In a game it's an **override**: `InstallManifest.Overrides` / `FileOverride`. OptiScaler's
      `amd_fidelityfx_upscaler_dx12.dll` waits in `.upshift\overrides\`.
    - Configure checks everything first and undoes every step on failure (`PutBack` leaves an unchanged file alone).
    - Verify, Repair, Update (the new release goes into the kept slot), Undo, Switch (dropped when the DLSS 5 build
      has the DLL elsewhere) and Uninstall handle it.
    - ini: `Fsr4ForceEnableInt8=true` and `Fsr4Update=true` (OptiScaler 0.9.4's ini says both default on only for
      RDNA 4). Not verified on a real RX 6000.
    - Options: one "FSR 4" switch with a source picker and a watermark toggle. Cards show `Fsr4Text`.
  - **Upscaler files for games:** Updates page rows for NVIDIA DLSS, AMD FidelityFX and Intel XeSS.
    - They download the catalog's single DLLs (`EnsureUpscalerFileAsync`), not the SDK release.
    - Rows show "In this game / Latest" and a per-file "Restore original".
    - `UpscalerFiles.IsModifiedFsr4` never offers, and `CheckJob` refuses, an unsigned
      `amd_fidelityfx_upscaler_dx12.dll` or an override.
    - Anti-cheat note names the anti-cheat (swaps stay blocked).
    - `BuiltInFsrNote` when PCGamingWiki lists FSR with no FSR file.
  - **Tested:** scratch harness (`fsr411b_test.cs.txt` and the swap test in `arttest`), both all passed, on
    throwaway folders with v0.9.2 / v0.9.4 / DLSSNR from the component store. Game folders were not changed.

- **After 1.0.2 (2026-10-04), not released:**
  - `Views/AboutPage` (sidebar "about"); About removed from Settings. The Buy Me a Coffee link is only there.
  - `AppUpdates`: `LatestVersion` (Velopack when installed, otherwise GitHub's release list), `NewerExists` for the
    sidebar `InfoBadge`. The Upshift row is built in `UpdatesPage.BuildAppRow`; "Check now" runs `AppUpdates.CheckAsync`.
  - `Helpers/Sections`: open/closed per section key in `settings.json` (`OpenSections`).
  - `Helpers/AutoScroll`: middle-click auto-scroll. A full-window transparent Popup takes clicks, Esc and the wheel;
    the cursor is polled each tick (PointerMoved never reached the overlay).
  - **Frame cap:** `[Framerate] FramerateLimit` (float, 0 = off). From OptiScaler 0.9.4's source (`Reflex_Hooks.cpp`,
    `menu_common.cpp`):
    - It works only with Reflex markers from the game; on AMD and Intel cards fakenvapi.dll (installed with the
      package) stands in. With OptiScaler FG on, it's off unless Reflex is on in-game (or fakenvapi is in use).
    - It's the final frame rate: OptiScaler halves it itself for OptiFG with FSR FG, and for DLSS FG through fakenvapi.
    - VRR calculator: `round(10000 / (1000/Hz + 0.3)) / 10`, i.e. 144 → 138, 165 → 157.2.
  - Frame cap UI, second pass:
    - One whole-number NumberBox (empty = no cap) plus a clear button. It saves on ValueChanged, which a NumberBox
      raises only on Enter or losing focus. Setting Value inside that handler doesn't raise it again, so the rounded
      value is saved directly.
    - The hint's numbers come from `Helpers.Display`: the rate set in Windows for the main monitor, or the one picked
      in "Screen the game runs on" (`AppSettings.FrameCapDisplay`, shown only with 2+ monitors). Checked every 3 s.
    - The user's main monitor (LG ULTRAGEAR, DISPLAY1) is set to 165 Hz in Windows, and that's also its highest mode.
      The LG TV (DISPLAY2) runs at 60 Hz.
    - Guide placeholders {hz} and {cap} (`CapUnderRefresh`, the VRR calculator rounded down). There's no
      "Suggested" wording any more.
    - "Show FPS counter": `[Menu] ShowFps` (OptiScaler 0.9.4 reads it at start; Page Up toggles it in game).
  - **Measure performance:**
    - Code: `Core/Measure` (FrameStats/PresentMonCsv, MeasurementStore, MeasureAdvice + MeasureThresholds,
      PresentMonRunner + MeasureJob), `App/Services/Measurement`, `GlobalHotkey`, `Views/MeasureView`.
    - PresentMon is MIT. The catalog's `presentmon` is v2.6.0, the console exe only; `ComponentStore` keeps a
      `.exe` asset as-is. It's Intel-signed, and both the main window and the helper check that.
    - Permission: unless the account is elevated or in Performance Log Users (S-1-5-32-559), arming starts
      `Upshift.exe --measure job.json --sha256 HASH` with runas.
      - The helper waits for `start.txt` (the game's PID), `cancel.txt`, the parent PID going away, or a 30-minute
        deadline. It runs PresentMon once (`--timed 60 --terminate_after_timed --track_frame_type --process_id`,
        killed after 80 s), then writes `result.json`.
      - The work folder is `<data>\measure\<id>`, deleted after reading.
      - Unelevated, PresentMon exits at once with code 6 ("access denied … Performance Log Users").
    - Hotkey: `RegisterHotKey(NULL, …)` on its own thread with its own message loop; only while armed. OptiScaler's
      keys (Insert, PgUp, PgDn, End, Home, plus the game's ini values) are refused. Beeps use kernel32 `Beep`.
    - 1% low = average frame time of the slowest 1% of frames. Generated frames come from PresentMon's FrameType
      (not Application, Repeated, NotSet, Unspecified or NA).
    - Tested: the CSV maths, advice, store, helper protocol (start, cancel, tampered job, outside path), the hotkey,
      the UI with sample runs, and Apply cap on The Witcher 3 (folder back exactly).
    - **Not tested:** a real measurement with the UAC prompt and a running game.
  - `OptiScalerInstaller.RepairDetails` mirrors Repair's rules. The "game update" guess is at least three
    non-OptiScaler files in the folder written within 2 minutes. `GameAnalyzer.RefreshQuick` re-runs `Verify`, so
    "Needs repair" is never stale.
  - `IniFile.Set` keeps the whitespace after "=".
  - Testing note: for a while the WinUI windows (old builds too) drew white and ignored input. Nothing in the logs,
    and it came back by itself, so test again before blaming a change.
  - The Witcher 3: frame cap Suggested → typed → Off. OptiScaler.ini is now `FramerateLimit =auto` instead of
    `= auto` (before the spacing fix); the manifest hash matches the file.

- **1.1.0 (2026-10-05) released** through the tag workflow (built on GitHub; `package.ps1` now appends the SHA-256
  of the installer and portable zip to the notes). 1.0.1 and 1.0.2 were never published separately.
- **1.2.0 (2026-10-05), not released: trust and troubleshooting.**
  - **OptiScaler's log** (0.9.4):
    - Off by default (`[Log] LogToFile=false`). Its default level is Trace (heavy). Upshift sets `LogToFile=true`,
      `LogLevel=2` (Info) on new installs, or via "Turn on the check". It's async by default and has no per-frame
      lines at Info.
    - The file is `OptiScaler.log` next to the exe, truncated each run, so its last write time is the run time.
    - Lines are "time	I	Function message". It loaded if the log exists. "Creating new <backend> upscaler/feature"
      gives the backend ("init successful for X, upscaler changed" later replaces it).
    - The input is the entry point logged just before: `hk_xess…CreateContext` (XeSS), `ffxCreateContext` (FSR 3.1),
      Fsr2/Fsr3 "context created", otherwise NGX/DLSS.
    - DLSSNR 0.2.0 has the same strings and already ships Info logging. AMD-NR wasn't checked (no source, 516 MB
      zip), so it's excluded.
    - "Didn't load" needs a launch Upshift saw (`GameHistoryStore.LastLaunchUtc`, from Play or Measure) with no log
      after it.
  - **Uninstall rewrite** (`OptiScalerInstaller.Uninstall`, `CheckUninstall`, `VerifyUninstall`, `ScanWithoutRecord`,
    `RemoveWithoutRecord`, `InstallOperation.RemoveWithoutRecord`, `InstallPlan.RemoveChanged`,
    `InstallResult.Remaining`/`FolderRestored`/`PermissionRefused`):
    - Each file is tried on its own. The record keeps exactly what's left and stays active (Removed=false) when
      something failed, so a retry finishes.
    - Before this, a failure part-way left a record listing already-restored files as "changed since install" on the
      next try.
  - `GameHistoryStore` (`data\history\<game>.json`): uninstall entries for the change history, and the last launch.
  - **Report a problem:** `Core/Services/ProblemReport` (Scrub, LogForGame, FileList, Save),
    `App/Services/ProblemReports`, `Views/ReportDialog`. The zip goes to the Desktop, then Explorer /select.
  - Testing: `p12_test` and `report_test` in the scratch harness. The Witcher 3's log check was turned on, tested with
    a sample log, then turned off; the folder matches the snapshot.
  - The "Battle.net warning" the user mentioned wasn't found in this repo, a branch, a stash or a worktree.

- **1.3.0 (2026-10-10), not released: HelixSR (experimental).** Branch `feature/helixsr`.
  - HelixSR (github.com/lonewolf0622/HelixSR) is an unofficial FSR 3.1-compatible DLL that runs NVIDIA's DLSS Model E
    network on AMD cards. Its source isn't published (freeware licence; setup scripts Apache 2.0); nothing it ships is
    signed. The release zip has no NVIDIA files: its setup (`helixsr-setup.ps1 OUT -Yes`) downloads Python 3.14.8,
    numpy 2.5.3 and DXC 1.9.2607 into `%LOCALAPPDATA%\HelixSR` (fixed in the script), downloads NVIDIA's DLSS 310.7.0 DLL
    from NVIDIA's GitHub, runs the author's `launch_synth.exe`, builds `helixsr_weights.bin` + `helixsr_kernels.pak`, and
    deletes NVIDIA's DLL.
  - `catalog.json` `helixSr`: the pinned release (1.4.3), its zip SHA-256, and SHA-256 of `helixsr-setup.ps1`,
    `setup/helixsr_setup.py`, `launch_synth.exe` and the DLL. **Never change the version without reading the new
    scripts again and pinning their hashes.** Not a `components` entry, so GitHub checks never offer a new version.
  - Core: `Install/HelixSr.cs` (cards: RDNA 1, RDNA 2, RDNA 2 integrated; reasons for other cards; ini values
    `Dx12Upscaler=fsr31`, `FfxDx12Path`/`FfxDx12SRPath` → `%LocalAppData%\Upshift\helixsr\files`; previous-choice record
    `helixsr-previous.json`; `helixsr.log` reading by keywords, not yet checked against a real log),
    `Install/HelixSrSetup.cs` (download, hash checks, run, staging folder moved into place only on success, Remove),
    `Services/SmartAppControl.cs` (reads `VerifiedAndReputablePolicyState`).
  - Every non-HelixSR upscaler choice also puts the two `[Libraries]` paths back (null); Configure now skips "put back"
    values for keys an ini doesn't have. Reinstall's settings restore leaves HelixSR's paths out.
  - App: `Views/HelixSrRowView.cs` (Updates row, notice, setup, Remove), `Services/HelixSrGames.cs` (offered for a game,
    games using it, switch back when files are missing: at Library start-up and when a game's options open, once per
    game per session), options view (choice, FSR 4 exclusion both ways), "Is it working?" with helixsr.log, problem
    report (helixsr.log, setup json, ini; `.bin`/`.pak` refused in `ProblemReport.Save`). Developer option
    "Show HelixSR on this card (testing)", session-only.
  - Tested: `helixtest` harness in the scratchpad (53 checks: cards, list, ini round trips on a copy of Silent Hill 2's
    ini and record, FSR 4 interplay, setup failures with fake releases on a local server) and the real setup on the
    RTX 4070 PC in Claude's sandbox.
  - **Never crash on HelixSR's state** (2026-10-10, after a crash report from the RX 6600 PC whose files came through
    unreadable, so the actual cause wasn't seen): `HelixSr.ReadState` never throws (NotSetUp / SetUp / Incomplete /
    Unreadable with the reason); an unreadable state is never treated as missing files (no switch back); every HelixSR
    entry point in the app (`HelixSrGames`, the Updates row's drawing and buttons, the report) catches everything but
    OutOfMemory; the setup has a final catch-all. Tested: 68 harness checks, and the app started with HelixSR complete,
    half-finished (DLL only + a staging folder), missing, a damaged record, and a file where the folder should be.
  - Silent Hill 2's OptiScaler.ini was put back to its pre-experiment content on 2026-10-10 at the user's request
    (`[Framerate] FramerateLimit` auto → 40, undoing the user's own 2026-10-07 change), so it matches its record
    (`9b10b5a8…`) again; its write time was set back to the record's. The Witcher 3's record (`0b9ffc8f…`) has never
    matched its ini.
  - **Shader test restarted (2026-10-10, RTX 4070 PC only, The Witcher 3 and Resident Evil Requiem):** The Witcher 3's
    OptiScaler.ini has the four recorder values again (`7cfa1ff8…`; back to "auto" gives `a590e925…`). Kit:
    `experiments\upshift_warm\dist\shader_proof_rtx4070`; record: `proof/game-changes.txt` on experiment/shader-warm
    (8cb7264). Requiem: the user installs REFramework and OptiScaler first; Claude then sets the same four values.
  - **Second batch (2026-10-10), "still in testing":** the RX 6600 PC is gone; HelixSR ships labelled so, off by default.
    - `Services/HelixSrSetupSession.cs`: the setup runs app-wide, independent of the page; each Updates page builds its
      own `HelixSrRowView`, which reattaches to the session (the old shared, re-parented row was the likely tab-switch
      crash). A 1 s timer keeps "m:ss so far" counting through the silent step 5. `HelixSrSetup` polls `HasExited`
      and reports "ended without finishing (exit code N), during …" when the process dies without an error line.
    - `Services/RunMarker.cs` (`data\running\<pid>.txt`) + `HelixSrGames.PauseAfterBadExitAsync`/`ResumeAsync`
      (`helixsr-paused.json`): after a bad exit, games set to HelixSR go back to their previous upscaler; the Library's
      InfoBar offers "Turn HelixSR back on". `ui2.ps1 close` kills the app, so it counts as a bad exit; `quit` doesn't.
  - **RE Engine (by engine, 2026-10-10):** `Core/Detection/ReEngineGames.cs` + catalog `reEngine` (`engineFiles`
    = `re_chunk_000.pak` next to the exe, `reFrameworkFiles`, `requiresReFramework` = the wiki's confirmed titles,
    `noWarning` = Monster Hunter Rise). Any RE Engine game without REFramework gets a warning: the firm text for the
    confirmed list, a softer one otherwise, none for noWarning or anti-cheat games. A catalog without the section gives
    the softer text. Title match also accepts the title without its number words (3+ words left). REX (RE Engine's
    successor) has no game yet: re-check engineFiles when the first ships (note in the code). The install dialog's
    first step asks Install anyway/Cancel. Catalog `updated` is now a timestamp (`2026-10-10T18:00Z`).
  - **In-game choice:** `Core/Detection/InGameChoice.cs`; wiki advice → DLSS → FSR 3.1+ → XeSS → FSR, leaving out
    OptiScaler's own added files. Shown in the OptiScaler options panel (and with HelixSR).
  - **Measure:** length 10–1800 s (`AppSettings.MeasureSeconds`), hotkey again stops early (`stop.txt`), Max FPS =
    best whole one-second average (`PresentMonCsv.MaxOneSecondFps`). PresentMon "No download" was the pinned stand-in
    release (v2.6.0 not in the cached list); `ComponentStore.IsDownloadable` accepts it.
  - **Bottleneck details (2026-10-11):** `Core/Measure/FrameStats.cs` (`FrameTiming`: MsCPUBusy/MsCPUWait/MsGPUBusy/
    MsGPUWait/SyncInterval, the default PresentMon 2.6.0 columns from its CsvOutput.cpp; v2 names accepted; generated
    frames left out), `SystemSampler.cs` (PDH, 1 s: GPU Engine utilization, busiest engine type per luid; Processor
    Information total + busiest core; GPU Adapter Memory dedicated peak; `VideoMemory` = display class registry
    `HardwareInformation.qwMemorySize` by ven/dev), `Bottleneck.cs` (`BottleneckRules`: cap/VSync reached ≥95% →
    frame cap; GPU busy ≥90% of the frame → card, ≤75% → processor; fallback counters GPU ≥95% / <80% + core ≥85%;
    frame gen → less certain). Saved on `MeasurementRun` (verdict by name), shown in MeasureView. Live on this PC: all
    counters work unelevated (RTX 4070: 12,282 MB). A WinUI window never calls Present, so PresentMon on Upshift's own
    window records nothing (exit 0, no CSV).
  - **Game page (2026-10-11, fae1288):** `LibraryPage.xaml` is now the Library grid (full width) or a game page (header
    with art, tabs Overview / Upscaling / Files / Performance / History); `ItemClick` opens it, Back/Esc/XButton1 return
    (scroll offset restored). `Helpers/ColumnsPanel` lays cards in columns (no more than visible children ask for; one
    column stacks in document order). `Views/OverviewParts.cs`: `GameNoticesView` (REFramework notice, Battle.net),
    `InUseView`, `LastRunView`, `UserFilesSummaryView`. `Core/Artwork/HeroArt` (Steam `appcache\librarycache\<appid>\…
    \library_hero.jpg`, else CDN, saved to `artwork\hero`); others get the cover decoded at 12 px wide (blur). Sharing:
    `Core/Measure/ResultSharing` (text, CSV), `Core/Services/PcInfo` (no user/PC name, no paths), run `Note`.
  - **Shader pre-build (2026-10-11, 2f2a786), Settings switch `ShaderPrebuild`, off by default:**
    - Native: `src/Upshift.ShaderPrebuild` (two .vcxproj, `$(DefaultPlatformToolset)`, static CRT, Release x64):
      `upshift_rec.asi` (recorder, writer thread; never waits at exit) and `upshift_prebuild.exe` (`--prebuild <exe>
      --dir <gameDir>`, copies itself under the game's name, reads `library\<model>.bin`, prints `card` / `progress` /
      `result built failed seconds threads different` / `error`). `Upshift.App.csproj` builds them with VS MSBuild and
      copies them to `ShaderPrebuild\`; `package.ps1` builds them via vswhere and checks the publish folder.
    - Core `ShaderPrebuild/`: `ShaderLibrary` (merge into one library per card model, `KitUndo`), `ShaderCaches` (test
      tools, the kit's scripts ported; no Intel cache), `PrebuildReport`, `PrebuildRunner`. Data: `%LocalAppData%\Upshift
      \shaderwarm` (same as the kit). App: `Services/ShaderPrebuildGames` (+ `PrebuildSession`), `Views/ShaderPrebuildView`.
    - The old kit's four values (`[Plugins] Path/LoadAsiPlugins`, `[Log] LogToFile/LogLevel`) are undone by learning off
      (`IniSetting.Unrecorded`): on a copy of The Witcher 3's ini this gives exactly `a590e925…`. W3's record hash
      (`0b9ffc8f…`) still won't match: it didn't before the kit either.
    - Tested: recorder → merge → real pre-build of 500 pipelines on the RTX 4070 (0 failed, 0 different), learning on/off
      byte for byte, the card in the app on a throwaway game. Not tested: the recorder inside a real game, Clear on real
      caches, the GitHub build of the native projects.
  - **Test builds:** `build\package.ps1 -TestBuild N` builds `x.y.z-test.N` (notes from `## [x.y.z]`); Velopack sorts
    test.N below x.y.z. `AppUpdates.IsNewer` also treats a release as newer than its test builds.
  - **How the app was tested here:** a stand-in catalog in Claude's data copy (`catalog\remote-catalog.json` with
    `Url` = settings' `CatalogUrl`), whose helixSr entry points at a fake release on `http://127.0.0.1:47312`; throwaway
    games added with "Add a game folder…" from the scratchpad (`uitest\games`, a `D3D12` folder makes them DirectX 12).
    Scripts: scratchpad `uitest\make_fake.py`, `addfolder.ps1`, `setlength.ps1`. Settings and catalog were restored
    afterwards, and the throwaway games, fake HelixSR files and sample measurement were deleted.
  - **test.5 (2026-10-14):**
    - **DLSS 5 build:** official OptiScaler has no Neural Rendering (v0.9.4; PR #1116 open), so the NVIDIA backends now
      use `optiscaler-dlss5` = Skynizz/optiscaler-dlss5 v1.2.1 (GPL-3.0). Catalog component fields: `packageFiles` (only
      OptiScaler.dll, OptiScaler.ini, nvngx.dll_dlssnr.dll are extracted, flattened; INSTALL.bat/install.py/tools never),
      `overlay` (the switch keeps the regular release's other files: `InstallPlan.KeepOldFiles`; Repair takes them from
      the from-release via `ExtraSourceDir`), `replacedBy` (`optiscaler-dlssnr` → `optiscaler-dlss5`; its Updates row
      only shows while a game uses it). `GameUpdates.MoveDlss5BuildAsync` = SwitchBack + SwitchToDlss5 carrying
      `Dlss5.CarriedKeys` that the new ini has (WhitePointSource isn't in it). Dlss5View's "Move to the new DLSS 5 build".
      `OptiScalerInstaller.VersionOfFile` labels files kept from the base release with its version. The fork's own
      installer also sets PreSr/CacheEnabled/CacheInterval (its Quality preset); Upshift leaves the shipped ini's values.
    - **Measure:** `GlobalHotkey` = RegisterHotKey + a WH_KEYBOARD_LL hook (watch only, passed on; a press seen by both
      counts once within 400 ms), so games with raw input/NOHOTKEYS still reach it. "Start in 10 seconds"
      (`Measurement.StartInAsync`, `CountdownUntilUtc`). A failed RegisterHotKey no longer cancels arming.
    - Frame cap: no NumberBox Minimum/Maximum (it clamped empty/0 to 1); `OptiScalerOptions.FrameCapFromBox`
      (empty/≤0 → no cap, 10–1000). The X saves directly. Esc hint: `KeyboardAcceleratorPlacementMode.Hidden` on LibraryPage.
    - Tested: harness 161 checks (real Skynizz zip extraction, Dagherbou → move → overlay → repair → back exact →
      uninstall), hook test (`hooktest`, F13 via SendInput, 7 checks), UI on a throwaway game (frame cap values, move
      button and move with a stand-in user file, switch back, Esc). Not tested: the hook in a real game (RE Requiem), the
      countdown with a real measurement (needs the UAC prompt), the new build in a game.
  - **Remove Upshift from all games (2026-10-14, after test.5):**
    - Core `Install/GameCleanup.cs`: `Find` (games with an active OptiScaler record or an upscaler-files record),
      `WhyNotNow` (running from the game's folders, or a recorded file locked → skip), `Remove` = shader-recorder values
      off (KitUndo/PutBack) → `Uninstall` (RemoveChanged off, ini saved to saved-settings) → `UpscalerFiles.Restore` for
      entries still Upshift's copy (or already the original); a file changed since stays with its backup and record, listed.
      `InstallOperation.RemoveFromGame` + `InstallPlan.InstallRoot`, through `InstallRunner` (and its UAC helper).
      `OptiScalerInstaller.RunningFrom`/`IsLocked` are public now.
    - App `Services/RemoveFromGames.cs` (summary; recorder removed from data when every game finished; driver shader
      cache backup restored). Settings > "Remove Upshift from all games…" (through `GameUpdates.RunExclusiveAsync`).
    - **Uninstaller:** Velopack's uninstall hook has a 30 s limit, so `Program.Uninstalling` only copies the program
      folder to `%TEMP%\Upshift-uninstall-<stamp>` (about 1 s for 166 MB here) and starts that copy with
      `--after-uninstall` (shell start, so it isn't waited for), then returns. The copy asks the games question (Yes by
      default; a 5-minute timeout counts as Yes), shows the summary, asks the data question (No by default), then deletes
      itself (`cmd /c ping … & rmdir`). If the copy can't be made in 18 s, the hook asks only the data question and says
      the games were left. Updates never run the uninstall hook.
    - **Debug-only `UPSHIFT_TEST_DATA`** points the app and the `--after-uninstall` copy at a throwaway data folder.
      **Never run `--after-uninstall`, `--veloapp-uninstall` or the Settings removal on Claude's data copy without it**:
      that library lists the real games (The Witcher 3, Silent Hill 2, RoboCop, Resident Evil Requiem…). On 2026-10-14 a
      stale build ignored the override and the question listed the real games; it was answered No and nothing changed
      (records checked). Always rebuild and check the question's list before answering Yes.
    - Tested: harness 172 checks (two throwaway games: in-use skip, OptiScaler + recorder values + upscaler restore,
      a game-changed file kept, REFramework and saves untouched, run twice), the real hook from the Debug build on
      throwaway data (Yes; one game skipped for a locked file and listed; No to data; temp copy gone), and the Settings
      button on throwaway data. Not tested: a real `Update.exe --uninstall` (no real installer from Claude's shell), games
      in protected folders (UAC helper), a running game detected by process (only a locked file).

  - **FSR 4.1.1b release check (test.7, 2026-10-14):** catalog `fsr411bRelease` (the3rdparty1917/fsr4xyz tag 4.1.1b,
    `FSR_4.1.1b_INT8_with_RDNA2_fix.7z`, 3,456,158 bytes, SHA-256 `66e9a818…69ff` from GitHub's asset digest; the release
    publishes no DLL hash). Settings: "Get FSR 4.1.1b" (Launcher, https only) and the line under it. On import,
    `Core/UserFiles/ReleaseFileCheck.Check` looks for the archive (name, also with " (1)") in the file's folder and two
    above, Downloads, Desktop; size + SHA-256 must match; then hashes the DLL inside in memory (SharpCompress) and compares.
    A confirmed DLL hash is kept in `user-files\release-files.json` (archive hash → DLL hash) for the row's label and
    later picks. Different → warning, kept. **Claude didn't download the archive** (standing rule), so the real DLL hash is
    unknown; tested with a stand-in archive (harness 178 checks).

  - **Frame cap clear (test.8, 2026-10-14):** the X sent FramerateLimit = null, which Configure treats as "put back the
    value from before Upshift's change". Silent Hill 2's ini had 40 with no IniChange for it (from the 1.0.1 settings
    restore), so 40 stayed and the page re-read it. `FrameCapSettings(null)` now writes `0` (`OptiScalerOptions.NoFrameCap`,
    OptiScaler's off value); the change list says "Frame cap turned off" / "Before Upshift's change: 40 fps". The cap is
    stored only in OptiScaler.ini (and its IniChange). Tested on a copy of SH2's real ini and record: harness (the old
    clear left 40; the new one writes 0) and the app (X → 0 and "No cap", after restart too; type 40 → X → 0). The real
    SH2 ini is unchanged (`9b10b5a8…`); the user's own copy still has 40 until they clear it with test.8.

  - **"Did it help?" (test.9, 2026-10-17):** `Core/ShaderPrebuild/StutterComparison.cs` (`StutterReport`: `Label` = the
    first session of the game after a "cache cleared" event is ColdStart, after a "pre-build" event PreBuilt, all else
    Normal; `SessionEnd` = newest write of `alive.txt`/`timing.csv`/`session.txt`; a Measure run overlapping the session is
    attached; `Compare` = latest of each, verdict on builds over 10 ms (or total build ms when the cold start had none),
    "No improvement" said plainly, a note when play times differ more than 2×; `Rows`/`Text`/`Csv`).
    - Recorder `upshift_rec 4`: the writer thread rewrites `alive.txt` (ms since hooks) at most every 30 s, also when
      idle (`wait_for` 30 s), so a killed game's session still has an end.
    - `FrameStats.Spikes` / `MeasurementRun.Spikes`: frames over twice the median frame time (new runs only).
    - App: the card's "Did it help?" section (dark result card = the image), `Helpers/ImageExport` (shared with Measure),
      `ShaderPrebuildGames.Comparison`/`ExportComparisonsAsync`: Export all results writes `<name> - shader pre-build.csv`
      beside the Measure CSV (different columns, so a separate table), only while the feature is on.
    - Tested: harness 196 checks (labels incl. "second session after a clear is Normal", end from the alive mark, Measure
      matching, verdict 97%, missing texts, no user/PC name or paths; the real recorder writes alive.txt), and the app on
      a throwaway data folder (`UPSHIFT_TEST_DATA`, synthetic sessions): the card, Copy as text, Save as image, Export.
      Not tested: a real game session with the new recorder, a real Measure run during a session.
    - The user's real Silent Hill 2 ini changed on 2026-10-15 outside Upshift (`FramerateLimit=auto`, no IniChange); the
      harness's SH2 frame-cap tests now set 40 in their copy first.

- **1.3.0-beta.1 (2026-10-18): public beta**, GitHub pre-release from branch `beta` (tag `v1.3.0-beta.1`). 1.2.0 stays
  the stable release (Latest). **main is untouched** and must stay 1.2.0-compatible until the final 1.3.0.
  - **Channels:** `package.ps1` packs x.y.z-beta.N in Velopack's `beta` channel (`releases.beta.json`, nupkg
    `Upshift.App-<v>-beta-full.nupkg`), notes = the `## [x.y.z]` section after a "Beta: for testing… use <newest stable>"
    line. The workflow uploads `releases.<channel>.json` and publishes betas with `--prerelease --latest=false`; its
    delta download uses `--pre --channel beta` for betas.
  - **Who sees what:** 1.1.0 and 1.2.0 use `GithubSource(prerelease: false)` on channel `win` (and their portable
    "latest" check skips pre-releases), so they never see a beta. A beta (`AppUpdates.IsBeta`) reads channel `beta` with
    pre-releases (later betas) and also `win` with `ExplicitChannel = "win"` (the final release); the higher version
    wins. After the final, it's a stable copy.
  - **Order (SemVer, `Core/Services/SemVer`):** 1.2.0 < 1.3.0-beta.1 < beta.2 < beta.10 < 1.3.0-test.N < 1.3.0. A PC with a
    1.3.0-test.N install doesn't update to a beta (test sorts above beta); it gets the final 1.3.0, or install the beta
    over it by hand.
  - **Catalog:** betas read `catalog.json` on the `beta` branch (`AppSettings.BetaCatalogUrl`, chosen by
    `IsBetaBuild`); stable versions read main. The 1.3 catalog must not reach main while 1.1/1.2 are in use: their DLSS 5
    switch would take Skynizz's zip whole (no `packageFiles`/`overlay`; everything sits under `DLSS5-Optimised\`).
    **Before the final 1.3.0:** decide how main's catalog changes (e.g. keep a 1.2-compatible catalog on main and move
    1.3+ to a new path), and pack the final so betas find it (they also read `win`, so a normal release is enough).
  - Catalog fixes for the beta: commit to `beta`, bump `updated`.
- **After beta.1 (2026-10-18), fixes from the user's SH2 recording (test build 1.3.0-beta.1.test.1):**
  - Cause of the missing Pre-built session: the game was started during the 76 s pre-build. Pre-build events are
    stamped at their end, so the session began "before" it, got the Cold start label, and the 15:31 measurement was in
    the same session. Also the old name-only running check counted Upshift's own pre-build copy (it runs under the
    game's exe name from the data folder), which is why the card said "The game is running" during the pre-build.
  - `ShaderPrebuildGames.RunningByName` (exe + launcher names, skips copies under the data folder; used for drawing,
    re-checked every 3 s by the card) and `RunningProgram` (also `RunningFrom` the game's folders; used just before Clear
    and Pre-build, and every 2 s during a pre-build, which stops if the game starts). `PrebuildSession.Start` refuses.
  - `PrebuildReport.PrebuildRuns` (start = end − seconds from `replays\*.txt`), `ShaderCaches.Clears` (in-use count per
    clear); `StutterReport.Label(…, prebuilds, clears)` sets `Problem` (pre-build overlapped: not compared, a note says
    why) and `Caveat` (partial clear before a Cold start). `StutterComparison.Notes` go into the card, text and CSV.
  - Measure length NumberBox: `SpinButtonPlacementMode.Hidden`.
  - Test builds after a beta: `package.ps1 -TestBuild N` with a beta version gives `x.y.z-beta.M.test.N` (beta channel),
    which sorts between beta.M and beta.M+1.
  - Tested: harness 207 checks (the reported sequence, the clean sequence, a real partial clear with a locked file), and
    the app on throwaway data with a stand-in game process (a renamed ping.exe in the game folder): Pre-build and Clear
    refused at the click right after the game started, the card's buttons following start/stop. Not tested: a pre-build
    stopped because the game starts during it (no learned shaders on the throwaway game), with the real SH2.


- **Simplify (2026-10-18, test build 1.3.0-beta.1.test.2): "a clean manager for OptiScaler and its forks, plus Measure".**
  - **Pre-build shaders removed completely** (Core `ShaderPrebuild/`, native `src/Upshift.ShaderPrebuild`, the view, the
    Settings switch, `AppSettings.ShaderPrebuild`, csproj/package.ps1 native build steps, changelog mentions). Everything
    above about the shader pre-build, the recorder, the test tools and "Did it help?" is history only.
    - What it may have left is cleaned once at start-up: `Core/Install/ShaderLeftovers` (`Loads`, `TurnOff` = Upshift's
      recorded values put back or the old kit's four to "auto", `RemoveData` = moved-aside driver caches back + delete
      `data\shaderwarm`) and `App/Services/ShaderLeftoverCleanup` (after the Library loads; data only deleted when every
      game succeeded). "Remove Upshift from all games" and the uninstaller use the same.
    - Silent Hill 2's OptiScaler.ini had learning on: turned off with Upshift's own put-back on 2026-10-18 (only
      OptiScaler.ini and its record changed; `[Plugins] Path/LoadAsiPlugins` back to auto). The Witcher 3 and RE Requiem
      have no OptiScaler.ini now.
  - **Game page:** tabs Upscaling (default) and Performance; Files and History behind the "Advanced" DropDownButton
    (`ShowTab("files"|"history")`, no tab selected). The Overview is gone: its warnings sit at the top of Upscaling; "Is it
    working?", Dlss5View, "Upscalers in this game" and Suggestions are under the "More options" expander
    (`game.moreOptions`, closed by default). `OptiScalerOptionsView` shows Upscaler, Frame generation and Frame cap;
    the rest goes to `MoreContent` (hosted in `MoreOptionsHost`). `InUseView`/`LastRunView` deleted.
  - **Text:** `Helpers/Hints` — a note of 12 words or fewer is shown; longer shows its first sentence (if short) or
    "Details", with "ⓘ" and the full text as tooltip and automation name. All views' `Subtle(...)` and
    `CardPart.Text(subtle: true)` use it. "Which one should I pick?" is a "?" link.
  - **Colour:** one accent; chips are neutral grey for every vendor (`Ui.VendorColors`); success InfoBars are
    Informational; yellow only for real warnings.
  - Library header line: "Better upscaling in any game. One click, undo anytime."

- **1.3.0 (2026-10-18): stable release**, tag `v1.3.0` from main (main fast-forwarded to the release commit), from the
  simplified beta.2 code the user verified. 1.2.0 copies get it through the `win` channel; betas through their `win` check.
  - **Catalog split:** 1.3+ embeds and reads `src/Upshift.Core/Catalog/catalog.v2.json` (embedded under the logical name
    `catalog.json`; online at main/…/catalog.v2.json, betas at beta/…/catalog.v2.json). `src/Upshift.Core/Catalog/catalog.json`
    is **frozen at 1.2.0's content** for 1.1.0 and 1.2.0, which read it from main: never edit it. Catalog changes go in
    `catalog.v2.json` (bump its `updated`).

- **1.4.0 (2026-10-20), test build 1.4.0-test.1, not released.** Branch `feature/1.4` (from feature/helixsr = main + nothing).
  - **SCSKiller (companion tool):** `App/Services/ScsKiller.cs` (`Find`: `AppSettings.ScsKillerPath` when it exists, else
    `%LOCALAPPDATA%\SCSKiller\SCSKiller.exe` when that folder exists; `Open`: shell start only), `Views/ScsKillerView.cs`
    (Performance tab, column 1: "Get SCSKiller" → github.com/BlueHeisenberg/SCSKiller/releases, or "Open SCSKiller"),
    Settings "SCSKiller" section (Select SCSKiller.exe… / Clear). Never read, change, bundle or download its files.
  - **Official FSR 4.1 (AMD Adrenalin 26.10.1):** `Core/Hardware/AmdOfficialFsr4.cs` (covered: RDNA 2, RDNA 3.5
    integrated, "Radeon integrated" with a "Ryzen AI" processor, Ryzen Z2 / Z2 Extreme by processor name; not Z2 Go, Z1,
    RX 5000, 680M/780M), `Core/Hardware/DriverDetails.cs` (display class registry: DriverVersion, DriverDate,
    RadeonSoftwareVersion; `PublishedVersion`, `CompareVersions`), `AppServices.OfficialFsr4`. Ready → FSR 4 section
    prefers built-in, file sources only while in use, the upscaler guide note is replaced in code (not the catalog: 1.3.0
    reads catalog.v2.json too), `HelixSr.ForCard(..., official)` says "Not needed". Too old/unknown → "Update your AMD
    driver to 26.10.1 for official FSR 4.1". The source picker sits in an "Advanced: modified FSR 4 files" expander;
    Settings moved the 4.0.2c/4.1.1b rows into an Advanced expander (`settings.advancedFiles`). Developer option
    "Pretend AMD driver" (`AppServices.PretendAmdDriver`, session-only).
  - **Driver check:** `Core/Hardware/DriverCheck.cs` + catalog `driverChecks` (NVIDIA: geforce.com AjaxDriverService JSON,
    psid 127/pfid 1015; AMD: release notes pages `RN-RAD-WIN-{yy-m-p}.html`, probed from this month back; Intel: download
    page + version pattern, **403 to scripts here**). Record `data\driver-check.json` (once a day, also after a failure),
    log `logs\driver-check.log`. `App/Services/DriverUpdates.cs`; sidebar line "Newer driver available (version X)" +
    "Release notes" (https only). Never downloads drivers.
  - **This PC:** the sidebar's card box is a button → ContentDialog (`PcInfo.Lines()/Text()`, plus `DriverDate`,
    `Displays`), Copy as text. `MeasureView.Pc()` now uses `DriverUpdates.ThisPc()` (AMD shows the Adrenalin version).
  - Tested: harness 181 checks (section 19: coverage, driver compare, live NVIDIA 617.42 and AMD 26.10.1 lookups, Intel
    403 logged, once-a-day record, failure path, This PC text without user/PC name or paths); the app on throwaway data:
    sidebar line, This PC + Copy as text, Performance tab both button states (a stand-in exe started), Settings sections,
    FSR 4 section on a throwaway game with a pretend RX 6600 at 26.9.1 and 26.10.1. Not tested: a real RX 6000 / Z2 with the
    new driver, the Advanced source picker with a file added, Intel's lookup.
  - Silent Hill 2 has no OptiScaler now (seen 2026-10-20; the user removed it). The harness falls back to its saved copy
    (`helixtest\game0`).

- **1.4.0 released (2026-10-20)** as the stable release at the user's request (tag v1.4.0, main = 5fecb11).
- **1.5.0 (2026-10-22), test build 1.5.0-test.1, not released.** Branch `feature/1.4` continued.
  - **Overlay while measuring:** `Core/Measure/LiveFrames.cs` (tails PresentMon's CSV with FileShare.ReadWrite, keeps an
    unfinished line, the game's busiest swap chain only; last-second FPS, 1% low from a 0.1 ms histogram (matches
    `PresentMonCsv.Read`), last-10-frames frame time, `IsExclusive` = PresentMode "Hardware: Legacy …"),
    `App/Services/MeasureOverlay.cs` (Win32 layered popup on its own thread: WS_EX_LAYERED|TRANSPARENT|TOPMOST|TOOLWINDOW|
    NOACTIVATE, alpha 220, HTTRANSPARENT, GDI text, per-monitor DPI, on the game window's monitor; `ExclusiveFullscreenNow`
    = SHQueryUserNotificationState 3). `Measurement.StartOverlay/StopOverlay` (250 ms loop; exclusive → no overlay and
    `NoticeOnce` per game via `AppSettings.OverlayNoticeShown`). `GlobalHotkey.TryRegister(vk, shift)`: the hook compares
    GetAsyncKeyState(Shift), so F10 and Shift+F10 never trigger each other. Settings `MeasureOverlay` (on by default),
    `OverlayCorner` (TopRight). MeasureView: switch + corner under the Measure button, "Works in any game, with or without
    OptiScaler." Debug-only `Upshift.exe --overlay-test <corner> <csv> [seconds]` (pid 4242 in the CSV).
  - **CapFrameX:** added in 1.5.0, **removed in 1.6.0** (the user's call): `Services/CapFrameX.cs` deleted,
    `Views/CompanionToolView.cs` is SCSKiller only again.
  - Tested: harness 189 (section 20: cut lines, pid/swap-chain filter, FPS, 1% low vs the saved result, exclusive modes),
    `hooktest` 9 (Shift+F13 vs F13), the overlay via `--overlay-test` with a script writing a fake capture (top right and
    bottom left: exstyle 0x080800A8, never foreground, clicks pass through, live figures drawn), the Performance tab and
    saved settings on throwaway data. Not tested: a real measurement with the overlay, exclusive fullscreen, CapFrameX installed.
- **1.5.0-test.2 (2026-10-23): OptiScaler test builds and the FSR 4 model.**
  - **Source (checked 2026-10-23):** optiscaler/OptiScaler's "Nightly Builds" release (tag `nightly`) has no files; its text
    says nightlies are at **optiscaler/OptiScaler-nightly** (same org): one pre-release a day, tag `nightly-yyyymmdd`, one
    `OptiScaler_v10.0.0-pre1_<date>.7z` with a SHA-256 digest. v10: bundled DLLs under `OptiScaler\` (+ D3D12_OptiScaler,
    Streamlined_fetcher_windows.bat), fakenvapi integrated, `[FSR] Fsr4ForceEnableInt8`/`Fsr4Update` gone, `Fsr4GpuSupport`
    (0 none, 1 FP8, 2 INT8, 3 INT8-2, 4 INT8 Lite) and `Fsr4Model` (0 FP8, 1 INT8, 2 INT8 RDNA2, 3 INT8 Lite; auto = best;
    "only for FSR 4.1.1 and newer"; RDNA2/Lite "only in the Vulkan driver FSR (amdvkffx64)") added. 0.9.4 has neither.
  - Catalog `testBuilds` (not `components`, so 1.3/1.4 copies never show it): `optiscaler-nightly`, `testBuildOf`
    "optiscaler". `UpdateChecker`: test builds' target = newest (Beta); their repo is only asked while
    `AppSettings.OptiScalerTestBuilds` is on. `AppServices.Updates` gets Components + TestBuilds.
  - `GameUpdates`: `ComponentFor` also finds test builds; `UpdateAsync(…, to:)` updates into another component;
    `InstallTestBuildAsync`; `BackToStableAsync` = Undo when the last update came from the stable tag (exact), else an
    update to it; `VersionText` ("Test build (23 Oct 2026)", `OptiScalerOptions.TestBuildLabel`). Updates page:
    `TestBuildBlock` inside the OptiScaler row (game picker + Install, a Back-to-stable button per game on a test build).
  - `OptiScalerOptions.ForIni`: settings in the installed ini's shape (Fsr4ForceEnableInt8 true ↔ Fsr4GpuSupport 2;
    Fsr4Update/Fsr4Model dropped where absent), applied in Configure (before the unknown-key check) and ApplyIni; the
    update's MergeIni carries a user's INT8 across the rename both ways and records it. `Fsr4InUse` also reads
    Fsr4GpuSupport=2. FSR 4 model picker (`Fsr4ModelPicker`) only when the ini has `Fsr4Model`.
  - Tested: harness 204 (section 21 with the real nightly: install 0.9.4 → INT8 → update to nightly (layout, settings,
    INT8 → Fsr4GpuSupport=2) → model 2 → Auto → FSR 4 off/on → Undo exact → update path back (no leftovers, INT8 back as
    Fsr4ForceEnableInt8) → nightly → uninstall leaves only the game's files); the app on throwaway data: switch, Updates
    block, Install test build (real download), the model picker, Back to stable (exact undo). `helixtest extract <7z> <dir>`
    unpacks archives. Not tested: AMD hardware, a real game on a test build.

- **1.5.0 released (2026-10-23)** as the stable release at the user's request (tag v1.5.0, main = dd79ddc).
- **1.6.0 (2026-10-24), test build 1.6.0-test.1, not released: "Show overlay".** The separate switch, `LiveOverlay` and the
  take-over were **removed in test.5** (see below); what follows about them is history only. The graph and the overlay fix stay.
  - `App/Services/LiveOverlay.cs` (states Off / Preparing / WaitingForGame / Running): `Measurement.PresentMonAsync` (shared
    download + Intel signature), `Measurement.StartHelperAsync` (shared UAC helper start), `MeasureJob.Live` (helper and
    `PresentMonRunner.Run(…, live: true)`: no `--timed`, `--terminate_on_proc_exit`, session `UpshiftOverlay` so measuring's
    `UpshiftMeasure --stop_existing_session` never kills it). Waits for `Measurement.FindGame`, then captures; ends when the
    switch goes off, the game exits, or Upshift closes (`MainWindow.Closed` → `Stop` → `PresentMonRunner.StopLiveSession`
    for direct captures; the helper sees cancel/parent gone). Its folder is deleted; `LiveOverlay.CleanLeftovers` (start-up)
    removes `data\measure\*` folders unwritten for an hour. A game without ExePath/LaunchExePath gets a message instead of
    waiting forever. Measuring another game stops it first.
  - **Handover:** `Measurement.ArmAsync` with `LiveOverlay.ActiveFor(game)` → `_viaLive` (no PresentMon, no prompt);
    `RecordFromLiveAsync` = `LiveOverlay.BeginRecording` (file offset; the overlay shows the dot, time left and a
    `LiveFrames(csv, pid, startAt)` for the recording only) … `EndRecording` → `LiveFrames.Slice(csv, from, to, job.CsvFile)`
    (header + whole lines between) → the usual `PresentMonCsv.Read`.
  - Overlay: `MeasureOverlay` is 118 px high with a frame-time graph (`LiveSnapshot.Graph` = last ~5 s; x = time, top =
    max(33 ms, 2× median, max×1.1), median line), `Update(…, graph, recording)` (no dot when live), `Follow(window)`.
    **Fix (also in 1.5.0):** Dispose cleared `_hwnd` before the window thread's `DestroyWindow(_hwnd)`, so the measuring
    overlay stayed on screen until Upshift closed; now `DestroyWindow(msg.hwnd)`.
  - Not hidden from capture (no SetWindowDisplayAffinity). Windows' `Process.MainWindowHandle` for Upshift can be the
    overlay while it shows (UI scripts: find `WinUIDesktopWin32WindowClass` and post WM_CLOSE to it; `ui2.ps1` does now).
  - MeasureView: "Show overlay" switch (session-only) + "Show overlay while measuring" + corner (always enabled), the
    overlay's message, and the recording hint in full.
  - **Debug-only `UPSHIFT_TEST_PRESENTMON`**: a stand-in PresentMon (scratchpad `fakepm`, writes rows for `--process_id`,
    honours `--timed`, `--terminate_on_proc_exit`, `--terminate_existing_session`), used directly (no helper, no prompt).
    The scan skips exes named like "overlay" (GameOverlayUI): stand-in games need another name (`Frame Lab`).
  - Tested: harness 211 (section 22: graph window, take-over offset mid-line, slices, live/measuring args and stops with the
    stand-in); the app on throwaway data with the stand-ins: switch → waits → overlay with graph; measuring takes over (one
    PresentMon, dot + time left, result saved, back to Live); switch off / game closed / Upshift closed → overlay and
    PresentMon gone; a plain measurement's overlay gone afterwards. Not tested: real PresentMon (UAC) and a real game,
    exclusive fullscreen.
  - **This PC now has an AMD Radeon RX 9070 XT** (Adrenalin 26.10.1; seen 2026-10-24) plus Intel UHD 730.
  - **Measure's card choice (fixed 2026-10-24):** the VRAM peak read 0 MB because `SystemSampler.Stop` reported the
    *busiest* adapter, and here the monitors/desktop run on the Intel UHD 730 (LUID `c81a`, DWM's engine use), which has
    no dedicated memory in use; the RX 9070 XT (`cd30`) idled. AMD's counters were fine (its Dedicated Usage reads
    normally). Now `SystemSampler.Start(gameProcessId)` adds up the game's own `pid_N_` engine use per LUID, and
    `Stop(total, vendorId, deviceId)` picks: the adapter the game used most → the detected card's adapter
    (`SystemSampler.AdapterLuid`, DXGI EnumAdapters1/GetDesc1 by PCI ids) → the busiest (old rule). GPU % follows the same
    card. Single-card PCs (the RTX 4070) behave as before. Tested: scratchpad `vramtest` (D3D11 load on the RX 9070 XT:
    1,104 MB peak, 34% GPU; idle: 64 MB on the detected card; a pid on the iGPU reports the iGPU), harness 212/212.
    Not tested: a real game measurement on the AMD card.

- **1.6.0-test.2 (2026-10-24): "Updates for this game".** Cause of the "DLSS-only" game page: since the simplification,
  FSR/XeSS (per-file) updates were only in the collapsed "Upscaler files (advanced)" expander on the Files tab (behind
  Advanced); the Upscaling tab kept only the DLSS InfoBar. Detection was fine. `Views/GameUpdatesView.cs` (CardPart)
  replaces that InfoBar: one line per family with updatable files (`GameCardViewModel.FileItems`, `CanUpdate`), "Update
  <family>" and "Update all" → `LibraryViewModel.UpdateUpscalerFilesAsync`. Order `OrderFor(vendor)`: AMD FSR/XeSS/DLSS,
  Intel XeSS/FSR/DLSS, else DLSS/XeSS/FSR, by `AppServices.EffectiveGpu` (rebuilt on EffectiveGpuChanged and on Loaded).
  DLSS on AMD/Intel: "Only used through OptiScaler"; on NVIDIA `UpscalerFileText.DlssUnlockLine`. FSR on AMD: "Lets AMD's
  driver upgrade this game to FSR 4." `HasDlssBar`/`DlssBarText`/`DlssBar()`/`UpdateDlss_Click` removed. Tested: RE Requiem
  page on throwaway data with the real RX 9070 XT and pretend RTX 4070 / Arc B580 (orders and notes); the buttons were not
  pressed on that (non-test) game; they use the same update path as the Files tab's.

- **1.6.0-test.3 (2026-10-25): "Allow AMD's FSR 4 upgrade".**
  - From AMD's ADL SDK docs (GPUOpen display-library `Public-Documents/html/group__APPPROFILESAPI.html`, fetched
    2026-10-25): `Core/Hardware/AdlProfiles.cs` loads the driver's `atiadlxx.dll` (NativeLibrary, nothing bundled):
    `ADL2_Main_Control_Create(malloc, 1, out ctx)`, `ProfileApplicationX2_Assign(ctx, file, path, version "", title, area,
    profile)` (docs: "If area exists, then override use record, otherwise create a new use record"), `RemoveApplication(ctx,
    file, path, "", area)`, `ProfileOfAnApplicationX2_Search` (read: does the exe have an area record), `Profile_Exist`,
    `System_Reload` after writes. Works unelevated here.
  - `Core/Hardware/AmdFsr4Upgrade.cs`: area `FSROVR`, profile `FsrOvrWhitelistProfile` (exists in Adrenalin 26.10.1 on this
    PC). Offer: RDNA 4 always; RDNA 3 / RDNA 2 (not integrated) with Adrenalin ≥ 26.10.1 (testing), else NeedsDriver; only
    D3D12 games with their own `amd_fidelityfx_dx12.dll` / `amd_fidelityfx_upscaler_dx12.dll` (OptiScaler's added copies
    excluded). Record `data\amd-fsr4-upgrade.json` (game, exe file name + folder); `Allow`/`Remove` only remove what
    Upshift added.
  - `Views/AmdFsr4UpgradeView.cs` on the Upscaling tab (after GameUpdatesView): switch "(testing)" on RX 6000/7000, driver
    line, anti-cheat (`UpscalerFiles.AntiCheatNote`) / Battle.net warning, the hint, "Already allowed in AMD's driver."
    when the driver lists the exe and Upshift didn't (shown on, disabled; Silent Hill 2's exe is in that state here),
    pretend card = preview only. History entries via `AppServices.History`. `RemoveFromGames.RunAsync` takes every
    recorded game off the list; the uninstaller's question and Settings' removal list them too.
  - Tested: harness 221 (section 23: offers, records, ADL read-only), `helixtest adlwrite` with the user's OK (a made-up
    `C:\UpshiftAdlTest\UpshiftAdlTest.exe`: not listed → Allow → listed + recorded → Remove → not listed, no record; SH2's
    entry untouched), the app on throwaway data (RE Requiem: off, offered; SH2: already allowed). Not tested: FSR 4 actually
    running in a game afterwards, RX 7000/6000.
  - test.4: the hint is "Then pick FSR in the game's graphics menu. This needs 'AMD FSR Upscaling' turned on in AMD Adrenalin >
    Gaming > Graphics…" (`AmdFsr4UpgradeView.Hint`).

- **1.6.0-test.5 (2026-10-25): the overlay fixed from the user's SH2 run (RX 9070 XT, borderless).**
  - **Cause of "Waiting for frames…"** (also in released 1.5.0): real PresentMon opens `--output_file` with no read sharing
    (checked: "being used by another process" while it writes), so `LiveFrames` saw nothing and the take-over's slice
    failed. `PresentMonRunner.Run` now passes `--output_stdout` and writes `frames.csv` itself (FileShare.ReadWrite|Delete,
    each line flushed; after exit `WaitForExit()` drains the last lines). PresentMon 2.6.0 sends stdout in batches about
    every 250 ms; its warnings go to stderr only (ErrorText). The stand-in `fakepm` now locks an `--output_file` like the
    real one, writes `--output_stdout`, and puts its args in `fakepm.args` in the working folder.
  - **False "Overlay needs borderless…"**: `SHQueryUserNotificationState` (QUNS 3) is no longer used (it fires in
    borderless). Only PresentMon's PresentMode counts: `LiveFrames.ExclusiveFrames` (30) "Hardware: Legacy …" frames in a row.
  - **One switch**: "Show overlay while measuring". `LiveOverlay`, `MeasureJob.Live`, the `UpshiftOverlay` session,
    `LiveFrames.Slice`/`startAt` and the take-over are removed. `Measurement.CleanLeftovers` (start-up) keeps removing
    `data\measure\*` folders unwritten for an hour.
  - **Paths in messages**: `ProblemReport.HidePaths` (a quoted full path → its file name, then `Scrub`) via
    `Helpers.ScreenText.Clean`, on every `ex.Message` shown in the window and on all of Measurement's messages (log lines
    keep full text).
  - **This account is in Performance Log Users**, so PresentMon runs here without the UAC helper. Real stand-in game:
    scratchpad `present\FrameLabGame.exe` (D3D11 window, vsync, `<seconds>` argument).
  - Tested: harness 228 (section 22 with the stand-in; section 24 with the real PresentMon: FPS read while it writes, the
    file opens for reading, an early stop keeps a complete file, the file deletes right after); the app on throwaway data
    with the real PresentMon and FrameLabGame: overlay with live FPS/1% low/graph, 20 s result saved, no fullscreen notice,
    overlay, PresentMon and work folder gone afterwards. Not tested: a real game, the UAC helper route, exclusive fullscreen.
  - Harness section 24 depends on `FrameLabGame.exe` presenting; covered by other windows it stops after a few frames, so
    its checks only need some frames, and compare the file's rows with what the overlay read (always equal so far).

- **1.6.0-test.6 (2026-10-25): from the user's SH2 crash testing (RX 9070 XT, OptiScaler 0.9.4).** The game's own FSR 3.1
  option crashed every time (inside OptiScaler's dxgi.dll with spoofing on; without OptiScaler a GPU hang 887A0006);
  DLSS/XeSS/TSR worked. Working: game on XeSS → install → DLSS in game (OptiScaler outputs FSR 4). Not Upshift's fault;
  **spoofing defaults stay as they are.**
  - **Per-game notes:** catalog.v2.json `gameNotes` (`Catalog.GameNote`: `titles`, `exeNames` (when given, the only match),
    `vendors` amd/nvidia/intel, `before`, `after`, `inGamePick`, `notes`), `Core/Detection/GameNotes.For(game, vendor, notes)`
    by `AppServices.EffectiveGpu?.Vendor`. Before: "Do this first" dialog first in `Install_Click`. After: InfoBar "For this
    game on AMD cards" in `GameNoticesView` (top of Upscaling; the Overview tab no longer exists) when `IsInstalledByUs`.
    `inGamePick` beats the wiki in `OptiScalerOptionsView.InGamePick`; `InGameChoice.Line(pick, source, helixSr)` takes the
    source text. Silent Hill 2 = exe `SHProto-Win64-Shipping.exe`, AMD. Catalog `updated` 2026-10-25T18:00Z.
  - **Removal warning** `GameNotes.RemoveWarning` on AMD/Intel (`WarnBeforeRemoving`): game uninstall dialogs, Settings'
    "Remove Upshift from all games", the uninstaller's games question (`Program.PrimaryVendor`, GpuDetector directly).
  - **Reinstall keeps edits:** `SavedSettings.Edits(saved, fresh, oldDefaults)` → Restorable / NotKept (keys the new ini lacks,
    HelixSR paths); `ValuesToRestore` = its Restorable. Install logs and reports NotKept ("Not kept, because this version has
    no such setting: …"). The install dialog's warning InfoBar names what won't be kept (all edits when Restore is unticked),
    leaving out `OptiScalerLog.LogSettings(true)` values every install sets. "Edits" = differs from the fresh default and
    from the old version's default (when that version is still downloaded).
  - Tested: harness 239 (section 25: matching by exe/vendor/title, the line, Edits, a real install restoring an edit and
    reporting a missing key), the app on throwaway data with a stand-in folder named like SH2's exe: Do this first, the after
    note, "choose DLSS", the removal warning, uninstall → reinstall dialog warnings (ticked/unticked) → edit restored. The
    real SH2 folder wasn't touched.

- **1.6.0-test.7 (2026-10-31): the overlay redesign** (the user's spec; the mockup `overlay-mockup.png` was never attached
  and isn't on disk, so it follows the written spec).
  - **Capture from arming:** `MeasureJob.Continuous` / `PresentMonRunner.Run(…, continuous)` (`--terminate_on_proc_exit`,
    no deadline). `Measurement.WatchForGameAsync` starts it when `FindGame` finds the game (`StartCaptureAsync`: direct Run
    or the helper's start.txt + `WaitForHelperAsync`), so Ready has live figures; it Finishes when the game closes while
    armed, or after 30 minutes. `StartAsync` marks `_recordFrom` (file offset), waits for the time/stop/game exit, +600 ms
    for PresentMon's batches, then `StopCapture` and `LiveFrames.Slice(from, to)` → `PresentMonCsv.Read`. `LiveFrames`
    has `startAt`/`Slice` again, plus `AverageFps`, `Low01Fps`, `MaxFps` (whole-second rule), `LatencyMs` (MsPCLatency,
    else MsAllInputToPhotonLatency, numeric values over ~5 s), `GpuBusyMs`/`GpuWaitMs`, `Length(csv)`.
  - `Core/Measure/OverlayModel.cs`: `OverlayPhase`, `LiveLoad`, `OverlayItems` (keys, defaults fps/average/low1/graph/
    progress, `Normalize`, `Tile`, `Build` → `OverlayFrame`). `SystemSampler.Now(cardLuid)` = the last sample's GPU %, CPU
    %, video memory in use (game's card first).
  - `App/Services/OverlayRenderer.cs`: GDI into a 32-bit DIB, then per-pixel alpha (`Finish`: the four background fill
    colours get the opacity, everything else solid, rounded corners with distance AA, a 32% light border), premultiplied.
    Full 324 px wide (tiles 3 per row, labels end in "…"), Minimal 228 px one line. Segoe UI digits are all one width
    (checked: 21.56 px regular, 23.01 bold at 40 px). `MeasureOverlay` now uses UpdateLayeredWindow (`Update(frame)`,
    `Restyle`, `Fade`); the Result frame shows 8 s, then 8 fade steps.
  - Settings: `OverlayStyle` ("Full"/"Minimal"), `OverlayOpacity` (70, 30–100), `OverlayItems` (null = defaults);
    `Views/OverlaySettingsView.cs` under Measure performance (switch, style, corner, opacity with %, checkboxes, preview with
    Ready/Recording/Result). The Performance tab keeps the switch and "Choose what it shows" (opens Settings).
  - Notice text: "Use borderless or windowed mode to see the overlay. Measuring still works."
  - Tested: harness 253 (section 26: figures vs the saved rules, latency/busy null without columns, the recording window =
    slice, items/defaults/normalize, Ready/Recording/Result frames, minimal, continuous stand-in capture); `--overlay-test`
    states; Settings preview (all items, Minimal); a real 20 s measurement with the real PresentMon and FrameLabGame on
    throwaway data (Ready before F10 with live FPS, Recording, Result 8 s then gone, result saved, no PresentMon or folder
    left). Not tested: the helper (UAC) route, a real game, exclusive fullscreen, a high-DPI screen.
  - The scratchpad was pruned on 2026-10-26 between sessions (`helixtest\game0`, `uitest\games`, the old writer). The
    harness now rebuilds `game0` from a fresh 0.9.4 install with a hand edit when missing (SH2 has no OptiScaler now), and
    reads the fixture's record hash instead of SH2's `9b10b5a8…`. New fake capture writer: scratchpad `ov\writer.py`;
    `ov\states.ps1`, `ov\timeline.ps1`.

- **1.6.0-test.8 (2026-10-31): the mockup, batch install, menu key, OptiPatcher.** The user sent `overlay-mockup.png` (saved as
  the conversation's image only; not in the repo).
  - **Overlay to the mockup** (`OverlayRenderer`, 300 px): header "UPSHIFT · MEASURE"/"· RESULT" in spaced small caps
    (`SetTextCharacterExtra`) with the state ("READY"/"RECORDING"/"SAVED") and its dot; Ready = big FPS + "FPS live",
    "Press [F10] to start · 60 s" (key cap), GPU (teal) and CPU (blue) bars from `LiveLoad` (no tiles, as in the mockup);
    Recording = big FPS, the line without a box, tiles with uppercase labels and one-decimal rates (`OverlayItems.Rate`;
    frame time's label is "Frame"), progress bar, "0:37 / 1:00" and "[F10] stop & keep"; Result = Average/1% low/Max tiles,
    a teal-edged verdict box (title + `Bottleneck.Advice`'s first sentence), "1:00 measured" and "Hides in N s" (the loop
    counts 8→1). Minimal = a pill sized to its text. `OverlayFrame` is a record now (KeyName, LengthText, GpuPercent,
    CpuPercent, VerdictAdvice, HidesIn); `OverlayItems.Length` ("60 s" / "5:00").
  - **Batch install:** Library header "Select" ToggleButton (GridView Multiple, no item click) + "Install OptiScaler on N
    games". `LibraryPage.BatchInstall_Click`: `WhyNotInstallable` skips (installed, anti-cheat, no folder, 32-bit), one
    dialog with Games / Do this first / Check first (REFramework, Battle.net) / Skipped + "Also add OptiPatcher", then per
    game `OptiScalerInstaller.Preview` blockers → skip, `InstallOptiScalerAsync` with the suggested settings and
    `RestoreSourceFor(card, target).ToRestore(true, true)` (shared with the single dialog), summary with every skip.
  - **Menu key:** `Core/Install/OptiScalerMenuKey` (ShortcutKey: auto/missing → Insert, -1 → none; Alt+Insert first for
    layouts with primary language 0x04/0x11/0x12) from 0.9.4's menu_common.cpp and README (issue #484: Alt+Insert is a
    reported workaround when the menu closes at once, "alternate keyboard layouts"; OptiScaler has no Alt+Insert code, so
    it isn't for keyboards without Insert). `GameCardViewModel.MenuKeyText` under Play (`GlobalHotkey.LayoutLanguage`).
  - **OptiPatcher:** catalog.v2.json `addons` (not components: 1.3–1.5 never see it) → `optipatcher`, optiscaler/OptiPatcher
    (MIT) v0.42, `OptiPatcher_v0.42.asi`, `pinnedSha256` 2a6e033a… (GitHub digest). `CatalogComponent.PinnedSha256` is
    checked by `ComponentStore` on the pinned version (besides GitHub's digest); `.asi` assets are kept as one file.
    `Core/Install/OptiPatcher` (RelativePath: `plugins\OptiPatcher.asi`, or `OptiScaler\plugins\…` for the v10 layout,
    per 0.9.4's dllmain.cpp: PluginPath = OptiDllPath\plugins, OptiDllPath "." = exe folder; `Settings(on)` = [Plugins]
    LoadAsiPlugins). Added/removed through Configure: AddFile now creates missing subfolders and records them in
    `CreatedFolders`; after a RemoveFile commits, the file's created folder goes when empty. `LibraryViewModel.Add/
    RemoveOptiPatcherAsync`; install dialog tick box; "OptiPatcher" switch in More options. Catalog `updated` 2026-10-31T18:00Z.
  - Tested: harness 267 (section 27: real download at the pinned hash, a wrong pin refused, add/off/uninstall exact, v10
    path, menu key lines, mockup texts); the app on throwaway data: preview in all states and Minimal, the real overlay via
    `--overlay-test`, batch install on Frame Lab + SH2 Stand-in + AC Stand-in (anti-cheat, skipped) with OptiPatcher (SH2
    stand-in's saved edit restored), the menu key under Play, OptiPatcher off from the options. Not tested: OptiPatcher in a
    real game, batch installs through the UAC helper, the menu-key text on a CJK layout in the app.
  - **Download rule (the user's, 2026-10-31):** open-licensed components (OptiScaler, fakenvapi, OptiPatcher, HelixSR,
    AMD-NR) come only from the author's own GitHub release at a pinned hash. NVIDIA files and modified AMD/NVIDIA files
    (the DLSS 5 file, FSR 4.1.1b, dlssg_for_sm86) are always user-supplied: never download them.

- **1.6.0 released (2026-11-01)** at the user's "go", from test.8's code plus the changelog (tag v1.6.0, main = 1f8aa91,
  fast-forwarded from dd79ddc; `feature/1.4` was pushed too, same commit). CHANGELOG 1.6.0 rewritten as short New / Fixes
  lines. Left out: the README/screenshot rewrite (unapproved draft, kept in `git stash` "README and screenshots draft").
  Harness 267/267 and a local Release package before tagging.

- **1.7.0-test.1 (2026-11-11), not released: FSR 4 model, FSR SDK 2.4, official DLSS 5, 4.1.1b retired.** Branch `feature/1.4`.
  - **Official DLSS 5:** catalog.v2.json `officialDlss5.titles` (NBA 2K27, Hogwarts Legacy, War Thunder, Where Winds Meet; matched by
    `WikiMatcher.Key`). `Dlss5.HasOfficial`; on NVIDIA `Dlss5Status.OfficialInGame` + blocker `Dlss5.OfficialText`; Dlss5View shows only
    that line (a game already switched keeps its switch-back). AMD-NR isn't blocked.
  - **FSR SDK 2.4 (FidelityFX v2.4.0, 2026-10-28):** upscalerFiles now has v2.4.0's signedbin DLLs for DX12 (loader 2.3.0.4555,
    upscaler 4.1.2.4555, frame generation 4.0.2.4555) and Vulkan (loader_vk 1.0.2.4555, upscaler_vk 4.1.2.4555,
    framegeneration_vk 4.0.2.4555), all AMD-signed; the v2.3.0 lines are gone. Fingerprints/UpscalerList know the `_vk` names.
    The v10 nightly already ships the 2.4 Vulkan DLLs.
  - **4.1.1b retired:** not in Settings' user files, not offered in the FSR 4 source picker unless a game uses it ("Your 4.1.1b file
    (no longer offered)"); overrides keep working until switched. `fsr411bRelease` stays in the catalog for older app versions.
  - **FSR 4 model:** `Core/Install/Fsr4Models.cs` (`[FSR] Fsr4Model` from the v10.0.0-pre1 nightly's own ini: 0 FP8, 1 INT8, 2 INT8 RDNA2,
    3 INT8 Lite, auto = best the GPU supports; Lite/RDNA2 only in the Vulkan driver FSR). Offered: Auto always; Full on RDNA 4 (FP8, or
    INT8 when Fsr4GpuSupport limits to INT8) and RDNA 3/3.5 (INT8); Lite only on AMD in Vulkan games; nothing else (RDNA 2 DX12 = Auto
    only). Shown on the Upscaling tab when the upscaler is FSR 4 (`IsUpscaler`: fsr31/fsr31_12 + UpscalerIndex 0); without the key (0.9.4)
    only "Needs a newer OptiScaler". The hint shows only when Lite is offered. Card/header `Fsr4Text` ends "· Lite model". Settings
    `Fsr4ModelDefault` → `Fsr4Models.ForNewInstall` (restored settings win on reinstall). `GameUpdates.UndoAsync` writes the game's model
    back after Undo when the restored ini has the key. Old `OptiScalerOptions.Fsr4Models`/`Fsr4ModelPicker` removed.
  - Tested: new harness `t9` in this session's scratchpad (83 checks: official list, model rules, all six 2.4 downloads with AMD signature
    and hash vs the repo copies, dx12 4.1.1/4.0.1 → 2.4 update and exact restore, Vulkan rules by version, model through 0.9.4 →
    nightly → nightly copy → undo → reinstall, another game untouched, a 4.1.1b override still recognised and removable); the app on
    throwaway data (`UPSHIFT_TEST_DATA`, real RX 9070 XT): FSR 4 → Auto/Full in a DX12 game, ini written, card "FSR 4 · Auto model", 0.9.4
    game "Needs a newer OptiScaler", Settings default saved. Not tested: Lite in a real Vulkan game, RX 7000/6000, a real game.
  - **The old harness source (helixtest, 267 checks) was pruned from the old scratchpad** between sessions; only its bin is left.
  - **OptiScaler v10 readiness (OptiScaler.dll in its own subfolder), not built:**
    - Today's nightly (v10.0.0-pre1 20261111) still has OptiScaler.dll and OptiScaler.ini at the root; only the bundled DLLs are in
      `OptiScaler\` (OptiDllPath default `.\OptiScaler`). Install/update/undo/uninstall of that layout are tested.
    - **Install:** `Preview` refuses a source without a root `OptiScaler.dll` (OptiScalerInstaller.cs ~390); `FilesToCopy` renames only the
      root `OptiScaler.dll` to the proxy name; `IsOptiScalerDll` checks OriginalFilename "OptiScaler.dll" (a root loader stub would differ).
      All three need the real v10 layout (which file the game loads) before changing.
    - **ini/log paths:** about 25 places read `TargetDir\OptiScaler.ini` (Configure, Update's MergeIni, SavedSettings, options view, card,
      Dlss5, HelixSR, Measure, problem report, GameCleanup, ShaderLeftovers). Move them to one helper (`OptiScalerPaths.Ini(target, manifest)`)
      first. `OptiScalerLog` reads `OptiScaler.log` next to the exe; v10's `LogFileName` default is "OptiScaler.log in current folder" and
      `SingleFile=false` makes one file per session, so "Is it working?" must follow LogFileName/SingleFile.
    - **Detection:** `ModDetector` finds hand installs by a proxy DLL's version text and a root `OptiScaler.ini`; `UpscalerFiles.OptiScalerOwner`
      and `GameAnalyzer.RefreshQuick` look next to the exe. Upshift's own installs are found by the manifest (unaffected).
    - **Undo, repair, uninstall:** manifest paths are relative, so subfolders work (tested with `OptiScaler\`); `CreatedFolders` and
      `OptiScalerFolders` (D3D12_Optiscaler, Licenses, OptiScaler) remove the folders when empty. `.upshift\` stays in the exe folder.
    - **OptiPatcher** follows `OptiDllPath` already; `Fsr4InUse`/`FsrUpscalerPath` take the shallowest upscaler DLL (fine).

- **1.7.0-test.2 (2026-11-12), not released: ANR frame generation (experimental).**
  - **Rule exception (the user's decision, 2026-11-12):** ANR (github.com/apex-compute/ANR) is allowed although it states no licence and
    has no pinned version, as an opt-in experimental feature. The rest of the download rule is unchanged. Downloads only from its GitHub
    releases API, only the newest regular release's `anr-fg-*-addon.zip`, only when GitHub reports the asset's SHA-256 digest and it
    matches (catalog `addons` → `anr`, `requireDigest`; `ComponentStore` refuses an asset without a digest when it's set).
  - **What the add-on needs** (from its own `install.ps1`, FG V.B15; never run): its `Apex Neural Rendering FG` folder copied to
    `<OptiDllPath>\custom\Apex Neural Rendering FG` (OptiDllPath auto → `OptiScaler\` when that folder exists), `[FrameGen]
    FGInput=nvngxfg` + `FGNvngxReplacement=Apex Neural Rendering FG`, and an existing `nr_fg.ini` kept. It needs an OptiScaler with
    `FGNvngxReplacement` (v10 nightly; **0.9.4 has none**, so 0.9.4 games show "ANR (beta): Needs a newer OptiScaler"). In game: turn on
    DLSS frame generation. Logs: `nr_fg-*.log` in its `dlssg` folder.
  - Core `Install/Anr.cs`: rules, `AnrRecord` (`manifest.Anr`: version, release date, folder, files, folders it made),
    `OptiScalerInstaller.AddAnr` (also a version change: the old folder moves aside, a user-edited nr_fg.ini and the logs come along, any
    failure puts everything back) and `RemoveAnr` (exactly plain OptiScaler: files, its folder with logs, the folders it made, the four
    FrameGen values put back). `InstallOperation.AddAnr/RemoveAnr` (also through the UAC helper). Every file is in `manifest.Added`;
    `Anr.IsConfig` (nr_fg.ini) is exempt from Verify/Repair/Uninstall's "changed" rule. Update's no-old-download fallback never counts ANR's
    files as the old release's.
  - App `Services/AnrGames.cs`: `WhyNot` (setting on, OptiScaler from Upshift, DirectX 12/Vulkan, no anti-cheat), Add/Remove/GoBack
    (`AnrHeldGames`: a game taken back is left alone by automatic updates until "Use the newest ANR"), `TakeOutAsync`/`PutBackAsync` around
    OptiScaler Update (put back when the new ini supports it), Undo and DLSS 5 switch (ANR out first: plain OptiScaler). Checks at start-up
    and once a day (10-minute timer): "Update ANR automatically" (default) downloads and updates games that aren't running; running games
    wait for a later tick; "Ask first" shows "ANR V.B15 is available: …" with Update now. Library InfoBar "ANR updated to V.B15: <first
    change in the release notes>". `ComponentStore` keeps the previous version (2 kept, plus versions in use).
  - UI: Settings > Experimental (switch with a one-time notice, `AnrNoticeShown`; "Update ANR automatically" / "Ask first"); Frame
    generation choice "ANR (beta)" with "Turn on frame generation in the game's own menu.", version + release date, "Go back to previous
    ANR version", "Use the newest ANR", "Switch back". Report a problem: `nr_fg-log.txt` (newest log, scrubbed) and the issues link.
  - Tested: harness t9 119/119 (36 for ANR: real B15 + B14 downloads at GitHub's digest, every file recorded, ini values, edited nr_fg.ini
    not "needs repair", update keeps nr_fg.ini and logs, go back, refused while a process runs from the folder, remove = exact plain
    OptiScaler (files, folders, manifest), uninstall with ANR leaves only the game's files, 0.9.4 refused unchanged, someone else's ANR
    folder refused); the app on throwaway data: Settings notice, choose ANR (real download), go back/newest, Switch back (0 differences),
    automatic update at start-up with the notes line, update held while a stand-in process ran and done after, Ask first + Update now.
    Not tested: ANR in a real game (needs DLSS FG in the game and a v10 OptiScaler), Undo/Update/switch with ANR in the app, the UAC
    helper route, the report zip with a real nr_fg log, the missing-digest refusal with a real release.

- **1.7.0-test.3 (2026-11-14), not released: OptiScaler test builds per game.** (Built on 1.5.0-test.2's test build support.)
  - Source: only optiscaler/OptiScaler-nightly, now with `requireDigest` (no GitHub SHA-256 → refused). `ComponentStore.Prune` always
    keeps a component's pinned version, so Stable 0.9.4 is never pruned (before, two newer OptiScaler downloads could remove it).
  - Settings: the old "OptiScaler test builds" switch moved from Updates to a new "OptiScaler" section (with the FSR 4 model default) as
    "Allow OptiScaler test builds", one-time notice (`TestBuildsNoticeShown`), "Test build updates": Ask first (default,
    `TestBuildAutoUpdate` false) / Update test builds automatically.
  - App `Services/TestBuilds.cs`: `WhyNot` (allowed, no anti-cheat, OptiScaler from Upshift, not while the DLSS 5 build is on: says so),
    `UseNewestAsync` (= `GameUpdates.InstallTestBuildAsync`), `BackToStableAsync` (exact Undo when the last update came from Stable),
    `GoBackAsync` (previous downloaded nightly: Undo when it came from there, else an update; holds the game via `TestBuildHeldGames`),
    all refused while a process runs from the game folder. Checks 30 s after start-up and then daily (10-minute timer; runs
    `AppServices.Updates.CheckAsync`), Ask first → Library InfoBar "OptiScaler test build 13 Nov is available: <changes>" + Update now;
    automatic → updates games behind (not held, not running; running ones wait for a later tick). ANR is taken out/put back by
    `GameUpdates.UpdateAsync` as before.
  - Game page (Upscaling tab, top): "OptiScaler version" Stable (0.9.4) / Test build (13 Nov); on a test build "OptiScaler 10.0.0-pre1 ·
    test build · 13 Nov" (`OptiScalerOptions.TestBuildText`: version from the release file name, else the DLL's product version
    "10.0.0-dev"), "Go back to previous test build", "Use the newest test build", "Back to Stable". The card's text is the same.
    `OptiScalerOptions.NightlyNotesLine`: first two changes from the release's "Changes Since the Last Nightly" list, without commit
    hashes and authors, "(+N more)". "Needs a newer OptiScaler" for ANR and the FSR 4 model now says to switch the game to the test build
    (or to allow test builds). Report a problem: OptiScaler version and channel (Stable / test build / DLSS 5 build / other release).
  - Layout: the 13 Nov nightly still has OptiScaler.dll and OptiScaler.ini at the top with the bundled DLLs in `OptiScaler\` (the layout
    already handled); OptiScaler in its own subfolder hasn't shipped, so the v10 readiness notes above still apply.
  - Tested: harness t9 136/136 (17 new: digest required, Stable never pruned, version and notes text from the real 13 Nov release, real
    11/12/13 Nov downloads, Stable → test build (settings in both kept, new ones at defaults) → Undo exact, 12 → 13 Nov → Undo exact, ANR
    and FSR 4 model supported, uninstall clean); the app on throwaway data: Settings notice and options, Ask-first notice with changes,
    Stable game → Test build (exact text, ANR offered) → Back to Stable (0 differences), go back to previous / newest, Update now with the
    "updated" notice. Not tested: the DLSS 5 refusal and the running-game wait in the app for test builds (same check as ANR's), the
    automatic mode, a real game on a test build.

- **1.7.0-test.4 (2026-11-15), not released: the Upscaler Store.**
  - Core `Store/`: `StoreModels` (entries, recipe steps, `StoreTypes`), `StoreCatalog` (embedded `Catalog/store.json` as resource
    `store.json`; `Load` takes `data\catalog\remote-store.json` when newer; `RefreshAsync` from main's raw URL; `Problems` = the rules,
    `NeverDownloaded`, `FitsGpu`/`FitsApi`), `StoreInstaller` (partial `OptiScalerInstaller`: `StoreAdd`/`StoreRemove`/`StoreRemoveAll`,
    record `.upshift\store.json` = `StoreGameRecord`; OptiScaler's own files replaced → `FileOverride` Kind `store:<id>`; game files →
    `.upshift\store-backup\<id>\`; inis backed up whole; `{UpshiftData}` = `data\store`, shared entry folders counted in `.games.json`;
    NVIDIA-signed DLLs refused via `SignatureCheck`), `AuthorSetup` (snapshots copied to `data\store\_snapshot-*`, 4 GB limit, unelevated
    run, 30-minute limit, `Outside` watch of top-level folders/files and HKCU/HKLM keys and values, `blocked.json`).
    `InstallOperation.StoreAdd/StoreRemove/StoreSetup` (also via the UAC helper, rules checked again there). OptiScaler `Update`,
    `UndoUpdate`, `SwitchBack` refuse while add-ons are in; `Uninstall` and `GameCleanup.Remove` take them out first (InstallRunner passes
    the data folder for Uninstall). `CatalogComponent.RequireDigest` serves the store's synthetic components `store-<id>-<download>`.
  - App: `Services/StoreService` (WhyNot, downloads by tag/latest, Add/Remove/GoBack/UseNewest, `StoreHeld`, TakeOut/PutBack around
    OptiScaler changes, daily check + `StoreAutoUpdate` default Ask first, Library InfoBar "Upscaler Store"), `Views/StorePage` (nav "Store":
    cards, Works on my PC / status / type / search, detail with Add to a game, experimental notice once per entry `StoreNoticesShown`,
    author-setup warning every time, user-supplied file picker, In your games + Remove), `Views/StoreInGameView` (Upscaling tab: "From the
    Upscaler Store" with Remove, go back, newest, issues link). `AnrGames` is now a wrapper for the "anr" recipe (old test.2 records still
    switch back); ANR updates follow the store setting (was automatic by default). Dlss5View on AMD points to the Store's AMD-NR recipe.
    Report: each add-on with version, status, type and its issues link. `.github/ISSUE_TEMPLATE/suggest_upscaler.yml`.
  - Entries: builtin HelixSR, DLSS 5 build (Skynizz), OptiScaler test builds; recipe ANR, AMD-NR (Alpha0.3.2 + runtime, laid over
    OptiScaler: OptiScaler.dll → {ProxyName}, OptiScaler\ files, lmxxf runtime, danielblnc runtime); link-only DittoSR (MIT), DLSS NR on
    Intel (Apache-2.0), SCSKiller (GPL-3.0).
  - Tested: harness t9 179/179 (43 new: store.json loads 8/8, 13 kinds of bad entry rejected, works-on-my-PC, the real ANR recipe B14 → B15
    keeping nr_fg.ini and logs → Switch back exact, OptiScaler update refused while in, an AMD-NR-shaped recipe on 0.9.4 (override of the
    loading file, game file backed up, data folder, inis in game and data) → removed exact incl. ini byte for byte, uninstall takes it out,
    an NVIDIA-signed DLL refused, user-supplied add/remove exact, author setup with a stand-in program: recorded, removed exact, failing
    setup undone, outside writes (LocalAppData folder + HKCU key) undone, removed and blocked); the app on throwaway data: Store page and
    filter (5 of 8 on the RX 9070 XT), ANR detail, only the two test-build games offered, notice, real download, game page section,
    Remove (0 differences), the Frame generation route (0 differences). Not tested: the real AMD-NR recipe (650 MB, and not in a game),
    an author-setup entry from a real project (none listed), the UAC helper route, a remote store.json (the repo is private: 404).

  - **How to add a store entry** (also in Projects/Upshift.md):

    - File: `src/Upshift.Core/Catalog/store.json` (built into the app; fetched from main at start-up and used when its `updated` is newer). Bump `updated` with every change. Each entry is checked when loaded; one that breaks a rule is left out (the reason is kept in `StoreCatalog.Rejected`).
    - Fields: `id` (lower-case, digits, dashes), `name`, `author`, `repo` (https; for anything downloaded `https://github.com/owner/repo`, the author's own), `license` (or "not stated"), `description` (one line), `gpus` ([{vendor: nvidia/amd/intel, generations: ["RDNA 4", "Blackwell", "Alchemist"…]}], empty = any; no generations = all of that vendor), `apis` (DX12/Vulkan/DX11, empty = any), `status` (Stable/Beta/Experimental), `type`, `notes`, and per type `recipe` / `setup` / `userFile` / `builtin`.
    - Types: `recipe` (steps below); `author-setup` (Experimental only; `setup`: {asset regex, tag, run = .exe inside the download, args with {GameFolder}/{EntryFolder}}; confirmed every time, snapshots before/after, anything outside the game folder and Upshift's folder → undone and the entry blocked on that PC); `user-supplied` (`userFile`: {fileName, to under {GameFolder}/{OptiScalerFolder}, link}; the user picks the file, Upshift keeps a copy in `store-user\<id>` and places it); `link-only` (card + project page, nothing downloaded); `builtin` (`builtin`: helixsr, dlss5 or testbuilds: opens Upshift's own page).
    - Recipe steps (nothing else is accepted):
      - `download` {id, asset (regex), tag ("latest" or a tag)}: from the entry's own GitHub repo; refused without GitHub's SHA-256 digest or when it differs.
      - `extract` {from: download id}: zip/7z unpacked into Upshift's components folder.
      - `copy` {from: "downloadId:path" (a file, a folder, or "" for all), to: under {GameFolder}, {OptiScalerFolder} or {UpshiftData}\<entry id>, keep: [files the user may edit, kept on a version change]}.
      - `rename` {file: a file the recipe copied, name: a plain file name or {ProxyName} (OptiScaler's loading name)}.
      - `ini-set` {file: an .ini under those places, section, key, value (may use {GameFolder}, {UpshiftData}, {EntryFolder})}.
      - `requires` {values: "OptiScaler from Upshift", "OptiScaler test build", "DX12", "Vulkan", "DX12|Vulkan", "GPU:amd", "GPU:amd:RDNA 4|RDNA 3"}: all must hold, checked before starting.
      - `message` {text}: shown after the install.
    - Placeholders: {GameFolder} = the game's exe folder; {OptiScalerFolder} = OptiScaler's DLL folder in it (OptiDllPath; the `OptiScaler` folder in v10 builds); {UpshiftData} = Upshift's `store` folder, so `{UpshiftData}\<id>` is the entry's own (shared by its games, removed with the last one).
    - What Upshift does with a recipe: every file recorded in the game's `.upshift\store.json`; a file of OptiScaler's it replaces is kept as an override (Verify, Update and Uninstall know it); a game file it replaces is backed up; every ini it edits is backed up whole and put back byte for byte (key by key if changed since). Remove / Switch back reverses all of it, folders and logs included; OptiScaler's uninstall, update, undo and switch take the add-ons out first (update puts them back). Version changes keep `keep` files and whatever the add-on wrote into its own folders. Latest-tag recipes are checked at start-up and daily (Settings: Ask first by default), never while the game runs; "Go back to the previous version" holds a game.
    - Hard limits for every type: nothing outside the game folder and Upshift's folder; never games with anti-cheat; never NVIDIA's own or modified files (names like nvngx_dlss*.dll, amdxcffx64.dll, dlssg_for_sm86, and any copied DLL signed by NVIDIA are refused): those are user-supplied.
    - To suggest one: the repo's "Suggest an upscaler" issue form.

- **1.7.0 released (2026-11-14)** at the user's "push it live and upload to github", from test.4's code plus the changelog (tag v1.7.0,
  main = d0d7309, fast-forwarded from 1f8aa91; `feature/1.4` pushed too, same commit). Workflow passed; normal release, Latest, with Setup (SHA-256 a2a1cd4e…), portable zip
  (8ac2bdb6…), full + delta nupkg and releases.win.json.
  main's catalog.v2.json now has the 1.7 changes (FidelityFX 2.4 sources incl. Vulkan, `officialDlss5`, `addons` anr, `requireDigest`);
  1.3–1.6 copies read it too and ignore what they don't know. store.json is on main now (read by 1.7+ only).

- **1.8.0-test.1 (2026-11-14), not released: the Store for all hardware.** Branch `feature/1.4`, version 1.8.0, package in
  `releases\1.8.0-test.1`.
  - store.json now has 22 entries in three page sections (`StoreTypes.SectionOf`): Managed by Upshift (builtin optiscaler,
    testbuilds, upscaler-files, dlss5, helixsr, amd-fsr4; recipes anr, amd-nr, optipatcher), Driver features (link-only with
    `"section": "driver"`: NVIDIA app DLSS override, Adrenalin FSR upgrade (AMD drivers page, since the driver check's link is a
    versioned release-notes page), Intel XeSS 3 FG override (the driver check's Intel page)) and Other projects (10 link-only).
  - New rules: `link` accepted for `repo` (store.json keeps `repo` for 1.7.0); `section` only "driver" on link-only; a download
    with a fixed tag may carry `sha256` (also checked, via the component's PinnedVersion/PinnedSha256); `copy` from `"id:"` takes
    a one-file download that isn't extracted (OptiPatcher's .asi); requirement `"Upshift 1.8"` (older copies reject the entry:
    1.7.0 doesn't know it, so it never sees the OptiPatcher recipe); author setups may not run cmd/powershell/wscript/etc. or
    pass .bat/.cmd/.ps1/.vbs/.js args. `StoreCatalog.GenerationIs`: "Turing" no longer matches "Turing GTX".
  - **OptiPatcher** is the `optipatcher` recipe (v0.42, pinned hash 2a6e033a…, `{OptiScalerFolder}\plugins\OptiPatcher.asi`,
    `[Plugins] LoadAsiPlugins=true`, from its README). The install tick box, batch install and the More options switch go through
    `StoreService` (`LibraryViewModel.AddOptiPatcherAsync`/`RemoveOptiPatcherAsync`, `HasOptiPatcherIn`); games that got it from
    1.6/1.7 (manifest `Added`) keep it and are removed the old way. The catalog `addons` entry stays for 1.6/1.7.
  - Entry facts checked on GitHub 2026-11-14: OpenNR-OptiScaler is GPL-3.0; DLSS NR on Intel says Apache-2.0 (the user's list
    said "not stated"; GitHub's licence kept); zmodelerlover/dlss5-neural-amd moved to zmodelerlover/OpenNR-ReShade (MIT).
    AMD-NR's README: RX 6000 runs the danielblnc runtime with AMD's HIP SDK (written for its current release, not checked for
    Alpha0.3.2).
  - Tested: harness t9 207/207 (28 new: counts and sections, new rules, a 1.7 copy leaves only OptiPatcher out, GTX, real
    OptiPatcher v0.42 at the pinned hash, wrong hash refused, add/remove exact on 0.9.4, v10 → `OptiScaler\plugins`,
    uninstall clean); the app on throwaway data (17 of 22 on the RX 9070 XT, 22 with the filter off, sections, details, the
    upscaler-files builtin opens Updates). `ui.ps1` now only drives the Debug build (the user's installed 1.7.0 was running).
    Not tested: the OptiPatcher switch in the app on a game (no throwaway game with OptiScaler), a real game.

- **1.8.0-test.2 (2026-11-15), not released: installable Store, Settings categories, Updates = what's on this PC.** Package in
  `releases\1.8.0-test.2`.
  - **store.v2.json** (`src/Upshift.Core/Catalog/store.v2.json`, embedded as `store.json`, online at main/…/store.v2.json):
    1.8+ only. **`store.json` is frozen at 1.7.0's content** (1.7.0 reads it from main): never edit it.
  - New types: `app` (`app`: {asset regex, tag, run = .exe inside; or `steamAppId`}; `Core/Store/StoreApps` keeps it in
    `data\apps\<id>` + `<id>.json`, a single top folder flattened, swapped in whole, Remove deletes it; `run` may not be an
    installer name (setup/unins/uninstall) or a script host; Open = shell start, never elevated by Upshift; Steam apps use
    steam://rungameid or steam://store, `SteamSource.AppInstalled`), `driver-feature` (`driver`: {vendor, howTo};
    `DriverApps.Find` = NVIDIA app / Adrenalin RadeonSoftware.exe / Intel Graphics Software or Arc Control, else the entry's page).
    `link-only` = "Not installable yet" (collapsed section); a 1.8.0-test.1-style link-only with `section: driver` still counts
    as a driver feature.
  - New recipe parts: `user-file` step {fileName, to (game only), optional, signer nvidia/amd/intel, sha256s, link}
    (`OptiScalerInstaller.UserFileProblem`; the copy must be in data\store-user\<id>; the DLSS 5 file from Settings is used
    when it passes; `InstallPlan.StoreUserFiles`), `extract.only` (paths/folders kept with their folders:
    `CatalogComponent.KeepPaths`), and every store unpack skips the never-downloaded names, folders `streamline`,
    `dlssg_sm86`, `dlssg_for_sm86`, `nvfp4` (`StoreCatalog.IsNeverDownloadedPath`) and deletes any NVIDIA-signed DLL straight
    after unpacking. Entry field `gameNeeds: ["dlss-fg"]` (ANR): DLSS-G in the game's files (`sl.dlss_g.dll`/`nvngx_dlssg.dll`).
    Copy `keep` naming the copied file itself works for one-file copies.
  - **Final types** (checked against each project's GitHub releases 2026-11-15): builtin optiscaler, optiscaler-test-builds,
    upscaler-files, dlss5-skynizz, helixsr, amd-fsr4-upgrade; recipe anr, amd-nr, optipatcher, dittosr (v10 custom FidelityFX
    provider: `{OptiScalerFolder}\custom\DittoSR\ffx\amd_fidelityfx_dx12.dll` + dittosr.ini, per its README; needs a test
    build), optiscaler-nr-presr-mfg (ShyVortex; laid over Upshift's OptiScaler like AMD-NR; only non-NVIDIA files unpacked;
    optional user-file nvngx_dlssnr.dll with the two hashes from its INSTALL-DLSSNR.md or an NVIDIA signature); app scskiller
    (Portable zip), magpie (x64 zip), opennr-installer (exe), lossless-scaling (Steam 993090); driver-feature NVIDIA app,
    Adrenalin, Intel; link-only dlssg-to-fsr3 (no release files on GitHub), opennr-reshade (runtime/weights from Discord),
    opennr-optiscaler (its own setup script + NVIDIA files), dlss-nr-on-intel (setup exe, Python, DXVK, NVIDIA files).
  - **ShyVortex's zip contains NVIDIA's files** (Streamline `nvngx_dlssg.dll`, `dlssg_sm86`, `nvfp4` weights): they pass
    through the downloaded archive (deleted after unpacking) but are never unpacked or kept. Told to the user.
  - **Add to a game** (`App/Services/StoreSetup.cs`): `Checklist` (card, ANR on, OptiScaler downloaded, test builds allowed,
    entry downloaded, user files) and `ForGame` (Added / Ready / SetUp with steps / Blocked: anti-cheat, folder, card, API,
    no DLSS-FG, 32-bit, hand-installed OptiScaler, DLSS 5 build). `SetUpAsync`: PC switches → OptiScaler Stable (the Library's
    plan, `LibraryViewModel.InstallPlanFor` + `LibraryPage.RestoreSourceFor`) → test build → entry; a failure undoes what it
    did. Record `data\store\setups.json`; `UndoAsync` removes the entry, back to Stable / uninstall, and turns the switches
    off when nothing else uses them.
  - Store page: sections Managed by Upshift / Apps / Driver features / Not installable yet (collapsed), fixed-height cards
    (310×168) with `StoreTags` (one line: "NVIDIA RTX 20+ · AMD RX 6000+ · Intel Arc", "Any card"), a main button each. Detail:
    HelixSrRowView (builtin helixsr), DLSS 5 build download + your file (builtin dlss5), app panel, driver panel, checklist +
    games. `StorePage.RequestedEntry`.
  - Updates: "Used now" lists a component only if it's OptiScaler/PresentMon, downloaded, or used by a game; HelixSR only
    when set up (or setting up); Store apps listed with "Open in the Store"; "Get more in the Upscaler Store".
  - **Settings**: categories (list; `SelectorBar` tabs under 820 px), `AppSettings.SettingsCategory` remembered,
    `SettingsPage.RequestedCategory`, search (AutoSuggestBox over every row's label/help/keywords; jumps and outlines it).
    `Helpers/SettingsRows.cs`: `SettingsCard`/`SettingsExpander` look-alikes. **CommunityToolkit.WinUI.Controls.SettingsControls
    wasn't used: it depends on the Microsoft.WindowsAppSDK metapackage (1.6), which this app leaves out.** New settings:
    `StartPage` (Page at start-up), Open logs folder, Reset settings (keeps files, hidden games, SteamGridDB key, game records;
    test builds/ANR stay while a game uses them). **No theme setting: the app is light-only** (App.xaml RequestedTheme=Light,
    fixed brushes in code-built views). Your files: rows that don't apply to the card in "Not used on this PC"; paths shown via
    `ScreenText.FriendlyPath` (%USERPROFILE%). SCSKiller: `ScsKiller.Find` also finds the Store copy; "Get SCSKiller" opens the
    Store entry.
  - Debug-only `snap-request.txt` in the data folder: the window renders its content to the PNG it names
    (`ImageExport.RenderToFileAsync`; `ui.ps1 snap`). This session's WinUI windows draw white on screen, so desktop captures
    are white; the in-app render isn't. Dialogs aren't in it.
  - Tested: harness t9 246/246 (section 10: types, rules, tags, unpacking with/without "only" never writing NVIDIA files, a
    user-file step (optional, listed hash, wrong file, outside folder, exact remove), apps (flatten, failed update keeps the
    old, installer refused, remove), real Magpie v0.13.0 and DittoSR v0.4.1 downloads, DittoSR add/keep ini/remove exact on
    a nightly game); the app on throwaway data: Settings categories and Overlay expander, Store sections, ANR checklist (Turn
    on / Allow), **Set up on a throwaway game (FG Lab)**: OptiScaler 0.9.4 → nightly-20261114 → ANR FG-V.B18, then Undo set-up:
    0 differences, switches back off; Magpie Get → Open/Remove → removed. Not tested: ShyVortex's recipe (177 MB), OpenNR
    Installer and SCSKiller downloads, Steam/driver app launching, the narrow-window tabs, a real game.

- **1.8.0-test.3 (2026-11-15), not released: Store needs, Get everything, "Did it work?".** Package in `releases\1.8.0-test.3`.
  - store.v2.json `needs` per entry (`Core/Store/StoreNeeds.cs`, `StoreNeed.Parse`): store:<id> (got first; must exist in the
    store or the entry is rejected), runtime:<id> (fixed list `Runtimes`: vcredist-x64, dotnet-desktop-<6+>, reshade-addon),
    driver:<vendor>>=<version> (published version: NVIDIA 617.42 / Adrenalin 26.x / Intel; only for that vendor's cards),
    sdk:amd-hip-<x.y> (`Sdks`: checked via ROCm folder / HIP_PATH, never installed), user-file:<name> (the recipe's step),
    game:dlss-fg|dx12|dx11|vulkan|dx12|vulkan|step:<text>, os:<build>, gpu:<vendor>[/<gen>]; "@gpu:…" limits any need.
    `verify` {logs (under {GameFolder}/{OptiScalerFolder}, * only in the name), success, errors[{text, says}]} (`StoreVerify`,
    only on entries that go into games).
  - App `Services/StoreNeedsService.cs`: `Checklist` (✓/✗ + button per need; per-game ones as ⓘ), `Blocker`, `PlanFor`
    (steps + "Left for you"), `GetEverythingAsync` (switches, OptiScaler, dependency apps/downloads, runtimes, the entry; record
    `data\store\gets.json`), `Undo` (apps, downloads not in use, switches; shared runtimes stay and are listed),
    `ForgetSwitches` (after Undo set-up), `InstallRuntimeAsync` (Microsoft hosts only; vcredist from aka.ms + Microsoft
    signature, .NET from the release metadata with SHA-512 + signature; `/install /quiet /norestart` with runas; exit 0/3010/
    1638 = done; file deleted after). reshade-addon is on the list but no entry uses it: it's only checked per game and links
    to reshade.me (no automatic install written). `StoreSetup` uses needs (dependency add-ons added first, game: checks, PC
    blockers "First: …"); Set up runs Get everything first. Store page: `NeedsPanel`, "Get everything", "Check again",
    "Undo Get everything"; apps' Get goes through Get everything when they need more. `AppServices.RefreshDriver`.
  - Game page `StoreInGameView`: verify line ("<name> is running" / error in plain words / no sign) + Report a problem;
    re-read on Loaded and window activation.
  - **Needs as set** (from READMEs/files, 2026-11-15): anr store:optiscaler-test-builds, game:dx12|vulkan, game:dlss-fg
    (**no vcredist**: its DLL imports no VC++ runtime and its README lists none); amd-nr store:optiscaler, gpu:amd/RDNA 4|3|2,
    driver:amd>=26.9.1, sdk:amd-hip-7.2@gpu:amd/RDNA 2, game:dx12|dx11|vulkan (README describes 0.3.5.x; pin is Alpha0.3.2);
    optipatcher store:optiscaler + GameSupport step; dittosr store:optiscaler-test-builds, game:dx12 + pick-in-menu step;
    optiscaler-nr-presr-mfg store:optiscaler, driver:nvidia>=616.56, user-file:nvngx_dlssnr.dll@gpu:nvidia + Insert step;
    scskiller os:19041, gpu:nvidia|amd; magpie os:18362; opennr-installer gpu:amd/RDNA 4|3|2, sdk:amd-hip-7.2@gpu:amd/RDNA 2
    (**no .NET**: README says the exe "needs nothing else installed"). Verify: anr (nr_fg-*.log; texts from strings in its DLL,
    not a real log), amd-nr (amd_bridge.log / lmxxf_backend.log, README texts), dittosr (dittosr.log, README text).
  - **Named exception, bundled NVIDIA files** (user's decision 2026-11-15): a recipe may download an author's own release zip
    that bundles NVIDIA files only if Upshift never extracts, keeps or installs them (store unpack skips them by name/folder and
    deletes NVIDIA-signed DLLs; the zip is deleted) and the user supplies their own. Used by ShyVortex's fork only.
  - Tested: harness 282/282 (section 11: needs rules, store-id check, AppliesTo/@gpu, driver/OS/game/card checks, runtimes list,
    .NET 10 metadata, the real vc_redist download passing / a changed copy failing the signature, verify states). App on
    throwaway data: DittoSR Get everything (allow test builds + download v0.4.2) and Undo (both back), ANR Set up on FG Lab
    (runs Get everything first) → stand-in nr_fg logs → "is running" / crash text + Report a problem → Undo set-up 0
    differences, AMD-NR checklist (driver 26.11.1 ✓, HIP need skipped on RDNA 4). **Not tested: actually running a runtime
    installer** (no entry needs one, and it would change this PC's Windows), dotnet download, sdk/driver links, a real game log.

- **1.8.0-test.4 (2026-11-16), not released: best option per game, OptiScaler control panel, provides, game mods, engine
  unlocks.** Package in `releases\1.8.0-test.4`.
  - **Overview tab** (default again; `LibraryPage` `OverviewTab`, `Views/BestOptionView.cs`): `Core/Advice/BestOption.Decide`
    (a) the game's own upscaler when the card runs it natively (DLSS on RTX; FSR 3.1 when `AmdFsr4Upgrade.For` offers the
    upgrade; XeSS on Intel) + that family's file update + Store entries with `role: driver-override`; (b) OptiScaler when
    `Hookable` (DLSS 2+, FSR 2+ (not 1), XeSS; DX11/12/Vulkan, 64-bit, no anti-cheat, wiki not "not working"); (c) Store
    entries whose `games` match; (d) catalog `engineUnlocks`; (e) `role: whole-screen` (Magpie, Lossless) and
    `driver-scaling` (new `amd-rsr`, `nvidia-nis`). Other families' file updates are a separate alternative. Rows exclude
    OptiScaler's own added files. Not hookable → "Install OptiScaler anyway…" link; `LibraryPage.InstallAsync(insisted)` asks
    "OptiScaler isn't suggested" first.
  - **Control panel** (`Views/OptiScalerControlPanel.cs`, partial `OptiScalerOptionsView`; `Core/Install/OptiScalerSettings.cs`):
    settings shown only when the game's OptiScaler.ini has their keys: render resolution ([UpscaleRatio] override, 100/77/67/
    59/50/33%), sharpening ([Sharpness] OverrideSharpness/Sharpness; levels + this version's own default from its comment,
    0.3 in 0.9.4), sharpening type ([Sharpness] Shader, test builds only), XeSS model ([XeSS] NetworkModel, Advanced, with the
    ini's own "doesn't seem to do anything"), problems: [Spoofing] Dxgi/Vulkan, [Inputs] Enable*Inputs. `IniComments` reads
    the installed release's shipped ini (cached component), else the game's. Presets: catalog.v2.json `optiScalerPresets`
    (nvidia RTX, amd RDNA 4/3, any; ratio + sharpening), "Custom" otherwise. Raw editor (`OptiScalerSettings.Diff`: changed
    values and removed keys → "auto", new keys refused) through Configure; undo steps in `data\ini-edits\<game>.json`.
    In-game change notice when OptiScaler.ini's hash ≠ the manifest's. "Changes take effect the next time the game starts."
  - **Measure:** `MeasuredSettings.Values` (`OptiScalerSettings.Describe`: preset, render resolution, sharpening…) and
    `Differences`; the comparison says "Average +N (…) after changing: …".
  - **Store fields:** `role`, `provides` ["upscaler"|"framegen"] + `select` {kind: {label, ini[], options[{label, ini[]}]}}
    (dropdown items once the entry is in the game; ANR keeps its own FG item), `games` [{title, steam, gog, epic, exe}]
    (`StoreGames.Matches`; section "For your games", only when a library game matches; "Made for other games" elsewhere).
    New game need `game:no-optiscaler`. ANR provides framegen; DittoSR provides upscaler (`Dx12Upscaler=DittoSR`, the
    nightly's custom-upscaler folder name).
  - **Luma** (Filoppi/Luma-Framework, licence non-standard): recipes for Prey (Steam 480490, Prey.exe), Dishonored 2 (403640,
    Dishonored2.exe), Deus Ex: Mankind Divided (337000, DXMD.exe): the release zip's ReShade `dxgi.dll`, the Luma add-on and
    `Luma\`; its bundled `nvngx_dlss.dll` is never unpacked (named exception) and is an optional user file (NVIDIA). DX11,
    not with OptiScaler (both dxgi.dll). RenoDX: HDR add-ons only, no upscaling mods, so no entries.
  - **Engine unlocks** (`Core/Advice/EngineUnlocks.cs`, catalog `engineUnlocks`, **empty**: no verified unlock yet): the
    exception to "game folder only" (user's decision, 2026-11-16): one game's config file under %LOCALAPPDATA%, %APPDATA%,
    Documents or Saved Games, only the listed lines, whole-file backup in `data\engine-unlocks\backups`, exact Undo (byte for
    byte when unchanged, else key by key; a file Upshift made is removed), "Did it work?" (dropped by the game / still set).
  - Bug fixed: a recipe's "copy everything" step (`from: "id:"`, e.g. AMD-NR's runtime) also copied the component store's
    `.upshift-complete.json` into the game.
  - Tested: harness 331/331 (section 12: decisions for RTX/RDNA 4/anti-cheat/no-hook/mod/unlock/FSR-only cases, unlock rules +
    apply/check/undo exact on a stand-in Engine.ini, settings offered per version (0.9.4 vs nightly), defaults from comments,
    "false" ≠ Default, presets per card and Custom, raw diff + undo through Configure, Measure differences, uninstall clean).
    App on throwaway data: Cyberpunk 2077's Overview (view only: own FSR + AMD switches; OptiScaler, file updates, Magpie,
    Lossless, RSR as alternatives), Plain Lab (no upscalers): not suggested → Install asks → installed → Upscaling tab →
    Balanced preset written (1.5, 0.4) and read back. Not tested: the raw editor dialog and Undo in the app, a provider in
    the dropdowns with a real add-on, Luma installs (37 MB each, and no such game here), a real engine unlock, a real game.

- **1.8.0-test.5 (2026-12-01), not released: AMDNR Launcher and NeuralHub.** Package in `releases\1.8.0-test.5`.
  - Sources (checked 2026-12-01): `3zwr1/AMD-NR---OptiScaler` release Alpha0.3.5.8.30 asset `AMDNR-Launcher-0.3.5.128.exe` (portable,
    self-updating; launcher source-available "all rights reserved" in `Launcher/OpenSource`, the mod GPL-3.0; its install records live in
    `%LOCALAPPDATA%\AMDNR\records`, its backups in the game's `AMDNR_backup\`); `danielblnc/DLSS-NR-on-AMD` v0.9.0 asset
    `NeuralHub_v0.9.0_setup.exe` (its own setup; licence personal non-commercial, no redistribution; repo has only README/LICENSE/
    THIRD_PARTY, no file list for its loader).
  - store.v2.json entries `amdnr-launcher` and `neuralhub` (app, Beta, AMD RDNA 2–4, DX12, `recommend: "amd"`, `detect`), 29 entries,
    `updated` 2026-12-01T18:00Z. New fields: `StoreEntry.Recommend` (Store section `StoreTypes.RecommendedFor(vendor)` first, only
    entries fitting the card), `StoreEntry.Detect` {files, notWith} (app entries only), `AppSpec.Installs` {displayName, program}
    (the only way an app may name an installer as `run`). `StoreApps.Install` keeps a single versioned .exe under `run`;
    `StoreApps.InstalledProgram` reads HKCU/HKLM Uninstall (DisplayIcon .exe, else InstallLocation\program); `Open(dataDir, entry)`;
    `RunSetup` (shell start, unelevated). Store page `SetupAppPanel` (Get / Run setup / Open / Remove setup / Check again).
  - `Core/Store/ForeignSetups.cs`: `Find(exeDir)` (files Upshift recorded in manifest or store record never count; `notWith` ids that
    are found apps or Upshift's own store entries/components in the game drop the match), `Blocker`. Set from `StoreService.Store`
    (loaded at `StoreService.Start`). Refused: `OptiScalerInstaller.Preview` (instead of "an OptiScaler copy this app didn't
    install"), `Update`, `Repair`, `GameUpdates` (update, switch, repair, candidates, test-build list), `TestBuilds.WhyNot`,
    `StoreSetup.ForGame`, `GameCardViewModel.CanInstall` (`ForeignSetup`), batch install. Overview: `BestOptionView.ForeignNotice`
    InfoBar "Set up by …" and `BestOptionInput.SetUpBy` (OptiScaler not offered). Measure isn't checked.
  - Tested: new harness `t10` (scratchpad, 29 checks; t9's source was pruned), the app on throwaway data (`ui3\data`, stand-in games
    `ui3\games\NR Lab` / `Hub Lab` via `manual-folders.json`; scripts `ui3\ui.ps1`, `ui3\card.ps1`): Radeon section, real Get of both
    (hashes equal GitHub's), notices, Install greyed, Measure available. Neither program was run (setup → Open untested).

- **1.8.0 released (2026-12-01)** at the user's "release it officially", from test.5's code plus the changelog date (tag v1.8.0,
  main = d795fb3, fast-forwarded from d0d7309; `feature/1.4` pushed too). Workflow #11 passed; Latest, 7 assets. Setup SHA-256
  29d8a56b…d770, portable 6d5be6c8…916a. main now has store.v2.json (1.8+) and the 1.8 catalog.v2.json (optiScalerPresets,
  engineUnlocks: older copies ignore them). `gh` isn't installed here; the release was checked in the browser pane.

- **1.8.1 (2026-12-02), released at the user's "commit this as v1.8.1 please and release"** (built as the planned 1.9.0-test.1).
  - **AMDNR as the route on Radeon:** catalog.v2.json `amdnr` {storeEntry, gpus: amd RDNA 4/3/2} (desktop only), `Core/Advice/Amdnr.cs`,
    `AppServices.AmdnrActive` (supported card and `AppSettings.UseOptiScalerOnRadeon` off). Then: BestOption's first option is AMDNR
    Launcher (Get/Open, `open-app:`), OptiScaler only as "OptiScaler with HelixSR" when HelixSR 3 is set up; `GameCardViewModel.HiddenForAmdnr`
    hides Install (`ShowInstallButton`, `NotInstalledText`); Dlss5View collapsed (unless already switched); Store hides `dlss5` builtin and
    `amd-nr` (`StoreService.HiddenForAmdnr`). Games with OptiScaler: Overview InfoBar Keep / Remove OptiScaler and use AMDNR
    (`AmdnrNoteGames`). First start / after a major.minor update: dialog (`AmdnrNoteShownFor`). Settings > OptiScaler switch
    (`GameUpdates.RefreshAllCards`). Wording in README, About, Store subtitle.
  - **HelixSR 3.4.1:** catalog `helixSr3` (pinned zip 31ab3fce…, setup/helixsr_setup.py, launch_synth.exe, DLLs, ps1; tools python/numpy/dxc
    with the ps1's URLs+hashes); `helixSr` stays 1.4.3 for older copies and 1.4.3 games. `Core/Install/HelixSr3.cs` (modes, `IniFor`:
    HLX DLSS = Dx12Upscaler=dlss + [DLSS] HelixSR=true + LoadAsiPlugins=true; Preset K same, picked in the game's menu (no ini key);
    HLX FSR 4 = ffx; Full = "HLX FSR 4 Full"; `LeftOutOfPackage` = Streamline, HelixSR-FG, readmes), `HelixSr3Setup.cs` (download, hash
    checks, tools into %LOCALAPPDATA%\HelixSR, runs `python helixsr_setup.py <rel>\HelixSR --dxc … --no-fg --yes [--preset-k]`, never
    helixsr_install.py, whose --yes updates games; package in data\helixsr\v3\scaler). Per game: `GameUpdates.SwitchToHelixSrAsync`
    (SwitchBuild, component `helixsr-scaler`), modes in the Upscaler dropdown with levels; other upscaler → SwitchBack first. Update,
    Repair, test builds refuse scaler games. store.v2.json helixsr `helixModes` (HelixSR's GPU table → Upshift generations; new
    generations Pascal, Vega, Polaris in GpuClassifier). HelixSrRowView rewritten (modes, Preset K checkbox, Remove switches games back).
  - Tested: harness t10 29/29, t11 54/54 (tables, route, best option, the real setup's package, a real 0.9.4 → HelixSR Scaler → modes →
    switch back exact → switch → uninstall exact); the real 3.4.1 setup with Preset K in Claude's sandbox (network ~3 min); the app on
    throwaway data (RX 9070 XT: start note, Overview AMDNR first, Install with HelixSR set up, the four modes with levels, HLX DLSS switch
    written, XeSS switched back). Not tested: HelixSR in a real game, the Keep/Remove note's Remove, a real Radeon RX 6000/7000, GTX/Arc.

- **1.9.0-test.1 (2026-12-05), not released: dlssg_for_sm86.** Package in `releases\1.9.0-test.1`.
  - **Named exception (user's decision, 2026-12-05):** Upshift may download dlssg_for_sm86's official release zip from
    github.com/sdli1995/dlssg_for_sm86 although it bundles NVIDIA runtime DLLs, and copy them into games unchanged; never hosted,
    re-shared or modified. Fixed in code: `StoreCatalog.NvidiaBundleAllowed` (id `dlssg-for-sm86` + that repo) turns off
    `SkipNeverDownloaded` for its download and PutFile's NVIDIA checks; another entry or repo with the same recipe is still refused.
  - store.v2.json entry `dlssg-for-sm86` (30 entries, `updated` 2026-12-05T18:00Z): newest `dlssg-release-*-x64.zip` (requireDigest),
    extract only version.dll / alternatives/ / dlssg_sm86.ini / dlssg_sm86/, new recipe step `proxy` (first free name of version,
    alternatives\winmm, dbghelp, dinput8, dxgi, d3d12; `StoreInstalled.Proxy`), ini copy with keep (update merges the user's values
    into the new ini for keys it still has), folder copy, message. gpus with new `level` (Ampere Tested, Turing Experimental), DX12,
    Beta, provides framegen (no select needed with `game:no-optiscaler`), needs driver:nvidia>=580.88. Licence per its LICENSE.md:
    MIT for its own code (the user said GPL-3.0). OptiScaler's Preview refuses while it's in a game; Store says "Remove OptiScaler
    first, or use OptiScaler's frame generation".
  - Game page (`StoreInGameView.Sm86Settings`, `Core/Store/Sm86.cs`): [DLSSG] Preset A/B/C, [DLSSG] Optimized 0–3, [SuperResolution]
    Mode Off/Auto-INT8, written straight to the game's dlssg_sm86.ini; "Loads as …"; Measure link (`StoreInGameView.ShowGameTab`).
  - Gone releases: `StoreService.CheckOneAsync` (GitHub "Not found.", or no release with the asset) → `AppSettings.StoreGone`; checks
    skip it; Store detail InfoBar "No longer available from its author".
  - Tested: harness t12 22/22 (real 0.4.3-bugfix download), t10 29/29, t11 54/54, the Store detail in the app. Not tested: an RTX
    30/20 game, the gone path against GitHub, the game-page settings in the app.
  - **Published as 1.9.0-beta.1 (2026-12-05)** at the user's "release it as a test version on github": tag v1.9.0-beta.1 (ab76672),
    GitHub pre-release in the beta channel, not Latest (1.8.1 copies never see it). Branch `beta` fast-forwarded to it (betas read
    catalog.v2.json from there); main untouched at 1.8.1.

- **1.9.0-beta.1.test.1 (2026-12-20), not released: OtterRR.** Package in `releases\1.9.0-beta.1.test.1` (beta channel test build).
  - Source (checked 2026-12-20): github.com/TheAutomatic/OtterRR (default branch `asi-plugin`), newest regular release v2.0.1
    `OtterRR-v2.0.1.zip` (30 MB, digest d6981b1c…a6d7, equal to its `.sha256` asset); earlier assets are `…-OptiScaler.zip`. Licence
    PolyForm Noncommercial 1.0.0 (README + NOTICE "Required Notice:" lines: keep TheAutomatic, OpenRR/Matheus Ferreira, DLSSNR-AMD
    credits; its NOTICE/LICENSE files go into the game). Ships no NVIDIA files; reads nvngx_dlssd.dll 310.9.1.0 / 310.9.16.0 from the
    game root or `OtterRR\`. Needs official OptiScaler nightly v0.10+ and `[Plugins] LoadAsiPlugins=true`.
  - store.v2.json entry `otterrr` (31 entries, `updated` 2026-12-20T18:00Z): requires test build + DX12|Vulkan; download with new
    `sha256File` (StoreService.CheckSha256FileAsync: the `<asset>.sha256` must equal GitHub's digest); copies OtterRR.ini (keep),
    `{OptiScalerFolder}\plugins\OtterRR.asi`, `OtterRR\` (new copy field `fresh`: patches/, shaders/, shaders-gfx11/, aco/ cleared on
    a version change, per its README); ini-set LoadAsiPlugins; user-file nvngx_dlssd.dll (new `versions`, signer nvidia, new
    `findInGame`: `OptiScalerInstaller.GameHasUserFile` = the game's own copy in the game root or OtterRR\ is used in place;
    `StoreService.FindUserFileInGame` = a copy elsewhere in the game is copied in; `UserFileReady`); provides `denoiser` (new kind,
    no select needed; older copies reject the entry). Levels: RDNA 4 Tested, RDNA 3 / 3 integrated / 3.5 integrated Experimental.
  - Game page: `Core/Store/Sm86.cs` now has `AddonSettingsList` + `OtterRr` ([OtterRR] Mode standard/fidelity, Preset full/quality/
    balanced/performance/ultra_performance/v2_experimental, from the shipped ini; OtterRR hot-reloads its ini).
  - Radeon: `AppServices.OtterRrWanted` (downloaded or in a game) keeps OptiScaler's install available on AMDNR cards, like HelixSR.
    BestOption: `OptionKind.Denoiser` for Store entries providing "denoiser" in games with DLSS Ray Reconstruction.
  - **Fixed:** removing a Store add-on deleted a folder it made even when another add-on's recorded files were inside (OptiPatcher +
    OtterRR share `OptiScaler\plugins`), and put back an OptiScaler.ini key another add-on still set. Now shared files stay, the folder
    passes to the add-on still using it, and a shared key's original value passes to it (`StoreRemoveEntry`).
  - Tested: harness t13 33/33 (real v2.0.1 + its .sha256, real nightly OptiScaler in a throwaway game, the game's own nvngx_dlssd.dll
    310.9.1 from NVIDIA's GitHub via Upshift's DLSS update path, add, settings defaults and values from the shipped ini, upgrade clears
    patches/shaders and keeps ini edits + own files, OptiPatcher both orders, exact remove, the user's copy into OtterRR\, wrong
    version refused, 0.9.4 refused); the Store detail in the app (RX 9070 XT). Not tested: a real ray-traced game, the in-game
    settings panel in the app, finding the DLL in a game's sub-folder in the app, the Overview's denoiser option. The scratchpad was
    pruned between sessions: t10–t12 sources are gone (bins only), so they weren't re-run.

- **Release channels (2026-12-27): Stable and Nightly. They replace the betas** (everything above about `beta` branches, tags and
  the beta channel is history; beta copies out there still get the finished 1.9.0 through `win`, but never a Nightly).
  - **Stable:** tag `vX.Y.Z` on main → `release.yml`, Velopack channel `win`, GitHub "Latest".
  - **Nightly:** `vX.Y.Z-nightly.YYYYMMDD(.N)` → `nightly.yml`, channel `nightly` (`releases.nightly.json`), pre-release, never Latest.
    Start it with Actions > Publish Nightly > Run workflow (builds the `nightly` branch, names it after the UTC date) or by pushing
    such a tag. The manual button needs `nightly.yml` on main: **keep both workflow files identical on main and `nightly`**.
    Publishing still needs the user's go each time.
  - `<Version>` in `Directory.Build.props` is always the next plain x.y.z; the workflow refuses a Nightly of a version already
    released. Notes: CHANGELOG.md's new "- " lines since the last Nightly tag ("## Unreleased / Nightly" until Stable).
    Catalog changes for Nightlies go on the `nightly` branch (`AppSettings.NightlyCatalogUrl`).
  - **10-release window:** Velopack's `GithubSource` reads only GitHub's 10 newest releases, so ten pre-releases after the last Stable
    would hide Stable from 1.8.1 and older. `nightly.yml` refuses past 9 (delete old Nightly releases first; ask the user). 1.9+
    reads Stable from `releases/latest/download/` (`SimpleWebSource`) and isn't affected.
  - App: `AppSettings.UpshiftChannel` ("stable"/"nightly"/null = follows the build; `NormalizeChannel` at start-up),
    `AppUpdates.SetChannelAsync` / `GoBackToStableAsync` (`AllowVersionDowngrade`), Settings > General > Update channel.
  - `Core/Services/DataBackup`: the first start of each Nightly copies settings, history and each game's `.upshift\*.json` to
    `data\backups\before-<version>`. `DataBackup.Format` (1) is raised only when a version writes something an older one would
    misread; going back to Stable then restores the settings files (not the game records: that version must handle those).
    `SettingsStore.Read` drops only the settings it can't read.
  - `package.ps1 -Tag v1.9.0-nightly.YYYYMMDD` makes a Nightly locally; `-TestBuild N` gives `x.y.z-test.N` (sorts above Nightlies).
  - Tested: harness t14 12/12, 1.8.1's own Core reads the new settings and records with unknown fields, a real portable Nightly →
    "Go back now" → 1.8.1 (settings kept, no bounce back).

## Next

1. **DLSS 5 follow-ups:**
   - Test AMD-NR on a real AMD card.
   - Consider moving the AMD-NR pin from Alpha0.3.2 to 0.3.4.x: lmxxf on RX 7000, a new runtime zip layout, and
     `amd-nr-runtime`'s assetPattern would need `v0.4.3-Runtime.zip`.
2. **Code signing** for the installer and app (Azure Trusted Signing or a certificate): `vpk pack` takes
   `--signParams` / `--azureTrustedSignFile`. Unsigned files trigger SmartScreen and can be blocked by Smart App
   Control.

## Known open items

- **Upshift fix (user's list, 2026-10-08):** the scan shows The Witcher 3's DirectX 12 build
  (`bin\x64_dx12\witcher3.exe`, GOG) with graphics API "None". It should say Direct3D 12. Not looked into yet; the game
  was updated by GOG that morning, so check whether the detection broke with the new exe or was always missing.
- Play still runs the store's reported exe, which for The Witcher 3 (GOG) is REDprelauncher. Launchers are now kept
  out of the Library.
- Upscaler files, not tested:
  - FSR updates: no test game has FSR files of its own; both have only OptiScaler's.
  - Ray Reconstruction (`nvngx_dlssd.dll`).
  - Upscaler updates through the UAC helper (GOG's folders are writable).
  - The 32-bit refusal and the anti-cheat block in the UI.
  - "Update selected" on the Updates page: it would change other games.
  - A remote catalog with `upscalerFiles`.
- The card's chips can be a little wider than the card when one has the up-arrow (e.g. The Witcher 3's "TAAU" is
  clipped).
- Installer test (2026-09-28), results:
  - Tested:
    - Setup installs per user without admin, with a Start menu shortcut and an uninstall entry.
    - Uninstall shows the question, removes the program folder, shortcut and registry entry, and leaves the data
      folder and the game folders hash-identical (the 25 s timeout path; no button was pressed).
    - The published build (the same files as `current\`) finds the existing data (22 games, covers, data path),
      and About shows 1.0.0.
  - Tested on 2026-09-29 (Setup wasn't blocked that time): the installed app starting, the uninstall question's
    "No", and the portable zip. After the question, Velopack shows an "Uninstall Complete" box, and the program
    folder is removed only once it's closed with OK.
  - Still not tested:
    - The uninstall question's "Yes".
    - A real self-update. This needs two releases, and the updater can't read releases while the repo is private.
      Velopack's `GithubSource` has no token, so the repo or its releases must be public.
- Size, after the Windows App SDK trim:
  - Setup: 75.1 MB (was 94.6).
  - Portable zip: 67.9 MB (was 87.3).
  - Installed: 164.1 MB (was 211.6).
  - The installed build hasn't been run since the trim; the published folder was.
- Untested:
  - Play for EA, Ubisoft, Battle.net, Heroic and Xbox.
  - Play being disabled while a game is busy, and the launch-error box.
  - "Keep updated".
  - A real online catalog (the default address 404s until the repo is public).
  - The Upscaler and Frame generation guide flyouts.
- OptiScaler.ini changes made before 2026-09-28 show "Date not recorded".
- The card's FSR chip can come from files OptiScaler added (their rows say so, but the chip doesn't).
- The user's Silent Hill 2 install had no line in the install log Claude could see: the user's log is in the real
  `%LocalAppData%\Upshift\logs`, which Claude's virtualized view doesn't show (see Environment quirks).
- The Witcher 3 shows "Needs repair" (seen 2026-10-03):
  - `libxell.dll` and `libxess_fg.dll` are older Intel builds (1.2.1.13 and 1.2.2.118) than OptiScaler's (1.3.0.5,
    1.3.1.78). They arrived on 2026-09-29 at 08:21, when every file in `bin\x64_dx12` was rewritten (all others with
    the same content).
  - Repair copies OptiScaler's back, and in 1.0.1 keeps those two as the originals for uninstall. Left for the user
    to decide.

## Files created outside this folder during the project

- **Claude's scratch folder** (about 210 MB, 114 items), all disposable:
  `%LocalAppData%\Temp\claude\C--Users-%USERNAME%-Downloads-PcvgsUpscaler-phase1\579f543a-cee3-485a-9f23-b377483c6a6d\scratchpad\`
  - `v1.6.250602001\` (163.5 MB) and `v1.8.260921001\`: Windows App SDK package files from the crash investigation.
  - `arttest\` (27 MB): console test harness against Upshift.Core, with a throwaway `fakegame\` install folder.
  - `corebuild\`: a Core-only build. `optiwiki\`: OptiScaler wiki pages fetched for tests.
  - Scripts:
    - UI automation: `ui.ps1`, `setbox.ps1`, `scrollto.ps1`, `elev.ps1`.
    - Folder hash snapshots: `tree.ps1`.
    - Python edit scripts: `*.py`.
  - About 54 screenshots (`*.png`).
  - Test snapshots: `w3-before-update.json`, `w3-after-undo.json`.
  - Copies of the Witcher 3 settings before testing: `witcher-ini-before.ini`, `witcher-manifest-before.json`,
    `w3-ini-093.ini`.
  - Backups: `catalog.before-updates.json`, `LibraryPage.xaml.orig`.
  - The DLSS programming guide (`dlss_guide.pdf` / `.txt`).
- **Claude's scratch folder for the installer session** (2026-09-28), all disposable:
  `%LocalAppData%\Temp\claude\C--Projects-Upshift\dac6047e-ca5e-4672-af97-e014e9bd2035\scratchpad\`.
  - `publish\` (212 MB) and `releases\` (about 270 MB).
  - Scripts: `snap.ps1` (hashes of the data folder and both game folders), `uninstall.ps1` (runs the registry
    uninstall string and answers the question), `ui.ps1` (copied from the old scratch folder).
  - Snapshots (`*.json`) and screenshots (`t1-library.png` … `t10-updates.png`).
  - From the step 3 session:
    - `research\` (391 MB): the XeSS 1.3.1, 2.1.1 and 3.0.2 SDK zips, FidelityFX 2.3.0 samples zip, and
      FSR 3.1.4 DLLs.
    - `gsnap.ps1` (game folder snapshots G0–G5), `link.ps1`, `menu.ps1`.
  - From the DLSS 5 session:
    - `nr\` (about 135 MB): the DLSSNR zip, both forks' ini and readme files, and the READMEs.
    - `dummy\`: the dummy `nvngx_dlssnr.dll` project and build.
    - Scripts: `preview.ps1`, `pickfile.ps1`, `dlss5set.ps1`.
    - Snapshots D0–D4 and screenshots `p0`–`p6`, `r1`, `w*`, `u-updates`.
  - App data: `components\optiscaler-dlssnr-v0.2.0-dlssnr\` (downloaded for the switch test).
  - From the 1.0 release session: `rel10\` (about 545 MB: publish, releases and the extracted portable copy),
    `rel-*.png` screenshots and `rel-*.json` snapshots.
- **Outside the scratch folder (1.0 release session):**
  - `%USERPROFILE%\Documents\Upshift-history-backup-20260929.bundle` (1.9 MB): the full history before the rewrite.
    Keep it until you're sure it isn't needed; it still contains the old paths.
  - `%TEMP%\upshift\` (`scrub.py`, `indexfilter.sh`): the rewrite scripts, disposable.
- **Installer leftovers:**
  - `%TEMP%\velopack\` (Velopack's own temp folder).
  - The vpk 1.2.158 tool, in the NuGet cache (`%UserProfile%\.nuget\packages\vpk`).
  - `%LocalAppData%\Upshift.App` was removed by the uninstall test and no longer exists.
- **App data created by tests** in `%LocalAppData%\Upshift`:
  - `components\optiscaler-v0.9.3\` (downloaded for the update test) and `launch-options.json` (now empty).
  - `components\upscaler-files\nvidia-dlss-v310.9.1\` (56 MB), used by both games' DLSS updates.
  - `components\upscaler-files\intel-xess-v1.3.1\` (64 MB), from the XeSS test.
  - The rest is the app's normal data.
- **Claude's memory for this project:**
  `%USERPROFILE%\.claude\projects\C--Users-%USERNAME%-Downloads-PcvgsUpscaler-phase1\memory\`. Two notes: decide small
  choices; check the game folder before tests. It's keyed to the old folder path, so a session in the new folder
  won't see it. Both rules are repeated above.
