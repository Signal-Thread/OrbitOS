# winget manifests

Manifest templates for the Windows Package Manager community repository
([microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs)): package `SignalThread.OrbitOS`, installer
`OrbitOS-<version>-setup.exe`, Inno AppId `{F1DCA3C0-146F-4A91-8AC7-23D6BE1D2E6F}` (`installer/windows/orbitos.iss`).

The folder holds the three-file format (schema 1.9.0): `<id>.yaml` (version), `<id>.installer.yaml` and
`<id>.locale.en-US.yaml` (default locale). It is an Inno Setup installer, x64, machine scope (it requires admin and installs
under Program Files), published by **Signal & Thread** under the MIT licence.

The OrbitOS description says "for Star Citizen" in plain text and carries the independence disclaimer,
as the Star Citizen Developer Terms require (Signal-Thread/EDNexus#371). Do not add Cloud Imperium / RSI logos or artwork to the
listing; the package icon, if one is ever added, is `assets/icons/orbitos-256.png`.

The templates contain placeholders, so they are not valid manifests as committed:

- `__VERSION__`: the release version without the `v` (e.g. `1.5.0`).
- `__SHA256__`: the installer's SHA-256 in upper-case hex. Every release publishes it next to the
  installer as `OrbitOS-<version>-setup.exe.sha256`.

## First submission (manual, once)

The release workflow can only **update** a package that already exists in winget-pkgs, so the first
version has to be submitted by hand after a tagged release is published:

```powershell
winget install Microsoft.WingetCreate
wingetcreate new https://github.com/Signal-Thread/OrbitOS/releases/download/v1.5.0/OrbitOS-1.5.0-setup.exe
```

When `wingetcreate` prompts, use the values in these templates (identifier, publisher, licence, descriptions,
`Scope: machine`, `ProductCode`). Alternatively render the templates and submit them as they are:

```powershell
$v = '1.5.0'
$sha = (Invoke-WebRequest "https://github.com/Signal-Thread/OrbitOS/releases/download/v$v/OrbitOS-$v-setup.exe.sha256").Content.Trim().ToUpper()
$out = "out\SignalThread.OrbitOS\$v"; New-Item -ItemType Directory -Force $out | Out-Null
Get-ChildItem "packaging\winget\SignalThread.OrbitOS\*.yaml" | ForEach-Object {
  (Get-Content $_ -Raw) -replace '__VERSION__', $v -replace '__SHA256__', $sha | Set-Content (Join-Path $out $_.Name) -NoNewline
}
winget validate $out
winget install --manifest $out   # needs `winget settings --enable LocalManifestFiles`
wingetcreate submit $out
```

Wait for that PR to be merged into winget-pkgs before turning on the automated job.

## Later releases (automated, opt-in)

The `winget` job in `.github/workflows/release.yml` runs after the GitHub release is published and uses [winget-releaser](https://github.com/vedantmgoyal9/winget-releaser) (pinned by commit) to open
the update PR in winget-pkgs. It does nothing unless the repository secret `WINGET_TOKEN` exists:

1. Fork `microsoft/winget-pkgs` under the account (or organisation) that owns this repository.
2. Create a classic personal access token with the `public_repo` scope for that account.
3. Add it as the Actions secret `WINGET_TOKEN` (Settings → Secrets and variables → Actions).

The job only runs for tag pushes (`v*`), not for manual `workflow_dispatch` runs. If you change a field that
the job carries over from the previous version (descriptions, tags, publisher), change it here too, so the
templates stay the reference for the listing.
