<#
.SYNOPSIS
Dice si hace falta una version nueva. No cambia, instala ni publica nada.

.DESCRIPTION
Es la revision del segundo miercoles de cada mes (ver docs\MANTENIMIENTO.md). Consulta a Microsoft la ultima version de .NET y a NuGet los
paquetes, y comprueba que el codigo compila, que pasa las pruebas y que los documentos dicen la version correcta.
Termina con codigo 0 si no hay nada que hacer y con 1 si hay algo.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File tools\Test-Maintenance.ps1

.EXAMPLE
powershell -ExecutionPolicy Bypass -File tools\Test-Maintenance.ps1 -SkipTests
Solo mira versiones y paquetes: tarda unos segundos.
#>
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
# La compilacion de Windows en la que se comprobaron por ultima vez las funciones que Microsoft no documenta.
$testedBuild = 26300
$script:pending = 0

function Write-Result([bool]$Good, [string]$Text) {
    if ($Good) { Write-Output "  bien     $Text" } else { $script:pending++; Write-Output "  PENDIENTE $Text" }
}

function Read-Text([string]$Path) { [IO.File]::ReadAllText((Join-Path $root $Path)) }

function Find-Text([string]$Path, [string]$Pattern) {
    $match = [regex]::Match((Read-Text $Path), $Pattern)
    if ($match.Success) { $match.Groups[1].Value } else { '(no consta)' }
}

function Get-Packages([string[]]$Options) {
    $text = & dotnet list "$root\WinMessages.slnx" package --format json @Options
    if ($LASTEXITCODE) { throw "No se han podido consultar los paquetes: $text" }
    foreach ($project in ($text -join "`n" | ConvertFrom-Json).projects) {
        foreach ($framework in $project.frameworks) { @($framework.topLevelPackages) + @($framework.transitivePackages) | Where-Object { $_ } }
    }
}

Write-Output '.NET'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$index = (Invoke-RestMethod 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json').'releases-index'
$channel = $index | Where-Object { $_.'channel-version' -eq '10.0' }
$latest = $channel.'latest-runtime'
$bundled = (& dotnet msbuild "$root\src\WinMessages.App" -getProperty:BundledNETCoreAppPackageVersion | Out-String).Trim()
Write-Result ($bundled -eq $latest) "El SDK instalado pone .NET $bundled en los .exe; el ultimo es $latest, del $($channel.'latest-release-date')."
$noted = Find-Text 'docs\LICENCIAS.txt' '\.NET (\d+\.\d+\.\d+)'
Write-Result ($noted -eq $bundled) "docs\LICENCIAS.txt habla de .NET $noted."
if (Test-Path "$root\publish\LICENCIAS.txt") {
    $published = Find-Text 'publish\LICENCIAS.txt' '\.NET (\d+\.\d+\.\d+)'
    Write-Result ($published -eq $latest) "La ultima copia publicada lleva .NET $published."
}
$end = [DateTime]::ParseExact($channel.'eol-date', 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
Write-Result ($end -gt (Get-Date).AddYears(1)) "Microsoft da soporte a .NET 10 hasta el $($end.ToString('dd/MM/yyyy'))."

Write-Output 'Paquetes'
$vulnerable = @(Get-Packages '--vulnerable', '--include-transitive' | ForEach-Object { "$($_.id) $($_.resolvedVersion)" } | Sort-Object -Unique)
Write-Result (-not $vulnerable) "Con fallos de seguridad conocidos: $(if ($vulnerable) { $vulnerable -join ', ' } else { 'ninguno' })."
$outdated = @(Get-Packages '--outdated', '--highest-minor' | ForEach-Object { "$($_.id) $($_.resolvedVersion) -> $($_.latestVersion)" } | Sort-Object -Unique)
Write-Result (-not $outdated) "Con una revision nueva de la misma rama: $(if ($outdated) { $outdated -join ', ' } else { 'ninguno' })."

Write-Output 'Windows'
$build = [Environment]::OSVersion.Version.Build
Write-Result ($build -eq $testedBuild) "Este equipo tiene la compilacion $build; lo no documentado se comprobo en la $testedBuild."

Write-Output 'Documentos'
$version = Find-Text 'src\WinMessages.App\WinMessages.App.csproj' '<Version>([^<]+)<'
$places = [ordered]@{
    'src\WinMessages.Cli\WinMessages.Cli.csproj' = '<Version>([^<]+)<'
    'README.md' = 'WinMessages-(\d+\.\d+\.\d+)-64bits'; 'README.en.md' = 'WinMessages-(\d+\.\d+\.\d+)-64bits'
    'docs\CAMBIOS.md' = '(?m)^## (\d+\.\d+\.\d+)'; 'docs\CHANGELOG.md' = '(?m)^## (\d+\.\d+\.\d+)'
}
$different = @($places.Keys | Where-Object { (Find-Text $_ $places[$_]) -ne $version })
$different += @('docs\guia.html', 'docs\guide.html' | Where-Object { -not (Read-Text $_).Contains($version) })
Write-Result (-not $different) "La version es $version. No coinciden: $(if ($different) { $different -join ', ' } else { 'ninguno' })."

Write-Output 'Copia publicada'
if (Test-Path "$root\publish\winmessages.exe") {
    $copy = (& "$root\publish\winmessages.exe" --version | Select-Object -First 1) -replace "\+.*"
    Write-Result ($copy -eq $version) "La carpeta publish lleva la version $copy."
    & "$root\publish\winmessages.exe" --verify | Out-Null
    Write-Result ($LASTEXITCODE -eq 0) 'La firma de la carpeta publish corresponde a sus archivos.'
}

if (-not $SkipTests) {
    Write-Output 'Pruebas'
    & dotnet test "$root\WinMessages.slnx" --nologo --verbosity quiet | Select-Object -Last 15
    Write-Result ($LASTEXITCODE -eq 0) 'El codigo compila y pasa las pruebas.'
}

Write-Output ''
if ($script:pending) { Write-Output "Hay $script:pending cosas pendientes. Que hacer con cada una: docs\MANTENIMIENTO.md"; exit 1 }
Write-Output 'No hay nada pendiente: este mes no hace falta una version nueva.'
