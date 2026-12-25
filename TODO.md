# TODO

## Bedienung und Ablauf

- Langlöcher werden nur als Bohrung in ihrer Mitte geliefert.
- Haltestege liegen gleichmäßig verteilt, nicht gezielt auf geraden Kanten.
- Einmess-Job für den Werkzeugversatz nach dem Wechsel Laser/Bohrer.
- Snapmaker: Die Vorlage setzt die Stiftmitte auf den Nullpunkt (0, 0). Ein schon gespeichertes Snapmaker-Profil hat noch die Vorgabe (175, 175).

## Laser am Gerät prüfen

Gebaut und mit Tests geprüft, aber noch nicht am Drucker gesehen:

- Lasern mit Auswahl je Objekt (Gravieren, Schneiden, Benutzerdefiniert).
- Materialtest aus der Zeichnung, zuerst als Probelauf.
- Fokustest mit verschiedenen Höhen, zuerst als Probelauf.
- Anzeige während des Auftrags: Prozent, Restzeit und gelaserte Bahnen in der Vorschau (`JobProgress.cs`).

## CNC (ruht)

- „CNC starten“ (Bohren und Fräsen) ist gebaut, am Gerät noch nicht geprüft; zuerst als Luftlauf.
- Später: Z aus der App einmessen (in kleinen Schritten absenken, „hier ist die Oberfläche“ setzen).

## GerberTools

- ImageSharp bleibt in Core bei 3.1.12: Ab 3.2 verlangt der Release-Build des direkten Nutzers einen Lizenzschlüssel von Six Labors. Unsere Projekte bekommen 3.2.1 (ohne bekannte Lücken) über `Directory.Packages.props`.
- Triangle bleibt: Die Panelisierung von GerberTools braucht es. Seine anfälligen Abhängigkeiten fallen mit .NET 10 weg.
- Neue Hauptversionen noch nicht übernommen: Clipper2 2, System.Drawing.Common 11.
