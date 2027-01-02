# OrbitOS

A free desktop companion app for Star Citizen, by Signal & Thread.

**This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.**

> Developer notes: [STAR_CITIZEN.md](STAR_CITIZEN.md). Versions up to 1.4 were released together with EDNexus, our Elite
> Dangerous app ([ADR 0002](adr/0002-orbitos-in-its-own-repository.md)).

## What it does

OrbitOS shows a live dashboard while you play: pilot, vitals, ship, location, contracts, earnings, alerts
and voice callouts. It works from two sources on your own PC and never reads the game's memory, injects code
or captures network traffic. Details of every card and alert are in [STAR_CITIZEN.md](STAR_CITIZEN.md).

## What it reads

- **The game's local telemetry service** (gRPC on `127.0.0.1:2942`), which the game serves when you turn on
  Game Telemetry (Options > Comms, FOIP, VR & Head Tracking > **Game Telemetry: Yes**). It authenticates with
  the passphrase the game saves in your profile, or one you paste in Settings.
- **`Game.log`**, the text log the game writes in its install folder, for events the telemetry does not carry
  (contracts, party, crime, shard and so on).
- **The logs the game saved of earlier sessions** (`logbackups`, next to `Game.log`), once each, for the blueprints you received.
- **The game's screen, optional and off by default** (Windows only), each on its own switch: the blueprint you select at the
  fabricator, your ranks on the mobiGlas reputation page, the signature on the scanner, the jobs at a refinery, what your contracts pay, and how full the salvage depot is.
- **Community data, optional and off by default**: ship specs and cargo grids, blueprints, the missions that reward them, their materials and where those are mined from the
  Star Citizen Wiki API (`api.star-citizen.wiki`), and commodity and player marketplace prices from UEX Corp (`api.uexcorp.uk`). The UEX trade log, a separate
  opt-in, reads UEX's terminal and commodity lists and commodity names from the wiki.

## Data use

- The telemetry and `Game.log` are read **on your PC and stay there**: nothing is pooled across players, and
  nothing is used for tracking or profiling. Nothing leaves your device unless you turn on one of the opt-ins
  below.
- **Reading the screen** (opt-in, default off, one switch each in Settings → Screen reading) sends nothing, but it watches your
  screen while Star Citizen is the window in front. Each reader looks at one part of the game's window about every 3 seconds for a
  heading, and only while that is there, about once a second, at the heading and the part it reads:
  - *Blueprints*: FABRICATION KIOSK in the top left, then the selected blueprint's name, once or twice a second (it checks every few
    seconds that the words are still there). It asks before adding one to the Owned list. It asks about every one you select, so you
    can click through several and answer later; leave each selected for about two seconds. When it does not ask, the Blueprints card
    says why: you have that one already, you said you don't have it, or its name could not be matched, with the text it read. That
    text is only shown there, never saved or sent. While the fabricator is open, the other readers wait.
  - *Reputation*: the tabs CAREER and DOSSIER of the mobiGlas, then the faction's page below them.
  - *Mining signature*: no heading; the middle of the window about once a second, only while telemetry says you scan or mine.
  - *Refinery jobs*: REFINEMENT CENTER near the top, then most of the window.
  - *Contract details*: the tabs OFFERS and BEACONS of the mobiGlas, then the selected contract. Kept in memory only.
    What it pays is left out when that is not certain, such as when you accept it within a few seconds.
  - *Salvage depot*: no heading; right of and below the middle about once a second, only while telemetry says you salvage. Kept in memory only.

  Anything in front of the game in those parts is in the picture too. The pictures are read on your PC and never saved. It needs
  the game in English, in Borderless or Windowed mode.
- **Online lookups** (opt-in, default off): the ship's class name (e.g. `DRAK_Cutlass_Black`) to the Star
  Citizen Wiki API for specs and cargo grids, the ship names you look up on the Cargo grid card, and the blueprint names you search for and choose on the Blueprints card for the missions that
  reward them (chosen ones again when OrbitOS starts), and the ids of the blueprint you pick on the Crafting card, the item it makes and
  its materials (again when OrbitOS starts), all cached in memory for 24 h; plain downloads of UEX Corp's full price, terminal and
  commodity lists for the Trade routes card (with *Only trade in armistice zones*, its station, city and outpost
  lists too), and of its price, raw ore price, refinery yield and terminal lists for
  the Mining and Salvage cards, only when you press the button, and of its price list and player marketplace averages for the
  Crafting card when you pick a blueprint and when OrbitOS starts with one picked, cached in memory for 10 min (prices), 1 h (marketplace) or 6 h (the
  other lists). Never your position, balance or handle.
- **UEX trade log** (a separate opt-in, default off): each commodity trade you make goes to your own account on UEX
  Corp: the commodity, the terminal (so where you were), buy or sell, the SCU, the price per SCU and whether it is a
  test, with the app token and secret key you entered. The commodity's game id goes to the Star Citizen Wiki API to get
  its name. Never your balance or handle. Trades are marked as tests until you turn test mode off. A trade OrbitOS is
  not sure about is sent only when you press Send to UEX.
- **Phonon voices**: downloaded once from GitHub and Hugging Face when you ask, then they run on your PC and send
  nothing.
- **Discord presence** (opt-in, default off): the ship, flying / docked / landed / on foot / in quantum / in the menu,
  party size and session start. You choose how exactly it says where you are with *Location detail*:

  | Location detail | Docked | Flying |
  |---|---|---|
  | Off (default) | Docked | Flying around |
  | Star system | Docked in Nyx | Flying around in Pyro |
  | Planet | Docked at Delamar | Flying around Pyro V |
  | Exact place | Docked in Levski | The most specific place the game names |

  It is never more exact than you choose, and less when the game names no such place. The jurisdiction (when no place is
  named) and the quantum destination are shown only at *Exact place*. "Docked" means landed in an armistice zone; anywhere
  else it says "Landed". Your RSI handle (as a profile link) and vehicle name are shown only with
  *Include your RSI handle* (off by default). Never your aUEC balance.
  If you already showed your location on Discord before this choice existed, you keep it as *Exact place*.
  OrbitOS hands it to the Discord app on your PC; Discord shows it to your friends.
- **Crash reports** (opt-in, default off, to Sentry): the app version, operating system, basic details of the PC
  (memory, language, time zone), the type of error, where in
  the code it happened, which part of OrbitOS failed and a random install id. The text of the error message is left
  out, because it could quote telemetry; it stays in the log on your PC. Never your telemetry, passphrase, `Game.log`,
  handle or user name.
- **Usage statistics** (a separate opt-in, default off, to Sentry), so effort goes into the features people use. Only
  what you do in OrbitOS itself is counted, never anything the game reports, and nothing in developer mode. Everything
  sent is defined in `src/OrbitOS.App/Telemetry/UsageMetrics.cs`:
  - `app.launch`: once per launch, with the on/off state of each feature in `FeatureStates` (online lookups, UEX trade
    log, Discord presence, whether it shows any location (not how exactly) and your handle, overlay options, voice callouts, spoken alerts, shield hint, Action
    pad, replay after a death, a ship kill or a CrimeStat, keybind backup, automatic updates, crash reports)
  - `settings.feature_toggled`: when one of those is switched on or off (`feature`, `enabled`)
  - `settings.opened`
  - `trade.route`: Find trade routes was pressed; `market.prices`: Get prices was pressed (`card`: mining or salvage)
  - with each: the app's name and version, and the same random install id as crash reports

  Never your telemetry, passphrase, `Game.log`, ship, location, balance or handle, nor the material, cargo or budget
  you typed or picked.
- **Feedback** (only when you press Send in the feedback form, opened from Settings or About, to Sentry): what you wrote, your email
  address if you gave one, the app's name and version, and your operating system. No logs, no install id and nothing
  from the game are attached, so leave your passphrase out of the message.
- A pasted passphrase and your UEX keys are kept in the Windows Credential Manager or your Linux keyring. Without
  one, they are in an unencrypted file (`secrets.json`) that only your user account can read; Settings says which.
  Emptying a box in Settings and saving deletes that key. Keys an older version kept in `settings.json` are moved at the
  next start, and removed from the copies OrbitOS made of that file. A damaged copy may hold the only readable key, so it
  stays until you enter or remove that key, or press **Delete the old copy** in Settings, which tells you about it. Backups made by other programs are out of its
  reach: replace the key on UEX if one worries you. An older OrbitOS does not find the moved keys.
- Settings stay in your settings file on this PC. OrbitOS keeps no
  telemetry history on disk (its own log records errors only) and runs no server that receives game data, so
  there is nothing to retain or delete.
- Game actions (the opt-in Action pad) are sent only when you press a button; telemetry, alerts and timers
  never trigger a game action.
- **Replay after a death, a ship kill or a CrimeStat** (three opt-ins, default off, Windows only): when you are downed
  or killed, when you destroy another player's ship, or when your CrimeStat goes up, OrbitOS presses the
  save shortcut of the instant replay that is on, NVIDIA's or the Xbox Game Bar's. It never turns one on by itself:
  Settings shows which is on, with a button to turn one on. No game action is sent.
  That program makes the clip and keeps it in its own folder; OrbitOS only checks that a new file appeared there, and
  never opens or sends it.

The full table (purpose, recipient, default, retention) is in [STAR_CITIZEN.md](STAR_CITIZEN.md#data-use).

## Coming from EDNexus's Star Citizen mode

On its first run OrbitOS copies the setup you had in EDNexus's Star Citizen mode: the telemetry port and
passphrase choice, the Game.log path, online lookups, tab follow, shield advice, the Action pad, the dashboard's
tabs and card layout, the overlay and voice choices (but not the voice engine), keybind backup (on/off, a folder you chose, snapshots kept)
and Discord (on only if you had both Discord and its Star Citizen option on, and only then with the location, as *Exact place*, and
handle if you showed them). It only reads EDNexus's
`settings.json` and never changes it. Crash-report and usage-statistics consent are not copied: OrbitOS asks
its own. The import runs once.

If you ran the `v1.0.0-rc` pre-release, published under the working name VerseNexus, OrbitOS's first run
copies that app's data folder (settings and logs) into its own instead, and skips the EDNexus import. The old
folder is left as it was; delete it once OrbitOS has your settings. On Windows, the OrbitOS installer upgrades
the pre-release in place.

## Limits

- Experimental. It only shows what the game's telemetry service and `Game.log` report, and the log format
  changes between patches.
- Needs Star Citizen 5.0 or later with Game Telemetry turned on.
- The overlay is Windows-only. On Linux, voice callouts need the Phonon voices (Settings → Overlay & voice).
- Not available from either source: cargo, coordinates, reputation, and the star system for every location.

## Support and privacy contact

[support@signal-and-thread.com](mailto:support@signal-and-thread.com). Privacy policy:
<https://signal-thread.github.io/OrbitOS/privacy.html>.

## Licence

OrbitOS's own code is MIT ([LICENSE](../LICENSE)). The official telemetry schemas it uses are vendored
unmodified under the Star Citizen Developer Terms and Licence (`LicenseRef-StarCitizen-Developer-Terms`,
see `src/SignalThread.Orbit/Protos/`); they are not covered by the MIT licence. The app installs its
third-party notices ([packaging/notices/OrbitOS-THIRD-PARTY-NOTICES.txt](../packaging/notices/OrbitOS-THIRD-PARTY-NOTICES.txt))
and the Developer Terms text next to itself; see [packaging/notices/README.md](../packaging/notices/README.md).

OrbitOS is free, with every feature free. Star Citizen, Roberts Space Industries and Cloud Imperium are
trademarks of Cloud Imperium Games. OrbitOS uses no Cloud Imperium Games logos, artwork or game UI icons.
