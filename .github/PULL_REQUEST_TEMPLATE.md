<!-- Title format: "Fix - short summary", "Feature - short summary" or "Chore - short summary" -->

## What & why
<!-- What does this change and which problem/issue does it address? -->

Closes #

## Changes
-

## How it was verified
<!-- Commands run + what you observed. Screenshots for UI changes. -->
```sh
dotnet build OrbitOS.slnx
dotnet test --solution OrbitOS.slnx
```

## Checklist
- [ ] Builds clean (`dotnet build OrbitOS.slnx`), no new warnings
- [ ] Nothing from the telemetry or `Game.log` leaves the PC without its own opt-in (docs/STAR_CITIZEN.md, "Data use")
- [ ] Game actions are sent only by a button press
- [ ] Platform-specific code sits behind an interface with a graceful fallback
- [ ] If the `external/Nexus` pin moved, it points at a commit on Nexus's `main`
- [ ] No secrets, telemetry passphrases or personal `Game.log` files committed
