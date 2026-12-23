# STS2 Mobile

Play Slay the Spire 2 on your iPhone. Build this app on your own Mac, or, with no Mac, install the
released IPA from Windows with your own Apple ID. When you open it and sign in to Steam with an account that
owns the game, it downloads the game from Steam and prepares it for the phone.

Neither this repository nor the released app holds any of the game: you still need to own it on Steam. It is
an unofficial fan project, not made or endorsed by Mega Crit or Valve.

## Is it safe?

- **Your password goes only to Steam.** You sign in on Steam's own servers, as the Steam app does. The app
  never stores your password, only the sign-in Steam gives back, encrypted on your iPhone.
- **There is no server of ours.** Without code mods, the app talks only to Steam and Mega Crit, plus a
  multiplayer relay if you approve it for an imported mod (imported code mods run in the app process; see
  [Mods and multiplayer](#mods-and-multiplayer) and [NETWORK.md](NETWORK.md)). There are no analytics, ads or
  tracking, and the game's own crash reporting and stats uploads are taken out.
- **Nothing happens behind your back.** The game downloads, updates and syncs saves with Steam Cloud only when
  you press the button for it.
- **You can read every line.** The app is built from this code, on your Mac or by this repository's
  GitHub Actions workflow, whose log anyone can read.

The details are in [Security and privacy](#security-and-privacy) below.

## What you need

To build it yourself (with no Mac, see [Install without a Mac](#install-without-a-mac-windows)):

- A Mac with Apple silicon (M1 or later) and about 20 GB free.
- Xcode 27.2 (other versions are refused), opened once, with your Apple ID added in **Settings > Apple
  Accounts**. A free Apple ID works.
- An iPhone with iOS 15 or later and its cable, with about 5.5 GB free during setup and 2.5 GB after.
  I've tested the app on an iPhone 11 Pro. I've also checked the layout on the iPhone SE (3rd generation),
  18 Pro, both iPhone Duo screens and [iPad](#ipad-and-livecontainer) in the simulator.
- A Steam account that owns Slay the Spire 2. The game does not need to be on the Mac.

## Install

1. Fork this repository on GitHub and clone your fork:

   ```sh
   git clone https://github.com/<you>/sts2-ios-launcher-public.git
   cd sts2-ios-launcher-public
   ```

2. Connect the iPhone by cable, unlock it and tap **Trust** if it asks. Turn on **Settings > Privacy &
   Security > Developer Mode** and restart it. (If Developer Mode is missing, open Xcode's **Window >
   Devices and Simulators** with the iPhone connected, then look again.)
3. Run:

   ```sh
   ./setup.sh --install
   ```

   The first run downloads its own tools (about 6 GB, into this folder) and takes about 15 minutes; later
   runs take about 5. If it finds more than one team or iPhone, it lists them: run it again with
   `--team <id>` or `--device <udid>`.
4. With a free Apple ID, trust the app once: **Settings > General > VPN & Device Management**, tap your Apple
   ID, then **Trust**.

## Install without a Mac (Windows)

The app cannot be built on Windows (Apple's tools for iPhone apps run only on a Mac), so this repository's
GitHub Actions workflow builds it on GitHub's Macs and publishes it on the **Releases** page as an IPA file.

**What the IPA is.** An unsigned iPhone app. It holds none of the game and no one's personal information.
An iPhone only installs apps signed by an Apple ID, so a sideloading tool signs it with **your own Apple ID**
on your PC and installs it. A free Apple ID works. Sideloadly, AltStore and SideStore need no account of their
own: they only ask for your Apple ID, which they use with Apple to make the signature, and Apple may ask for
your two-factor code.

**You need:** an iPhone (iOS 15 or later) and its cable, a Windows PC, an Apple ID, and a Steam account that
owns Slay the Spire 2. The phone needs about 5.5 GB free during setup and 2.5 GB after.

### With Sideloadly

1. Download the newest `STS2Mobile-<version>.ipa` from this repository's **Releases** page.
2. On the PC, install iTunes from Apple's website (not the Microsoft Store version), so Windows can talk to
   the iPhone, then install [Sideloadly](https://sideloadly.io).
3. Connect the iPhone by cable, unlock it and tap **Trust**.
4. Open Sideloadly, drop the IPA on it, pick your iPhone, type your Apple ID and press **Start**. Type the
   Apple ID password and, if asked, the two-factor code.
5. On the iPhone, turn on **Settings > Privacy & Security > Developer Mode** and restart. The switch appears
   only once a sideloaded app is installed; if the iPhone already has it on, skip this.
6. Trust your Apple ID once: **Settings > General > VPN & Device Management**, tap your Apple ID, then
   **Trust**.
7. Open **STS2 Mobile** and follow [First launch](#first-launch): sign in to Steam, and the app downloads the
   game from Steam.

**Every 7 days with a free Apple ID** the app stops opening. Do step 4 again with the same IPA and the same
Apple ID: it installs over the old app, so the game, your saves and your sign-in stay. **Do not delete the
app from the iPhone**: that deletes the game and the saves on it. A newer release installs over it the same
way. A free Apple ID can have three sideloaded apps at once.

### With AltStore or SideStore

Install [AltStore](https://altstore.io) (with AltServer on the PC) or [SideStore](https://sidestore.io) by their
own instructions, then add this source in their **Sources** tab:

```text
https://github.com/MikeMikerson/sts2-ios-launcher-public/releases/latest/download/altstore-source.json
```

Install **STS2 Mobile** from the source, then do steps 5 to 7 above. AltStore and SideStore show new releases
and renew the 7 days for you (AltStore while AltServer runs on the same Wi-Fi). They count toward the three
apps.

### Your own build, still without a Mac

Fork this repository, open **Actions > Build IPA > Run workflow** in your fork, and after about 15 to 20
minutes download the IPA from the run's **Artifacts** (a zip with the IPA inside). Pushing a tag such as
`v1.0.0` to your fork also publishes a release with its own AltStore source, at the address above with your
fork's owner and name.

## First launch

Open **STS2 Mobile**. It walks you through signing in to Steam (password and Steam Guard code, or a QR code
scanned with the Steam app), checks that you own the game, downloads it (about 1.2 GB), prepares it (about 2
minutes) and warms up its effects (about 6 minutes). Keep the app open during setup. If setup is interrupted, open the app
again to continue. When it asks, close the app and reopen it. If the saved effects are missing or incomplete,
the app warms them up again without another download.

When both versions are available, choose **Stable version** for the regular Steam release or
**Beta version** to try changes still in testing. A save from one version may not open in the other.

After that it opens on **Play**, which starts the game without connecting to Steam, so you can play offline:
your ownership was already checked when you signed in and downloaded. Below it, **Settings** configures
Appearance (`System`, `Light` or `Dark`), launch orientation (`Start in Landscape` or `Start in Portrait`),
landscape screen fit (`Safe area` or `Full screen`), In-game haptics, Battery saver, Render resolution, Lower FPS when idle, and
Cool down when hot; **Game version** updates, switches or deletes the game; **Cloud saves** gets your saves
from Steam Cloud, sends them there, or opens **Save backups**; **Steam account** changes the account or signs
out; **Mods** manages mods; **Tools** shows a storage breakdown (game files, mods, save backups, and shader
cache), offers **Clear shader cache** (effects are prepared again at the next start, with no new download),
**Save backups** (manual backups, validated `.zip` save export/import via Files and the Share Sheet, and
automatic backups made before Cloud Get, Cloud Send, branch switches, Unlock all, restores, and imports),
**Share game log**, and **Unlock all** (the game's own `unlock all` command, applied when the game starts
next, after a backup of your saves); and **About** shows the app's version, what it sends where, the
components it holds, and a link to the app's releases on GitHub, where you can see whether a newer version
is out. None of them touch your saves without asking. After Unlock all, do not press Send under Cloud saves
if you want to keep the progress you have on a computer.

If you have both **Standard saves** and **Modded saves**, choose which to send under **Cloud saves**.
Both use the same save slots on Steam. **Get from Steam Cloud** updates both sets of profiles on
your iPhone. It can replace your Modded profiles even when your Standard saves already match Steam.

## Touch controls

The game starts in landscape, or upright when **Start in Portrait** is picked in launcher **Settings**. In either orientation, drag a hand card to play it in one motion, tap a card to
raise it upright in place in the hand with its keyword tips (tap empty space or tap it again to lower it,
or tap another card to switch), or long press to open full inspection with View Upgrades. In landscape the card
follows your finger until the targeting arrow appears. Enemy damage stays visible over the arrow.
If a description covers **End Turn**, tapping the text dismisses it.
Touch controls give haptic feedback, which can be turned off under **Settings > Graphics** or launcher **Settings**.
Tap a pile to see its cards and use Back
to return to the fight. On the loot screen, tap an owned potion to read its effect. Tap outside the potion menu to dismiss it.
In portrait, tap **Add a card to your deck** once to open the offer.
When choosing cards from a grid, drag from a card to scroll or hold a card to inspect it. Back keeps your
marked copies. In grids where you can mark several cards up to a fixed maximum, the prompt shows how many
you have marked. Hold a card reward to inspect it and any cards it creates before deciding. **Skip** returns
to the loot list. **Skip Rewards** leaves that list. For a card or relic choice, tap an item to select it.
**Choose** takes the selection. When both actions are available, **Skip** is on the left and **Choose** is
on the right. In the shop, tap a card to read its name and rules beside **Buy**. Tap another offer
to compare. To purchase the selected item at the displayed price, tap **Buy** or tap the item again.

Tap the room or boss icon to see its details. In Daily and Custom runs, tap a modifier to read what it does.
In Blitz, the route is at the top of the screen. Tap a floor you've visited to see what happened there, or
tap the last icon to see which boss you'll fight. The Blitz shop shows how many choices you have left.
Tap an offer to read it, then tap **Choose** to take it.

In landscape, your hand fans out along the bottom of the screen. Each card shows its cost, title, and art above
the Home indicator, and a tap raises it whole to read its text. Deck and pile grids show five larger cards per row.
The Ascension badge sits beside the character portrait. The potions sit beside your gold when there's room
and below the bar when there isn't. If you have the run timer on, it's on the top bar in both orientations.
Tap a relic below the bar to inspect it. The Top Bar, Potions, Relics, Energy, End Turn, and the
Draw and Discard piles are sized for a phone, and hover tips keep clear of enemy intents. The Map Legend is a drawer
that folds away, and map nodes have larger touch areas that do not overlap. The map shows as many floors as on a
computer. Rewards, the Shop, deck and pile grids, Events, the Rest Site, Pause, Settings, Character Select, the Main
Menu, Game Over, and tutorial tips are larger.

Landscape uses **Full screen** screen fit by default, drawing edge to edge across the display; **Safe area** adds black
side bars beside the notch or Dynamic Island so nothing at the edges sits near them. You can switch live between the two in the game's
**Settings > Graphics** or in launcher **Settings**. To play with the iPhone upright, open the game's
**Settings > Graphics** and turn on **Portrait Mode** (or pick **Start in Portrait** in launcher **Settings**);
the game turns at once, also in the middle of a run, and turning it off goes back to landscape. **Set Portrait
as Default**, shown while Portrait Mode is on, starts the game upright the next time.

In portrait, open the deck from the top bar to browse three cards per row. Swipe to scroll and tap a card
to read its details. You can change the sort order and toggle **View Upgrades** while scrolled down.
To aim an attack, drag toward an enemy. The card lifts a little above its spot in your hand and stays there
while the arrow follows your finger. Release on the enemy to play it, or drag back to cancel.

## Every 7 days, with a free Apple ID

A free Apple ID's apps stop opening after 7 days. Connect the iPhone and run `./setup.sh --install` again. It
reinstalls over the old app, so the game, your saves and your sign-in stay. **Do not delete the app from the
iPhone**: that deletes the game and the saves on it. Saves on the iPhone reach Steam Cloud only when you press
**Send** under Cloud saves.

## iPad and LiveContainer

The same build installs on an iPad. It has been checked on iPad simulators (iPad Pro 13-inch), not on a real
iPad, so treat iPad support as untested on hardware:

- The launcher is upright and the game turns to landscape, as on an iPhone, and Portrait Mode works. The game
  fills the iPad's squarer screen; some menus leave empty space below them.
- The app takes the whole screen: no Split View, Slide Over or Stage Manager windows.
- On an iPad, Render Resolution 83% and 67% both draw at half the screen's resolution, since the engine needs
  a whole-number scale; 100% draws at full resolution.

The app also runs inside [LiveContainer](https://github.com/LiveContainer/LiveContainer), checked with
LiveContainer built from source on an iPad simulator. Inside LiveContainer, iPadOS
can resize the app, so the app cannot turn the screen itself: hold the iPad sideways before starting the game,
or it shows letterboxed in an upright window. The game, your saves and your sign-in there are kept in
LiveContainer's own folder for the app, apart from an installed copy.

## Mods and multiplayer

- **Mods > Browse Steam Workshop** searches the Slay the Spire 2 Workshop, lists your Steam subscriptions, or
  opens a mod by its Workshop link or ID over your signed-in Steam connection (without changing your Steam
  subscriptions). **Check Workshop updates** checks installed Workshop mods for updates. Every downloaded mod
  goes through the same importer and questions as a zip from Files.
- **Mods > Import from Files** takes a mod's zip: a resource pack, a code mod, or both, kept as its author
  shipped it. A code mod (or a pack with scripts) runs with the same access as the app, just as code mods do
  on a PC, and patches the game with Harmony while it runs, so the app says what its code reaches and asks
  first. Only add mods you trust.
- **Online co-op** requires an imported multiplayer mod. The launcher provides Steam lobbies, relay connections
  and voice audio. For [Quick Match](https://github.com/MikeMikerson/sts-mods-quickmatch-workshop/releases),
  download the iPhone ZIP, import it through **Mods > Import from Files**, turn on mods and **Steam multiplayer
  this launch**, and start the game.

## Game versions

The app supports the builds Steam's Stable and Beta serve now, and both are tested: v0.111.1 from Stable and
v0.115.0 from the beta branch. A tested build's files are checked by hash and its patches are known to apply.
The app holds one of them at a time; switching downloads the other. Any other build is still offered,
marked untested: the app downloads its code first and checks that it can run it, then patches it on the iPhone
in a tolerant mode. If the check fails, the game on your iPhone stays as it is. Older builds are not supported.
The app never updates the game by itself.

## Troubleshooting

`./setup.sh --install` stops with a message that says what to do, and keeps its logs in `.work/logs/`.

- **"No Apple ID is signed in to Xcode"**: add it in Xcode's **Settings > Apple Accounts**.
- **"Developer Mode is off"**, **"is not paired"**, **"No iPhone is connected"**: see step 2, and keep the
  iPhone unlocked and connected for the whole build.
- **A signing error** (in `.work/logs/mono-xcode.log`): open Xcode's **Settings > Apple Accounts**, wait for
  your team to load, and run the command again. A free Apple ID allows 10 new app ids a week, so keep
  `.local/device.json` rather than making new ones.
- **The app limit**: a free Apple ID can have 3 of its apps on the iPhone. Delete one of the others.
- **"Untrusted Developer"**: see step 4. **"Unable to verify app"**: connect the iPhone to the internet and
  trust it again.
- **"This checkout is validated with Xcode 27.2"**: install that version, or point to it with
  `DEVELOPER_DIR=/path/to/Xcode.app/Contents/Developer ./setup.sh --install`.
- **A tool download fails**: run the command again.
- **A game version fails its compatibility check**: choose the other branch if Steam has one, or wait for an
  update of this app. Only the version's code, about 10 MB, is downloaded to check it, and then deleted.
- **Steam Guard**: use the code from the Steam app or Steam's email. The QR sign-in needs the Steam app on
  another device.

## Security and privacy

This section is for anyone who wants to check the claims above. Each point names where it lives in the code.

### Your Steam sign-in

- The app signs in with SteamKit2, an open-source Steam client library, directly to Steam's servers. Your
  password goes only there and is never written to disk. The QR sign-in sends no password at all.
- The sign-in is kept on this iPhone in two files encrypted with **AES-256-GCM**, with no password and no
  Steam Guard data (`src/STS2Mobile.Steam/Auth/SteamCredentialStore.cs`). The first holds your account name
  and, once Steam has confirmed that the account owns the game, its Steam ID and Steam name. Its key is
  random, 256 bits, and kept only in the **iOS Keychain** (`src/STS2Mobile.FullGame/KeychainSecureStorage.cs`,
  `src/STS2Mobile.Platform/AppleKeychain.cs`), readable only while the iPhone is unlocked and only on this
  device (`kSecAttrAccessibleWhenUnlockedThisDeviceOnly`), so the game can start with no prompt.
- The second holds the refresh token Steam issues, under a new key for each token
  (`src/STS2Mobile.FullGame/KeychainTokenVault.cs`). By default only Face ID, Touch ID or the passcode opens
  that key, so the app asks before it uses Steam. **Face ID or passcode lock** on the account screen turns
  that off; playing with code mods asks to turn it back on. On an iPhone with no passcode the key cannot be
  locked. Neither key is in iCloud or device backups or moves to another phone; without them the files are
  useless, and the app asks you to sign in again.
- Steam checks that the account owns the game when you sign in and before every download, update or switch
  of version (`src/STS2Mobile.Steam/Auth/OwnershipVerifier.cs`). Play does not ask again: the game could only
  be downloaded after that check, so Play and the game's own start check use the stored sign-in, its Steam ID
  and Steam name, and need no connection (`src/STS2Mobile.Launcher/SteamLoginSession.cs`). A sign-in stored
  by an older version of the app has no Steam ID yet, so its next Play checks with Steam once. Signing out
  ends this, and so does a later check that finds the account no longer owns the game. Offline, Cloud saves
  and Game version say that Steam could not be reached, and mods cannot find or host Steam lobbies. The one
  wait is the first Play on an iPhone with no saves yet, which still offers your Steam Cloud saves: offline,
  that gives up after about 15 seconds and the game starts.
- **Steam account > Sign out** signs out of Steam on this iPhone: it deletes the stored sign-in and its key,
  and asks Steam to end the sign-in. The game and your saves stay, and you sign in again to play. If Steam
  cannot be reached it still signs out on the phone, and you can remove the sign-in under **Authorized
  Devices** in your Steam account settings.
- The app's files are not shared with the Files app or a computer (file sharing is off).

### What the app connects to

Without code mods, every connection the app makes goes through a policy in the code that allows only HTTPS or
WSS on port 443 to named hosts, and refuses IP addresses, redirects, proxies, cookies and overridden Host headers
(`src/STS2Mobile.Steam/Network`, `src/STS2Mobile.Platform/GameNetworkPolicy.cs`). The allowed destinations:

- **Steam**: sign-in, the ownership check, the game download (from `steamcontent.com`), Steam Cloud, the Steam
  Workshop and lobbies.
- **Steam Cloud's storage** (on Amazon, Google, Microsoft and Alibaba clouds and Akamai, at the address Steam gives
  for each file):
  only when you press Get or Send. The client that uploads to it can only write, never read or delete. A
  Send may still remove a cloud file the iPhone no longer has (such as a finished run's save), through Steam's
  own cloud API over the signed-in connection, never through the storage hosts.
- **Mega Crit's and Steam's websites**, for the game's own web requests.
- **A mod relay**, after you approve the host named by the imported mod.

Without code mods, nothing else. When you run an imported code mod, the app applies a default .NET proxy and a
.NET name-lookup and socket check while the game runs, but a code mod runs inside the app process and can bypass
those .NET checks through Godot networking, native calls or reflection. [NETWORK.md](NETWORK.md) lists each rule,
the allowed hosts and those limits.

### What was removed from the game

When the app prepares the game on your iPhone, it patches the game's code
(`src/STS2Mobile.GamePatcher`):

- Sentry crash reporting is removed completely.
- Run, achievement and settings stats, and the feedback upload (logs and a screenshot), are removed: nothing
  is uploaded to anyone.
- LAN play's raw network sockets are refused.

The app's own log (`Documents/full-game-startup.log`), the previous launch's log (`Documents/full-game-previous.log`),
the last actual game launch's log (`Documents/full-game-last-game.log`), the logs of the last three launches whose picture
stopped (`Documents/full-game-picture-stopped.log`, then `.1.log` and `.2.log`), and GPU/stall diagnostics (`Documents/watch.log`) stay on the iPhone and
are never sent anywhere automatically. When you choose, you can share the last game launch's log (including `watch.log`
when present) through the iOS share sheet from **Tools > Share game log** or **Mods > Share game log**; the shared log
includes your Steam account number (no password or sign-in token).

### Multiplayer

- Mods can find, host and join lobbies and exchange lobby chat through your signed-in Steam account.
- Before a mod connects to its configured relay, the launcher asks you to approve the mod and host. A change of host needs fresh approval. The relay sees your IP address and the data the mod sends.
- A mod can request microphone access for voice chat. iOS manages the microphone permission for the app.

### Files and mods

- **Import from Files** sees only the one zip you choose, as a copy. Paths that leave the mod's folder, links
  and oversized files are refused (`src/STS2Mobile.Platform/ModPackageImport.cs`).
- **Save backups > Export saves / Import saves** exports your account's saves under `steam/<account>/` through
  the iOS share sheet only when you press Export; Import sees only the chosen `.zip` copy, rejects links,
  duplicate or escaping paths, and oversized archives (`src/STS2Mobile.Platform/SaveArchive.cs`), preserves your
  device `settings.save`, and creates a safety backup before replacing saves.
- Code mods are trusted code, as on a PC: the app reads what their assemblies reach (the network, native
  code) and says so before adding one, names a pack that holds scripts without reading what they do, and
  refuses nothing for it, which is not a sandbox. A code mod that has
  run can change the app's copy of the game and keep running after it is turned off or deleted, so only
  deleting the app removes it for certain (`NETWORK.md`).

### The build

- Every toolchain and archive setup downloads itself is checked against a hash pinned in
  `tools/dependencies.json` before use: SHA-512 for Godot, its export templates, .NET and the LibraryBuilder
  pack, SHA-256 for the rest. `setup.sh` pins uv by SHA-256; uv installs Python 3.13.9, checked by uv.
- Python packages install only as the wheels whose SHA-256 `tools/requirements.txt` pins
  (`--require-hashes`, no source builds). Every NuGet package the projects reference, direct or transitive,
  is locked to its content hash in the `packages*.lock.json` next to each project, and a restore that would
  differ stops the build.
- Pinned by version only, as NuGet delivers them: the .NET iOS workload, which `dotnet workload install`
  installs at the workload set version in `tools/dependencies.json`, with the Mono runtime and AOT compiler
  packs it brings, and the `Godot.NET.Sdk` MSBuild SDK. Of their files, only the Mono library and its hot
  reload component are checked, against hashes in `tools/dependencies.json`; the rest, such as the AOT
  compiler that makes the app's code, is not.
- Also pinned by version only: the packages a project downloads without referencing them, which lock files do
  not record. `Microsoft.NETCore.App.Ref` 9.0.20 and `Lib.Harmony.Ref` 2.4.2
  (`src/STS2Mobile.GamePatcher/STS2Mobile.GamePatcher.csproj`) give the framework and Harmony metadata the app
  embeds to prepare the game, and nothing checks their hashes. `Lib.Harmony` 2.4.2
  (`tools/HarmonyEdit/HarmonyEdit.csproj`) is the Harmony the build edits into the app's copy; the edit checks its
  `0Harmony.dll` against hashes in `tools/dependencies.json` first.
- The repository and the built app hold no file from the game. The build ends by scanning the app for game
  files (`tools/scan_no_game_files.py`).

## For developers

- [BUILDING.md](BUILDING.md): the build pipeline, the checks, the tests and the test switches.
- [NETWORK.md](NETWORK.md): every network rule, in full.
- [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md): the components the app is built from, and their licenses.
- [LICENSE](LICENSE): MIT, for this repository's own code. Third-party parts keep their own licenses.
