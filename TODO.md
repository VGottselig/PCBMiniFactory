# To do

## Operation

- Slots are only delivered as one hole at their centre.
- Tabs are spread evenly instead of being placed on straight edges.
- Calibration job for the tool offset after changing between laser and drill.
- Snapmaker: the template puts the pin centre at the origin (0, 0). A profile saved earlier still has the old default (175, 175).
- Snapmaker: request the token from the app instead of by hand (`docs/Snapmaker-A350T.md`).
- Snapmaker 2.0 with the 1.6 W laser: template of its own (tool head in the file header, start commands compared with a Luban file) and a bed photo
  put together from nine shots, 106 mm apart on the A350. This laser cannot measure the thickness.

## Check on the machine

Built and tested, but not yet seen on the printer:

- Lasering with a choice per object (engrave, cut, custom).
- Material test from the drawing, first as a dry run.
- Focus test with different heights, first as a dry run.
- Snapmaker: getting a token for the first time, as described in `docs/Snapmaker-A350T.md`.
- Automatic search for devices in the network from the machine profile.
- Display during a job: percent, remaining time and lasered paths in the preview (`JobProgress.cs`).

## CNC (on hold)

- “Start CNC …” (drilling and milling) is built but not checked on the machine; first as an air run.
- Later: set Z from the app (lower in small steps, “the surface is here”).

## GerberTools

- Newer major versions not adopted yet: Clipper2 2, System.Drawing.Common 11.
