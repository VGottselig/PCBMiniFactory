# Erzeugt nuget-local\GerberTools.GerberLibrary.<version>.nupkg aus einem fertigen Build von GerberTools.
# Vorher GerberLibrary im GerberTools-Repo bauen. Die Paketversion enthaelt den Commit von GerberTools.
param(
    [string]$GerberToolsDir = (Join-Path $PSScriptRoot '..\..\..\GerberTools'),
    [string]$Configuration = 'Debug'
)
$ErrorActionPreference = 'Stop'

$commit = (git -C $GerberToolsDir rev-parse --short=7 HEAD).Trim()
$binDir = (Resolve-Path (Join-Path $GerberToolsDir "GerberLibrary\bin\$Configuration")).Path
$version = "1.0.0-git.$commit"

dotnet pack (Join-Path $PSScriptRoot 'GerberLibraryPackage.csproj') --nologo `
    "-p:GerberBinDir=$binDir" "-p:GerberVersion=$version"
if ($LASTEXITCODE -ne 0) { throw "dotnet pack fehlgeschlagen ($LASTEXITCODE)" }

Write-Host "Paket $version erstellt. Version in Directory.Packages.props anpassen, falls sie sich geaendert hat."
