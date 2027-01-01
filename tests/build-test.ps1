# Copie les sources du launcher et compile les tests sans interface, la version de test (-define:TEST), les faux programmes et le testeur.
# -Source : dossier de build.cmd et des .cs (par defaut le dossier parent, quand le banc est range dans tests\).
param([string]$Source = (Split-Path $PSScriptRoot), [switch]$ToolsOnly)
$ErrorActionPreference = 'Stop'
$bench = $PSScriptRoot
$src = Join-Path $bench 'src'; $bin = Join-Path $bench 'bin'
if (-not (Test-Path (Join-Path $Source 'build.cmd'))) { throw "Pas de build.cmd dans $Source : precise -Source <dossier des sources>." }
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
if (Test-Path $src) { Remove-Item $src -Recurse -Force }
New-Item -ItemType Directory -Force $src, $bin | Out-Null
Get-ChildItem $Source -File | Where-Object { $_.Extension -in '.cs', '.cmd', '.manifest', '.ini', '.ico' } | Copy-Item -Destination $src

# La commande vient de build.cmd : lignes jointes (^), variables %...% remplacees.
$lines = ((Get-Content (Join-Path $src 'build.cmd') -Raw -Encoding UTF8) -replace '\^\s*\r?\n', ' ') -split '\r?\n'
$vars = @{}
foreach ($l in $lines) { if ($l -match '^\s*(?:if exist \S+ )?set (\w+)=(.*)$') { $vars[$Matches[1]] = $Matches[2].Trim() } }
$cmd = @($lines | Where-Object { $_ -match '^\s*%CSC%' })
if ($cmd.Count -ne 1) { throw "build.cmd : $($cmd.Count) ligne(s) %CSC%, 1 attendue" }
$argsLine = $cmd[0] -replace '^\s*%CSC%', ''
foreach ($k in $vars.Keys) { $argsLine = $argsLine -replace "%$k%", $vars[$k].Replace('$', '$$') }
if ($argsLine -match '%\w+%') { throw "variable non remplacee dans build.cmd : $($Matches[0])" }
$csc = $vars['CSC'].Trim('"')
$out = Join-Path $bin 'Scarlett Launcher.exe'
$argsLine = ($argsLine -replace '-out:("[^"]*"|\S+)', '') + " -define:TEST -out:`"$out`""

function Invoke-Csc([string]$what, [string]$arguments) {
    $rsp = Join-Path $bin 'args.rsp'
    [IO.File]::WriteAllText($rsp, $arguments, (New-Object Text.UTF8Encoding($false)))
    Push-Location $src
    try { $o = & $csc "@$rsp"; $code = $LASTEXITCODE } finally { Pop-Location }
    $o | Where-Object { $_ -match 'error|warning' } | ForEach-Object { Write-Host "  $_" }
    if ($code -ne 0) { throw "compilation ratee : $what" }
    Write-Host "OK  $what"
}
$f = Join-Path $bench 'fake'; $r = Join-Path $bench 'runner'
$wpf = "-r:$fw\WPF\PresentationFramework.dll -r:$fw\WPF\PresentationCore.dll -r:$fw\WPF\WindowsBase.dll -r:$fw\System.Xaml.dll"
Invoke-Csc 'vodka-launcher.exe (faux)' "-nologo -target:winexe -win32manifest:`"$f\FakeVodka.manifest`" -r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -out:`"$bin\vodka-launcher.exe`" `"$f\FakeVodka.cs`""
Invoke-Csc 'idle.exe (faux vodka.exe / larp.exe)' "-nologo -target:winexe -out:`"$bin\idle.exe`" `"$f\Idle.cs`""
Invoke-Csc 'Mock Launcher.exe' "-nologo -langversion:latest -target:winexe -win32manifest:Scarlett.manifest $wpf -r:System.dll -r:System.Core.dll -r:System.Web.Extensions.dll -out:`"$bin\Mock Launcher.exe`" `"$f\MockLauncher.cs`" EngineHost.cs"
Invoke-Csc 'Tests.exe' "-nologo -langversion:latest -target:exe -win32manifest:Scarlett.manifest $wpf -r:$fw\WPF\UIAutomationClient.dll -r:$fw\WPF\UIAutomationTypes.dll -r:System.dll -r:System.Core.dll -r:System.Web.Extensions.dll -r:System.IO.Compression.dll -out:`"$bin\Tests.exe`" `"$r\Tests.cs`" `"$f\WingVinPackage.cs`" `"$f\HiddenDesktop.cs`""

# Memes sources et memes references que le launcher, avec un autre point d'entree.
if (-not $ToolsOnly) {
    $unit = ($argsLine -replace '-win32icon:\S+', '') -replace '-target:winexe', '-target:exe -main:ScarlettLauncher.VodkaTests' -replace [regex]::Escape($out), "$bin\UnitTests.exe"
    Invoke-Csc 'UnitTests.exe' "$unit `"$bench\unit\VodkaTests.cs`" `"$bench\unit\NavigationTests.cs`" `"$bench\unit\WingVinTests.cs`" `"$bench\unit\SuspectTests.cs`" `"$bench\unit\SavesTests.cs`" `"$bench\unit\StartSettingsTests.cs`" `"$f\WingVinPackage.cs`" `"$f\HiddenDesktop.cs`""
}

# Version de VODKA attendue par ces sources : le faux VODKA l'annonce, pour ne pas declencher la question de mise a jour.
$m = [regex]::Match([IO.File]::ReadAllText("$src\Vodka.cs"), 'const string Version = "([^"]+)"')
[IO.File]::WriteAllText("$bin\vodka-version.txt", $(if ($m.Success) { $m.Groups[1].Value } else { '99.0.0' }))
if (-not $ToolsOnly) {
    if (Test-Path $out) { Remove-Item $out -Force }
    Invoke-Csc 'Scarlett Launcher.exe (TEST)' $argsLine
    # Sans ces garde-fous, l'exe toucherait a la vraie installation ou s'ouvrirait a l'ecran : on ne le garde pas.
    $vodka = [IO.File]::ReadAllText("$src\Vodka.cs")
    $all = (Get-ChildItem "$src\*.cs" | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }) -join "`n"
    $missing = @()
    if ($vodka -notmatch '#if TEST[\s\S]*?TestHome[\s\S]*?#endif') { $missing += 'dossiers VODKA rediriges (Vodka.cs)' }
    if ($all -notmatch '#if TEST[\s\S]*?LocalAppData => Path\.Combine\(TestHome') { $missing += 'AppData\Local redirige (Core.cs)' }
    if ($all -notmatch 'SCARLETT_TEST_HOME') { $missing += 'SCARLETT_TEST_HOME' }
    if ($all -notmatch 'SCARLETT_TEST_SHIFT') { $missing += 'SCARLETT_TEST_SHIFT' }
    if ($all -notmatch 'Left = -6000;[^\n]*ShowInTaskbar = false') { $missing += 'fenetre hors ecran et hors barre des taches (Left = -6000, ShowInTaskbar = false)' }
    # Live.cs ne sert qu'au statut Discord, coupe dans toutes les configurations du banc.
    $raw = @(Get-ChildItem "$src\*.cs" -Exclude Live.cs | Select-String 'GetProcessesByName\(' -AllMatches | ForEach-Object { $_.Matches }).Count
    if ($raw -gt 2) { $missing += "recherche de processus filtree : $raw appels directs a GetProcessesByName, 2 attendus (Ops.Named)" }
    if ($missing) { Remove-Item $out -Force; throw ('Exe de test refuse, code #if TEST incomplet : ' + ($missing -join ' ; ')) }
}
