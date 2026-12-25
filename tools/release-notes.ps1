# Prints the section of a version from CHANGELOG.md; for a pre-release without its own section the one under "Unreleased".
param([Parameter(Mandatory)][string]$Version)
$lines = Get-Content (Join-Path (Split-Path $PSScriptRoot) 'CHANGELOG.md') -Encoding utf8
function Get-Section([string]$name) {
    $start = [Array]::FindIndex($lines, [Predicate[string]] { param($l) $l.StartsWith("## [$name]") })
    if ($start -lt 0) { return $null }
    $rest = $lines[($start + 1)..($lines.Count - 1)]
    $end = [Array]::FindIndex([string[]]$rest, [Predicate[string]] { param($l) $l.StartsWith('## ') })
    if ($end -ge 0) { $rest = $rest | Select-Object -First $end }
    ($rest -join "`n").Trim()
}
$text = Get-Section $Version
if (-not $text -and $Version.Contains('-')) { $text = Get-Section 'Unreleased' }
if (-not $text) { throw "CHANGELOG.md has no section [$Version]." }
$text
