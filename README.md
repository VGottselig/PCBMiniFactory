# PCBMiniFactory

Turns Gerber and SVG files into G-code for a laser and a drilling/milling spindle, and runs the jobs on hobby machines
such as the Snapmaker A350T or a printer converted with Marlin.

[![Build](https://github.com/VGottselig/PCBMiniFactory/actions/workflows/build.yml/badge.svg)](https://github.com/VGottselig/PCBMiniFactory/actions/workflows/build.yml)
[![Licence: MIT](https://img.shields.io/badge/licence-MIT-blue.svg)](LICENSE)

![Board app with the laser paths of a copper layer](docs/images/board-app.png)

There are two Windows apps on the same core:

- **PCBMiniFactory** makes circuit boards at home: expose or isolate copper, solder mask, silkscreen, drilling, stencil and
  cutting out, single- or double-sided.
- **PCBMiniFactory SVG** engraves, cuts and mills SVG drawings, with a choice for every object.

![SVG app with an engraved and cut key tag](docs/images/svg-app.png)

## Safety

**This software controls lasers and spindles. You use it at your own risk.** Never leave a running machine unattended, wear laser
safety glasses for your wavelength, provide extraction, and keep a fire extinguisher at hand. Do the first run of every new job without a tool
or with the laser at minimum power (“dry run” and “air run” in the start dialog). Check origin, focus and limits on your machine.

What has been checked on a real machine and what has not is listed in [docs/Development.md](docs/Development.md#checked-on-a-real-machine).
In particular, drilling and milling started from the app have not been tried on a machine yet.

## Installation

Download from the [releases](https://github.com/VGottselig/PCBMiniFactory/releases):

| File | Use |
|---|---|
| `PCBMiniFactory-…-setup-win-x64.exe` | installs both apps, no administrator needed |
| `PCBMiniFactory-…-portable-win-x64.zip` | unpack anywhere and start; settings stay in the folder `data` |

Requirements: Windows 10 or 11, 64 bit. .NET is included. The files are not signed, so Windows SmartScreen may warn on the first start
(“More info” → “Run anyway”). `SHA256SUMS.txt` contains the checksums.

**Updating:** run the new setup over the old one, or unpack the new ZIP and copy your `data` folder into it. Settings of the
installed version are in `%APPDATA%\PCBMiniFactory` and stay when uninstalling.

## First steps

1. Open **Settings …** and choose a machine: *Marlin (default)* or *Snapmaker A350T*. Every command, speed and limit can be changed,
   and you can add machines of your own.
2. Open one of the files in [`samples`](samples), or your own.
3. Select a step on the left. The middle shows its paths in real line width, the right its settings. Changes apply immediately.
4. **Save step …** writes the G-code. If the machine is connected, you can also send or start it from the app.

## Circuit boards

**Open Gerber …** takes a ZIP file or any file from the Gerber folder; drag and drop works too. The steps follow from the layers it finds:

- copper, solder mask and silkscreen per side
- drilling, one step per drill bit
- solder paste stencil, cut from foil by the laser
- cutting out, with tabs that hold the board until you break it off

The solder mask is either exposed by the laser, or fully cured and scraped off above the pads with a cutter.
**Save step …**, sending and starting apply to the selected step, because you flip, etch or change tools in between.
**Save all steps …** writes one file per step, e.g. `01_Copper_top.gcode`.

### Double-sided boards and alignment pins

Pins fixed in the table hold the blank, so both sides match. Their positions, their diameter and the sizes of your blanks are in the machine profile.

1. **Pin holes in the table**: drill once and insert the pins. They then sit exactly at the coordinates from the profile.
2. **Pre-drill blank**: clamp the blank anywhere; the machine drills the holes for the pins.
3. Put the blank on the pins and process the top side.
4. Turn the blank over left to right, put it back on the same pins and process the bottom side. It is mirrored at the pin axis.

The smallest blank that fits is chosen automatically. Drag the board in the preview to use a blank for several boards.
An offset between tool and pin axis counts twice after flipping, so set the tool offset in the profile precisely.

## SVG drawings

- In the **Laser** step every object has its own choice: **Engrave** (fill areas, trace lines), **Cut** (follow the edge), **Custom** or
  **Do not laser**. The suggestion is: engrave areas, cut lines. Engraving always comes first.
- The choices are stored next to the drawing, e.g. in `key-tag.svg.pcbmini.json`. Take that file along when you move the drawing.
- A **material** holds feed rate, power and passes for engraving and cutting. Choose it under “Artwork and placement”.
- **Material test …** replaces the drawing with a matrix of fields to find the right values. Every field is an ordinary object.
- **Focus test** (material test, kind “Focus”) draws lines at different heights. The value of the sharpest line is the “Focus correction” in
  the machine profile.
- The width of the laser line is set once in the machine profile and applies to all steps of both apps.

## Connecting the machine

With an address in the machine profile, **Connect** appears at the top right.

- **Snapmaker 2.0 directly** (address and token): state and head position, light and fan, photo of the bed as a background, measuring the material
  thickness, starting, pausing and stopping. Focus, measuring and photos need the 10 W laser. Only one program can be connected at a time, so Luban is
  locked out meanwhile. How to get the token and more background: [docs/Snapmaker-A350T.md](docs/Snapmaker-A350T.md#token).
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
