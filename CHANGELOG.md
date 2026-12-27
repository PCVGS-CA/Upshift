# Changelog

All notable changes to Upshift. Each release's section becomes its GitHub release notes, so the heading must be `## [x.y.z]` with the same version as `Directory.Build.props` (a date after it is fine). Work since the last Stable release goes under "Unreleased / Nightly": each Nightly's notes are the lines added since the Nightly before it, and the heading becomes `## [x.y.z]` when that version is released as Stable.

## Unreleased / Nightly

### New

- dlssg_for_sm86 (by sdli1995) in the Upscaler Store: DLSS Frame Generation (2X–4X) on RTX 30 (tested) and RTX 20 (experimental) cards in DirectX 12 games, added to a game in one click from its official GitHub release. It loads as version.dll, or the next free name when the game already has one. Its frame generation preset, optimized kernels and INT8 super resolution can be set on the game's page. Not in games that have Upshift's OptiScaler. Not yet tested in a real game on those cards.
- Store add-ons whose author's release is gone say "No longer available from its author"; games that have them keep working.
- OtterRR (by TheAutomatic, based on OpenRR) in the Upscaler Store: DLSS Ray Reconstruction on Radeon RX 9000 (tested) and RX 7000 (experimental) as an OptiScaler plugin, in one click on games with an OptiScaler test build. It uses the game's own nvngx_dlssd.dll when it has a supported version, or yours. Its mode and preset can be set on the game's page. On Radeon it keeps OptiScaler available for the games you pick, as HelixSR does. Not yet tested in a real game.
- Update channel (Settings > General): Stable or Nightly. Nightly gets new features first and may have bugs. Changing back to Stable offers to go back to the latest Stable straight away. A Nightly says so in the window title, on the About page and in problem reports, and copies your settings and game records before its first start.

### Fixes

- Removing one Store add-on no longer takes out a folder or an OptiScaler.ini setting that another add-on in the same game still uses (OptiPatcher and OtterRR share OptiScaler's plugins folder).
- A setting this version can't read (from a newer Upshift) goes back to its default on its own instead of resetting every setting.

## [1.8.1] - 2026-12-02

AMDNR on Radeon, and HelixSR 3.4.1 for more cards.

### New

- Best on NVIDIA and Intel. On Radeon, it works alongside AMDNR: on Radeon RX 6000–9000 cards, each game's Overview suggests AMDNR Launcher (DLSS 5 neural rendering and the DLSS features in DX12 games), and Upshift's own OptiScaler install, DLSS 5 build and AMD-NR are hidden. Settings > OptiScaler > "Use OptiScaler on my Radeon instead of AMDNR" brings them back. Games that already have OptiScaler keep it exactly as it is, with a one-time choice to keep it or remove it and use AMDNR. Measure, DLSS/FSR/XeSS file updates, AMD's FSR 4 switch and the Store work on every card.
- HelixSR 3.4.1: HLX DLSS, Preset K, HLX FSR 4 and HLX FSR 4 Full as upscaler choices in DirectX 12 games, each with how sure HelixSR's own GPU table is for your card ("Expected", "May work"…). Now for GTX 10/16, Radeon RX 400 to RX 9000 (and Steam Deck-class graphics) and Arc cards; RTX cards don't need it. Picking a mode switches the game to HelixSR Scaler, HelixSR's own OptiScaler, with an exact way back. Preset K is optional in the setup.

### Changes

- HelixSR's setup runs only HelixSR's build step: it never changes a game. Games set up with HelixSR 1.4.3 keep working.
- Older Radeon (RX 400/500, Vega) and GTX 10 cards are recognised by name.

## [1.8.0] - 2026-12-01

A Store you can install from, tidier Settings, and Updates for what's on your PC.

### New

- The Upscaler Store installs: every entry has its main button (Open, Add to a game, Get, Get on Steam). Apps (SCSKiller, Magpie, OpenNR Installer) are kept in Upshift's own folder and open from there; nothing is installed in Windows. Driver features open your driver's app.
- "Add to a game" shows what's missing on this PC and fixes it (turn on, allow, download, choose your file), then each game's status. Set up does a game's missing steps in one go, and Undo set-up puts everything back.
- New add-ons: DittoSR (with an OptiScaler test build), OptiScaler NR PreSR MFG (your own DLSS 5 file for neural rendering), and OptiPatcher as a Store add-on.
- HelixSR's setup and the DLSS 5 build's download are now in the Store.
- Store entries say what they need (other add-ons, official runtimes, a driver version, an SDK, your own file, the game's own settings, Windows version, card) and show each with a tick or a cross and its own button. "Get everything" does the automatic steps after one confirmation; Undo takes them back (shared runtimes stay).
- The only things Upshift installs for all of Windows are official runtimes from a fixed list (Microsoft Visual C++ Redistributable, .NET Desktop Runtime), downloaded from Microsoft and checked first. SDKs and drivers are never installed: Upshift links to them and checks again.
- "Did it work?": after the game runs, a game's page says the add-on is running, or what went wrong in plain words, with Report a problem.
- A game's page opens on Overview: "Best option for this game" picks the best way to upscale it on your card (its own DLSS/FSR/XeSS with updates and the driver's override, OptiScaler, a mod made for the game, an engine unlock, or a whole-screen upscaler), with the alternatives below. OptiScaler isn't suggested where it has nothing to take over; Install asks first there.
- The Upscaling tab is OptiScaler's control panel: Best quality / Balanced / Most FPS presets for your card, render resolution, sharpening, "If the game has problems" (spoofing, which upscalers OptiScaler takes over) and an OptiScaler.ini editor with Undo. Only settings your OptiScaler version has are shown, and changes made in OptiScaler's in-game menu are shown and kept.
- Store add-ons can add their own upscaler or frame generation to a game's choices, and mods made for particular games (Luma for Prey, Dishonored 2 and Deus Ex: Mankind Divided) show under "For your games".
- Measure comparisons list the settings that changed between two runs next to the frame-rate difference.
- AMDNR Launcher and NeuralHub in the Store, under "Recommended for your Radeon" on AMD cards. They are separate apps that set games up themselves: Upshift downloads them from their authors' GitHub releases (NeuralHub's own setup runs only when you press Run setup), and a game they set up says so on its Overview. Upshift doesn't install or update OptiScaler there until that app removes its files; Measure still works.
- Settings in categories (General, OptiScaler, Measure, Store & add-ons, Your files, Advanced) with a search box; one line of help per setting. New: page at start-up, open the logs folder, reset settings.

### Changes

- Updates lists only what's on this PC (OptiScaler and PresentMon always).
- Projects without a usable release are in a collapsed "Not installable yet" section.
- Store cards: short card tags on one line and no cut-off lines.
- Files for other graphics cards are under "Not used on this PC" in Settings > Your files.
- ANR is Beta and for every card; AMD-NR also on RX 6000; the DLSS 5 build for RTX 40 and newer. GTX 16 cards no longer count as RTX 20.

## [1.7.0] - 2026-11-15

The Upscaler Store, OptiScaler test builds per game, the FSR 4 model choice, and AMD's newest FSR files.

### New

- Upscaler Store: browse upscalers, forks and test projects, filtered to what works on your PC, and add them to a game. New entries arrive without an app update, and everything it installs comes out again exactly.
- OptiScaler test builds per game: allow them in Settings > OptiScaler, then pick Stable or Test build on a game's page. Back to Stable undoes the move.
- Choose the FSR 4 model per game: Auto, Full or Lite (on OptiScaler test builds), plus a default for new installs.
- AMD FSR SDK 2.4 (FSR 4.1.2) files for games that ship FSR, Vulkan games included.
- Experimental, in the Store: ANR frame generation (beta) and AMD-NR. Off until you add them; updates ask first and never run while the game does.
- Games with official DLSS 5 (NBA 2K27, Hogwarts Legacy, War Thunder, Where Winds Meet) say to turn it on in the game's menu.

### Removed

- The modified FSR 4.1.1b file is no longer offered: AMD's official FSR 4.1 covers RX 6000. Games already using it keep it until you switch.

## [1.6.0] - 2026-11-01

A new Measure overlay, installing on several games at once, and safer installs.

### New

- New Measure overlay: Ready, Recording and Result, with live FPS, a frame-time line and the bottleneck verdict.
- Choose what the overlay shows, its style, corner and opacity in Settings, with a live preview.
- Install OptiScaler on several games at once: Library > Select.
- "Updates for this game" lists every newer DLSS, FSR and XeSS file, ordered for your graphics card.
- "Allow AMD's FSR 4 upgrade" per game, for DirectX 12 games with FSR 3.1 (RX 9000; RX 7000 and RX 6000 in testing).
- Optional OptiPatcher add-on, from the OptiScaler team, checked against a fixed checksum.
- Per-game "Do this first" notes for your graphics card, starting with Silent Hill 2 on AMD.
- OptiScaler's menu key is shown under Play.

### Fixes

- The overlay no longer shows "Waiting for frames…" for the whole measurement.
- The fullscreen notice no longer appears in borderless games.
- The overlay no longer stays on screen after a measurement.
- Measure reads the right graphics card on PCs with two.
- Reinstalling OptiScaler keeps your own settings, or tells you which it can't keep.
- Removing OptiScaler on AMD and Intel cards warns about the game's DLSS setting first.
- Error messages no longer show folder paths with your Windows user name.

### Removed

- The CapFrameX suggestion.

### Not tested yet

- The overlay and Measure in a real game, and with Windows' permission prompt.
- OptiPatcher in a real game.
- AMD's FSR 4 upgrade with FSR 4 actually running in a game, and on RX 7000 or RX 6000.

## [1.5.0] - 2026-10-23

A live overlay while measuring, for any game, and CapFrameX as a companion tool.

### New

- **Overlay while measuring.** Turn on "Show overlay while measuring" next to Measure this game, for any game, with or without OptiScaler. A small box in a corner of the game's screen shows the live frame rate, the 1% low so far, the frame time and a recording dot with the time left. Pick the corner; Shift+F10 (Shift with your measuring key) hides and shows it. It's Upshift's own see-through window, fed by the same PresentMon capture: nothing is injected into the game. A game in exclusive fullscreen can't show it, and Upshift says once: "Overlay needs borderless or windowed mode in the game's settings." Measuring still works.
- **CapFrameX.** The Performance tab suggests CapFrameX (free, open source) for deeper frame-time analysis: "Get CapFrameX" opens its releases page, and "Open CapFrameX" starts it when it's installed. Upshift never bundles, downloads or changes it.
- The Performance tab says that Measure works in any game, with or without OptiScaler.
- **OptiScaler test builds (opt-in).** Settings has "OptiScaler test builds", off by default: untested development builds that may crash games. When it's on, the OptiScaler row on the Updates page offers the newest official nightly build as "Test build (date)", from OptiScaler's own nightly builds on GitHub (the Nightly Builds release points there) and nowhere else. Installing one works like a normal update and keeps your settings; "Back to stable 0.9.4" is one click away.
- **FSR 4 model.** With an OptiScaler build that has the setting (the current test builds; 0.9.4 doesn't), FSR 4's options have "FSR 4 model": Auto, FP8, INT8, INT8 RDNA 2 or INT8 Lite. Auto picks the best model for your card. INT8 RDNA 2 is for RX 6000. The values come from that build's own OptiScaler.ini. The FSR 4 switch also works with the test builds, whose INT8 setting has a new name.

### Not tested yet

- The overlay during a real measurement in a real game (tested with a stand-in capture, not with PresentMon and a game), and over an exclusive fullscreen game.
- "Open CapFrameX" with CapFrameX installed.
- The FSR 4 model picker: not yet tested on AMD hardware. OptiScaler's own notes say INT8 RDNA 2 and INT8 Lite exist only in AMD's Vulkan driver FSR.
- Test builds in a real game (tested on a stand-in game folder with the real 23 Oct 2026 build: install, settings kept, back to stable exactly, uninstall).

## [1.4.0] - 2026-10-20

Official FSR 4.1 on older AMD cards, a driver check, a "This PC" panel, and SCSKiller as a companion tool.

### New

- **Official FSR 4.1 on RX 6000 and Ryzen AI / Z2 graphics.** With AMD's Adrenalin 26.10.1 or newer, Upshift suggests OptiScaler's own FSR 4 on these cards and no longer suggests the modified 4.1.1b file or HelixSR. With an older driver it says "Update your AMD driver to 26.10.1 for official FSR 4.1". The modified FSR 4 files stay available under Advanced, for cards AMD doesn't cover (RX 5000, Radeon 680M/780M, Ryzen Z1).
- **Driver check.** Once a day, Upshift compares your graphics driver with the newest from NVIDIA, AMD or Intel. When there's a newer one, the graphics card box says "Newer driver available" with a link to the maker's release notes. Upshift never downloads or installs drivers; if the lookup fails, nothing is shown.
- **This PC.** Click the graphics card box for your processor, graphics card and driver (with its date), memory, Windows version and displays, with Copy as text. It never includes your Windows user name, PC name or folder paths.
- **SCSKiller.** The Performance tab suggests SCSKiller (free, open source) for shader stutter on first play: "Get SCSKiller" opens its releases page, and once it's installed (or you point Upshift at SCSKiller.exe in Settings), "Open SCSKiller" starts it. Upshift never reads, changes or downloads SCSKiller's files.

### Not tested yet

- Official FSR 4.1: not yet tested on a real RX 6000 with the new driver (tried with pretend cards and driver versions only). Ryzen Z2 handhelds are recognised by the processor's name.
- The driver check on AMD and Intel PCs: AMD's release notes pages answered from here; Intel's site refused the lookup, so Intel cards may never show the line.

## [1.3.0] - 2026-10-18

A simpler game page, a new DLSS 5 build, uninstall that can undo Upshift's changes to games, HelixSR (experimental, still in testing), a warning for Capcom RE Engine games, and a more flexible Measure performance.

### New

- **Simpler.** The game page has two tabs, Upscaling and Performance; Files and History are under Advanced. Upscaling shows the upscaler, frame generation and frame cap, with everything else under More options. Notes are one short line, with details in a tooltip; colour is kept for real warnings. The Library says what Upshift does: better upscaling in any game, one click, undo anytime.
- **A page for each game.** Picking a game opens its own page in place of the Library, with its art across the top, its name, store and graphics API, Install or Update, and Play. Back (or Esc, or the mouse's back button) returns to the Library at the same place.
  - **Warnings first** on the Upscaling tab: anti-cheat, needs repair, a damaged record, Battle.net and REFramework.
  - **Capcom RE Engine games** get the REFramework notice: where to get it, which file to copy where, and Check again. If OptiScaler is already there without REFramework, the notice offers to remove it.
- **A new DLSS 5 build for NVIDIA cards:** Upshift now uses Skynizz's OptiScaler DLSS 5 build (v1.2.1) in place of Dagherbou's OptiScaler_DLSSNR, which it no longer installs or updates. Official OptiScaler doesn't include Neural Rendering yet. The new build goes on top of the regular OptiScaler already in the game: only its OptiScaler.dll, OptiScaler.ini and its small forwarder DLL are added, never its own installer or tools, and "Switch back" still returns the game to the regular OptiScaler exactly. You still add your own nvngx_dlssnr.dll in Settings.
  - **Games already on Dagherbou's build** show "Move to the new DLSS 5 build" in their DLSS 5 section. It switches back to the regular OptiScaler exactly, then to the new build, and keeps Neural Rendering on or off, the hotkey and the sliders.
- **Uninstalling Upshift can undo what it did to your games.** The uninstaller asks "Also remove OptiScaler and Upshift's changes from your games?" (Yes by default). Yes removes OptiScaler and everything Upshift added from every game, puts back the game's own DLSS, FSR and XeSS files Upshift replaced. It works from each game's own record, so REFramework, saves, other mods and the files you supply in Settings stay where they are, and so does any file that changed since Upshift's change (listed). A game that's running, or has a file in use, is skipped and listed, and the rest carry on. Your OptiScaler settings are saved for a later reinstall unless you also delete Upshift's data. Updating Upshift never does this.
  - **Portable version:** Settings > "Remove Upshift from all games" does the same.
- **"Get FSR 4.1.1b"** in Settings, beside the FSR 4.1.1b file: it opens the release page on GitHub (Upshift still never downloads the file). When you choose the file, Upshift checks it against the release download you saved (found in Downloads, on the Desktop or next to the file) and says whether it's that release's file. A different file gets a warning, and you can keep it.
- **Measure** records frame-time spikes (frames that took more than twice the usual frame time) with each new result.
- **Battle.net games** get a warning on their game page and before OptiScaler is installed: most are played online, where changed game files can get players banned, so check that the game allows mods first.
- **Sharing results.** Each measurement can carry a note (resolution and in-game settings, which Upshift can't read), and can be copied as text or saved as an image with the game, the frame rates, the verdict, and the PC's processor, graphics card, memory and Windows version. "Export all results" saves every game's results as a CSV file to combine with other PCs. Shared results never include your Windows user name, the PC's name or a folder path.
- **HelixSR (experimental, still in testing), for AMD RDNA 1 and RDNA 2 cards (RX 5000 and RX 6000 series, and Radeon 680M-class graphics):** HelixSR is an unofficial project, not affiliated with NVIDIA or AMD, that runs NVIDIA's DLSS 3.7 network on Radeon cards without FSR 4. It's off by default. On those cards, the Updates page has a HelixSR row with "Set up". After you accept a notice (what HelixSR is, everything its setup downloads and from where, that its source code isn't published and nothing it ships is signed, and how long it takes), Upshift runs the HelixSR author's own setup once. It downloads only the HelixSR release Upshift has checked, verifies it and its scripts against pinned SHA-256 values, and stops with the real error if anything goes wrong, leaving nothing half-installed.
- **Setup progress you can leave:** the setup keeps running if you switch to another page, and the HelixSR row picks it up again when you come back. The time keeps counting through the last step (compiling shaders), which takes several minutes and prints nothing while it works. If the setup ends for any reason, including being closed from outside, Upshift notices and shows the result.
- **"DLSS 3.7 via HelixSR (experimental, still in testing)"** is then an upscaler choice in Direct3D 12 games with OptiScaler installed by Upshift. Choosing it points OptiScaler at HelixSR's files in Upshift's data folder; nothing is added to the game folder, and choosing another upscaler or uninstalling puts OptiScaler.ini back exactly. HelixSR and FSR 4 both use OptiScaler's FSR slot, so turning one on turns the other off, and Upshift says so.
- **Safety net:** if Upshift didn't close properly last time and a game is set to HelixSR, Upshift switches that game back to its previous upscaler at start-up and offers "Turn HelixSR back on".
- **Which option to pick in the game's own menu:** once OptiScaler is installed, its options say which upscaler to choose in the game's graphics menu: the OptiScaler wiki's advice for that game when it has some, otherwise DLSS when the game offers it, otherwise FSR 3.1, then XeSS. The same line shows when HelixSR is selected.
- **Capcom RE Engine games:** OptiScaler's wiki says these games need REFramework before OptiScaler works. Upshift recognises them by the engine's own files, not by name, and asks before installing OptiScaler into one without REFramework in its folder:
  - Games the wiki confirms (Resident Evil 2, 3, 4, 7, Village and Requiem, Devil May Cry 5, Monster Hunter Wilds, Monster Hunter Stories 3, Dragon's Dogma 2, Onimusha: Way of the Sword, PRAGMATA): "This game crashes with OptiScaler unless REFramework is installed first."
  - Any other RE Engine game: "Capcom RE Engine games usually need REFramework before OptiScaler will work. Check that REFramework supports this game."
  - Games the wiki says don't need it, such as Monster Hunter Rise, get no warning.
  - Both lists are in Upshift's online catalog, so they can change without an app update. Upshift never downloads or installs REFramework, and games with anti-cheat stay blocked as before.
- **Measure performance:**
  - Choose how long to measure, from 10 seconds to 30 minutes (60 seconds by default); Upshift remembers your choice.
  - Press the hotkey again during a measurement to stop early and keep the result.
  - Each result shows how long it really ran.
  - New: **Max FPS**, the best one-second average (not the single fastest frame), in results, history and the comparison. Older results show a dash.
  - New: **what held the frame rate back.** Each result says "Limited by your graphics card", "Limited by your processor", "Balanced" or "Limited by your frame cap" (when Upshift's frame cap or VSync sets the pace), with one line of advice: a lower upscaler quality when it's the card, frame generation when it's the processor. With frame generation on, the verdict is marked less certain.
  - The details behind it: how long the graphics card and the processor were busy and waiting per frame (from PresentMon's recording), GPU usage, processor usage and its busiest core, and peak video memory against what the card has (from Windows' own counters, no extra download). They're saved with each result and shown in the comparison and history; older results, or a counter a PC doesn't have, show a dash.
  - While waiting, Upshift says "Waiting for you to press F10 in the game" instead of just spinning.
  - **The hotkey works in more games.** Some games keep keys to themselves, so F10 never reached Upshift (for example Resident Evil Requiem). Upshift now also watches the key the way overlays do; the key still goes to the game as before.
  - **"Start in 10 seconds"** for games where no key works: press it in Upshift's window, switch to the game, and measuring starts by itself. "Stop and keep result" ends it early.
- **"Which upscaler should I pick?"** on RX 6000 cards compares HelixSR with FSR 4.1.1b and suggests trying both with Measure performance.
- **"Is it working?"** also reads HelixSR's own log and says whether its DLSS network actually ran. "Report a problem" includes that log, never HelixSR's network files.
- **Safe if something's missing:** if a game is set to HelixSR and HelixSR's files are gone, Upshift switches the game back to the upscaler it had before and tells you. "Remove HelixSR" switches every game using it back first, then deletes its files, and offers to delete the setup's tools too. If HelixSR's files are incomplete or can't be read (a setup that didn't finish, a damaged record), it shows as "Not set up" with the reason and a "Remove what's there" link; HelixSR's state can never stop Upshift from starting.

**Where HelixSR stands:**

- HelixSR's setup has completed once, on a Radeon RX 6600.
- HelixSR has never been run in a game.
- A crash of Upshift after that setup was hardened against, but it isn't confirmed fixed.

If you have an RX 5000 or RX 6000 card and try it, please tell us how it went, good or bad, with **Report a problem** (About page, or in the game's panel). On other cards the HelixSR row explains why it isn't needed.

### Not tested yet

These were tested only on test folders, copies or made-up data, not in a real game or a real install:

- The new DLSS 5 build running in a game, and "Move to the new DLSS 5 build" on a real game.
- Measure's hotkey in a game that keeps keys to itself (such as Resident Evil Requiem), and "Start in 10 seconds" with a real measurement.
- Removing Upshift from games through a real uninstall, and games in protected folders that need Windows' permission.
- The FSR 4.1.1b check with the real release file (Upshift never downloads it).
- HelixSR in a game (see above).

### Fixes

- The Measure length box no longer shows arrows that float over the text below while typing.
- A small "Esc" hint no longer pops up at random places on a game's page. Esc still goes back to the Library.
- Frame cap: the X clears the cap, and an empty box (or 0) means no cap; neither turns into 1 fps any more. The lowest cap is 10 fps. Clearing now always writes OptiScaler's "off" value (0) to OptiScaler.ini: before, a cap that was already in the file when Upshift first changed it (for example 40, set in OptiScaler's menu or restored with your settings) came back after saving.
- "Is it working?" before the game's first run now says "Run the game once, then press Check again."
- The PresentMon row on the Updates page showed a greyed-out "No download" when PresentMon wasn't on the PC; it's a working Download button again.
- Restoring your previous OptiScaler settings after a reinstall no longer brings back settings that pointed at HelixSR's files.

## [1.2.0]

Trust and troubleshooting: Upshift can now tell you whether OptiScaler is working, explains every uninstall, and makes reporting a problem easy.

### New

- **"Is it working?" for each game:** after you've played, the game's panel says what OptiScaler's own log shows, for example "According to OptiScaler's log: Working. The game's DLSS is being replaced with FSR 4." It also tells you when OptiScaler loaded but the game isn't using an upscaler it can take over (and what to pick in the game's menu), when OptiScaler didn't load (with the likely causes and what to try), or to run the game once first, with the date and time of the run it's based on. New installs turn OptiScaler's log on at its lightest level, which doesn't slow games down; for games installed earlier, press "Turn on the check". Shown for standard OptiScaler and its DLSS 5 build; the AMD-NR build's log hasn't been checked yet.
- **Uninstall that explains itself:** before removing anything, Upshift checks for problems and says how to fix each: the game or its launcher is still running ("Close the game and try again"), the folder needs Windows' permission ("Try again with permission" if the prompt was declined), or files changed since the install (listed, with "Leave them" or "Remove anyway and restore the originals"). Afterwards it checks the folder file by file and says "This game's folder is back to how it was before Upshift", or lists what remains with an "Open folder" button. Uninstalls and their results are kept in the game's change history.
- **Remove what Upshift added:** if Upshift's record for a game is missing or damaged, it lists the OptiScaler files it finds (the ones that may be the game's own are unticked) and its backed-up originals, and removes only what you tick.
- **Report a problem:** "Report a problem" on the About page and "Report a problem with this game" in each game's panel save one zip file to your Desktop for a GitHub issue: Upshift's and Windows' versions, your graphics cards, today's log and crash log, and for a game its OptiScaler settings and version, Upshift's record, the change history, OptiScaler's log and a list of the game's files (names, sizes and versions only). Your Windows user name is taken out of every path, your SteamGridDB key and other games are left out, and you see what's inside before it's saved. Nothing is sent anywhere. The GitHub issue forms now ask for this file.

### Fixes

- **An uninstall is never left half done without saying so:** if a file can't be removed (because the game has it open, say), everything else is still finished, the exact paths of what's left are listed, and trying again picks up where it stopped. Before, it stopped at the first such file, and trying again could mistake files it had already put back for files that had changed.
- **A missing backup is reported:** if Upshift's copy of a game's original file has gone missing, the uninstall says so (with the path) instead of skipping it.

## [1.1.0]

Everything new since 1.0.0 (versions 1.0.1 and 1.0.2 weren't released on their own).

### New

- **Measure performance:** each game's panel has a new section that measures how a game runs. Press "Measure this game", start the game, press F10 (you can pick another key in Settings) and play for 60 seconds; a beep marks the start and two beeps the end. You get the average frame rate and the "low points" (1% low), the two latest runs side by side with the difference, up to 10 older runs, and "What to try": a frame cap you can apply with one click, plus tips on quality and frame generation. Runs with frame generation on are marked. Windows asks for permission only for the short measuring step; Upshift itself stays a normal app. Nothing measured leaves your PC.
- **Frame cap:** a per-game frame cap in the OptiScaler options, using OptiScaler's own limiter. Type a number (empty means no cap); the hint under it uses your monitor's refresh rate, and you can pick the monitor when you have more than one. A "Show FPS counter" switch turns on OptiScaler's frame-rate counter so you can see what a game runs at first.
- **FSR 4.1.1b for RX 6000:** besides the 4.0.2c file, you can add the newer modified FSR 4.1.1b file in Settings. A game's OptiScaler options now have one "FSR 4" switch with a choice of source: OptiScaler's built-in FSR 4, your 4.1.1b file or your 4.0.2c file. Each game shows which one it uses, and there's a "Show FSR 4 watermark" switch.
- **Game upscaler files:** the NVIDIA DLSS, AMD FidelityFX and Intel XeSS rows on the Updates page now download the files games actually use. Each file in a game shows "In this game" and "Latest", with Update, Update all and Restore original per file.
- **About** has its own place in the sidebar, with an optional Buy Me a Coffee button. Upshift is free forever and never asks for donations anywhere else.
- **Upshift's own update** is the first row on the Updates page, "Check now" checks it too, and a dot on Updates in the sidebar shows when a newer Upshift is out.
- **Tidier game panel:** the list of changes Upshift made is collapsible and shows how many there are and the latest date; long suggestion notes show three lines with "Show all"; every collapsible section stays open or closed as you left it.
- **Middle-click auto-scroll** in the Library, the game panel and Settings.
- **Restore my previous OptiScaler settings:** your OptiScaler.ini is saved when you uninstall, and installing again offers your settings back.

### Fixes

- **App icon:** the Start menu and desktop shortcuts show Upshift's logo again. Installing over an older version replaces shortcuts that showed a blank page, and Upshift fixes its shortcuts at start-up if they point somewhere else.
- **Needs repair** now explains each file (what it is, the version Upshift installed, the version there now, what Repair will do), says when a game update probably put the game's own files back, and disappears as soon as the files are fine again. Repair keeps a game's own newer file as the original, so uninstalling puts it back.
- **Uninstall cleans up completely,** including OptiScaler's logs and the folders it made, and a leftover OptiScaler.ini no longer blocks an install.
- **The Library keeps your place:** changing a game refreshes only its card, and the selected game stays in view.
- **Updates page:** downloads show their progress in place, without the page jumping or closing what you had open.
- **OptiScaler.ini** keeps its spacing when Upshift changes a value, so turning a setting off restores the line exactly.
- **Crash log:** if Upshift ever closes unexpectedly, the error is written to logs\crash.log in Upshift's data folder.

### Files Upshift never ships

Upshift never downloads or bundles the DLSS 5 file (nvngx_dlssnr.dll) or the modified FSR 4 files (amdxcffx64.dll 4.0.2c, amd_fidelityfx_upscaler_dx12.dll 4.1.1b); you add those yourself. PresentMon, Intel's frame-timing tool used by Measure performance, is downloaded from its official GitHub page only if you use Measure.

## [1.0.0]

The first public release. Upshift is free, unofficial and open source (MIT License).

- **Finds your games** from Steam, Epic, GOG, Xbox / Game Pass, EA, Ubisoft, Battle.net, Heroic and itch.io, plus folders you add and an optional drive scan.
- **Shows what's inside each game:** its DLSS, FSR and XeSS files and versions (with names such as "DLSS 4.5"), DirectX or Vulkan, the engine and anti-cheat, together with PCGamingWiki info and suggestions from the OptiScaler wiki.
- **Installs OptiScaler in one click,** with a backup of every file it touches and an exact uninstall. Pick the upscaler, frame generation and DLSS model, with a "Which one should I pick?" guide for each.
- **Updates the DLSS, FSR and XeSS files** a game ships with to newer official ones, in one game or all of them at once. Every new file must be signed by NVIDIA, AMD or Intel, and "Restore original files" brings the originals back.
- **Keeps things up to date:** new OptiScaler versions (Stable or Beta) keep your settings, with "Undo last update" and repair for changed or missing files.
- **DLSS 5 (experimental):** switch a game to the DLSS 5 build of OptiScaler and back, with checks for your card and driver.
- **Play** games through their own store, with launch options, and see a dated list of every change Upshift made to each game.
- **Safe by design:** games with anti-cheat are never changed, games never start as admin, and admin rights are asked for only when a game folder needs them.
- **Installer and portable zip,** no admin needed. Upshift updates itself when you choose "Restart to update", and uninstalling keeps your data unless you ask.
