# PCBMiniFactory

Erzeugt aus Gerber- und SVG-Dateien G-Code für eine Marlin-Maschine mit Laser.

## Voraussetzungen

- Windows
- .NET SDK 10

## Klonen

GerberLibrary kommt als Submodule aus [GerberTools](https://github.com/ThisIsNotRocketScience/GerberTools).

```bash
git clone --recurse-submodules <repo-url>
```

In einem bestehenden Klon:

```bash
git submodule update --init
```

## Bauen und testen

```bash
dotnet build PCBMiniFactory.sln
```

```bash
dotnet test --solution PCBMiniFactory.sln
```

Die Referenzdateien in `tests/PCBMiniFactory.Tests/Golden` halten die erwartete G-Code-Ausgabe fest.
Ändert sich dort etwas, ändert sich das Verhalten an der Maschine.

## GerberTools aktualisieren

```bash
git -C external/GerberTools pull origin master
```

```bash
dotnet test --solution PCBMiniFactory.sln
```

Bestehen die Tests, den neuen Stand mit `git add external/GerberTools` übernehmen und committen.
