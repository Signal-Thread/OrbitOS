# OrbitOS

A free desktop companion app for Star Citizen, by Signal & Thread. Windows and Linux.

**This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.**

[Website](https://signal-thread.github.io/OrbitOS/) · [Download](https://github.com/Signal-Thread/OrbitOS/releases/latest) · [Privacy](https://signal-thread.github.io/OrbitOS/privacy.html) · [Terms](https://signal-thread.github.io/OrbitOS/terms.html)

OrbitOS shows a live dashboard while you play: ship, vitals, combat, location, contracts, earnings, trade routes,
mining and salvage, with alerts, an overlay and voice callouts. It reads the game's own telemetry service and
`Game.log` on your PC. It never reads the game's memory, injects code or captures network traffic.

- What it does and what it sends: [docs/ORBITOS.md](docs/ORBITOS.md)
- Every card and alert, and where the data comes from: [docs/STAR_CITIZEN.md](docs/STAR_CITIZEN.md)

## Install

Get the newest version from the [releases page](https://github.com/Signal-Thread/OrbitOS/releases/latest). There is
nothing else to install.

| Platform | How |
|---|---|
| Windows 10 (1607) or later, 64-bit | Run `OrbitOS-<version>-setup.exe` |
| Linux, Steam Deck | `flatpak install --user ./OrbitOS-<version>.flatpak` (the overlay is Windows-only; voice callouts need the Phonon or Azure voices) |

Then turn on the telemetry in the game: Options > Comms, FOIP, VR & Head Tracking > **Game Telemetry: Yes**. It needs
Star Citizen 5.0 or later.

Versions up to 1.4 were released from [Signal-Thread/EDNexus](https://github.com/Signal-Thread/EDNexus/releases).

## Build from source

You need the .NET 10 SDK. The code OrbitOS shares with [EDNexus](https://github.com/Signal-Thread/EDNexus), our app for
Elite Dangerous, is a git submodule ([Nexus](https://github.com/Signal-Thread/Nexus)), so clone with it:

```sh
git clone --recurse-submodules https://github.com/Signal-Thread/OrbitOS
cd OrbitOS
dotnet run --project src/OrbitOS.App -- --sample     # the app on sample data, no game needed
dotnet test --solution OrbitOS.slnx
```

In a clone without it, run `git submodule update --init`. More in [CONTRIBUTING.md](CONTRIBUTING.md).

The telemetry and `Game.log` readers are also a library for other .NET tools, `SignalThread.Orbit`: see
its [guides and API reference](https://github.com/Signal-Thread/OrbitOS/wiki) and [docs/libraries.md](docs/libraries.md).

## Licence

OrbitOS's own code is [MIT](LICENSE). The official telemetry schemas in `src/SignalThread.Orbit/Protos` are under the
Star Citizen Developer Terms and Licence, not the MIT licence. Third-party notices:
[packaging/notices](packaging/notices/README.md).

Star Citizen, Roberts Space Industries and Cloud Imperium are trademarks of Cloud Imperium Games. OrbitOS uses no
Cloud Imperium Games logos, artwork or game UI icons.

Support: [support@signal-and-thread.com](mailto:support@signal-and-thread.com)
