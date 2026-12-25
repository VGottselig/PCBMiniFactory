# Development

## Requirements

Windows and the .NET SDK 10.

GerberLibrary comes as a submodule from a [fork](https://github.com/VGottselig/GerberTools) of
[GerberTools](https://github.com/ThisIsNotRocketScience/GerberTools), so clone with submodules:

```bash
git clone --recurse-submodules https://github.com/VGottselig/PCBMiniFactory
```

In an existing clone:

```bash
git submodule sync
git submodule update --init
```

## Build and test

```bash
dotnet build PCBMiniFactory.sln
dotnet test --solution PCBMiniFactory.sln
```

## Projects

| Project | Contents |
|---|---|
| `PCBMiniFactory.Core` | geometry, board, vector drawing |
| `PCBMiniFactory.Import` | Gerber, Excellon and SVG |
| `PCBMiniFactory.Toolpath` | isolation, hatching, contours, tabs |
| `PCBMiniFactory.Workflow` | steps, settings, materials, alignment pins |
| `PCBMiniFactory.Machine` | machine profiles, G-code, connections, photos |
| `PCBMiniFactory.Wpf` | shared user interface: connection, photos, start dialogs |
| `GdiRender` | preview |
| `PCBMiniFactoryGUI`, `PCBMiniFactorySvg` | the two apps, PCBMiniFactory and SVGMiniFactory (`SVGMiniFactory.exe`) |

Rules, partly enforced by `ArchitectureTests`:

- Machines are only addressed through the interfaces in `src/PCBMiniFactory.Machine/MachineConnection.cs`.
- The preview is WinForms and always lies above WPF. It draws its own hints.
- Values the user entered must survive every change of the file format. New formats read the old ones and keep a backup.

`tools/snapmaker-live.cs` tries out single functions on a real Snapmaker. `tools/app-icons.cs` draws the app icons.

## Settings files

Everything is in `%APPDATA%\PCBMiniFactory`, or in the folder `data` next to the program if that folder exists (portable version).

| File | Contents |
|---|---|
| `machines\*.json`, `settings.json` | machine profiles including API key, and the selected machine |
| `snapmaker-tokens.json` | tokens of the Snapmaker printers by address, requested by the app; a token in a profile comes from an earlier version |
| `process.json`, `ui.json` | board app: steps, blank, window |
| `updates.json` | update check: on or off, last check, latest version |
| `svg.json`, `svg-ui.json`, `svg-draft.*` | SVGMiniFactory: steps, materials, window, unsaved drawing |
| `camera-correction.json`, `camera-grid.json` | camera calibration |

The choices per object are next to the drawing in `<name>.svg.pcbmini.json`.

## Checked on a real machine

All of it on one Snapmaker A350T with the 10 W laser. Everything else is only covered by tests or a simulated device.

| Function | State |
|---|---|
| Connect, status, bed photo, detail photo, measure thickness, calibrate camera | checked |
| Direct upload, “Start laser …” with dry run, pause, stop | checked |
| Choices per object, material test from the drawing, focus test, progress in the preview | not checked yet |
| All drilling and milling, as a file and with “Start CNC …” | not checked yet |
| Sending through OctoPrint or sm2uploader | tests only since the last change |

## Releases

Versions follow [Semantic Versioning](https://semver.org/). The version comes from the tag; a local build is `0.0.0-dev`.

1. Move the entries under “Unreleased” in `CHANGELOG.md` to the new version and commit.
2. Tag and push:

   ```bash
   git tag v1.2.3
   git push origin v1.2.3
   ```

3. `.github/workflows/release.yml` tests, builds setup and portable ZIP, and creates the GitHub release with the text from the changelog.
   A tag with a suffix such as `v1.2.3-beta.1` becomes a pre-release.

Build the same files locally (the setup needs [Inno Setup 6](https://jrsoftware.org/isinfo.php); without it only the ZIP is built):

```powershell
.\tools\publish.ps1 -Version 1.2.3
```

## Updating GerberTools

```bash
git -C external/GerberTools checkout master
git -C external/GerberTools pull https://github.com/ThisIsNotRocketScience/GerberTools master
dotnet test --solution PCBMiniFactory.sln
```

If the tests pass, push the fork, then commit the new reference with `git add external/GerberTools`.

- ImageSharp stays at 3.1.12 in GerberLibrary.Core: from 3.2 on, a release build of the direct consumer needs a licence key.
  This project gets 3.2.1, without known vulnerabilities, through `Directory.Packages.props`.
- GerberLibrary references the package Triangle, whose licence restricts commercial use. PCBMiniFactory does not use that part,
  so the library is left out of the build (`ExcludeAssets`).
