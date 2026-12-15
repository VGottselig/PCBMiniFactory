# TODO

## Genauigkeit

- `OffsetPolyLinesCalculator.ToPolyline` teilt bei `Negative` und `Positive` über `float` und kostet bei 100 mm rund 8 µm. Der Arbeitsablauf nutzt beide nicht mehr; `Hatch` (Kupfer, Maske, Beschriftung) rechnet schon genau. Auf `double` umstellen und die Referenz-G-Codes bewusst neu erzeugen, oder die beiden samt Referenzen entfernen.
- `OffsetPolyLinesCalculator` nutzt noch das alte ClipperLib aus GerberLibrary. Ein Wechsel auf Clipper2 würde `Toolpath` ganz von GerberLibrary lösen, ändert aber den G-Code.

## Bedienung und Ablauf

- Bohren nach Durchmesser trennen (Werkzeugwechsel oder eine Datei je Bohrer). Bisher alle Löcher in einem Programm.
- Langlöcher werden nur als Bohrung in ihrer Mitte geliefert.
- Haltestege liegen gleichmäßig verteilt, nicht gezielt auf geraden Kanten.
- Einmess-Job für den Werkzeugversatz nach dem Wechsel Laser/Bohrer.
- Snapmaker: Die Vorlage setzt die Stiftmitte auf den Nullpunkt (0, 0). Ein schon gespeichertes Snapmaker-Profil hat noch die Vorgabe (175, 175).
- Snapmaker-Laser direkt aus der App starten, wie Luban. Die App spricht dabei nur mit sm2uploader, nie direkt mit dem Snapmaker; sm2uploader muss die nötigen Aufrufe der Snapmaker-HTTP-API (Port 8080) durchreichen.
  - Stufe 1: Nullpunkt wird vorher am Touchscreen gesetzt. In der App Materialstärke von Hand eingeben oder die automatische Messung beauftragen (`request_Laser_Material_Thickness?x&y&feedRate`). Vor dem Start Fokus-Z in Maschinenkoordinaten anfahren: `G53` / `G0 Z<Brennweite + Materialstärke> F1500` / `G54` (heute `G1 Z…` im Werkstück-System). Brennweite des Laserkopfs als „Fokushöhe über Unterlage“ im Profil (Wert aus der Fokuskalibrierung). Dann hochladen und starten (Luban: `prepare_print`, `start_print`); der Ablauf am Touchscreen entfällt.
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
