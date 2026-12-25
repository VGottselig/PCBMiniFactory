# User guide

From the first start to the finished part, for both apps. How to install them is described in the [README](../README.md#installation).

- [Safety](#safety)
- [1. Set up the machine](#1-set-up-the-machine)
- [2. The window](#2-the-window)
- [3. SVGMiniFactory: engrave and cut a drawing](#3-svgminifactory-engrave-and-cut-a-drawing)
- [4. Find the right laser values](#4-find-the-right-laser-values)
- [5. PCBMiniFactory: make a circuit board](#5-pcbminifactory-make-a-circuit-board)
- [6. Run the job](#6-run-the-job)
- [7. Snapmaker with the 10 W laser: photo, measuring, starting](#7-snapmaker-with-the-10-w-laser-photo-measuring-starting)
- [8. Where your data is](#8-where-your-data-is)
- [9. When something does not work](#9-when-something-does-not-work)

## Safety

- Never leave a running machine unattended. Wear laser safety glasses for your wavelength and use extraction.
- Only laser material you know. PVC and other plastics containing chlorine release toxic, corrosive gas.
- Do the first run of a new job with the laser at minimum power or without a tool.
- **All drilling and milling (CNC) is untested on a real machine**, whether saved as a file or started from the app. Begin with an air run above the material and without a tool.
- Not every laser function has been tried either. The list is in [Development.md](Development.md#checked-on-a-real-machine).
- You use the software at your own risk, see the [disclaimer](../README.md#safety-and-disclaimer).

## 1. Set up the machine

Both apps share the machines. Open **Settings …** and choose one, or create your own:

1. **New …** copies the selected machine. In the window that opens, **Load template …** fills in the commands for a machine type:
   *Marlin (default)*, *Marlin 2 with laser/spindle (M3/M5)*, *GRBL laser engraver (X/Y only)*, *GRBL CNC (3018 and self-built)* or *Snapmaker A350T*.
2. Compare the commands with the manual of your machine. The templates are a starting point, not a guarantee.
3. Check the fields in the table, then **OK**.

![Machine profile](images/machine-profile.png)

| Field | Why it matters |
|---|---|
| Laser on, Laser off, Power | The highest value for the laser, for example 255 for Marlin or 1000 for GRBL |
| Width of the laser spot | Determines the spacing of the lines. Too large leaves gaps, too small takes longer |
| Focus height above bed | Optional. If set, the file moves the laser to this height plus the material thickness. If empty, focus by hand |
| Offset (laser and spindle) | Shifts the tool. For double-sided boards an error counts twice, so be precise |
| Pin distances, Pin diameter, Blanks | Only for circuit boards with alignment pins |

**Load …** and **Save as …** exchange a profile as a file. Addresses and the OctoPrint API key are part of the profile, so remove them before you pass it on. The permission for the Snapmaker is not included.

## 2. The window

- **Left:** the steps. Select one to calculate and show it.
- **Middle:** the paths in the real width of the tool. Turn the mouse wheel to zoom, drag an empty spot to move the view, double-click to show everything.
  Drag the artwork or the board to place it. The coordinates count from the origin of your machine.
- **Below:** **Playback** replays the job move by move. Drag the slider or use the arrow keys.
- **Right:** what to do at the machine, and the settings of the step. Changes apply immediately and are saved.

## 3. SVGMiniFactory: engrave and cut a drawing

![Laser step with a choice for every object](images/svg-app.png)

1. **Open SVG …**, or drag a file into the window. To try it out, use [`samples/key-tag.svg`](../samples/key-tag.svg).
   **New** starts an empty drawing with lines, rectangles, circles and ovals.
2. Select **Artwork and placement**. Choose the **material**, enter the **material thickness**, and set size and position.
3. Select the **Laser** step and choose for every object:

   | Choice | Effect |
   |---|---|
   | Engrave | Fills areas, traces lines |
   | Cut | Follows the edge of areas and the lines |
   | Custom | Own values, for example a different power, more passes or hatched closed lines |
   | Do not laser | Leaves the object out |

   Areas are set to *Engrave* and lines to *Cut* at first. To change several at once, mark them with Ctrl or Shift in the list or in the preview, or use **Mark all**.
4. Check the preview and the playback. Engraving comes first, so the part does not move before it is finished.
5. **Save step …** writes the G-code, or start it from the app ([Run the job](#6-run-the-job)).

**Sharp edges:** when filling, the laser first follows the contour just inside the edge and then hatches the rest. More **Contour paths** under *Custom* give
smoother edges and take longer.

The choices are kept in a small file next to the drawing, for example `key-tag.svg.pcbmini.json`. Take it along when you move the drawing.
**Reset to default** returns to the suggestion.

**Preparing the SVG:** convert text to paths in your drawing program, otherwise the result depends on the fonts of the computer. Pixel images inside the SVG are ignored.
Clipping is not applied either: what is hidden by a clip in the drawing program would be lasered.

The other steps, **Engrave**, **Clear pockets** and **Cut out**, are for a milling spindle and are untested on a real machine. They choose their objects by colour.

## 4. Find the right laser values

Every material and every laser is different. A test on a leftover piece saves the good one.

### Materials

**Materials …** holds feed rate, power and passes, separately for engraving and cutting. Include the thickness in the name, because the values for cutting depend on it.

![Materials](images/materials.png)

### Material test

**Material test …** creates a matrix of fields:

- **Engrave:** feed rate × power, as filled squares
- **Cut:** feed rate × number of passes, at full power, as outlines

![Material test](images/material-test.png)

1. Choose the kind and the range of values.
2. Limit the energy with the slider **Energy band**. 0 % is the weakest field of the matrix, 100 % the strongest. Fields outside the band are not lasered,
   for example those that would leave no mark or only burn the material. The energy is power ÷ feed rate, or passes ÷ feed rate for cutting.
3. In SVGMiniFactory, **Place in drawing** replaces the drawing with the test. Save your own drawing first. In PCBMiniFactory, **Save G-code …** writes a file.
4. Place it, run it, and look for the best field. Its row shows the feed rate, its column the power or the passes.
5. Enter these values in **Materials …**.

### Focus test

The kind **Focus** draws lines, each with the laser at a different height. The narrowest, darkest line is the sharpest. If it is not the one at 0, enter its value as **Focus correction** in the machine profile.
The laser goes lower than usual during this test, so keep clamps out of the way. As a file, it needs a focus height in the machine profile.

## 5. PCBMiniFactory: make a circuit board

> The steps with a drill bit or cutter are untested on a real machine. Check their G-code and begin with an air run.

**Open Gerber …** takes a ZIP file, or any file of a Gerber folder, which then opens the whole folder. With drag and drop, use the ZIP file or the folder,
because a single file loads only that one layer. To try it out, use the folder [`samples/board`](../samples/board).

The steps follow from the layers and are listed in the order of work. Only what is in the data appears.

| Step | Tool | What happens |
|---|---|---|
| Pin holes in the table, Pre-drill blank | Drill bit | Preparation for the alignment pins, see below |
| Copper top, bottom | Laser | Exposes the photoresist. Choose *negative* or *positive* to match yours |
| Solder mask top, bottom | Laser or cutter | Exposes the mask, or scrapes the pads free after curing the whole area |
| Silkscreen top, bottom | Laser | Lasers the print |
| Drill … mm | Drill bit | One step for each diameter |
| Solder paste stencil | Laser | Cuts the openings into foil |
| Cut out | Cutter | Mills the outline. Tabs hold the board until you break it off |

![Cut out with tabs](images/board-cut-out.png)

Developing, etching and curing are done by hand between the steps. The app does not show them as steps of their own.

### Double-sided boards

Two pins fixed in the table hold the blank, so the top and bottom match.

1. **Once:** screw a sacrificial board to the table and run **Pin holes in the table**. Insert the pins.
2. **For every blank:** clamp it beside the pins at the position shown and run **Pre-drill blank**. Only the distance of the holes matters.
3. Put the blank on the pins, top side up, and run the steps for the top.
4. Turn the blank over left to right, put it back on the same pins and run the steps for the bottom. They are already mirrored.
5. Drill, and cut out last.

The smallest blank from the machine profile that fits is chosen automatically. Drag the board in the preview to place several boards on one blank.

**Limits:** slots are drilled only as one hole at their centre. Tabs are spread evenly and can lie on a corner.

## 6. Run the job

### As a file

**Save step …** writes the G-code of the selected step. PCBMiniFactory also has **Save all steps …**, one file per step, such as `01_Copper_top.gcode`.

At the machine: fix the material, set the origin in X and Y, set the height or the focus as described on the right of the window, and start the file.

### Through OctoPrint or sm2uploader

Enter the address under *OctoPrint* in the machine profile, and the API key for OctoPrint. **Search network …** finds them if they announce themselves.
The button **Send to …** then uploads the selected step. It offers to start the job right away only if “Start from the app” is switched on in the profile.

### Directly on the Snapmaker

See the next section.

## 7. Snapmaker with the 10 W laser: photo, measuring, starting

Tested on one A350T. The camera, measuring and **Start laser …** need the 10 W laser.

**Connect**

1. Enter the address under *Snapmaker directly* in the machine profile. The first time you connect, the printer asks on its touchscreen whether the app may connect, and the app points it out: tap “Allow”. The app remembers the permission and asks for it again only if the printer has forgotten it.
2. Home the machine and set the origin in X and Y on the touchscreen.
3. Click **Connect** at the top right. Luban and other programs are locked out until you disconnect.

**Place the artwork on the photo**

1. Enter the material thickness, or click **Measure** and then a point in the preview. **The head moves there immediately** and measures.
2. Click **Bed photo**. **The head moves up immediately.** The picture then lies to scale behind the artwork.
3. For small material, click **Detail photo** and then a point. **The camera immediately moves close above it**, so leave nothing tall on the bed.
   The close-up covers about 13 × 17 cm and is about 2.6 times finer than the bed photo. Take several if you need them.
4. Drag the artwork to where it belongs.

**Calibrate camera …** lasers a grid on paper once and corrects the picture. On the tested machine this reduced the mean error from 0.7 mm to 0.24 mm.
Repeat it after recalibrating the laser.

**Start**

1. Select the laser step and click **Start laser …**.
2. The dialog shows the height, the position on the bed and a warning if the job extends beyond it. Read it: after your click the head moves and the job starts **without another question on the machine**.
3. **Dry run** goes through the whole job at very low power, so you see where it will land. Delicate material can still get marks.
4. **Start laser** runs the job. Pause and stop are at the top right.

**Stop** in the app needs the network. In an emergency, switch the machine off.

## 8. Where your data is

| | Folder |
|---|---|
| Installed | `%APPDATA%\PCBMiniFactory` |
| Portable | `data` next to the program |

Everything you enter is saved automatically and is there again at the next start, even a drawing you have not saved yet.
The folder contains the machines, materials and all settings. Copy it as a backup. It also holds tokens and API keys unencrypted, so do not pass it on.
The choices for a drawing are next to the SVG file.

## 9. When something does not work

| Problem | Remedy |
|---|---|
| Windows warns at the first start | The files are not signed. Compare the checksum with `SHA256SUMS.txt`, then “More info” → “Run anyway” |
| Only one layer of the board appears | A single file was dropped into the window. Drop the ZIP file or the folder |
| The board is not recognised as double-sided | The bottom layers are missing in the ZIP file or folder. Check the export |
| Text in the SVG looks different or is missing | Convert text to paths in the drawing program |
| Gaps between the engraved lines | Reduce “Line spacing (%)” in the step or “Width of the laser spot” in the machine profile |
| The laser burns too weakly or not at all | Check “Power” and “Laser on” in the machine profile, then the focus |
| Drilling or milling reports an error | The profile is set to “no spindle”, as in the template for GRBL laser engravers |
| “The Snapmaker is busy” | Another program is connected. Disconnect it there and try again. If there is none, the printer may have forgotten the app: after a minute the app offers to ask the printer for permission again |
| “The Snapmaker is not homed” | Home it on the touchscreen, then set the origin again |
| Artwork and photo do not match | Check the material thickness, take the photo again, and run “Calibrate camera …” |

If that does not help, open an [issue](https://github.com/VGottselig/PCBMiniFactory/issues) with the version from the window title, your machine and, if possible, the file.
