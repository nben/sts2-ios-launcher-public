# Build pipeline

The build uses Godot 4.5.1 .NET, .NET SDK 10.0.401, a .NET 9 runtime for tools, and Xcode 27.2. Setup provisions local tools and verifies dependency archives before extracting them. The dependency manifest specifies the exact sources and checksums.

The app's build uses no game file, and needs no Steam install. Only its final checks read prepared game files, when they exist, to compare the app against them. The game's assemblies are replaced by `STS2Mobile.GameStub`, which holds names only, and the game's files reach the app's data folder on the phone.

`./setup.sh` runs all of it, unsigned, and ends with `analysis/full-game-mono/FullGame.ipa`:

1. Provision the toolchain (.NET, LibraryBuilder with the `FullInterp` edit, Godot), FMOD, Spine, and the native texture encoder (`astc-encoder` and `bcdec`).
2. Generate static Steam serializers and stage the patched SteamKit2 (`scripts/stage-steam.sh`), and stage the edited Harmony (`scripts/stage-harmony.sh`).
3. Prepare the host project (staged native extensions, SteamKit2, Harmony and a placeholder icon) and write the game member reference list to `.tools/game-references.txt` (`scripts/list-game-references.sh`).
4. Export the Godot host (`scripts/export-host.sh`): the Xcode project and the main pack, with an empty stub in place of the app's library.
5. Prepare native lifecycle, presentation, orientation, appearance, haptics, file sharing, overlay and GPU watch files in the generated Xcode project (`tools/prepare_full_game_xcode.py`, run by `scripts/export-host.sh`).
6. Build the Mono app: `scripts/build-mono.sh --unsigned`.

`./setup.sh --prepare-only` stops before step 6, for a signed build next. `./setup.sh --install` replaces step 6 with a signed build and installs it on the connected iPhone (see "Signing and installing"). The Xcode scheme uses the Release configuration and physical-device libraries. It cannot build for a simulator. `scripts/simulator.sh` makes a simulator app from its output, for testing (`tools/mono/simulator_app.py`).

## The app build

`scripts/build-mono.sh` builds the app on Mono from a tree where `./setup.sh --prepare-only` has run, in about 3.5 minutes, most of it (about 2.5 minutes) the publish's AOT compile. It ends by running its check and scanning the IPA. Step logs are in `.work/logs/mono-*.log`, and the output is `analysis/full-game-mono/FullGame.app` and `FullGame.ipa`.

- It signs with `team` and `dev_bundle_id` from `.local/device.json`. `--unsigned` builds without signing. `--reuse-publish` repeats only the steps after the publish.
- It has its own copy of the sources and its own package folder in `analysis/full-game-mono`, and it reuses the export's Xcode project through APFS clones.
- `tools/scan_no_game_files.py` stops the build if the IPA holds a game file. When `analysis/game-files` exists, it also compares the IPA with those files.
- The app holds no game. On the first run it signs in to Steam, checks that the account owns the game, and downloads it into its data folder. From then on it runs the game from there: a mounted pack, a settings override and a Mono preload hook (`tools/mono/game_assembly_hook.c`).
- The game's code runs in Mono's interpreter, which needs eleven workarounds (listed under "Mono workarounds" below). The steps live in `tools/mono/`:
  - `MonoBuildTool`: the GodotSharp rewrites (workarounds 3, 7, 10), the P/Invoke listing and the check of game references.
  - `mono_library.py`: the source edits and binary patches (startup mode, workarounds 4, 6, 8, 11).
  - `pinvoke_table.py`: the P/Invoke override (workaround 9).
  - `check_mono_build.py`: confirms all eleven in the built files, that the library is stripped, and that everything the app and the game refer to is in the publish. To run it alone: `tools/python/bin/python3 tools/mono/check_mono_build.py`.
  - The host project sets workarounds 2 and 5, and `build_mono.py` sets workaround 1 and links the C files of workarounds 6 and 9.
- The app's library is stripped, and `analysis/full-game-mono/STS2Mobile.FullGame` keeps the symbols: read native crash reports against that copy. `REMOVED_ASSEMBLIES` in `check_mono_build.py` lists the .NET assemblies left out of the publish. When adding a patch profile for a new game version, rebuild with that game in `analysis/game-files`, so the check covers what it refers to. Names built in strings at run time are out of the check's sight, so also search the game for removed names.
- Every step is pinned in `tools/dependencies.json`: the LibraryBuilder pack archive in `downloads`, and `AppleBuild.targets` before and after its edit, `GodotSharp.dll` before and after its rewrite, `libmonosgen-2.0.a` (the source of the code the binary patches change), and the hot reload static component (`hot_reload_component_sha256`) in `mono`. A mismatch stops the build. The linked library has no pinned hash of its own, because Mono's AOT compiler embeds per-build module identifiers.

## Mono workarounds

The game's code, and the app's code that uses it, runs in Mono's interpreter (Mono 10.0.12, full AOT plus interpreter), while the rest is AOT compiled. Mono needs these eleven workarounds for that, numbered as in the code's comments and in `CHECKS` in `tools/mono/check_mono_build.py`, which confirms each in the built app. Besides them, setup edits the LibraryBuilder pack's `AppleBuild.targets` to the `FullInterp` AOT mode (`tools/setup_ios.py`), and `edit_autoinit` in `mono_library.py` makes startup call `mono_jit_set_aot_mode (MONO_AOT_MODE_INTERP)` in place of `mono_jit_set_aot_only (true)`.

1. The AOT compiler asserts in its dedup step. The publish sets `iOSLikeDedup=false` (`build_mono.py`).
2. The app's assemblies that use the game, `STS2Mobile.GameHost` and `STS2Mobile.GameAdapters`, cannot be AOT compiled: the game's assemblies are absent at build time and change with every game build, and an AOT module whose dependency is missing or changed is unusable. `0Harmony` is also interpreted at startup rather than AOT compiled. The host project's `InterpretGameAssemblies` target has all three interpreted, and the check also confirms the library exports Godot's entry point `godotsharp_game_main_init` exactly once.
3. The AOT compiler asserts on the custom modifier in the function pointer type of `Godot.Callable._trampoline`. The modifiers are stripped from GodotSharp (`MonoBuildTool`, `GodotSharpRewrites.cs`).
4. Mono's `key_from_id` calls `strcmp(NULL, ".dll")` for an assembly name without a dot, which crashes at startup. A one-instruction patch of the linked library (`patch_key_from_id` in `mono_library.py`).
5. In library mode CoreLib's globalization calls throw `DllNotFoundException` at the first culture lookup. The host project adds `libSystem.Globalization.Native` to `DirectPInvokes`.
6. Mono runs a class's static constructor whenever reflection invokes one of its methods, even for a BeforeFieldInit class, where CoreCLR waits for the first static field access, and the game depends on that timing. The eager class-init calls in `mono_jit_runtime_invoke` and `mono_interp_transform_method` are pointed at a shim (`invoke_class_init.c`, patched in by `patch_class_init` in `mono_library.py`).
7. GodotSharp's generic `Callable.From` hands an interpreter pointer to AOT code as a trampoline, which crashes. The 19 generic `Callable.From` methods are rewritten to pass one AOT trampoline (`GodotSharpRewrites.cs`).
8. An assembly embedded at an unaligned address silently loses every try/catch/finally in its interpreted methods. The embedded arrays are aligned to 16 bytes before the link (`align_bundled_resource` in `mono_library.py`). The game's own assembly is mapped from its file by `game_assembly_hook.c`, so it is page aligned.
9. Interpreted code that makes a P/Invoke itself, for example after tier-up inlines `Stopwatch.GetTimestamp`, cannot find the .NET native libraries, which are linked in statically. A P/Invoke override table is installed when the library loads (`pinvoke_table.py`).
10. Once the interpreter tiers a hot method up it inlines small AOT callees, and an inlined `Callable.From` handled a function pointer inside the interpreter, so Godot later jumped to a non-code address. Every GodotSharp method that creates, takes or calls a function pointer is marked NoInlining (`GodotSharpRewrites.cs`).
11. In library mode nothing starts Mono's finalizer thread, so no finalizer runs, every Godot object a managed wrapper holds stays, and iOS ends the app at its memory limit after about nine minutes of play. Startup starts it (`edit_autoinit` in `mono_library.py`).

## Signing and installing

`./setup.sh --install` is the path in `README.md`. Once its own Python is installed, and before the toolchain download, it fills in `.local/device.json` (gitignored) and checks the iPhone, then runs the setup, the signed build and the install. `tools/install_app.py` does the signing values and the install:

- `team`: one of the teams signed in to Xcode, read from Xcode's preferences. With more than one, `--team` picks it.
- `dev_bundle_id`: the same random identifier as `.local/signing.json`, so it is free on any team. Changing it installs a second app with an empty container.
- `device_udid`: the connected iPhone, from `devicectl`. With more than one, `--device` picks it. The build names it as its destination with `-allowProvisioningDeviceRegistration`, so Xcode registers it with the team; a free Apple ID's team has no profile without a registered device.

Values already in the file are kept, and other keys in it are left alone. `tools/python/bin/python3 tools/install_app.py` installs the last signed build again, and `--configure-only` only writes the file. `devicectl device install app` over an installed app with the same bundle id and team keeps its container (`Documents`, saves, the downloaded game) and its Keychain items (the Steam sign-in). That is how a free Apple ID's app is renewed after 7 days.

To keep a second copy beside the first (another checkout of the repository), give it its own `bundle` in `.local/signing.json` and `dev_bundle_id` in `.local/device.json`. Two optional keys in `.local/signing.json` tell the copies apart on the home screen: `name`, the name under the icon (up to 30 letters, digits, spaces, dots, dashes or underscores), and `icon`, a 1024 x 1024 PNG given as a path inside the repository, from its root. Run `./setup.sh --prepare-only` after changing them.

## Releases for people with no Mac

`.github/workflows/build-ipa.yml` runs only by hand or for a pushed `v*` tag. It writes `.local/signing.json` with the bundle id `io.github.<owner>.sts2mobile` (one per repository owner, so AltStore and SideStore updates keep the app's data), runs `./setup.sh --prepare-only`, the tests and `scripts/build-mono.sh --unsigned`, scans the IPA, and keeps it as the run's artifact for 7 days. Every run sets `STS2_APP_BUILD` from the run number. A tag must match the app's version, `config/version` in `src/STS2Mobile.FullGame/project.godot` (`v1.2.0` needs 1.2.0), or the run stops, so raise that first; the run then publishes `STS2Mobile-<version>.ipa`, `icon.png` and `altstore-source.json` (from `tools/make_altstore_source.py`, which reads the IPA's `Info.plist`) as a GitHub Release. Pushing a workflow file needs a token with the `workflow` scope.

Every build takes the version from `config/version`, with the same number as its build unless `STS2_APP_BUILD` is set. `STS2_APP_VERSION` and `STS2_APP_BUILD` override them for `scripts/build-mono.sh`.

## Game files on the Mac

The app downloads the game itself. `scripts/prepare-game-files.sh` makes the same files on a Mac from the Steam install of the supported version, for the tests on the real game and for copying onto a test install. It reads the installed game and writes only into generated folders:

1. Verify the supported game assembly and asset-pack hashes.
2. Extract and audit resources, remove Sentry, convert phone textures to ASTC, limit particle pre-simulation, and prepare the shader inventory.
3. Build the platform boundary and the adapters, patch the game assembly, check the code mods listed in `mods/builtin.json` against their pinned hashes, and weave their patches in.
4. Check every game reference of the game-facing assemblies against the patched game.
5. Write `analysis/game-files`, which goes into the app's `Documents/game`: the game's own assemblies and pack. The app makes the assembly, the converted textures and the pack it runs from those.
6. Write `analysis/full-game-reference/FullGame.pck`, the Python tools' game pack, which stays on the Mac for `tests/GamePack.Tests` to compare with.

Under a minute when the extracted stages are reused. `--check` only verifies the installed game's version.

## Changing the app

- After changing anything under `src/`, `tools/` (apart from `tools/mono/`) or `scripts/`, run `./setup.sh --prepare-only` (about 35 s once the tools are there) before `scripts/build-mono.sh`, or the build stops at its inputs check. Then `./setup.sh --install`, or `scripts/build-mono.sh` and `tools/python/bin/python3 tools/install_app.py`.
- `scripts/test.sh`: the Python and .NET tests and the Steam wire checks, about 30 s, after `./setup.sh --prepare-only`. Without a Steam install, the tests on the real game and on Steam's cached manifest report as skipped. The game pack tests also need `scripts/prepare-game-files.sh`. The test on real mods' packs (`RealModExportsLoseOnlyTheirExportLeftovers`) runs only with their `.pck` files as their authors released them in `.local/mod-packs` (QuickRestart v1.2.1, BaseLib and DamageTracker, pinned by hash in the test), and is skipped without that folder.
- `scripts/simulator.sh` makes a simulator app from the device build and installs it on the "iPhone 11 Pro" simulator, or "iPhone 18 Pro" when there is none (one of them must exist; `STS2_SIMULATOR=<name>` picks another, such as `STS2_SIMULATOR="iPad Pro 13-inch (M5)"`; `--no-install` only makes the app); `scripts/simulator-run.sh` launches it on that simulator and presses the launcher's buttons for you: `scripts/simulator-run.sh <name> <labels|to|press> <regex> <timeout> [ENV=VALUE ...]`, with its log in `.work/simlogs`. It finds the simulator and the app's bundle id itself (`tools/mono/simulator_app.py --print-target`). The switches are listed below. The simulator shares the phone's code, not its speed, memory or heat.
- On the iPhone Duo simulator, select the screen in Device Hub before you run `scripts/simulator-proof.sh`. For the outer display use `STS2_SIMULATOR="iPhone Duo" STS2_SIMULATOR_DISPLAY=primary scripts/simulator-proof.sh outer hud-standard 300`. For the inner display, open the Duo and use `STS2_SIMULATOR_DISPLAY=primary-1` with a different capture name. Other simulators use their default display.
- `STS2_FULL_GAME_VERBOSE=1 ./setup.sh` makes a diagnostic build whose game log records every resource load and shader cache miss. The logging costs time on the phone, so leave it unset for play.
- `scripts/build-mono.sh --host-only`: when only `src/STS2Mobile.GameHost` changed since the last full build, compiles the game host alone and puts it into the last build's output, in seconds rather than minutes. It refuses when anything else changed. For test builds only.
- `tools/python/bin/python3 tools/mono/analyze_session.py <log>` reads a play session from the game's log (`Documents/full-game-startup.log` in the app's container), from its `[stats]` samples: frame rate, memory, heat and battery.
- `tools/python/bin/python3 tools/scan_no_game_files.py analysis/full-game-mono/FullGame.ipa`: the scan for game files. The build already runs it.
- `git status --porcelain -uall` must never show a game file (`.dll`, `.pck`, extracted resources) as untracked or staged. They belong only in the gitignored folders.

### Test switches

Each is an environment variable, passed to `scripts/simulator-run.sh` as `ENV=VALUE` (or to `xcrun devicectl device process launch --environment-variables` on a phone). They only change what the app does when set.

- `STS2_AUTO_TAP=<label|label|...>`: the launcher presses those buttons, in order, as they appear. Each screen is logged as `Screen [step]: text | buttons`. A fresh install asks about Steam Cloud saves before Play: pass `Keep the saves on this iPhone` to leave them alone.
- `STS2_SCREEN=<name>`: opens one launcher screen with made-up content and nothing else, for a screenshot (the names are in `LauncherPreview.cs`; `account-signout` shows the sign-out confirmation).
- `STS2_APPEARANCE=light|dark|system`: overrides launcher and UIKit setup overlay Appearance for that launch only without changing the saved preference (`LauncherAppearance.cs`).
- `STS2_FREE_BYTES=<n>` stands in for the free space; `STS2_START_FAILURE=start|unsupported` and `STS2_PREPARE_FAILURE=1` stand in for those failures.
- `STS2_CLOUD_SEND_DRY_RUN=1`: a Send does everything but the upload calls and logs what it would send. A Send whose confirmation `STS2_AUTO_TAP` presses is refused unless `STS2_CLOUD_SEND_REAL=1` is also set.
- `STS2_AUTOSLAY=<seed>`: the game's own automatic player plays a whole new run and returns to the menu, logging `[AutoSlay] [MemProfile]` lines per room. Pass `STS2_AUTO_TAP=Play` too. It replaces the saved run and changes unlocks, so copy `Documents/steam` first and restore it after.
- `STS2_STEAM_DROP_AFTER=<seconds>` closes the Steam connection that long after each lobby is entered or created.
- `STS2_CHECK_VOICE=1` runs the voice audio once at startup (grant the microphone first with `xcrun simctl privacy <udid> grant microphone <bundle id>`).
- `STS2_TEXTURE_OPTIONS=<workers,large threads,batch MB,large MB>`: four positive whole numbers that tune the texture conversion during preparation, for measuring it without a rebuild. Anything else leaves the defaults.
- `STS2_MODS=1` or `0` turns the launcher's mods switch on or off for that launch only; the saved choice is not changed.
- `STS2_IMPORT_MOD=<name>.zip` imports that zip from the app's `Documents` during preparation, through the same importer as **Import from Files**. It skips the question a code mod asks, so it is for tests only.
- `--headless` as a launch argument runs preparation with no renderer.
- `STS2_PORTRAIT_PROOF=<mode>` (`PortraitProof.cs` and the `PortraitProof*.cs` files beside it) opens a portrait or landscape state directly and logs each step as `Portrait proof` lines, with what does not fit the screen and the touch targets under 44 points. Settings: `settings-off`, `settings-default-on`, `settings-live-on`, `settings-live-off`, `relaunch-portrait`, `screen-fit`, `graphics-settings-landscape`. Menus: `compendium-portrait` and `mode-menus-portrait`. Fights and runs: `combat-suite`, `between-suite`, `map-acts`, `map-routes`, `map-routes-landscape`, `loot-rows-landscape`, `read-card-landscape`, `discard-grid-portrait`, `run-potion-5`, `run-relics-30`, `run-relics-30-page2`, `hand-bosses-shop` (a run as The Fool with thirty relics: the Touch of Orobas tip, the hand's motion, End Turn under a held card, bosses and elites, a scroll that starts on a card, the shop under the relic strip), `enemy-size` and `enemy-size-bosses` (each creature's drawn size in small and large portrait fights), `portrait-combat-clarity` (enemy rows, intents and tips in portrait fights of two to five enemies), `landscape-end-turn` (End Turn's touch area clear of enemy health bars and intents in landscape fights of three or more enemies), `events-landscape` (every event and ancient in landscape: options inside the safe area, text at 11 points or larger, long text scrolls), `event-kill-glow` and `event-kill-glow-landscape` (at 1 HP, in portrait and in landscape, the Abyssal Baths' option that would kill the player is the only one lit by the game's red glow, which keeps its margin around the taller phone rows), `jump-audit` (buttons and text that move after settling on each between-fight screen). Screen audits: `audit-menus`, `audit-run`, `audit-victory`, `audit-victory-landscape` (both rotate on the victory screen, return and tap Continue), `audit-landscape`, `landscape-ux`. Touch: `touch-suite` and `touch-suite-landscape` (the same fight in each orientation), `touch-rewards`, `touch-choices` and `touch-choices-landscape`, `switch-mid-choice`, and `landscape-hand-choices` (landscape hand and choice controls). Use `deck-browse` for browsing and sorting the portrait deck and `portrait-combat-touch` for attack targeting and End Turn. Use `inspect-combat` and `inspect-combat-portrait` for the fight, and `inspect-combat-change` to invalidate a pending action. Use `inspect-rewards` and `inspect-rewards-landscape` for inspecting loot. Run `selection-grid` and `choice-consequences` in landscape or add `-portrait` to either mode. Multiplayer: `steam-lobby`. `scripts/simulator-proof.sh <name> <mode> <timeout s>` runs one mode: each step waits for an acknowledgement, which the script sends after keeping a screenshot of the step in `.work/shots/<name>/` (without it, a step waits about two minutes). Every mode but the menu modes, `audit-menus`, `steam-lobby`, `resume-sequence` and the settings modes other than `screen-fit` starts a run, which changes the profile: a won fight adds to its counters, and `audit-run`, `audit-victory` and `audit-victory-landscape` finish the run and record the result. Copy `Documents/steam` first and restore it after.
  - To run these checks silently, use a separate simulator profile. With the game closed, set `volume_master`, `volume_bgm`, `volume_ambience` and `volume_sfx` to zero in that profile's `Documents/steam/<account>/settings.save`.
  - `mode-rotation` checks Host and Custom in both landscape fits. It switches to portrait and back, cycles the Ascension settings and restores the starting level. On builds with Blitz and Dread it also checks the mode dropdown and opens the rules in both orientations. Use a simulator profile with the modes unlocked.
  - `jump-audit-landscape` tracks the corner buttons and card piles for 90 frames each time a screen opens. It checks for jumps, changes of direction and unwanted tooltips. Use `jump-audit` for the portrait screens between fights.
  - `hud-start` shows the first fight with the starting deck, gold and potion slots. It checks both orientations with the timer off and on, then adds five relics and two potions and checks the same fight again.
  - `hud-standard`, `hud-daily` and `hud-custom` check the same fight in both orientations, including the room, floor, boss, timer and active modifiers. Standard checks that tapping neighbouring relics opens the correct descriptions. Daily and Custom use local test runs. On builds with Blitz and Dread, use `hud-blitz` for the route and floor history, `hud-dread` for the boss and map, and `blitz-shop` for the shop's remaining choices.
  - Use `shop-potions` to browse merchant cards, check their localized details, and verify the price, wallet, deck and potion belt after purchases. Use `choice-order` to verify Skip and Choose. Both modes accept a `-portrait` suffix. Pass `STS2_PROOF_LANGUAGE=eng`, `jpn` or `deu` after the runner timeout to select the game's language.
  - On a prepared simulator profile with backed-up saves, `run-sequence` and `run-sequence-portrait` play through a fight, reward, shop and map, and write a game checkpoint. The runner rotates the simulator and backgrounds the game during a drag and a pending reward. Follow with `resume-sequence` to verify the checkpoint through Continue. Add `STS2_PROOF_OFFLINE=1` to deny external .NET connections for that simulator process and verify cached Play.
- `STS2_PORTRAIT_NOFIT=1` turns off the portrait fit (`PortraitScreenFit`) for screens with no layout of their own, so a proof run can measure how wide each one needs.
- `STS2_GPU_FAULT_TEST=1` treats every Metal command buffer as failed from 60 s after launch (`native/gpu_watch.mm`), to show the screen the app puts up when the picture stops.
- `STS2_MISSING_GAME_REFERENCE=1` adds a synthetic missing game member to the preparation reference check (`GamePreparation.cs`, `GameAssemblyPreparation.cs`), to test refusal of an incompatible game build.

### Test mods

Three mods in `tests/` check on the simulator that imported mods run as on a PC. Setup and the tests do not build them: build one, import it, and read the game's log, where each of its lines starts with the mod's name and a colon.

- `tests/HarmonyCheckMod`: Harmony patches of the game and of the mod's own methods (prefixes, postfixes with `__state`, finalizers, reverse patches, transpilers, getters, protected members, async methods, overloads, a manual `Harmony.Patch` in a fight), what a mod sees of the platform and dynamic code, and what it reaches on the network and through the app's Steam connection. Build it with `dotnet build tests/HarmonyCheckMod -c Release -o <folder>`, and zip `HarmonyCheck.dll` and `HarmonyCheck.json` unchanged in a folder `HarmonyCheck/`.
- `tests/ScriptSceneMod`: a scene whose script is a class of the mod's own assembly. `tests/ScriptSceneMod/build-package.sh <zip>` builds the zip as a Godot export ships it.
- `tests/SelfLoadingMod`: a mod that loads a library, a data zip and a manifest of their hashes from its own folder, and patches the library with Harmony. `tests/SelfLoadingMod/build-package.sh <zip>` builds the zip. Run it with `NUGET_PACKAGES` unset: in the repository's package folder, which `scripts/test.sh` sets, the repository's style rules stop the build on Krafs.Publicizer's source file.

To run one, delete an earlier import's `Documents/mod-inputs/<id>/` and `Documents/mods/<id>/` in the app's data container (`xcrun simctl get_app_container <udid> <bundle id> data`), since a test import cannot answer the question about replacing a mod. Copy the zip into `Documents/` there and launch with `STS2_MODS=1 STS2_IMPORT_MOD=<name>.zip`, which logs `Mod import Installed`. A mod folder copied into `Documents/mods/` by hand is not loaded. HarmonyCheck's Steam lines need Steam multiplayer for the launch (`STS2_AUTO_TAP='Steam multiplayer this launch|Play'`).

## Local state

- `tools/ios-dotnet`, `tools/python`, and `.tools`: tools and download cache.
- `vendor`: the FMOD and Spine libraries setup downloads and checks.
- `analysis`: extracted assets, staging manifests, compiler outputs, and the generated Xcode projects.
- `src/STS2Mobile.FullGame/staged`, `addons`, and `icon.png`: prepared host inputs, none from the game.
- `.local/signing.json`: bundle identifier and development team captured from the generated Xcode project before regeneration.
- `.local/device.json`: the signing team, bundle id and iPhone for the signed build and the install.
- `.work` holds local logs and simulator screenshots.

These paths are not publication files. Do not share generated game packs or compiled assemblies as part of the source repository.

## Updating inputs

A different game version needs its own patch profile: the patches, their count guards and the input hashes are written for the two builds Steam serves now, v0.115.0 on the beta and v0.111.1 on Stable. Only those are supported. Never replace expected hashes just to make setup accept a new game build.

Moving to a new game version:

1. Get the new build's files on the Mac. Steam installs one branch; the depot manifest id is the name of `depotcache/2868842_<manifest>.manifest` and `InstalledDepots` in `steamapps/appmanifest_2868840.acf`. For the other branch, `app_info_print 2868840` in Steam's console (`steam://open/console`) lists each branch's manifest under depot 2868842, and `download_depot 2868840 2868842 <manifest>` fetches it into `~/Library/Application Support/Steam/Steam.AppBundle/Steam/Contents/MacOS/steamapps/content/app_2868840/depot_2868842/`.
2. In `tools/dependencies.json`, `game` is the beta's build and `previous_game_profiles` holds Stable's when it is another build; drop every other profile. Write a profile from `shasum -a 256` of its files (`release_info.json`, the pack, `sts2.dll` and the other assemblies), never from an error message, with the pack's entry count as `pack_entries`.
3. When the beta's build changes, bump the version in the profile ids together: `tools/profiles.py` and `TextureProfile` in `src/STS2Mobile.GamePack/GamePackBuilder.cs`.
4. Run `./setup.sh --prepare-only` and `scripts/prepare-game-files.sh` (with `--game-path <folder>/SlayTheSpire2.app` for a build outside Steam's install), and fix each patch that fails in `src/STS2Mobile.GamePatcher`. Both builds run the same patches, so a renamed target is found by either name (`GamePatch.Method(type, name, earlierName)`). Compare the patch report (`analysis/full-game-managed/public/game/profile.json`) with the other build's, and look at every method whose patch moved.
5. Copy `keptOriginal` from `analysis/full-game-textures-astc-v1/texture-report.json` into the profile's `textures_kept_original`.
6. Run `scripts/test.sh` on each build. It tests the build in Steam's install and the one `scripts/prepare-game-files.sh` last prepared; for the other, prepare it with `--game-path`, run `STS2_GAME_DATA=<folder>/SlayTheSpire2.app/Contents/Resources/data_sts2_macos_arm64 scripts/test.sh`, then prepare Steam's install again. Then build, and set up the new version on a phone. Measure setup's peak disk use for `peak_disk_bytes` (on the Mac, the eight downloaded files plus the two packs in `analysis/full-game-reference`, which the app makes byte for byte), play a fight, and only then pin the installed-game tests' output hashes for that version.

Python packages are pinned by wheel hash in `tools/requirements.txt`; to change one, replace its version and its `--hash` with the values PyPI lists for the `cp313` macOS arm64 wheel. NuGet packages are locked in the `packages*.lock.json` next to each project: the plain file for ordinary builds and tests, and one per runtime for the iOS builds, whose dependencies differ: `packages.ios-arm64.mono.lock.json` for the Mono publish, and in `src/STS2Mobile.FullGame` also `packages.ios-arm64.lock.json`, `packages.iossimulator-arm64.lock.json` and `packages.iossimulator-x64.lock.json` for the stub slices Godot's iOS export restores. After changing a package reference, run the restores once with `RestoreLockedMode=false` in the environment (for example `RestoreLockedMode=false ./setup.sh`, `scripts/build-mono.sh` and `scripts/test.sh`), check the changed lock files and commit them.

### Multiplayer mod builds

Reference `src/STS2Mobile.ModApi/STS2Mobile.ModApi.csproj` or its built `STS2Mobile.ModApi.dll` with copy-local disabled. The launcher supplies the assembly at runtime. The API namespace is `STS2Mobile.ModApi`. Use `Multiplayer.Lobbies` for Steam discovery, membership, metadata and chat. It is null in a launch with code mods unless the player turned on Steam multiplayer for that launch on the launcher, so a mod that needs it checks for null and tells the player to turn it on. In such a launch the app signs in to Steam once, before the game starts: if that connection drops, lobby calls fail (a search returns null) until the player closes and reopens the app, so say that rather than retrying. Call `Multiplayer.RequestSteamProfile(steamId)` on the game thread when a player selects a teammate. It returns true when the launcher presents its Open or Cancel prompt. Lobby events arrive on Steam's threads. `Multiplayer.Voice` exposes permission state, capture and playback of 16 kHz mono PCM on the game thread.

For relay access, include an optional `<mod-id>.cfg` beside the DLL and manifest in the import zip. Set `relay = wss://<host>` with a DNS hostname and no path. Call `Multiplayer.GetRelay()` from the mod assembly. When it returns a transport, call `Open(region, listener)` and dispose the socket when finished. A missing or declined relay leaves the mod free to use lobby chat. Do not include the API DLL in the zip.

## Troubleshooting

- **Unsupported game hash (game files only):** supply a tested build's installation (v0.115.0 or v0.111.1; `--game-path` for one outside Steam's install). A matching version label alone is insufficient.
- **Missing Xcode components:** finish Xcode's first-launch setup and install its iOS platform.
- **Signing error:** check `team` in `.local/device.json` is your own team, signed in to Xcode. Do not copy another person's certificate or provisioning profile.
- **Stale prepared inputs:** rerun `./setup.sh`, then reopen or rebuild the generated project.
- **Dependency download failure:** retry setup. Unverified downloads must never become staged inputs.

Only `./setup.sh --install`, `tools/install_app.py` and a signed `scripts/build-mono.sh` touch a phone: the signed build reads the phone's id and registers it with the team, and the other two install the app. None of them reads device saves or publishes anything.
