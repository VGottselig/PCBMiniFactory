# PCBMiniFactory: notes for Claude

Read first: `docs/Development.md` (structure, state, releases), `TODO.md` (open work), `docs/Snapmaker-A350T.md` (the printer).
If present, `docs/local/` holds private notes (printer address and token, photos, older German documents). It is not in the repository:
never commit or quote anything from it.

## Working together

- Speak German with the maintainer. Everything in the repository (interface, code, comments, docs, commits) is English.
- The maintainer often works remotely; send files and pictures instead of opening them locally.
- Work directly on `master`, branches only on explicit instruction. Commit and push only when told to.
- The running app may be closed, rebuilt and restarted without asking. Close it normally first (`CloseMainWindow`), so that the printer is released.
- What the user entered must be kept. No value may be lost when profiles or settings change.
- Ask before downloading anything.

## Technology

- C# / .NET 10, WPF. Build: `dotnet build PCBMiniFactory.sln`. Test: `dotnet test --solution PCBMiniFactory.sln`.
- Address hardware only through the interfaces in `src/PCBMiniFactory.Machine/MachineConnection.cs`.
- The preview (`GdiRenderControl`) is WinForms and always lies above WPF. It draws its own hints.
- Double-sided boards are flipped using alignment pins, not a camera or a stop.
- GerberTools stays the Gerber library (submodule, own public fork under VGottselig). Commit and push changes there before
  committing the reference here.

## Printer (Snapmaker A350T)

- Reading is allowed without asking. Clear everything that moves the machine, heats or switches the laser on with the user first.
- Always connect with the fixed token, never without. On 403 “busy” wait and keep the token. Disconnect afterwards.
- Never send `M1999` (restart), `M502` or `M500` (factory settings).
- After `G28` always `G53` before `G54`. “Go to Work Origin” or `G0 Z0` right after homing drives 28 mm below the grid.

## Trap: settings under %APPDATA%

If Claude starts the app from the Claude desktop app, Windows may redirect `%APPDATA%\PCBMiniFactory` to a separate copy under
`%LOCALAPPDATA%\Packages\Claude_…\LocalCache\Roaming`. The user's settings are then missing.
So start the app through the terminal panel, and check the profiles there as well.
