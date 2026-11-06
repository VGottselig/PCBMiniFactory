# PCBMiniFactory

Erzeugt aus Gerber- und SVG-Dateien G-Code für eine Marlin-Maschine mit Laser.

## Bauen und testen

```bash
dotnet build PCBMiniFactory.sln
```

```bash
dotnet test PCBMiniFactory.sln
```

Die Referenzdateien in `tests/PCBMiniFactory.Tests/Golden` halten die erwartete G-Code-Ausgabe fest.
Ändert sich dort etwas, ändert sich das Verhalten an der Maschine.

## GerberLibrary

[GerberLibrary](https://github.com/ThisIsNotRocketScience/GerberTools) gibt es nicht auf nuget.org.
Das Paket liegt deshalb im lokalen Feed `nuget-local`. Zum Aktualisieren GerberLibrary im
GerberTools-Repo neben diesem Repo bauen, `tools/GerberLibraryPackage/pack.ps1` ausführen und die
Version in `Directory.Packages.props` anpassen.
