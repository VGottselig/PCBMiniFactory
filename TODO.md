# TODO

## Bedienung und Ablauf

- Langlöcher werden nur als Bohrung in ihrer Mitte geliefert.
- Haltestege liegen gleichmäßig verteilt, nicht gezielt auf geraden Kanten.
- Einmess-Job für den Werkzeugversatz nach dem Wechsel Laser/Bohrer.
- Snapmaker: Die Vorlage setzt die Stiftmitte auf den Nullpunkt (0, 0). Ein schon gespeichertes Snapmaker-Profil hat noch die Vorgabe (175, 175).
- Snapmaker-Laser direkt aus der App starten, wie Luban: direkt verbinden und verbunden bleiben. sm2uploader bleibt nur zum Hochladen. Die Verbindung liegt hinter Schnittstellen in `MachineConnection.cs` (`IMachineConnection`, `IJobControl`, `IFocusSource`, `IThicknessProbe`, `IBedCamera`), umgesetzt in `SnapmakerConnection` und `OctoPrintConnection`.
  - Vom Nutzer am Gerät geprüft (24.12.2026): Laser starten mit Probelauf, Pause und Stopp, Dicke messen, Kamera kalibrieren, An Snapmaker senden.
  - Live-Vorschau zeigt bisher nur die Kopfposition. Erledigte Pfade einfärben: `currentLine` aus dem Status auf die Bahnen abbilden, sobald ein Auftrag aus der App startet. Direkt nach `G53`/`G54` passen Position und Nullpunkt im Status kurz nicht zusammen (Sprung um den Nullpunkt), das abfangen.
  - Es fehlt: Start aus dem Materialtest-Fenster.
  - „CNC starten“ (Bohren und Fräsen) ist gebaut, am Gerät noch nicht geprüft; zuerst als Luftlauf. Später: Z aus der App einmessen (in kleinen Schritten absenken, „hier ist die Oberfläche“ setzen).
  - Stufe 1: Nullpunkt X/Y wird vorher am Touchscreen gesetzt. **Normalfall: Die Materialstärke ist bekannt** (steht schon in den Einstellungen), dann ohne Messung direkt loslegen. Die automatische Messung (`request_Laser_Material_Thickness?x&y&feedRate`) nur auf Wunsch.
    - Vor dem Start Fokus-Z in Maschinenkoordinaten anfahren: `G53` / `G0 Z<Fokus + Materialstärke + Korrektur> F1500` / `G54` (heute `G1 Z…` im Werkstück-System). Damit ist der Z-Nullpunkt am Touchscreen egal. Auch die tieferen Durchgänge auf dieses Z beziehen.
    - Fokus vor jedem Auftrag aus dem Status lesen (`laserFocalLength`), nicht fest eintragen: Eine Kalibrierung ändert ihn (37,8 → 40,0). Ohne Verbindung gilt die „Fokushöhe über Unterlage“ im Profil.
    - Nicht starten, wenn Fokus oder Materialstärke fehlt. Nie `G0 Z0` nach Home: Das kann Maschinen-Z 0 sein und liegt unter dem Gitter (siehe `docs/Snapmaker-A350T.md`).
    - Dann hochladen und starten (Luban: `prepare_print`, `start_print`); der Ablauf am Touchscreen entfällt.
  - Nullpunkt aus der App setzen: Die App folgt bisher nur dem Nullpunkt vom Touchscreen (`OriginTracker`), einen Knopf dafür gibt es nicht. Von Hand gesendete Befehle hatten am Gerät funktioniert (siehe `docs/Snapmaker-A350T.md`).
  - Stufe 2: Kamerafoto des Betts holen und als Hintergrund nutzen, Pfade direkt darauf platzieren; dann entfällt auch das Nullpunktsetzen am Touchscreen. Foto: `request_capture_photo` (Kopf fährt hin, Bild je `index`; 10-W-Laser ein Bild, 1,6-W-Laser neun zum Zusammensetzen), `get_camera_image`; Kalibrierung über `request_10w_laser_camera_calibration` / `set_10w_laser_camera_calibration_matrix`. G-Code in Maschinenkoordinaten; vor dem Start wie Luban `G53` / `G0 X Y` / `G54` / `G92 X Y`, damit Werkstück = Maschine.

## GerberTools

- ImageSharp bleibt in Core bei 3.1.12: Ab 3.2 verlangt der Release-Build des direkten Nutzers einen Lizenzschlüssel von Six Labors. Unsere Projekte bekommen 3.2.1 (ohne bekannte Lücken) über `Directory.Packages.props`.
- Triangle bleibt: Die Panelisierung von GerberTools braucht es. Seine anfälligen Abhängigkeiten fallen mit .NET 10 weg.
- Neue Hauptversionen noch nicht übernommen: Clipper2 2, System.Drawing.Common 11.
