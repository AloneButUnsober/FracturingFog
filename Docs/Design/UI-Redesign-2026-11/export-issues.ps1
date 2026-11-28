# Snapshot the UI-redesign issue bodies (#2056-#2096) into ./issues so the design
# pack and its canonical specs travel together. Uses your existing gh login.
#
#   pwsh Docs/Design/UI-Redesign-2026-11/export-issues.ps1
#
# Re-run any time; files are overwritten with the current issue text.

$ErrorActionPreference = 'Stop'
$repo = 'AloneButUnsober/FracturingFog'
$dir  = Join-Path $PSScriptRoot 'issues'
New-Item -ItemType Directory -Force -Path $dir | Out-Null

foreach ($n in 2056..2096) {
    $json = gh issue view $n --repo $repo --json number,title,state,body | ConvertFrom-Json
    $text = "# #$($json.number) $($json.title)`n`nState: $($json.state)`n`n$($json.body)`n"
    Set-Content -Path (Join-Path $dir "$n.md") -Value $text -Encoding utf8
    Write-Host "issues/$n.md"
}
