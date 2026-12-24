# PCBMiniFactory: Hinweise für Claude

Zuerst lesen: `docs/UEBERGABE.md` (Stand, nächste Schritte), `TODO.md` (offene Arbeiten), `docs/Snapmaker-A350T.md` (alles zum Drucker).

## Zusammenarbeit

- Mit dem Nutzer Deutsch sprechen. Er arbeitet oft aus der Ferne; Dateien und Bilder schicken statt lokal öffnen.
- Direkt auf `master` arbeiten, Branches nur auf ausdrückliche Anweisung. Committen und pushen nur, wenn er es sagt.
- Die laufende App darf ohne Nachfrage geschlossen, neu gebaut und wieder gestartet werden. Erst normal schließen (`CloseMainWindow`), damit der Drucker freigegeben wird.
- Eingaben des Nutzers müssen erhalten bleiben. Beim Umbau von Profilen und Einstellungen darf kein Wert verloren gehen.
- Downloads vorher erfragen.

## Technik

- C# / .NET 10, WPF. Bauen: `dotnet build PCBMiniFactory.sln`. Testen: `dotnet test --solution PCBMiniFactory.sln`.
- Hardware nur hinter den Schnittstellen in `src/PCBMiniFactory.Machine/MachineConnection.cs` ansprechen.
- Die Vorschau (`GdiRenderControl`) ist WinForms und liegt immer über WPF. Hinweise darin zeichnet sie selbst.
- Doppelseitige Platinen werden über Passstifte gewendet, nicht über Kamera oder Anschlag.
- GerberTools bleibt die Gerber-Bibliothek (Submodule, eigener öffentlicher Fork unter VGottselig). Änderungen dort committen und pushen, bevor der Verweis hier committet wird.

## Drucker (Snapmaker A350T)

- Lesen ist ohne Nachfrage erlaubt. Alles, was die Maschine bewegt, heizt oder den Laser einschaltet, vorher mit dem Nutzer klären.
- Immer mit dem festen Token verbinden (steht in `docs/Snapmaker-A350T.md`), nie ohne. Bei 403 „busy“ warten und den Token behalten. Danach trennen.
- Nie `M1999` (Neustart), `M502` oder `M500` (Werkseinstellungen) senden.
- Nach `G28` immer `G53` vor `G54`. „Go to Work Origin“ oder `G0 Z0` direkt nach Home fährt 28 mm unter das Gitter.

## Falle: Einstellungen unter %APPDATA%

Startet Claude die App aus der Claude-Desktop-App heraus, kann Windows `%APPDATA%\PCBMiniFactory` auf eine eigene Kopie unter
`%LOCALAPPDATA%\Packages\Claude_…\LocalCache\Roaming` umleiten. Dann fehlen die Einstellungen des Nutzers.
Deshalb die App über das Terminal-Panel starten und dort auch die Profile prüfen.
