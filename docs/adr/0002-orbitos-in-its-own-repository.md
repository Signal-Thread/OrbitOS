# ADR 0002: OrbitOS in its own repository

- Status: accepted (2026-12-25)
- Changes [ADR 0001](0001-split-elite-and-star-citizen-apps.md): repo layout, release cadence, site and legal pages
- The same decision in EDNexus: [ADR 0002 there](https://github.com/Signal-Thread/EDNexus/blob/main/docs/adr/0002-orbitos-in-its-own-repository.md)

## Context
OrbitOS was built in EDNexus's repository and released from the same tag. It had no site, privacy policy or terms of
its own, and every release of one app was a release of the other.

## Decisions

| Question | Decision |
|---|---|
| Repository | This one, with the history of the files that came along. Commit ids differ from EDNexus's; `#NNN` in old messages became `Signal-Thread/EDNexus#NNN`. |
| Shared code | `Nexus.Core` and `Nexus.UI` move to [Signal-Thread/Nexus](https://github.com/Signal-Thread/Nexus). Both apps have it as a submodule, `external/Nexus`, pinned to a commit, and reference the projects in it. |
| `SignalThread.Orbit` | Developed and published from here. |
| Releases | OrbitOS has its own version tags, from after 1.4 on. |
| Site | `docs/`, on GitHub Pages, with OrbitOS's own privacy policy and terms. |

### Why a submodule, not NuGet packages
`Nexus.*` is the inside of two apps, not a public API: it changes with them and has no compatibility promise. A
published package id or version can never be deleted, and every shared fix would need a package release first. With the
submodule a fix is made once, in Nexus, and each app takes it by moving its pin.

The cost: a clone needs `--recurse-submodules`, GitHub's source zip lacks the shared code, and a change to shared code and an
app takes two PRs.

## Moving installed copies
OrbitOS 1.4 and older look for updates only in EDNexus's latest release. EDNexus's release workflow attaches the newest
installer from this repository to each of its releases, so those copies update once from there and from here afterwards.
OrbitOS's versions must therefore stay above 1.4.
