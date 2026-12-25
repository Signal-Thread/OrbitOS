This wiki documents **SignalThread.Orbit**, the .NET library behind [OrbitOS](https://github.com/Signal-Thread/OrbitOS). It reads what Star Citizen offers to companion tools: the game's own telemetry service, and the `Game.log` file it writes. It has no dependency on OrbitOS.

> This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.

Start with [Getting started](Getting-started.md) and [Rules for your application](Rules-for-your-application.md). The rules matter: RSI's Developer Terms apply to every tool that uses this library.

| Guide | Use it to |
|---|---|
| [Telemetry](Telemetry.md) | Follow the ship and the character live, through the game's telemetry service |
| [Game actions](Game-actions.md) | Let the player press a game action from your tool |
| [Game.log](Game-log.md) | Follow the session: contracts, locations, purchases, party |
| [Alerts and earnings](Alerts-and-earnings.md) | Warn about low oxygen or fuel, and work out aUEC per hour |

The [API reference](https://github.com/Signal-Thread/OrbitOS/wiki/API-reference) lists every public type and member.

## Looking for something else?

- Using the OrbitOS app: [the OrbitOS guide](https://github.com/Signal-Thread/OrbitOS/blob/main/docs/ORBITOS.md).
- How OrbitOS itself uses the game's data: [STAR_CITIZEN.md](https://github.com/Signal-Thread/OrbitOS/blob/main/docs/STAR_CITIZEN.md).
- Working on the code: [CONTRIBUTING](https://github.com/Signal-Thread/OrbitOS/blob/main/CONTRIBUTING.md).
- Elite Dangerous: [SignalThread.Elite](https://github.com/Signal-Thread/EDNexus/wiki), in EDNexus's wiki.
