# Compile la version de test et lance les scenarios. Voir README.md.
param([string[]]$Only = @(), [string]$Source = (Split-Path $PSScriptRoot), [switch]$NoBuild, [switch]$Mock)
$ErrorActionPreference = 'Stop'
if (-not $NoBuild) { & "$PSScriptRoot\build-test.ps1" -Source $Source -ToolsOnly:$Mock }
$list = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
if ($Mock) { $list = @('--mock') + $list }
$failed = 0
# Regles, installation et fenetre de VODKA (sans l'interface), puis les parcours dans Scarlett.
if (-not $Mock -and (-not $list -or $list -contains 'unit')) {
    & "$PSScriptRoot\bin\UnitTests.exe"
    if ($LASTEXITCODE) { $failed = 1 }
    if ($list -contains 'unit') { exit $failed }
}
& "$PSScriptRoot\bin\Tests.exe" $list
if ($LASTEXITCODE) { $failed = $LASTEXITCODE }
exit $failed
