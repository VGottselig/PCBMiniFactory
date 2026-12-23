# TODO

## Bedienung und Ablauf

- Bohren nach Durchmesser trennen (Werkzeugwechsel oder eine Datei je Bohrer). Bisher alle Löcher in einem Programm.
- Langlöcher werden nur als Bohrung in ihrer Mitte geliefert.
- Haltestege liegen gleichmäßig verteilt, nicht gezielt auf geraden Kanten.
- Einmess-Job für den Werkzeugversatz nach dem Wechsel Laser/Bohrer.
- Snapmaker: Die Vorlage setzt die Stiftmitte auf den Nullpunkt (0, 0). Ein schon gespeichertes Snapmaker-Profil hat noch die Vorgabe (175, 175).
- Snapmaker-Laser direkt aus der App starten, wie Luban: direkt verbinden und verbunden bleiben. sm2uploader bleibt nur zum Hochladen. Die Verbindung liegt hinter Schnittstellen in `MachineConnection.cs` (`IMachineConnection`, `IJobControl`, `IFocusSource`, `IThicknessProbe`, `IBedCamera`), umgesetzt in `SnapmakerConnection` und `OctoPrintConnection`.
  - Am Gerät geprüft (23.12.2026): Verbinden, Status, Fokus lesen und anfahren, Foto, Hochladen. Noch zu prüfen: Messung (Messpunkt), Start, Pause, Stopp und welche Felder der Status während eines Auftrags liefert.
  - Live-Vorschau zeigt bisher nur die Kopfposition. Erledigte Pfade einfärben: `currentLine` aus dem Status auf die Bahnen abbilden, sobald ein Auftrag aus der App startet. Direkt nach `G53`/`G54` passen Position und Nullpunkt im Status kurz nicht zusammen (Sprung um den Nullpunkt), das abfangen.
  - Direktes Senden lädt nur hoch (`/api/v1/upload`), am Gerät geprüft (23.12.2026). Knopf und Dialog in der App noch ausprobieren.
  - Stufe 1 ist in der SVG-App gebaut („Laser starten“, `LaserStart.cs`), aber noch nicht am Gerät geprüft. Es fehlen: Materialtest-Fenster und Platinen-App, Messpunkt, automatische Messung.
  - Stufe 1: Nullpunkt X/Y wird vorher am Touchscreen gesetzt. **Normalfall: Die Materialstärke ist bekannt** (steht schon in den Einstellungen), dann ohne Messung direkt loslegen. Die automatische Messung (`request_Laser_Material_Thickness?x&y&feedRate`) nur auf Wunsch.
    - Vor dem Start Fokus-Z in Maschinenkoordinaten anfahren: `G53` / `G0 Z<Fokus + Materialstärke + Korrektur> F1500` / `G54` (heute `G1 Z…` im Werkstück-System). Damit ist der Z-Nullpunkt am Touchscreen egal. Auch die tieferen Durchgänge auf dieses Z beziehen.
    - Fokus vor jedem Auftrag aus dem Status lesen (`laserFocalLength`), nicht fest eintragen: Eine Kalibrierung ändert ihn (37,8 → 40,0). Ohne Verbindung gilt die „Fokushöhe über Unterlage“ im Profil.
    - Messpunkt der automatischen Messung wählbar machen (Vorgabe: Mitte des Auftrags wie Luban). `x`/`y` im Aufruf sind die Kopfposition in Maschinenkoordinaten, nicht der Messpunkt. Luban (`FileTransferView.tsx`, 10 W): Kopf X = Messpunkt X + 166/√3 − 30 + 9,5 (≈ +75,3 mm), Kopf Y = Messpunkt Y + 5. Bei X-Grenze 326 sind Messpunkte nur bis etwa X 250 möglich. Nicht am Gerät geprüft.
    - Fokus-Korrektur in mm als Einstellung, wird gemerkt. Die Kalibrierung im Gerät bleibt unberührt.
    - Nicht starten, wenn Fokus oder Materialstärke fehlt. Nie `G0 Z0` nach Home: Das kann Maschinen-Z 0 sein und liegt unter dem Gitter (siehe `docs/Snapmaker-A350T.md`).
    - Dann hochladen und starten (Luban: `prepare_print`, `start_print`); der Ablauf am Touchscreen entfällt.
  - Stufe 2, erster Teil gebaut: Das Foto liegt mastäblich unter dem Motiv und folgt dem Nullpunkt vom Touchscreen. Offen: ohne Nullpunktsetzen am Touchscreen auskommen, Materialdicke und Linsenverzeichnung einrechnen.
  - „Detailfoto“ in der SVG-App ist gebaut (Z 120, liegt über dem Bettfoto). Am A350T geprüft (23.12.). Offen: Kameralage für A150/A250 ist nicht vermessen.
  - Stufe 2: Kamerafoto des Betts holen und als Hintergrund nutzen, Pfade direkt darauf platzieren; dann entfällt auch das Nullpunktsetzen am Touchscreen. Foto: `request_capture_photo` (Kopf fährt hin, Bild je `index`; 10-W-Laser ein Bild, 1,6-W-Laser neun zum Zusammensetzen), `get_camera_image`; Kalibrierung über `request_10w_laser_camera_calibration` / `set_10w_laser_camera_calibration_matrix`. G-Code in Maschinenkoordinaten; vor dem Start wie Luban `G53` / `G0 X Y` / `G54` / `G92 X Y`, damit Werkstück = Maschine.

## Beim Fork von GerberTools

- Gerber-Tests schreiben, das Original hat keine Unit-Tests. Eigene Dateien mit nachgerechneter Geometrie:
  - Makros, Flächen und Clear-Polarität
  - Excellon-Positionen und Durchmesser
  - Erkennung von Maske, Bestückungsdruck und Kontur
- `GerberLibrary.Core` auf .NET 10 heben (zielt noch auf .NET 9).
- ImageSharp in Core aktualisieren. Danach die Anhebung auf 3.2.0 in `Directory.Packages.props` entfernen.
- Ungenutzte Pakete entfernen: `ExcelDataReader` und `ExcelDataReader.DataSet` kommen im Code von Core nicht vor.
- Triangle entfernen oder ersetzen: Es wird nur für Panelisierung und einen ungenutzten Formen-Cache gebraucht.
- Paketversionen im Fork pflegen statt über `Directory.Packages.props`.
