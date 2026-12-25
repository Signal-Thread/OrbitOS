# Licence notices

[`OrbitOS-THIRD-PARTY-NOTICES.txt`](OrbitOS-THIRD-PARTY-NOTICES.txt) is installed next to the app as
`THIRD-PARTY-NOTICES.txt`, with `LICENSES/LicenseRef-StarCitizen-Developer-Terms.txt` beside it. `src/OrbitOS.App/OrbitOS.App.csproj`
copies both.

The Developer Terms text has one copy in the repo, `src/SignalThread.Orbit/Protos/LicenseRef-StarCitizen-Developer-Terms.txt`,
next to the vendored `.proto` files it covers, so a new SDK release updates one file (and
`src/SignalThread.Orbit/PACKAGE-LICENSE.txt`, which `dotnet pack` checks).

When a shipped dependency is added, removed or changes licence, update the notices file. That includes what `Nexus.Core` and
`Nexus.UI` bring in (Avalonia, SkiaSharp, Inter, Sentry, DiscordRichPresence, LibVLCSharp), so check it when the
`external/Nexus` pin moves.
