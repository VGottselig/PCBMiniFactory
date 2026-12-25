# PCBMiniFactory

Erzeugt aus Gerber- und SVG-Dateien G-Code für Laser und Bohr-/Fräsmotor, z. B. für einen Marlin-Umbau oder den Snapmaker A350T.

## Bedienung

1. **Gerber öffnen …**: eine ZIP-Datei oder eine beliebige Datei aus dem Gerber-Ordner wählen. Ziehen und Ablegen auf das Fenster geht auch.
   Die zuletzt geöffnete Platine wird beim nächsten Start wieder geladen.
2. Links stehen die Schritte, die sich aus den vorhandenen Lagen ergeben, in der Reihenfolge der Bearbeitung:
   Kupfer, Lötstoppmaske und Beschriftung je Seite, Bohren (ein Schritt je Bohrer), Lötpastenschablone je Seite, Ausschneiden mit Haltestegen.
   Die Lötstoppmaske wird entweder belichtet (Laser) oder vollflächig ausgehärtet und über den Pads freigekratzt (Fräser).
   Die Schablone schneidet der Laser aus Folie, samt Löchern für die Passstifte.
   Darüber die Vorbereitung: Stiftlöcher in den Tisch (einmalig) und Rohling vorbohren.
3. Ein Schritt zeigt in der Mitte die Bahnen in echter Linienbreite und rechts seine Einstellungen samt Hinweis, was an der Maschine zu tun ist.
   Änderungen werden sofort neu berechnet.
4. **Schritt speichern …**, **senden** und **Laser starten …** bzw. **CNC starten …** gelten für den links gewählten Schritt, weil dazwischen gewendet, geätzt oder das Werkzeug gewechselt wird.
   **Alle Schritte speichern …** schreibt je Schritt eine Datei, z. B. `01_Kupfer_oben.gcode`. Die Endung kommt aus dem Maschinenprofil.

Die Breite einer Laserlinie steht nur im Maschinenprofil („Breite des Laserpunkts“, 0,075 mm) und gilt für alle Laserschritte beider Apps.
Ebenso dort: der Schraffurwinkel (Laser und Fräser) und ob die Leistung beim Gravieren und beim Schneiden konstant ist.
Der Linienabstand im Schritt zählt in Prozent davon; über 100 % bleiben Lücken.

Die Maschine wird unter **Einstellungen …** gewählt. Alle Eingaben bleiben gespeichert, unter `%APPDATA%\PCBMiniFactory`:
`process.json` (Einstellungen der Schritte, Rohling), `ui.json` (letzte Platine, Speicherordner je Platine, Fensterlage),
`machines\*.json` und `settings.json` (Maschinen und Auswahl).

### SVG-App

- Links einen Schritt wählen: **Schritt speichern …**, **senden** und **Laser starten …** bzw. **CNC starten …** gelten für ihn. Fräsen läuft getrennt vom Laser.
- Im Schritt **Laser** steht jedes Objekt der Zeichnung in einer Liste, mit eigener Auswahl: **Gravieren**, **Schneiden**,
  **Benutzerdefiniert** oder **Nicht lasern**. Vorschlag: Flächen gravieren, Linien schneiden. Gravieren füllt Flächen und fährt Linien nach,
  Schneiden folgt dem Rand. Benutzerdefiniert öffnet die übrigen Werte (Konturbahnen, Schraffur auch für geschlossene Linien, eigene Laserwerte).
  Mehrere markierte Objekte lassen sich zusammen umstellen; ein Klick in die Vorschau markiert das Objekt.
  **Auf Standard zurücksetzen** gibt allen Objekten wieder den Vorschlag. Alles läuft in einem Programm, Gravieren zuerst.
- Diese Auswahl gilt je SVG und liegt in einer Datei daneben, z. B. `hirsch.svg.pcbmini.json`. Wer die SVG verschiebt, umbenennt oder
  kopiert, nimmt die Datei mit gleichem Namen mit; sonst gilt wieder der Vorschlag. Material, Materialstärke und Schritte gelten für alle SVGs.
- **+ Schritt** und **Kopieren** legen weitere Schritte an, z. B. um dasselbe Objekt erst zu gravieren und dann auszuschneiden. Jeder wird einzeln gestartet.
- Das **Material** wird unter „Motiv und Lage“ gewählt. Je Material sind Vorschub, Leistung und Durchgänge zum Gravieren und zum Schneiden
  hinterlegt (**Materialien …**). Mit „Kein Material“ gelten die eigenen Werte im Schritt. Fräser haben eigene Vorlagen.
- **Materialtest …** leert die Zeichnung und legt die Testmatrix hinein. Danach ist sie eine Zeichnung wie jede andere: Jedes Feld ist
  ein Objekt mit eigenen Werten im ersten Laserschritt und lässt sich einzeln ändern oder abschalten.
- **Fokustest** (Materialtest, Art „Fokus“): Linien im Abstand von 1 mm, jede mit dem Laser auf einer anderen Höhe, vorgegeben −3 bis +3 mm
  in Schritten von 0,25 mm. Vorschub und Leistung kommen vom gewählten Material (Gravieren), ohne Material gelten eigene Werte. Der Wert der schärfsten Linie gehört als „Fokus-Korrektur“ ins Maschinenprofil. Ohne „Fokushöhe über Unterlage“
  im Profil wirkt er nur mit „Laser starten“. Dahinter steckt der **Höhenversatz**, den jedes Objekt unter „Benutzerdefiniert“ haben kann.
- Einstellungen liegen in `svg.json`. Die Form mit zwei Laserschritten wird beim ersten Start übernommen,
  die alte Datei bleibt als `svg.vor-laserschritt.json` liegen. Ebenso werden Laservorlagen zu Materialien (`svg.vor-materialien.json`),
  und die Bereiche „Flächen“ und „Konturen“ gehen auf die Objekte der zuerst geöffneten Zeichnung über (`svg.vor-objekten.json`).
  Lässt sich neben der SVG nicht schreiben, bleibt die Auswahl der Objekte ebenfalls in `svg.json`.

### Verbindung zur Maschine

Steht im Maschinenprofil eine Adresse, erscheint oben rechts **Verbinden**. Die App bleibt dann verbunden und zeigt Zustand und
Position; die Vorschau zeigt den Kopf als Fadenkreuz.

- **Snapmaker direkt** (Adresse und Token): geht vor OctoPrint. Solange die App verbunden ist, sind Luban, sm2uploader und n8n
  ausgesperrt. „An Snapmaker senden …“ lädt nur hoch, gestartet wird am Touchscreen.
- **OctoPrint** (Adresse und API-Schlüssel): auch für sm2uploader; „An OctoPrint senden …“.

Alles Weitere zum Snapmaker steht in `docs/Snapmaker-A350T.md`, der aktuelle Arbeitsstand in `docs/UEBERGABE.md`.

### Passstifte und doppelseitige Platinen

Die Passstifte sitzen fest im Tisch, auf einer Achse parallel zu Y und symmetrisch um eine Mitte. Mitte, Stiftabstände,
Durchmesser und Rohlingsgrößen stehen im Maschinenprofil (Gruppe „Passstifte“).

- **Stiftlöcher in den Tisch**: einmal bohren und die Stifte einsetzen. Dann sitzen sie genau an den Koordinaten aus dem Profil.
- **Rohling vorbohren**: Rohling an einer freien Stelle ausrichten und festklemmen. Die CNC bohrt Löcher für alle Stifte unter ihm.
  Es kommt auf den Lochabstand an, nicht auf die genaue Mitte.
- Beim Öffnen einer Platine wird der kleinste passende Rohling gewählt, bei Bedarf gedreht. Eine eigene Wahl bleibt, solange die Platine passt.
- Die Platine liegt zunächst mittig zwischen den Stiften. In der Vorschau lässt sie sich mit der Maus auf dem Rohling verschieben (gestrichelter Rahmen), so passen mehrere Platinen nacheinander auf einen Rohling. Neben der Stiftachse ist mehr Länge frei als zwischen den Stiften.
- Die Unterseite wird an der Stiftachse gespiegelt; zum Wenden den Rohling links-rechts umdrehen und wieder auf dieselben
  Stifte legen. Liegt die Platine rechts der Achse, liegt die Unterseite links davon.
- Ausschneiden lässt Haltestege als Sollbruchstellen stehen; Anzahl, Breite und Reststärke sind einstellbar.
- Ein Versatz zwischen Werkzeug und Stiftachse wirkt sich beim Wenden doppelt aus; den Werkzeugversatz im Profil genau einmessen.

## Voraussetzungen

- Windows
- .NET SDK 10

## Klonen

GerberLibrary kommt als Submodule aus einem [Fork](https://github.com/VGottselig/GerberTools) von [GerberTools](https://github.com/ThisIsNotRocketScience/GerberTools).

```bash
git clone --recurse-submodules <repo-url>
```

In einem bestehenden Klon:

```bash
git submodule sync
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
git -C external/GerberTools checkout master
git -C external/GerberTools pull https://github.com/ThisIsNotRocketScience/GerberTools master
```

```bash
dotnet test --solution PCBMiniFactory.sln
```

Bestehen die Tests, den Fork mit `git -C external/GerberTools push origin master` hochladen, dann den neuen Stand mit `git add external/GerberTools` übernehmen und committen.
