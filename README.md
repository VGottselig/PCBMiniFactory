# PCBMiniFactory

Turns Gerber and SVG files into G-code for a laser and a drilling/milling spindle, and runs the jobs on hobby machines
such as the Snapmaker A350T or a printer converted with Marlin.

[![Build](https://github.com/VGottselig/PCBMiniFactory/actions/workflows/build.yml/badge.svg)](https://github.com/VGottselig/PCBMiniFactory/actions/workflows/build.yml)
[![Licence: MIT](https://img.shields.io/badge/licence-MIT-blue.svg)](LICENSE)

![PCBMiniFactory with the laser paths of a copper layer](docs/images/board-app.png)

> **Drilling and milling (CNC) are untested.** In the current version, the G-code for the spindle has only been checked by automated tests, not on a real machine.
> The laser functions have been used on one Snapmaker A350T. Please read [Safety and disclaimer](#safety-and-disclaimer) first.

There are two Windows apps on the same core:

- **PCBMiniFactory** makes circuit boards at home: expose or isolate copper, solder mask, silkscreen, drilling, stencil and
  cutting out, single- or double-sided.
- **SVGMiniFactory** engraves, cuts and mills SVG drawings, with a choice for every object.

![SVGMiniFactory with an engraved and cut key tag](docs/images/svg-app.png)

## The story behind it

It started more than ten years ago with a Prusa i3 clone, a 3D-printed bracket for a laser module, and a drill. With a G-code generator of my own,
I made my first circuit boards on it.

Other projects at the time lasered boards from PDF files, line by line like a raster image. I took a different route: with [GerberTools](https://github.com/ThisIsNotRocketScience/GerberTools),
the Clipper library and my own G-code, the laser **followed the copper traces in parallel paths**. The boards came out in impressive quality, which was exactly the point.
That idea is still at the heart of this project.

Then the Prusa clone gave up the ghost, and the project went quiet. Recently I found the perfect successor in the Snapmaker A350, but its software left me wanting more, once again.
So I brought the project back to life, this time with the help of [Claude](https://claude.com/claude-code). It went surprisingly fast,
and it has grown to a size I would never have managed without AI.

## Why not just Snapmaker Luban?

[Luban](https://github.com/Snapmaker/Luban) is the maker's own software for Snapmaker machines and does a lot more than this project. PCBMiniFactory is for what is missing there:

- **From Gerber data to the finished board.** Luban does not import Gerber or drill files. Here a ZIP file from your PCB program becomes a list of steps
  in working order: copper, solder mask, silkscreen, one step per drill bit, stencil and cutting out with tabs.
- **Sharper edges.** Filled areas are traced along their contour as well as hatched, with the laser line lying just inside the edge. Curves and slanted edges
  become smooth instead of ending in steps. Luban fills with parallel lines only; the contour needs a second toolpath there. The number of contour paths can be set.
- **Two sides that match.** Alignment pins hold the blank, and the bottom side is mirrored at their axis automatically.
- **Machines of other brands.** Luban supports Snapmaker machines only. Here you choose a template for your firmware: Marlin, for example a converted 3D printer,
  or GRBL, for example a laser engraver or a 3018 router. Every command can be changed in the machine profile, so other G-code machines can be set up too.
- **OctoPrint.** The app finds OctoPrint on the network, uploads the job, starts it if you allow that, and can pause and stop it. Luban can receive files the way OctoPrint does,
  but it cannot send to an OctoPrint server.
- **Material tests with an energy limit.** Set the minimum and maximum energy with a slider, and fields that would be too weak or would only burn the material are left out.
  That saves time and material. Luban always lasers the whole matrix.
- **Material test for cutting too.** Luban varies speed and power. Here there is also a matrix of speed and number of passes.
- **Close-ups with the camera.** Besides the photo of the whole bed, the camera of the 10 W laser moves close above a point you click and shows it about 2.6 times finer,
  to scale and in the right place behind the artwork. This helps to hit small parts and edges. Luban takes a single photo from a fixed height with this laser.
- **More accurate camera calibration.** The app lasers a grid of small crosses on paper, finds them in the photo and corrects the picture over the whole bed.
  On the tested A350T, the mean error fell from 0.7 mm to 0.24 mm and the largest from 2.2 mm to 0.65 mm. Luban relies on the four points of the calibration in the
  device, or four corners set by hand. The calibration in the device stays unchanged.
- **Everything you enter is remembered.** The settings of every step, materials, material test, window and the last drawing are there again at the next start,
  without saving a project. Even an unsaved drawing comes back. The choices for the objects of a drawing are stored next to its file.
- **You choose where the thickness is measured.** Click a point in the preview, for example beside a hole or a clamp. Luban calculates the point from the origin and work area.

| | PCBMiniFactory | Luban 4.15 |
|---|---|---|
| Gerber and drill files | yes | no |
| Machines | Marlin, GRBL, Snapmaker A350T, own profiles | Snapmaker |
| Send to OctoPrint | yes | no |
| Filling an area | contour and hatching in one step | parallel lines or dots |
| Material test | speed × power, speed × passes | speed × power |
| Energy limit in the material test | minimum and maximum | no |
| Material thickness | measured at a point you click, or typed in | measured at a calculated point, or typed in |
| Bed photo as background, start from the PC | Snapmaker with the 10 W laser | yes |
| Close-up photos | Snapmaker with the 10 W laser | no |
| Camera calibration | grid over the bed | four points |
| Drawings | SVG | SVG, DXF, pixel images and more |
| 3D printing, rotary module | no | yes |
| Systems | Windows | Windows, macOS, Linux |
| Tested on | laser on one A350T; CNC, other machines and OctoPrint by automated tests only | the maker's machines |
| Licence | MIT | AGPL-3.0 |

**Stay with Luban** for 3D printing, photo engraving, the rotary module, or if you want the maker's support. Both can be used side by side, but only one can be connected to the machine at a time.

<sub>Compared in December 2026 with Luban 4.15.2, from its source code, Snapmaker's documentation and, for the filling, the output of version 4.15.0. Please report anything that is no longer right.</sub>

## Compatibility

Only the laser functions on **one Snapmaker A350T with the 10 W laser** have been tried on a real machine. Everything else follows from the code of this project and
of Luban, so do the first run as a dry run. Reports from owners of other machines are very welcome.

✅ tested · 🟡 built for it, not tested · 🟠 may work with an adapted machine profile, not tested · ❌ not supported · – not available for this machine

| Snapmaker | Laser files | CNC files | Direct connection from the app |
|---|:---:|:---:|---|
| 2.0 A350 / A350T, 10 W laser | ✅ | 🟡 | ✅ status, bed photo, close-ups, measuring thickness, starting the laser · 🟡 starting CNC |
| 2.0 A150 / A250, 10 W laser | 🟠 | 🟠 | 🟡 the same, but no close-ups |
| 2.0 with the 1.6 W laser | 🟠 | as above | 🟡 status, light, fan, upload · ❌ photo, starting the laser |
| 2.0 with the 20 W or 40 W laser | 🟠 | as above | 🟡 status, light, fan, upload · ❌ starting the laser · – photo (no camera) |
| 2.0 with the 2 W infrared laser | 🟠 | as above | 🟡 status, light, fan, upload · ❌ starting the laser |
| Artisan | 🟠 | 🟠 | ❌ |
| Original | 🟠 | 🟠 | ❌ |
| Ray | 🟠 GRBL template | – | ❌ |

| Other machines | Laser files | CNC files | Direct connection from the app |
|---|:---:|:---:|---|
| Marlin, for example a converted 3D printer | 🟡 | 🟡 | 🟡 through OctoPrint |
| GRBL laser engravers | 🟡 | – | ❌ |
| GRBL CNC, for example a 3018 | – | 🟡 | ❌ |

“Adapted profile” means: enter the machine, tool head and work area in the file header, check the start commands, and find your own laser values with the material test.

## Safety and disclaimer

**This software controls lasers and spindles, which can cause fire, eye injuries and other harm.** Never leave a running machine unattended, wear laser
safety glasses for your wavelength, provide extraction, and keep a fire extinguisher at hand. Do the first run of every new job without a tool
or with the laser at minimum power (“dry run” and “air run” in the start dialog). Check origin, focus and limits on your machine.

What has been checked on a real machine and what has not is listed in [docs/Development.md](docs/Development.md#checked-on-a-real-machine).
**All drilling and milling is untested**, whether saved as a file or started from the app. If you try it, begin with an air run above the material and without a tool.

**Disclaimer:** This is a private hobby project, provided free of charge and “as is”, without warranty of any kind. You use it at your own risk. You are responsible for
checking the generated G-code, for operating your machine safely and for following the rules that apply to you. To the extent permitted by law, the authors are not liable
for injury, fire, damage to machines, material or other property, loss of data or any other damage arising from the use of this software or its documentation.
The full terms are in the [licence](LICENSE).

## Installation

Download from the [releases](https://github.com/VGottselig/PCBMiniFactory/releases):

| File | Use |
|---|---|
| `PCBMiniFactory-…-setup-win-x64.exe` | installs both apps, no administrator needed |
| `PCBMiniFactory-…-portable-win-x64.zip` | unpack anywhere and start; settings stay in the folder `data` |

Requirements: Windows 10 or 11, 64 bit. .NET is included. The files are not signed, so Windows SmartScreen may warn on the first start
(“More info” → “Run anyway”). `SHA256SUMS.txt` contains the checksums.

**Updating:** the apps ask GitHub at most once a day whether there is a new version and show a notice at the bottom right. A click opens the download page;
nothing is downloaded or installed by itself. You can switch this off under **Settings …**. To update, run the new setup over the old one, or unpack the new ZIP and copy your `data` folder into it. Settings of the
installed version are in `%APPDATA%\PCBMiniFactory` and stay when uninstalling.

## First steps

1. Open **Settings …** and choose a machine, or add your own from a template for Marlin, GRBL or the Snapmaker A350T. Every command can be changed.
2. Open one of the files in [`samples`](samples), or your own.
3. Select a step on the left. The middle shows its paths in real line width, the right its settings. Changes apply immediately.
4. **Save step …** writes the G-code. If the machine is connected, you can also send or start it from the app.

## User guide

The **[user guide](docs/User-Guide.md)** leads from the first start to the finished part, with pictures:
[machine](docs/User-Guide.md#1-set-up-the-machine) ·
[SVG drawings](docs/User-Guide.md#3-svgminifactory-engrave-and-cut-a-drawing) ·
[laser values](docs/User-Guide.md#4-find-the-right-laser-values) ·
[circuit boards](docs/User-Guide.md#5-pcbminifactory-make-a-circuit-board) ·
[Snapmaker](docs/User-Guide.md#7-snapmaker-with-the-10-w-laser-photo-measuring-starting) ·
[troubleshooting](docs/User-Guide.md#9-when-something-does-not-work)

## Connecting the machine

With an address in the machine profile, **Connect** appears at the top right.

- **Snapmaker 2.0 directly** (only the address; the printer asks once on its touchscreen): state and head position, light and fan, photo of the bed as a background, measuring the material
  thickness, starting, pausing and stopping. Focus, measuring and photos need the 10 W laser. Only one program can be connected at a time, so Luban is
  locked out meanwhile. More background: [docs/Snapmaker-A350T.md](docs/Snapmaker-A350T.md#token).
- **OctoPrint** (address and API key), also for sm2uploader: sending and starting files.
- **Any other machine**: save the G-code and run it as usual.

Tokens and API keys are stored unencrypted in the settings folder. Do not pass that folder on.

## Contributing

Bug reports and pull requests are welcome. For a bug, please add the version from the window title, the machine and, if possible, the file.
Building, project structure and releases are described in [docs/Development.md](docs/Development.md), open work in [TODO.md](TODO.md).

## Licence

[MIT](LICENSE). Components of others are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Gerber files are read with
[GerberTools](https://github.com/ThisIsNotRocketScience/GerberTools).

Snapmaker, OctoPrint and Marlin are names of their respective owners. This project is not affiliated with them.
