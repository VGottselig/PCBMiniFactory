# Snapmaker A350T: Koordinaten und HTTP-Schnittstelle

Stand 2026-12-22. Ausgelesen am Gerät mit montiertem Druckkopf (einfacher 3D-Druckkopf, Gehäuse dran),
Controller-Firmware `Marlin SM2-4.7.2` (Paket `Snapmaker_V4.7.2`, kompiliert 3. Juni 2024). Was nicht am Gerät
geprüft wurde, ist als solches markiert.

## 1. Koordinatenschichten

Die angezeigte Position (Touchscreen, `M114`, `/api/v1/status`) entsteht aus drei Schichten:

```
Anzeige = Motorposition + home_offset (M206) − Bettkarte (nur Z) + Nullpunkt-Versatz (position_shift)
```

| Schicht | Woher | Wert am Gerät | Überlebt Home? |
|---|---|---|---|
| Motorposition | Schrittzähler ÷ Schritte je mm (`M114` → `Count`, `M92`) | Home: X 0 · Y 358 · Z 334 mm | wird beim Home neu gesetzt |
| `home_offset` | `M206` in `M503` | X −19 · Y −4 · Z 0 | ja (gespeichert) |
| Bettkarte (Z) | `G29`/`M420 S1`, 5 × 5 Punkte | Z +7,32 … +7,75 mm | ja (gespeichert) |
| Nullpunkt-Versatz | `G92` bzw. „Set Origin“ in Luban (`M1007`, Status `offsetX/Y/Z`) | nach Home 0 / 0 / 0 | **nein**, Home setzt ihn auf 0 |

Schritte je mm (`M92`): X 160 · Y 160 · Z 400 (Spindel X/Y 20 mm, Z 8 mm Steigung).

### Home-Position

| | X | Y | Z |
|---|---|---|---|
| Schrittzähler | 0 | 57280 | 133600 |
| Motorposition (mm) | 0 | 358 | 334 |
| Anzeige | −19 | 354 | 326,35 |

- X und Y: Motorposition + `home_offset`.
- Z: Motorposition − Bettkarte (rund 7,65 mm an dieser Stelle). Deshalb ist **Z 0 nach jedem Home die
  Bettoberfläche**: Die eingemessene Bettkarte ist gespeichert und gilt nach dem Home weiter. Die Werte der Karte
  sind keine kleinen Korrekturen, sondern die Höhe der Bettoberfläche über Motor-Z 0.
- Welchen Kartenwert die Firmware an der Home-Position außerhalb des Rasters nimmt, ist nicht nachgerechnet
  (Eckwert 7,606, beobachtet ≈ 7,646).

### Versuch Nullpunkt setzen, dann Home

1. Kopf von Hand verfahren auf Motorposition 60 / 318 / 293,96 (Anzeige 41 / 314 / 286,35).
2. `G92 X0 Y0 Z0`: bewegt nichts, Anzeige 0 / 0 / 0, `M1007` meldet Versatz −41 / −314 / −286,35.
   Kein G54–G59 aktiv („Selected origin num: 0“), der Versatz steht direkt in `position_shift`.
3. `G28`: Anzeige wieder −19 / 354 / 326,35, Versatz 0 / 0 / 0.

Folge: **Ein Nullpunkt muss nach jedem Home neu gesetzt werden.** Am Touchscreen gibt es dafür beim Druckkopf
keine Option. Luban setzt ihn vor dem Start selbst (Kamera-Modus: `G53` / `G0 X Y` / `G54` / `G92 X Y`).

### Grenzen (`M211`)

Software-Endschalter an, in Anzeige-Koordinaten: X −19 … 339 · Y −4 … 354 · Z 0 … 334, „z home limited 327.35“.
Achslängen (`M1005`): X, Y1, Y2, Z1, Z2 je 356 mm.

### `G53` und das Fokus-Z

`G53` schaltet bei Marlin nur den Nullpunkt-Versatz ab (`position_shift` = 0). `home_offset` und Bettkarte
bleiben aktiv. `G53 / G0 Z…` fährt also nicht in reinen Motorkoordinaten, sondern in „Motor + home_offset −
Bettkarte“. Ob beim Laserkopf eine Bettkarte gilt und welche Fokushöhe gespeichert ist, steht noch aus
(`M1006` mit montiertem Laser).

## 2. HTTP-Schnittstelle (Port 8080)

Hinweis: Die App spricht über `SnapmakerConnection` (Projekt `PCBMiniFactory.Machine`) direkt mit dem Drucker. Solange sie
verbunden ist, sind Luban, sm2uploader und n8n ausgesperrt.

Adresse: `http://snapmaker.local:8080` (so steht es auch bei sm2uploader unter `-host`).

Token: `<token>`

Wer diese Datei lesen kann, kann sich damit direkt mit dem Drucker verbinden und ihn bewegen.

### Verbinden (Beispiel mit curl)

```sh
H=http://snapmaker.local:8080
T=<token>

# verbinden: immer mit Token
curl -s -X POST "$H/api/v1/connect" --data-urlencode "token=$T"

# Zustand lesen
curl -s "$H/api/v1/status?token=$T"

# G-Code ausführen, Antwort ist die Konsolenausgabe
curl -s -X POST "$H/api/v1/execute_code" --data-urlencode "token=$T" --data-urlencode "code=M114"

# trennen, sonst sind sm2uploader und n8n blockiert
curl -s -X POST "$H/api/v1/disconnect" --data-urlencode "token=$T"
```

### Token-Regeln

- Immer mit dem festen Token verbinden: `POST /api/v1/connect`, Feld `token`. Ohne Token entsteht ein neuer, der
  einen bestehenden verdrängt (der Drucker merkt sich nur wenige).
- Bei 403 „busy“ Token behalten und später erneut versuchen, nie ohne Token neu verbinden.
- Kein „Allow“ am Touchscreen. Erscheint die Abfrage, war der Token schon ungültig.
- Nach Gebrauch `POST /api/v1/disconnect`, sonst sind sm2uploader und n8n blockiert.
- Der Token läuft nicht ab und übersteht Neustart und Stromausfall.
- Nach `G28` über `execute_code` verwirft der Drucker die Sitzung („Machine is not connected yet“,
  `disconnect` → 401). Mit demselben Token neu verbinden funktioniert.

### Lesende Endpunkte (getestet)

| Aufruf | Antwort |
|---|---|
| `POST /api/v1/connect` | `{"token":…,"readonly":false,"series":"Snapmaker 2.0 A350","headType":1,"hasEnclosure":true}` |
| `GET /api/v1/status?token=` | Zustand, Position X/Y/Z, `homed`, Nullpunkt-Versatz `offsetX/Y/Z`, `toolHead`, Temperaturen, `workSpeed`, `printStatus`, Module, Tür (siehe Anhang) |
| `GET /api/v1/enclosure?token=` | `{"isReady":true,"isDoorEnabled":false,"led":100,"fan":0}` |
| `GET /api/v1/module_list?token=` | Module mit `moduleId` 0 (Druckkopf), 512 (Heizbett), 5 (Gehäuse) |
| `GET /api/v1/module_info?token=` | Temperaturen je Modul, Gehäuse mit LED, Lüfter, Tür |
| `GET /api/v1/active_extruder?token=` | 409 „Wrong head type.“ (nur Zweikopf-Drucker) |
| `GET /api/v1/print_file?token=` | 403 „File not Exist.“ (kein Auftrag geladen) |
| `POST /api/v1/execute_code` (`token`, `code`) | führt G-Code aus, Antwort ist die Konsolenausgabe |
| `POST /api/v1/disconnect` | 200 |

### Weitere Endpunkte (aus dem Luban-Quellcode, nicht getestet)

Ändern den Zustand oder bewegen die Maschine, deshalb nicht aufgerufen:

- Auftrag: `POST /api/v1/upload` (nur Datei; am 23.12. getestet: bewegt nichts, die Datei erscheint am Touchscreen), `POST /api/v1/prepare_print` (Datei als Auftrag, Feld `type`
  3DP / Laser / CNC), `/api/v1/start_print`, `pause_print`, `resume_print`, `stop_print`.
- Während des Auftrags: `override_work_speed`, `override_laser_power`, `override_nozzle_temperature`,
  `override_bed_temperature`, `override_z_offset`.
- Druckkopf: `filament_load`, `filament_unload`, `switch_extruder`.
- Gehäuse und Luftreiniger: `POST /api/v1/enclosure` (LED, Lüfter, Tür; die App schaltet damit Licht und Lüfter über `led` bzw. `fan` = 0 oder 100, am Gerät noch nicht geprüft), `air_purifier_switch`,
  `air_purifier_fan_speed`.
- Laser: `GET /api/request_Laser_Material_Thickness?token&x&y&feedRate` (fährt hin und misst die Materialdicke).
- Kamera (nur mit Laserkopf): `request_capture_photo?index&x&y&z&feedRate` (fährt hin, macht ein Bild),
  `get_camera_image?index`, `request_camera_calibration` bzw. `request_10w_laser_camera_calibration`,
  `camera_calibration_photo` bzw. `10w_laser_camera_calibration_photo`,
  `set_camera_calibration_matrix` bzw. `set_10w_laser_camera_calibration_matrix`.

### Lesende G-Codes (über `execute_code` getestet)

| Befehl | Inhalt |
|---|---|
| `M114` | Anzeige-Position und Schrittzähler (`Count`), die einzige Stelle mit Motorpositionen |
| `M1007` | gehomt, aktives Koordinatensystem, Nullpunkt-Versatz je Achse |
| `M503` | gespeicherte Einstellungen: `M92`, `M203`, `M201`, `M204`, `M205`, `M206`, `M218`, `M420`, Bettkarte `G29 W`, `M301`, `M851`, `M900` |
| `M420 V` | Bettkarte 5 × 5 und unterteilt 13 × 13, „Bed Leveling ON“, „Fade Height OFF“ |
| `M211` | Software-Endschalter und Grenzen |
| `M119` | Endschalter, Sonden, Filamentsensoren |
| `M105` | Temperaturen |
| `M115` | Firmware und Fähigkeiten |
| `M1005` | Firmware-, Paket- und Modulversionen, Achsen mit Länge und Steigung, Maschinengröße |
| `M1006` | montierter Kopf; beim Laser auch Zustand, Leistung und **Fokushöhe** |
| `M220`, `M221` | Vorschub- und Flussfaktor |
| `M2000 S0` | Controller-Zustand und **alle Versätze auf einmal**: aktives Koordinatensystem, gespeichertes G54, `position_shift`, `home_offset`, `workspace_offset`, interne Position, Live-Z-Offset, Achsgrenzen |
| `M31` | Druckzeit des laufenden Auftrags („Print time: 0s“ im Leerlauf) |

`M20` (Dateiliste) kennt diese Firmware nicht: „Unknown command“. Die Dateien liegen beim Touchscreen, nicht beim
Controller.

Die Konsole in Luban (Workspace) schickt dieselben Befehle; `g` und `m` zeigen dort nur eine fest eingebaute Liste
gängiger Befehle aus Luban selbst, keine Abfrage am Gerät.

`M206` ohne Werte zeigt bei dieser Firmware die Position, nicht den gespeicherten Versatz; den zeigt nur `M503`.

### Makros in Luban

Luban bringt zehn Makros mit (gespeichert in `%USERPROFILE%\.snapmaker-luban.json`, Schlüssel `macros`):

| Makro | Befehl | Wirkung |
|---|---|---|
| Restore Factory Defaults | `M502`, `M500` | **setzt alle Einstellungen auf Werkszustand und speichert**, auch `home_offset` und Bettkarte. Nicht ausführen. |
| Controller Status (zweimal) | `M2000 S0` | lesend, siehe oben |
| Booting Log | `M1999` | **startet den Controller neu** (`will reboot machine`), trotz des Namens. Nicht ausgeführt. |
| Firmware Info | `M1005` | lesend |
| Bed Leveling Data | `M420 V` | lesend |
| Limit&Proximity Switch Status | `M119` | lesend |
| Controller Settings | `M503` | lesend |
| Toolhead Status | `M1006` | lesend |
| Origin Info | `M1007` | lesend |

### Firmware-Stand

Am Gerät: Controller `SM2-4.7.2`, alle Module `v1.14.6`. Das ist aktuell, es gibt kein Update.

Nicht verwechseln: Die Pakete `Snapmaker2_V1.x.x` im Snapmaker-Forum zählen die Gesamt-Firmware (Touchscreen
samt Controller). Das letzte, `V1.21.0` (2026), ändert laut Changelog nur den Touchscreen (Direktverbindung zu
Snapmaker Orca, „Repeat Job“); der Controller bleibt `4.7.2`. Die Tags bis `v5.2.1` im GitHub-Repository des
Controllers und die Beta `V2.4.0` mit Schwingungsausgleich (FT-Motion) sind keine offiziellen Versionen.

## CNC-Kopf (aus dem Quellcode, nicht am Gerät geprüft)

Aus Luban (`copy.ts`, `SstpHttpChannel.ts`) und der Firmware (`system.cpp`, `toolhead_cnc.cpp`), gelesen am 24.12.2026:

- `toolHead` im Status: `TOOLHEAD_CNC_1`; `headType` beim Verbinden: 2 (200-W-Spindel: 8).
- Hochladen wie beim Laser mit `prepare_print`, `type=CNC`, dann `start_print`.
- Der Start stellt die Leistung auf 100 %, schaltet die Spindel aber nicht ein; das macht erst `M3` in der Datei.
- Bei offener Gehäusetür oder ohne Home startet die Firmware nicht.
- **Nach Pause schaltet „Weiter“ die Spindel immer ein**, auch wenn sie vorher aus war. Beim Luftlauf also nur „Stopp“.

## Anhang: Rohdaten vom 2026-12-22 (Druckkopf, gehomt)

`GET /api/v1/status`:

```json
{"status":"IDLE","x":-19,"y":354,"z":326.354,"homed":true,"offsetX":0,"offsetY":0,"offsetZ":0,
 "toolHead":"TOOLHEAD_3DPRINTING_1","nozzleTemperature":200,"nozzleTargetTemperature":200,
 "heatedBedTemperature":19,"heatedBedTargetTemperature":0,"isFilamentOut":false,"workSpeed":3000,
 "printStatus":"Idle","moduleList":{"enclosure":true,"rotaryModule":false,"emergencyStopButton":false,
 "airPurifier":false},"isEnclosureDoorOpen":false,"doorSwitchCount":0}
```

`M1005`:

```
Marlin SM2-4.7.2
Compiled: Jun  3 2024, 17:42:45
PACKAGE: Snapmaker_V4.7.2
Module Ver: 7 Module, alle v1.14.6
linear_tmc X1 length: 356 mm, lead: 20 mm
linear_tmc Y1 length: 356 mm, lead: 20 mm
linear_tmc Z1 length: 356 mm, lead: 8 mm
linear_tmc Y2 length: 356 mm, lead: 20 mm
linear_tmc Z2 length: 356 mm, lead: 8 mm
Machine Size: L
```

`M115` (Auszug):

```
FIRMWARE_NAME:Marlin SM2-4.7.2 (Github) SOURCE_CODE_URL:https://github.com/whimsycwd/SnapmakerMarlin
PROTOCOL_VERSION:1.0 MACHINE_TYPE:GD32F305VGT6 EXTRUDER_COUNT:2
Cap:EEPROM:1  Cap:AUTOREPORT_TEMP:1  Cap:PRINT_JOB:1  Cap:Z_PROBE:1  Cap:LEVELING_DATA:1  Cap:THERMAL_PROTECTION:1
(übrige Fähigkeiten 0)
```

Die Adresse `whimsycwd/SnapmakerMarlin` in `M115` ist fest im offiziellen Quellcode eingetragen
(`Snapmaker/Snapmaker2-Controller`, `Marlin/src/inc/Version.h`). Es ist also die Original-Firmware von Snapmaker.

`M503`:

```
G21 ; (mm)
M92 X160.00 Y160.00 Z400.00 B888.89 Current E212.21, BACKUP SINGLE E212.21, BACKUP DUAL E667.22
M203 X100.00 Y100.00 Z40.00 E40.00
M201 X1000.00 Y1000.00 Z500.00 E3000.00
M204 P1000.00 R1100.00 T1000.00
M205 B20000.00 S0.00 T0.00 P0.05 L3.00 C0.05 J0.02
M206 X-19.00 Y-4.00 Z0.00
M218 T1 X26.00 Y0.00 Z-1.500
left_z_compensation: 1.00  right_z_compensation: 1.00
M420 S1 Z0.00
G29 W … (25 Punkte, siehe M420 V)
M301 E0 P13.00 I0.10 D17.00
M301 E1 P13.00 I0.10 D17.00
M851 Z0.00
M900 T0 K0.14
M900 T1 K0.04
```

`M420 V` (5 × 5):

```
      0      1      2      3      4
 0 +7.422 +7.390 +7.356 +7.327 +7.320
 1 +7.610 +7.684 +7.736 +7.552 +7.421
 2 +7.754 +7.726 +7.580 +7.629 +7.507
 3 +7.694 +7.710 +7.624 +7.654 +7.525
 4 +7.606 +7.540 +7.529 +7.566 +7.564
Bed Leveling ON, Fade Height OFF
```

`M2000 S0`:

```
systat: 1
SC checksum error: 0
Fault: 0x00000000, action ban: 0x0, power ban: 0x0
Homing: 0xF, axes_known: 0xF
active coordinate: -1
coordinate 1: X: -102.50Y: -123.50Z: -41.73B: 0.00
position_shift:   X: 0.00,   Y: 0.00,  Z: 0.00
home_offset:      X: -19.00, Y: -4.00, Z: 0.00
workspace_offset: X: -19.00, Y: -4.00, Z: 0.00
cur position:     X: 0.00,   Y: 358.00, Z: 326.35
```

Die interne Position ist X/Y ohne `home_offset` (0 / 358), Z aber schon mit Bettkarte (326,35 statt 334 nach
Schrittzähler): Die Bettkarte wirkt unterhalb der internen Position im Bewegungsplaner. Ein früher gespeichertes
G54 (X −102,5 · Y −123,5 · Z −41,73) liegt noch im Speicher, ist aber nicht aktiv.

`M211`:

```
Soft endstops: ON  Min: X-19.00 Y-4.00 Z0.00  Max: X339.00 Y354.00 Z334.00
z home limited327.35
```

`M119`: alle Endschalter und Sonden `open`, `filament_extruder0` und `filament_extruder1` `TRIGGERED`.

`M105`: `T:200.00 /200.00 B:18.52 /0.00 T0:200.00 /200.00 T1:0.00 /0.00 @:65 B@:0`

Gehäuse und Module:

```json
{"isReady":true,"isDoorEnabled":false,"led":100,"fan":0}
{"moduleList":[{"key":1,"moduleId":0,"status":true},{"key":2,"moduleId":512,"status":true},{"key":3,"moduleId":5,"status":true}]}
{"moduleInfo":[{"key":1,"nozzleTemperature":200,"nozzleTargetTemperature":200,"isFilamentOut":false},
 {"key":2,"heatedBedTemperature":19,"heatedBedTargetTemperature":0},
 {"key":3,"isReady":true,"led":100,"fan":0,"isDoorEnabled":false,"isEnclosureDoorOpen":false,"doorSwitchCount":0}]}
```

## 3. Mit Laserkopf (10 W, kalibriert)

Ausgelesen 2026-12-22, gleiche Firmware. Kopf stand nach der Kalibrierung bei X 232 · Y 178 · Z 290, das ist die
Position, an der Luban das Kamerafoto macht (`request_capture_photo?x=232&y=178&z=290`).

### Was sich gegenüber dem Druckkopf ändert

| | Druckkopf | Laserkopf |
|---|---|---|
| `headType` beim Verbinden | 1 | 4 |
| `toolHead` im Status | `TOOLHEAD_3DPRINTING_1` | `TOOLHEAD_LASER_2` |
| Modul-ID (`module_list`) | 0 | 14 |
| `home_offset` (`M206`) | X −19 · Y −4 · Z 0 | X −19 · **Y −10** · Z 0 |
| Bettkarte | an, 7,32 … 7,75 mm | **aus** (`M420 S0`), alle Punkte Platzhalter 50,000 |
| Software-Endschalter (`M211`) | X −19 … 339 · Y −4 … 354 · Z 0 … 334 | X −19 … 326 · Y −10 … 347 · Z 0 … 334 |
| „z home limited“ | 327,35 | 334,00 |
| Sonden (`M119`) | alle `open` | `z_probe_proximity_switch`, beide Optokoppler `TRIGGERED` |

Der `home_offset` ist also je Kopf gespeichert, die Firmware tauscht ihn beim Kopfwechsel.

Ohne Bettkarte ist beim Laser **Anzeige-Z = Motor-Z**: Schrittzähler Z 116000 ÷ 400 = 290 mm, angezeigt 290.
X und Y wie gehabt: Motor 251 / 188 (`M2000 S0` „cur position“), Anzeige 232 / 178 = Motor + `home_offset`.

### Fokus

| Quelle | Wert |
|---|---|
| `M1006` „Focus Height“ | 31 |
| `/api/v1/status` `laserFocalLength` | 37,8 (37.79999923706055) |

Luban nimmt `laserFocalLength` aus dem Status und fährt vor dem Start `G53` / `G0 Z<laserFocalLength + Materialdicke>`
/ `G54`. Mit Bettkarte aus und `position_shift` = 0 ist das hier Motor-Z. Die Differenz 37,8 − 31 = 6,8 mm ist nicht
geklärt (siehe Auflagen: Laser-Auflage 12,86 mm).

**Kopf auf der Gitterebene (2026-12-22):** Kopf von Hand bis auf das Gitter der Laser-Auflage abgesenkt
(X/Y unverändert an der Fotoposition).

| Größe | X | Y | Z |
|---|---|---|---|
| Motor (`cur position`, Counts X 40160 · Y 30080 · Z 11200) | 251 | 188 | **28,00** |
| Maschine `G53` (Motor + home_offset) | 232 | 178 | **28,00** |
| `position_shift` (gespeicherter Origin, G54) | −102,5 | −123,5 | −41,728 |
| Anzeige / `M114` / Status | 129,5 | 54,5 | −13,728 |

- Kopf auf Gitter = Maschinen-Z 28,0. Luban fährt für Materialdicke 0 auf `G53 Z37,8`, also steht der Kopf dann
  **9,8 mm über dem Gitter**; mit `M1006` 31 wären es 3 mm.
- Der Origin (G54: X −102,5 · Y −123,5 · Z −41,728) war schon beim ersten Auslesen am 22.12. gespeichert, nur nicht
  aktiv. Z-Nullpunkt = Maschinen-Z 41,728, also 13,73 mm über dem Gitter.
- Automatische Dickenmessung auf einem A4-Blatt (23.12.): Maschinen-Z 40,293 = 2,49 mm über Luban, 2,42 mm am
  Drucker, erwartet 0,1 … 0,2 mm. Dicke 0 von Hand ergibt genau 37,80. Behoben durch Neukalibrierung (siehe unten).

### Achtung: nach Home nicht direkt „Go to Work Origin“

Am 22.12. fuhr der Kopf so ins Gitter. Luban-Log (UTC): 19:32:37 `G54`, `G28`; 19:32:40 `G54`;
19:33:02 `G0 X0 Y0 B0 Z0`. Erklärung aus dem Firmware-Code (`G53-G59.cpp`):

- `G28` setzt `position_shift` auf 0, lässt aber G54 als aktiv markiert.
- `G54` tut nichts, wenn G54 schon als aktiv gilt. Der gespeicherte Origin kommt also nicht zurück.
- `Z0` ist damit Maschinen-Z 0, und das liegt 28 mm **unter** dem Gitter.

Abhilfe laut Code (nicht am Gerät getestet): nach Home erst `G53`, dann `G54`. Vor `G0 Z0` prüfen, dass `offsetZ` im
Status nicht 0 ist.

Vergleich vor und nach dem Vorfall (22.12. 13:43 gegen 23.12.): `M503`, `M206`, Fokus 37,8 / 31, Bettkarte und
Kamerapunkte unverändert.

### Weitere Werte

- `M1006`: „10W LASER“, Zustand OFF, Leistung 20.
- Status: `laserPower` 20, `laserCamera` true, `laser10WErrorState` 0, `workSpeed` 1500, Temperaturen fehlen.
- `module_info`: `{"key":1,"laserPower":20,"laserCamera":true,"laser10WErrorState":0}`.
- Gehäuse: `isDoorEnabled` jetzt **true** (Türschalter beim Laser aktiv), LED 100, Lüfter 0.
- `M1005`: zusätzlich Modul `0x00E05AEE` mit `v1.13.19` (der Laserkopf), sonst wie beim Druckkopf.
- `M1007`, `M2000 S0`: Nullpunkt-Versatz 0, kein Koordinatensystem aktiv, gespeichertes G54 unverändert
  (X −102,5 · Y −123,5 · Z −41,73).

### Kamera (lesend, getestet)

Ohne Token-Pflicht laut Luban, hier mit Token aufgerufen; beide bewegen nichts und liefern ein gespeichertes Bild:

| Aufruf | Antwort |
|---|---|
| `GET /api/get_camera_image?index=0` | JPEG 1024 × 1280, ein gespeichertes Bettfoto, laut User **alt** (nicht von der aktuellen Kalibrierung; die Kalibrierung überschreibt es also nicht): [kamera-letztes-bild.jpg](snapmaker/kamera-letztes-bild.jpg) |
| `GET /api/v1/10w_laser_camera_calibration_photo` | JPEG 1024 × 1280, das Foto der Kamerakalibrierung (gelaserte Quadrat-Kontur auf Papier), **aktuell** von der Kalibrierung am 2026-12-22: [kamera-kalibrierung.jpg](snapmaker/kamera-kalibrierung.jpg) |

### Kamera: neues Foto aufnehmen (getestet)

`GET /api/request_capture_photo?index=0&x=232&y=178&z=290&feedRate=3000&photoQuality=0` (mit Token) fährt den Kopf an
die Aufnahmeposition und nimmt ein Bild auf. Antwort nach rund 14 s: `{"status":true}`. Danach liefert
`get_camera_image?index=0` das neue Bild (JPEG 1024 × 1280, rund 590 KB):
[kamera-bett-2026-12-22.jpg](snapmaker/kamera-bett-2026-12-22.jpg).

- Aufnahmeposition laut Luban (`LASER_10W_TAKE_PHOTO_POSITION`): A150 155/82/150, A250 186/130/230,
  **A350 232/178/290**. Der 10-W-Laser macht ein einziges Bild.
- `photoQuality` 0 … 255 ist die „Image Quality“ in Lubans Aufnahmedialog. Luban-Vorgabe: **10** für den 10-W-Laser,
  31 für den 1,6-W-Laser (neun Bilder), sonst 255. Gemessen am 2026-12-22, gleiche Position, gleiches Motiv:

  | `photoQuality` | Dateigröße | Dauer der Aufnahme |
  |---|---|---|
  | 0 | 588 KB | 14 s |
  | 5 | 275 KB | 4,6 s |
  | 10 | 131 KB | 3,4 s |
  | 31 | 60 KB | 3,1 s |
  | 64 | 589 KB | 14 s |
  | 128 | 588 KB | 14 s |
  | 192 | 588 KB | 14 s |
  | 255 | 30 KB | 3,2 s |

  Kleiner Wert = bessere Qualität (JPEG-Stufe). 64, 128 und 192 verhalten sich wie 0, 255 wie die schlechteste
  Stufe: Vermutlich zählen nur die unteren 6 Bit (Wert modulo 64, also 0 … 63). Auflösung immer 1024 × 1280.
  Sichtbar: 0 und 5 scharf, 10 leicht weicher, 31 und 255 deutlich blockig
  ([vergleich.png](snapmaker/qualitaet/vergleich.png), Einzelbilder in `snapmaker/qualitaet/`).
  Wiederholt (8 Aufnahmen hintereinander, Kopf bleibt stehen): 0 und 64 jedes Mal 13,9 … 14,4 s, 5 jedes Mal
  4,3 … 4,6 s; Dateigröße schwankt nur um 0,1 %. Abholen mit `get_camera_image` dazu 2 … 2,4 s bei 0, 0,4 … 0,6 s
  bei 5. Die Dauer hängt also an der Qualitätsstufe, nicht am ersten Aufruf oder an einer Fahrt.
  Stufen 0 … 10 noch einmal mit gleichem Motiv (Klemmen auf dem Kalibrierpapier), Abstand zu Stufe 0 als PSNR
  (Graustufen, ganzes Bild):

  | Stufe | Größe | Aufnahme | PSNR zu 0 |
  |---|---|---|---|
  | 0 | 576 KB | 14,5 s | – |
  | 1 | 502 KB | 10,0 s | 43,5 dB |
  | 2 | 430 KB | 6,5 s | 43,6 dB |
  | 3 | 368 KB | 5,3 s | 43,5 dB |
  | 4 | 304 KB | 5,1 s | 43,7 dB |
  | 5 | 269 KB | 4,3 s | 43,4 dB |
  | 6 | 216 KB | 3,9 s | 43,2 dB |
  | 7 | 192 KB | 4,3 s | 43,1 dB |
  | 8 | 157 KB | 3,9 s | 42,7 dB |
  | 10 | 129 KB | 3,4 s | 42,1 dB |

  0 … 4 sind nicht dasselbe (Größe und Dauer fallen stetig), aber der Unterschied liegt im Bildrauschen zwischen
  zwei Aufnahmen: 1 bis 5 sind gleich weit von 0 entfernt (≈ 43,5 dB), erst ab 6 wird es messbar schlechter,
  und auch 10 verliert nur rund 1,4 dB. Im Ausschnitt ([vergleich-0-10.png](snapmaker/qualitaet/vergleich-0-10.png))
  sind 0 bis 5 nicht zu unterscheiden, 8 und 10 zeigen leichte Blöcke.
  **Empfehlung: Stufe 5** (rund 4,3 s + 0,5 s Abholen, 270 KB). Die Einzelbilder in `snapmaker/qualitaet/` sind
  die aus dieser zweiten Reihe (0 … 10) bzw. der ersten (31, 64, 128, 192, 255).
- Wie nach `G28` verwirft der Drucker danach die Sitzung („Machine is not connected yet“, `disconnect` → 401).

Das alte Bettfoto ist deutlich schräg, das neue kaum; die Linsenverzeichnung bleibt.

### Kamera-Kalibrierung auslesen (getestet)

`GET /api/request_10w_laser_camera_calibration` (mit Token) liest nur und bewegt nichts. Luban ruft es vor jeder
Aufnahme auf (beim 1,6-W-Laser heißt es `request_camera_calibration`). Antwort, gespeichert als
[kamera-kalibrierung.json](snapmaker/kamera-kalibrierung.json):

```json
{"points":[{"x":358,"y":508},{"x":649,"y":502},{"x":657,"y":775},{"x":365,"y":781}],
 "corners":[{"x":122,"y":228},{"x":222,"y":228},{"x":222,"y":128},{"x":122,"y":128}]}
```

- Gespeichert ist also **keine Matrix**, sondern vier Punktpaare: `points` sind Pixel im Foto (1024 × 1280,
  y nach unten), `corners` die zugehörigen Bettkoordinaten in mm. Das ist das 100 × 100-mm-Quadrat X 122 … 222,
  Y 128 … 228, das bei der Kalibrierung gelasert wird. Auf dem neuen Foto liegt das gezeichnete Quadrat genau an
  diesen Pixeln.
- Der Name `set_10w_laser_camera_calibration_matrix?matrix=` stammt daher, dass Luban dieselben `points`/`corners`
  als JSON zurückschreibt.
- Daraus folgt die Homographie Pixel → mm (aus den vier Paaren gerechnet):

  ```
  [  0.345822  -0.007322    2.722275 ]
  [ -0.007506  -0.366909  418.584661 ]
  [  0.000001   0.000013    1        ]
  ```

  Maßstab rund 0,35 mm/px in X und 0,37 mm/px in Y. Bildecken: oben links ≈ (2,7 | 418,6), oben rechts
  ≈ (356,3 | 410,7), unten rechts ≈ (341,4 | −57,4), unten links ≈ (−6,5 | −49,9); Bildmitte ≈ (173,6 | 178,4).
  Gilt für die Höhe der Kalibrierung; die Linsenverzeichnung deckt sie nicht ab. Luban rechnet zusätzlich die
  Materialdicke ein (`materialThickness`); wie genau, ist noch nicht nachgelesen.

## Neu kalibriert (2026-12-23), gültige Werte

| Wert | alt (22.12.) | neu (23.12.) |
|---|---|---|
| Status `laserFocalLength` | 37,8 | **40,0** |
| `M1006` „Focus Height“ | 31 | **34** |
| Kamera `points` (px) | (358,508) (649,502) (657,775) (365,781) | (363,508) (657,501) (665,777) (370,782) |
| Kamera `corners` (mm) | X 122 … 222, Y 128 … 228 | unverändert |
| `M503` (Offsets, Schritte), Firmware | | unverändert |

- Der Fokus liegt 2,2 mm höher. Das entspricht dem Fehler der Dickenmessung vorher (2,42 … 2,49 mm statt
  0,1 … 0,2 mm). Laut Nutzer passt die automatische Messung jetzt.
- Dicke 0 heißt jetzt Maschinen-Z 40,0. Die Abschnitte darüber mit 37,8 / 31 beschreiben den alten Stand.
- **Fokus und Kamerapunkte nie fest eintragen**, sondern vor jedem Auftrag auslesen; jede Kalibrierung ändert sie.
- Homographie Pixel → mm, neu (Unterschied zur alten in der Bildmitte: X 2.0 mm, Y 0.2 mm):

  ```
  [   0.350702   -0.007512    0.342709 ]
  [  -0.002990   -0.368847  419.882198 ]
  [   0.000026    0.000011    1.000000 ]
  ```

- Genauigkeit, geprüft am A4-Blatt auf einem Foto (Ecken von Hand abgelesen, ±0,4 mm): Breite 209,1 … 210,3 mm
  (Soll 210), Länge 296,4 … 299,2 mm (Soll 297). Am Bildrand also bis etwa 2 mm Fehler, ohne Linsenkorrektur.
- `G53` / `G0 Z43` / `G54` fährt richtig auf Maschinen-Z 43. Der Status braucht danach bis zu 3 s: Direkt nach `G54`
  zeigte er `z` 43 mit altem `offsetZ` −41,728 (ergäbe Maschinen-Z 84,7), danach richtig `z` 1,271.
- Rohdaten: [kamera-kalibrierung-2026-12-23.json](snapmaker/kamera-kalibrierung-2026-12-23.json),
  Foto [kamera-kalibrierung-2026-12-23.jpg](snapmaker/kamera-kalibrierung-2026-12-23.jpg).

## Gitter gelasert und Umrechnung geprüft (2026-12-23)

72 Kreuze (10 mm, alle 40 mm) auf zwei A4-Blättern, 30 % bei 500 mm/min, danach Foto mit den gültigen Kamerapunkten:
[kamera-gitter-2026-12-23.jpg](snapmaker/kamera-gitter-2026-12-23.jpg). Erster Auftrag über `LaserStart` (Fokus anfahren,
`prepare_print`, `start_print`), ohne Zwischenfall.

- Kalibrierung des Geräts allein: im Mittel 0,7 mm, höchstens 2,2 mm (X 300 / Y 15). Der Fehler wächst nach rechts.
- Mit Korrektur zweiten Grades aus dem Gitter (`BedCorrection`): im Mittel 0,24 mm, höchstens 0,65 mm an denselben Kreuzen.
- Ohne Kalibrierung, nur Maßstab und Lage: im Mittel 4,4 mm, höchstens 11 mm.
- Gilt für Papier. Bei dickerem Material steht die Kamera um die Materialstärke höher (Z 290 + Stärke, höchstens 40 mm), dann gilt die Umrechnung an der Oberfläche. Am Gerät noch nicht geprüft.
- Der Gehäuselüfter (`M1010 S4 P100`) lässt das Papier flattern. `CrossGrid` schaltet ihn deshalb mit `M1010 S4 P0` aus
  (am Gerät noch nicht geprüft). 30 % bei 500 mm/min war stellenweise zu blass. Papier schneidet laut Materialtest gut mit **100 % bei 2000 mm/min**; das ist die Vorgabe für das Kalibriergitter, einstellbar im Kalibrierfenster (`CrossGridSettings`).
- Status während des Auftrags: `currentLine`/`totalLines` kommen (333/333 am Ende, eilen dem Kopf voraus), `remainingTime`
  startete mit 5 min bei 10 min Laufzeit. Am Ende fährt der Kopf selbst auf Maschinen-Z 334.

## Nahaufnahmen (2026-12-23)

`request_capture_photo` nimmt auch andere Positionen an. Kopf X 299,7 / Y 183, Laser aus, Stufe 5, rund 5 … 10 s je Foto:

| Maschinen-Z | mm/Pixel | Ausschnitt | gelaserte Linie im Bild | Kontrast der Linie |
|---|---|---|---|---|
| 90 | 0,094 | 95 × 120 mm | 5,8 px = 0,54 mm | 22 |
| **120** | 0,133 | 135 × 170 mm | 4,5 px = 0,60 mm | 30 |
| 150 | 0,172 | 175 × 220 mm | 3,1 px = 0,52 mm | 40 |
| 200 | 0,237 | 240 × 300 mm | 2,0 px = 0,46 mm | 61 |

- Aus der Nähe wird das Bild größer, aber unschärfer (vermutlich fester Fokus). Der Nutzer hat **Z 120** gewählt.
- Lage der Kamera, aus Festpunkten auf dem Papier in fünf Fotos bestimmt: **X −60,0 / Y −0,85 mm** gegenüber der Kopfposition,
  rechnerischer Abstand zum Papier = Maschinen-Z − **13,2 mm**. Restfehler meist unter 1 Pixel, an einer Papierecke 2 Pixel.
- Damit gilt die Kalibrierung von Z 290 auch für andere Positionen, ohne neue Aufnahmen: `BedMapping.From`. Teile, die höher
  oder tiefer liegen als die eingetragene Materialstärke, sind im Nahfoto verschoben (Parallaxe, stärker als im Bettfoto).
- In der App: „Detailfoto“ (`TakeDetailPhotoAsync`), Aufbereitung in `PhotoEnhancer`. Der Kopf fährt erst hoch, dann zur Seite,
  dann hinunter und bleibt bei Z 120 + Materialstärke stehen.
- Zielen: Der grüne Rahmen zeigt den Ausschnitt (`DetailView`), die orange Linie die Grenzen. Detailfoto: ganzes Bett (320 × 350 mm),
  am Rand rückt der Ausschnitt nach innen. Dicke messen: X 0 … 244,66 / Y 0 … 345 mm, weil der Kopf daneben steht (`ProbeArea`).
- Fotos: [Z 290](snapmaker/kamera-nah-z290-2026-12-23.jpg), [Z 120](snapmaker/kamera-nah-z120-2026-12-23.jpg).

## Auflagen (gemessen 2026-12-22)

| Auflage | Dicke | Bemerkung |
|---|---|---|
| Druckbett-Auflage (3D-Druck) | 1,8 mm | |
| Laser-Auflage | 12,86 mm | theoretisch 12 mm: 8 mm Rippenunterlage + 4 mm Schiene, dazu Unterlegscheibe |

Noch nicht ausgewertet; für Fokushöhe und Materialstärke relevant.

## Offen

- Fokus: Warum `M1006` 31 und der Status 37,8 meldet, und wie beides mit der Laser-Auflage (12,86 mm) zusammenhängt.
- Kamera: wie Luban die Materialdicke in die Entzerrung einrechnet; Genauigkeit der Homographie mit einem Testmuster prüfen.
- Ob `M1010` (Gehäuse) ohne Werte den Zustand meldet: nicht geprüft.
