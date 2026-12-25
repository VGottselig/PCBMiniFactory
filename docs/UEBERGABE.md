# Übergabe, Stand 25.12.2026

Zum Weiterarbeiten auf einem anderen Rechner. Offene Arbeiten im Einzelnen stehen in `../TODO.md`.

## Neuen Rechner einrichten

1. Auf dem alten Rechner die App schließen oder „Trennen“ drücken, sonst ist der Drucker belegt.
2. .NET SDK 10 und Git installieren.
3. `git clone --recurse-submodules https://github.com/VGottselig/PCBMiniFactory`
   (bestehender Klon: `git pull`, dann `git submodule sync` und `git submodule update --init`)
4. Einstellungen übernehmen: Ordner `%APPDATA%\PCBMiniFactory` vom alten Rechner kopieren. Er ist **nicht** im Repo.
   Darin liegen Maschinenprofile (samt OctoPrint-Schlüssel und Snapmaker-Token), Schritte, Materialtest-Werte, Materialien und Vorlagen.
   Pfade zu zuletzt geöffneten Dateien passen nur, wenn die Dateien dort am selben Ort liegen.
   Ohne Kopie: in der App das Profil „Snapmaker A350T“ wählen und unter „Snapmaker direkt“ Adresse und Token eintragen
   (beides in `Snapmaker-A350T.md`).
5. Bauen und testen: `dotnet build PCBMiniFactory.sln`, `dotnet test --solution PCBMiniFactory.sln` (395 Tests grün).
6. SVG-App: `src\PCBMiniFactorySvg\bin\Debug\net10.0-windows\PCBMiniFactorySvg.exe`, Platinen-App: `PCBMiniFactoryGUI` entsprechend.

Für Claude gilt `../CLAUDE.md`; sie wird im Repo automatisch geladen. Die persönliche `%USERPROFILE%\.claude\CLAUDE.md`
(Zugang zum Docker-Host) liegt nicht im Repo und muss bei Bedarf von Hand kopiert werden.

## Was zuletzt fertig wurde

- Verbindung hinter Schnittstellen: `MachineConnection.cs`, umgesetzt in `SnapmakerConnection` und `OctoPrintConnection`.
  `MachineConnections.Create(profil)` wählt; die direkte Verbindung geht vor OctoPrint/sm2uploader.
- `MachineMonitor`: hält die Verbindung, fragt jede Sekunde den Status, wartet bei „belegt“ (alle 5 s), gibt bei falschem Token auf.
- `ConnectionBar` (Projekt `PCBMiniFactory.Wpf`): in der Kopfzeile beider Apps: Maschine mit Zustand, daneben „Verbinden“ oder „Pause“ und „Stopp“; das Menü zeigt Position, Licht, Lüfter, „Kamera kalibrieren …“ und „Trennen“. Fotos liegen in der Leiste unter der Vorschau, „Messen“ neben der Materialstärke.
- `BedPhotoBar` (Projekt `PCBMiniFactory.Wpf`): Bettfoto, Detailfoto, Messen und Kamera kalibrieren für beide Apps. Die App liefert Profil und Materialstärke, trägt den Messwert ein (`ThicknessMeasured`) und schaltet die Vorschau zum Zielen in den Zeichenmodus (`PickChanged`).
- Platinen-App: Stifte und Rohling liegen relativ zum Nullpunkt (`PinCenter` im Maschinenprofil). Steht der Nullpunkt in der Bettmitte statt am Bezug der Stifte, liegt der Rohling auf dem Foto neben dem Bett.
- Icons: einfarbige Linienzeichnungen in `Icons.cs`, nur der gewählte Schritt ist blau. Die Programmsymbole (`app.ico`) erzeugt `tools/app-icons.cs`.
- Vorschau: `GdiRenderControl.HeadPosition` zeichnet den Kopf als Fadenkreuz, außerhalb des Ausschnitts als Punkt am Rand.
- Laufender Laserauftrag aus der App: Die Vorschau zeigt Gelasertes kräftig und den Rest blass, die Abspielleiste heißt so lange „Gelasert“. `JobProgress` rechnet aus gemeldeter Zeile und Kopfposition (die Zeile eilt dem Kopf voraus), `GCodeFile.MoveLines` ordnet Zeilen den Bewegungen zu.
- „An Snapmaker senden …“ lädt direkt hoch, startet aber nichts.

## Was am echten Drucker geprüft ist

| Funktion | Stand |
|---|---|
| Verbinden, Status, Position, Trennen beim Schließen | geprüft (SVG-App) |
| Fokus lesen und anfahren, Foto | geprüft (über `tools/snapmaker-live.cs`) |
| Direktes Senden | geprüft (23.12., Datei mit Leistung 0 erscheint am Touchscreen, nichts bewegt sich); Knopf und Dialog vom Nutzer geprüft (24.12.) |
| Anzeige während eines Auftrags (Prozent, Restzeit, gelaserte Bahnen) | mit nachgebautem Gerät in der SVG-App angesehen, Zeilennummern kommen vom echten Gerät (23.12.); am Drucker **nicht geprüft** |
| „Laser starten …“ mit Probelauf, Pause, Stopp (beide Apps, `LaserStarter.cs`; es gilt der gewählte Schritt, Häkchen gibt es nicht mehr) | vom Nutzer am Gerät geprüft (24.12.) |
| Ein Laserschritt aus Flächen und Linien (SVG-App) | Übernahme der alten Werte, Vorschau und Abschalten in der App angesehen; damit gelasert noch **nicht** |
| Dickenmessung („Dicke messen“, Punkt in der Vorschau anklicken, SVG-App) | vom Nutzer am Gerät geprüft (24.12.) |
| „Kamera kalibrieren“ | vom Nutzer am Gerät geprüft (24.12.) |
| Breite des Laserpunkts, Schraffurwinkel und konstante Leistung (getrennt für Gravieren und Schneiden) nur im Maschinenprofil (`LaserSpotWidth` 0,075 mm, `HatchAngle`, `EngraveConstantPower`, `CutConstantPower`), Linienabstand über 100 % überall erlaubt | gebaut und mit Tests geprüft, in der SVG-App angesehen |
| Laserschritt: Bearbeitung je Objekt statt nach Farbe (`SvgObjects.cs`, `ObjectList.xaml`), Übernahme der Bereiche „Flächen“ und „Konturen“ | gebaut und mit Tests geprüft, in der App angesehen; damit gelasert noch **nicht** |
| Auswahl je SVG in `<Name>.svg.pcbmini.json` daneben (`SvgObjectFile.cs`, Schritte über `SvgStep.Id`), „Auf Standard zurücksetzen“ | gebaut und mit Tests geprüft, in der App angesehen |
| Material mit Laserwerten (Vorschub, Leistung, Durchgänge) statt Laservorlagen (`SvgMaterial.cs`, `MaterialWindow.cs`), Übernahme der alten Vorlagen | gebaut und mit Tests geprüft, in der App angesehen |
| Materialtest in der Zeichnung der SVG-App (Foto, Messen, Laserstart; `LaserMaterialTest.ToDrawing`), jedes Feld ein gewöhnliches Objekt | gebaut, in der App angesehen; am Gerät **nicht geprüft** |
| Fokustest: Linien auf verschiedenen Höhen (`MaterialTestKind.Focus`, `FocusOffset` je Objekt, −5 … +20 mm), Vorschub und Leistung aus dem Material | gebaut und mit Tests geprüft, in der App angesehen; am Gerät **nicht geprüft** |
| „CNC starten …“ für Bohren und Fräsen, mit Luftlauf (beide Apps, `CncStart.cs`, `CncStarter.cs`) | gebaut und mit Tests geprüft, Dialog angesehen; am Gerät **nicht geprüft** |
| Bohren: ein Schritt je Bohrer | mit der ESP32-Platine in der App angesehen; damit gebohrt noch **nicht** |
| „Bettfoto“ in der Platinen-App | aufgenommen und angezeigt (23.12.); Detailfoto und Messen dort nur bis zum Zielen |
| Fotos und Messen in der SVG-App nach dem Umzug in `BedPhotoBar` | gebaut, verbunden noch **nicht geprüft** |
| „Detailfoto“ (Stelle anklicken, Kamera auf Z 120, SVG-App) | geprüft (23.12., Klemme lag 0,2 bis 0,5 mm neben dem Bettfoto) |
| Rahmen und Grenzen beim Zielen („Detailfoto“, „Dicke messen“) | Anzeige in der App geprüft; Klick außerhalb der Grenzen nicht ausprobiert |
| Maschine in der Kopfzeile bei laufendem Auftrag (Pause, Stopp) | nur mit simuliertem Zustand angesehen |
| Senden über OctoPrint/sm2uploader nach dem Umbau | nur mit Tests geprüft |

Zuletzt gelesen: Laserkopf 10 W, Fokus 40,0 mm, Kopf bei X 232 / Y 178 / Maschinen-Z 43.

## Wie es weitergeht

Ziel des Nutzers: Die Materialstärke ist bekannt, also den Laser ohne Messung direkt aus der App starten.

1. Erledigt: Direktes Senden mit einer kleinen Datei geprüft.
2. Erledigt: Start aus der App am Gerät geprüft, mit „Probelauf mit 3 %“ (`LaserDryRunPower` im Profil). Ablauf in `LaserStart.cs`: Fokus anfahren, Höhe zweimal bestätigt, hochladen (`prepare_print`), starten. In der Datei stehen nur relative Z-Schritte (G91), der Z-Nullpunkt vom Touchscreen spielt keine Rolle.
3. Erledigt: Gelaserte Bahnen werden in der Vorschau eingefärbt. Beim nächsten Auftrag ansehen, ob die Anzeige zum Kopf passt.
4. Erledigt: „Dicke messen“ am Gerät geprüft.
5. „CNC starten“ am Gerät prüfen, zuerst als Luftlauf mit kleinem Auftrag. Bewegt die Maschine, vorher absprechen. Dabei ansehen: Meldet sich das Modul als `TOOLHEAD_CNC_1`? Stimmt der angezeigte Nullpunkt mit dem Touchscreen überein? Bleibt die Spindel aus? Gespeicherte Dateien zählen Z ab der Unterlage; beim Start aus der App wählt der Nutzer im Dialog, ob er auf die Unterlage oder die Oberfläche eingemessen hat.
6. Bettfoto als Hintergrund: gebaut („Bettfoto“ in „Motiv und Lage“, `BedImage.cs`, `BedMapping.Rectify`, `OriginTracker.cs`), in der App am Gerät geprüft (23.12.). „Kamera kalibrieren“ (`CrossGrid.cs`, `BedCorrection.cs`) gleicht die Linse aus, am Gerät geprüft (24.12.). Der Nullpunkt muss dafür nicht aus der App gesetzt werden: Das Foto wird auf den aktuellen Nullpunkt umgerechnet.
