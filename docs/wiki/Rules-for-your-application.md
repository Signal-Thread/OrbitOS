The library contains RSI's telemetry schemas, so RSI's **Star Citizen Developer Terms** apply to every application that uses it, even one that only reads `Game.log`. This page is a summary for orientation, not legal advice. The [full terms](https://github.com/Signal-Thread/OrbitOS/blob/main/src/SignalThread.Orbit/Protos/LicenseRef-StarCitizen-Developer-Terms.txt) are what counts, and they are also in the package's `LICENSE.txt`.

| Rule | In practice |
|---|---|
| **Keep it free** | No fees, ads, sponsorship, paywalls or paid bundles. Voluntary donations are allowed, with conditions. Anything commercial needs RSI's written agreement |
| **Star Citizen only** | Not for Squadron 42, another game or a general-purpose product, without RSI's permission |
| **Your own brand** | Your own name, no game artwork or logos, and a statement that you are independent of RSI and Cloud Imperium Games |
| **The player presses the button** | Send a [game action](Game-actions.md) only on deliberate input. Never from telemetry, a timer or a loop |
| **Telemetry stays on the PC** | Use only what a feature needs. Don't sell, pool, track or profile. A transfer elsewhere has to be allowed by the SDK documentation and turned on by the player |
| **Tell players first** | Before they install, say what the tool does, how it uses data and how to reach you |
| **Protect the passphrase** | Not in logs, crash reports or public code |
| **Pass the licence on** | Include the Developer Terms with every copy you distribute, and mark changes to RSI's files |

The [longer version](https://github.com/Signal-Thread/OrbitOS/blob/main/docs/libraries.md#your-obligations-if-you-build-on-signalthreadorbit) names the section of the terms behind each rule.

## Licences

The library's own code is MIT. The `.proto` files and the code generated from them (`Sc.Game.Telemetry.V1`) are licensed by Roberts Space Industries under the Developer Terms. Both are in the same assembly, so the package as a whole is `MIT AND LicenseRef-StarCitizen-Developer-Terms`.

## A statement you can use

> This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.
