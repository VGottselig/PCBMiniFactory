# Snapmaker A350T: coordinates and HTTP interface

Notes from one machine, read out in December 2026 with controller firmware `Marlin SM2-4.7.2`
(package `Snapmaker_V4.7.2`). This is not official documentation. Anything not checked on the machine is marked as such.
Values such as offsets, bed mesh and focus differ from machine to machine: always read them, never copy them from here.

## Rules that prevent damage

- **After `G28` always send `G53` before `G54`.** `G28` sets the work offset to 0 but leaves G54 marked as active, so a following
  `G54` does nothing. “Go to Work Origin” or `G0 Z0` then drives to machine Z 0, which lies 28 mm *below* the laser grid.
  Before any `G0 Z0`, check that `offsetZ` in the status is not 0.
- `M1999` (“Booting Log” in Luban) restarts the controller. `M502` with `M500` (“Restore Factory Defaults”) resets and saves
  all settings, including offsets and bed mesh. PCBMiniFactory never sends any of them.
- Focus height and camera points change with every calibration. Read them before every job.
- After pausing a CNC job, “Resume” always switches the spindle on, even if it was off before (from the source code, not checked).

## Coordinate layers

```
Displayed = motor position + home_offset (M206) − bed mesh (Z only) + work offset (position_shift)
```

| Layer | Source | Survives homing? |
|---|---|---|
| Motor position | step counter ÷ steps per mm (`M114` → `Count`, `M92`: X 160, Y 160, Z 400) | set by homing (X 0, Y 358, Z 334) |
| `home_offset` | `M206` line in `M503`; stored per tool head | yes |
| Bed mesh (Z) | `G29`/`M420`, 5 × 5 points; off with the laser head | yes |
| Work offset | `G92` or “Set Origin” (`M1007`, status `offsetX/Y/Z`) | **no**, homing sets it to 0 |

- `G53` only switches the work offset off; `home_offset` and bed mesh stay active.
- With the printing head, Z 0 after homing is the bed surface, because the stored mesh holds the height of the bed.
  With the laser head the mesh is off, so displayed Z = motor Z.
- `M206` without values shows the position on this firmware, not the stored offset. Only `M503` shows that.

| | Printing head | 10 W laser head |
|---|---|---|
| `headType` when connecting | 1 | 4 |
| `toolHead` in the status | `TOOLHEAD_3DPRINTING_1` | `TOOLHEAD_LASER_2` |
| Module id | 0 | 14 |
| `home_offset` | X −19, Y −4 | X −19, Y −10 |
| Soft limits (`M211`) | X −19…339, Y −4…354, Z 0…334 | X −19…326, Y −10…347, Z 0…334 |

## HTTP interface (port 8080)

The printer allows a single session. While PCBMiniFactory is connected, Luban, sm2uploader and other programs are locked out.

```sh
H=http://<printer address>:8080
T=<token>

curl -s -X POST "$H/api/v1/connect" --data-urlencode "token=$T"
curl -s "$H/api/v1/status?token=$T"
curl -s -X POST "$H/api/v1/execute_code" --data-urlencode "token=$T" --data-urlencode "code=M114"
curl -s -X POST "$H/api/v1/disconnect" --data-urlencode "token=$T"
```

### Token

- Connecting without a token creates a new one, which has to be allowed on the touchscreen. The printer remembers only a few,
  so a new token can displace an existing one. Always reuse yours.
- The app gets its token itself, as Luban does: `connect` without the field `token`, take the `token` from the answer, then query
  `status`. It is empty (204) until “Allow” has been chosen on the touchscreen. Not yet tried from the app on a real printer.
- The app requests a new one only if it has none or the printer rejects it (401, or another token in the answer). According to
  sm2uploader an expired token can also be answered with 403, the same as “busy”; then the app asks the user first.
- Anyone who has the token can move the machine. Treat it like a password.
- 403 “busy” means another program is connected: keep the token and try again later.
- Always disconnect after use. The token does not expire and survives a restart.
- After `G28` through `execute_code` and after taking a photo, the printer drops the session (“Machine is not connected yet”).
  Reconnecting with the same token works.

### Endpoints that only read

| Call | Answer |
|---|---|
| `GET /api/v1/status` | state, position, `homed`, `offsetX/Y/Z`, `toolHead`, `laserFocalLength`, `currentLine`/`totalLines`, door |
| `GET /api/v1/enclosure` | `{"isReady":true,"isDoorEnabled":false,"led":100,"fan":0}` |
| `GET /api/v1/module_list`, `module_info` | mounted modules |
| `GET /api/get_camera_image?index=0` | last photo, JPEG 1024 × 1280 |
| `GET /api/request_10w_laser_camera_calibration` | four pairs of points, see below |

### Endpoints that change something

| Call | Effect |
|---|---|
| `POST /api/v1/upload` | stores a file; it appears on the touchscreen, nothing moves |
| `POST /api/v1/prepare_print` (`type` = 3DP, Laser or CNC), then `start_print` | loads a file as a job and starts it |
| `pause_print`, `resume_print`, `stop_print` | controls the running job |
| `POST /api/v1/enclosure` | light (`led`) and fan (`fan`), 0 or 100 |
| `GET /api/request_Laser_Material_Thickness?x&y&feedRate` | moves there and measures the material thickness |
| `GET /api/request_capture_photo?index=0&x&y&z&feedRate&photoQuality` | moves there and takes a photo |

### G-codes that only read

`M114` position and step counter, `M1007` origin, `M503` stored settings, `M420 V` bed mesh, `M211` limits, `M119` switches,
`M105` temperatures, `M115` and `M1005` versions, `M1006` tool head, `M2000 S0` all offsets at once.

## Laser: focus

- Before a job, Luban moves to `G53` / `G0 Z<laserFocalLength + material thickness>` / `G54`. PCBMiniFactory does the same
  and checks the reached height twice before it starts.
- `laserFocalLength` in the status and “Focus Height” in `M1006` differ (40.0 and 34 after the last calibration). The first one counts.
- After `G54` the status needs up to 3 s: directly afterwards it can combine the new `z` with the old `offsetZ`.
- If the automatic thickness measurement is off by millimetres, recalibrate the laser on the touchscreen. That fixed an error of 2.4 mm here.

## Camera of the 10 W laser

- Luban's photo position: A150 155/82/150, A250 186/130/230, **A350 232/178/290**. One photo shows the whole bed.
- `photoQuality` is a JPEG level, smaller is better. Level 5 takes about 5 s (270 KB) and cannot be told apart from level 0,
  which takes 14 s (590 KB). From 6 on it gets measurably worse.
- The calibration is not a matrix but four pairs of points: `points` are pixels, `corners` the matching bed coordinates in mm
  (a 100 × 100 mm square). A homography follows from them (`BedMapping`).

| Conversion pixel → mm, checked with 72 lasered crosses | Mean error | Largest error |
|---|---|---|
| calibration of the device alone | 0.7 mm | 2.2 mm |
| with the correction from “Calibrate camera …” (`BedCorrection`) | 0.24 mm | 0.65 mm |

- Photos from lower heights are larger but less sharp. Z 120 (0.133 mm per pixel, 135 × 170 mm) turned out best for detail photos.
- The camera sits at X −60.0 / Y −0.85 mm from the head position. Parts higher or lower than the entered material
  thickness are shifted in detail photos.
- The enclosure fan makes thin paper flutter, so the calibration grid switches it off (`M1010 S4 P0`).

## CNC head (from the source code, not checked on the machine)

- `toolHead`: `TOOLHEAD_CNC_1`, `headType` 2 (200 W spindle: 8).
- Upload with `prepare_print`, `type=CNC`. Starting sets the power to 100 % but does not switch the spindle on; only `M3` in the file does.
- With the enclosure door open or without homing, the firmware does not start.
