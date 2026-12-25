# Builds the files of a release into artifacts\release: portable ZIP and, if Inno Setup 6 is installed, the setup.
#   .\tools\publish.ps1 -Version 1.2.3 [-RequireSetup]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version,
    [switch]$RequireSetup
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = Join-Path $root 'artifacts\publish\PCBMiniFactory'
$out = Join-Path $root 'artifacts\release'
foreach ($folder in (Split-Path $app), $out) {
    if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
}
New-Item -ItemType Directory -Force $app, $out | Out-Null

# Both apps share one folder and the .NET runtime in it.
foreach ($project in 'PCBMiniFactoryGUI', 'PCBMiniFactorySvg') {
    dotnet publish "$root\src\$project\$project.csproj" -c Release -r win-x64 --self-contained true `
        -p:Version=$Version -p:DebugType=none -o $app -v quiet -nologo
    if ($LASTEXITCODE -ne 0) { throw "Publishing $project failed." }
}

# Licences, including those of the .NET runtime in the folder.
Copy-Item "$root\LICENSE", "$root\THIRD-PARTY-NOTICES.md", "$root\README.md" $app
$licenses = New-Item -ItemType Directory -Force (Join-Path $app 'licenses')
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$runtime = (Get-Content (Join-Path $app 'PCBMiniFactorySvg.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
foreach ($framework in $runtime) {
    $source = Join-Path $packages "$($framework.name.ToLower()).runtime.win-x64\$($framework.version)"
    foreach ($file in Get-ChildItem $source -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)') {
        Copy-Item $file.FullName (Join-Path $licenses "$($framework.name)-$($file.Name)")
    }
}
if (-not (Get-ChildItem $licenses)) { throw 'The licences of the .NET runtime were not found.' }
if (Test-Path (Join-Path $app 'Triangle.dll')) { throw 'Triangle.dll must not be shipped, see THIRD-PARTY-NOTICES.md.' }

# The setup comes first: it must not contain the data folder of the portable version.
$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($iscc) {
    & $iscc /Qp "/DAppVersion=$Version" "/DSourceDir=$app" "/DOutputDir=$out" "$root\tools\setup.iss"
    if ($LASTEXITCODE -ne 0) { throw 'Building the setup failed.' }
}
elseif ($RequireSetup) { throw 'Inno Setup 6 was not found.' }
else { Write-Warning 'Inno Setup 6 was not found, so only the portable ZIP is built.' }

$data = New-Item -ItemType Directory -Force (Join-Path $app 'data')
Set-Content (Join-Path $data 'README.txt') -Encoding ascii -Value @(
    'The portable version keeps its settings in this folder.'
    'Without this folder the settings are in %APPDATA%\PCBMiniFactory.')
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($app, (Join-Path $out "PCBMiniFactory-$Version-portable-win-x64.zip"), 'Optimal', $true)

Get-ChildItem $out | ForEach-Object { '{0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB) }
