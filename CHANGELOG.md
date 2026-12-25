# Changelog

All notable changes. The format follows [Keep a Changelog](https://keepachangelog.com/), versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.1.2] - 2026-12-25

- Snapmaker: the app gets the access token itself when it needs one and points out that the connection has to be allowed on the touchscreen. The field for the token is gone; a token entered before is still used.

## [0.1.1] - 2026-12-25

- Notice in the status bar when a newer version is on GitHub, checked at most once a day. It can be switched off in the settings; nothing is downloaded.
- Link to the project page on GitHub in the status bar of both apps.
- `SHA256SUMS.txt` now works with `sha256sum -c`.

## [0.1.0] - 2026-12-25

First public version.

- PCBMiniFactory: Gerber and Excellon files to G-code for laser, drilling and milling, including double-sided boards with alignment pins.
- SVGMiniFactory: laser and mill SVG drawings, with a choice per object, materials, material test and focus test.
- Machine profiles for Marlin and the Snapmaker A350T, with templates for every command.
- Direct connection to the Snapmaker 2.0 (status, bed photo, measuring thickness, starting jobs) and sending through OctoPrint.
- Interface in English. Settings from earlier German builds are taken over.
- User guide with pictures (`docs/User-Guide.md`).
- Known limit: drilling and milling (CNC) have not been tried on a real machine yet.
