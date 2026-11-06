# TODO

## Genauigkeit

- `OffsetPolyLinesCalculator.ToPolyline` teilt über `float` und kostet bei 100 mm rund 8 µm. Vor den doppelseitigen Platinen auf `double` umstellen und die Referenz-G-Codes bewusst neu erzeugen.
- `OffsetPolyLinesCalculator` nutzt noch das alte ClipperLib aus GerberLibrary. Ein Wechsel auf Clipper2 würde `Toolpath` ganz von GerberLibrary lösen, ändert aber den G-Code.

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
