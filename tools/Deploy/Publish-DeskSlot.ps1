<#
.SYNOPSIS
    Maakt op de ontwikkel-pc het uitrolpakket van DeskSlot: één zip-bestand met manifest en SHA-256-controlesom.

.DESCRIPTION
    Zie TECHNISCHE-NASLAG 8.1 en 8.6. Stopt zonder pakket als:
      - de werkboom van Git niet schoon is;
      - de app nog draait vanuit de repository (die houdt de bestanden vast; stop hem zelf met Ctrl+C);
      - dotnet test niet groen is;
      - de offline-controle (ONDERHOUD-EN-BEVEILIGING 1.7) iets anders vindt dan de bekende uitzonderingen in quill.js;
      - dotnet publish met de lockbestanden (-p:RestoreLockedMode=true) mislukt;
      - de versie in Directory.Build.props geen MAJOR.MINOR.PATCH is, of niet in de gebouwde bestanden staat;
      - de publicatie niet compleet is (web.config, e_sqlite3.dll, wwwroot met Quill, licenses met Liberation Sans);
      - de zip iets bevat dat er niet in hoort: een database, sleutels, instellingen of geheimen van een omgeving, of
        testbestanden (Test-PackageZip; de zip wordt dan weer verwijderd).
    Uitkomst in de uitvoermap (<versie> uit Directory.Build.props, <commit> de korte commit):
      deskslot-<versie>-<commit>.zip         de publicatie, met manifest.json (versie, commit, datum, runtime, PDF-bibliotheek)
      deskslot-<versie>-<commit>.zip.sha256  de controlesommen van de zip en van de scripts hieronder
      Install-DeskSlot.ps1 en DeskSlot.Deploy.psm1   het uitrolscript voor de server
      deskslot-<versie>-<commit>\             de uitgepakte publicatie (om lokaal te proberen)
      testuitslag-<datum-tijd>\               de uitslag van dotnet test: per testproject een .trx-bestand, met bij
                                             een mislukte test de foutmelding en de stack trace
    Breng de zip, het .sha256-bestand en de twee scripts via het interne kanaal naar de server.

.PARAMETER OutputFolder
    Map voor het pakket. Standaard de map "publish" naast de repository (dus buiten Git).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\Deploy\Publish-DeskSlot.ps1
#>
[CmdletBinding()]
param(
    [string]$OutputFolder
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
Import-Module (Join-Path $PSScriptRoot 'DeskSlot.Deploy.psm1') -Force

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not (Test-Path -LiteralPath (Join-Path $repo 'DeskSlot.slnx'))) { Write-Host "De repository is niet gevonden bij $repo." -ForegroundColor Red; exit 1 }
if (-not $OutputFolder) { $OutputFolder = Join-Path (Split-Path $repo -Parent) 'publish' }
$OutputFolder = [System.IO.Path]::GetFullPath($OutputFolder)
if (Test-IsSameOrInside $OutputFolder $repo) { Write-Host "De uitvoermap mag niet in de repository staan: $OutputFolder" -ForegroundColor Red; exit 1 }

function Step([string]$Text) { Write-Host ''; Write-Host ">> $Text" -ForegroundColor Cyan }
function Fail([string]$Text) { Write-Host "   $Text" -ForegroundColor Red; Write-Host ''; Write-Host 'Er is geen pakket gemaakt.' -ForegroundColor Red; exit 1 }
function Info([string]$Text) { Write-Host "   $Text" }

function Invoke-Native {
    # Runs a program, shows its output and returns the exit code.
    param([string]$File, [string[]]$Arguments)
    & $File @Arguments | ForEach-Object { Write-Host "   $_" }
    return $LASTEXITCODE
}

Push-Location $repo
try {
    Step 'Werkboom van Git'
    $dirty = @(& git status --porcelain)
    if ($LASTEXITCODE -ne 0) { Fail 'git status mislukte; is Git geïnstalleerd en is dit de repository?' }
    if ($dirty.Count -gt 0) {
        $dirty | Select-Object -First 10 | ForEach-Object { Info $_ }
        Fail 'De werkboom is niet schoon. Leg de wijzigingen eerst vast (commit) of zet ze terug; een pakket hoort bij precies één commit.'
    }
    $commit = (& git rev-parse HEAD).Trim()
    $short = (& git rev-parse --short HEAD).Trim()
    $commitDate = (& git show -s --format=%cI HEAD).Trim()
    Info "Schoon; commit $commit."

    Step 'Versie (Directory.Build.props)'
    try { $version = Get-ProjectVersion -PropsText ([System.IO.File]::ReadAllText((Join-Path $repo 'Directory.Build.props'))) }
    catch { Fail $_.Exception.Message }
    $name = Get-PackageName -Version $version -ShortCommit $short
    Info "Versie $version; pakket $name."

    Step 'Draait de app nog?'
    $running = @(Get-Process -Name 'DeskSlot.Web' -ErrorAction SilentlyContinue | Where-Object { $_.Path -and (Test-IsSameOrInside $_.Path $repo) })
    if ($running.Count -gt 0) { Fail ('De app draait nog vanuit de repository (proces {0}). Stop hem zelf met Ctrl+C in het venster van dotnet run en start dit script opnieuw.' -f ($running.Id -join ', ')) }
    Info 'Nee.'

    Step 'Tests (dotnet test)'
    # The console shows only the summary; the TRX files keep the message and stack trace of every failed test.
    $testResults = Get-TestResultsFolder -OutputFolder $OutputFolder -Now (Get-Date)
    $testArgs = @('test', 'DeskSlot.slnx', '--nologo', '-v', 'q', '--logger', 'trx', '--results-directory', $testResults)
    if ((Invoke-Native 'dotnet' $testArgs) -ne 0) { Fail (Get-TestFailedText -TestResults $testResults) }
    Info "Testuitslag: $testResults"

    Step 'Offline-controle van wwwroot'
    $wwwroot = Join-Path $repo 'src\DeskSlot.Web\wwwroot'
    $found = @()
    foreach ($f in Get-ChildItem -LiteralPath $wwwroot -Recurse -File) {
        $rel = Get-RelativePath $wwwroot $f.FullName
        $found += @(Find-ExternalReferences -Text ([System.IO.File]::ReadAllText($f.FullName)) -RelativePath $rel)
    }
    if ($found.Count -gt 0) { $found | ForEach-Object { Info $_ }; Fail 'De offline-controle vond externe verwijzingen.' }
    Info 'Geen externe verwijzingen (alleen de bekende, beoordeelde uitzonderingen in lib/quill/quill.js).'

    Step 'Publiceren (dotnet publish, exacte versies uit de lockbestanden)'
    $staging = Join-Path $OutputFolder $name
    if (Test-Path -LiteralPath $staging) {
        if (-not (Test-Path -LiteralPath (Join-Path $staging 'manifest.json'))) { Fail "De map $staging bestaat al en is geen eerdere publicatie van dit script; kies een andere uitvoermap." }
        Remove-Item $staging -Recurse -Force
    }
    New-Item -ItemType Directory -Force $staging | Out-Null
    $code = Invoke-Native 'dotnet' @('publish', 'src\DeskSlot.Web', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false',
        '-p:RestoreLockedMode=true', '--nologo', '-v', 'q', '-o', $staging)
    if ($code -ne 0) { Fail 'dotnet publish is mislukt (bij NU1004: een lockbestand past niet; zie ONDERHOUD-EN-BEVEILIGING 1.3).' }
    # The version the app shows (tab Instellingen) comes from the built file: it must be this version.
    $built = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $staging 'DeskSlot.Web.dll')).ProductVersion
    if ("$built".Split('+')[0] -ne $version) { Fail "De gebouwde DeskSlot.Web.dll heeft versie $built, niet $version. Draai dotnet clean en probeer het opnieuw." }
    Info "DeskSlot.Web.dll: $built"

    Step 'Manifest'
    $runtimeConfig = Get-Content (Join-Path $staging 'DeskSlot.Web.runtimeconfig.json') -Raw | ConvertFrom-Json
    $framework = @(@($runtimeConfig.runtimeOptions.frameworks) | Where-Object { $_.name -eq 'Microsoft.AspNetCore.App' })
    if ($framework.Count -eq 0) { Fail 'DeskSlot.Web.runtimeconfig.json noemt Microsoft.AspNetCore.App niet.' }
    $target = $framework[0].version
    $tested = Get-HighestRuntime -ListRuntimes @(& dotnet --list-runtimes) -Framework 'Microsoft.AspNetCore.App'
    if ($null -eq $tested) { Fail 'Microsoft.AspNetCore.App 10.0 is niet gevonden op deze pc (dotnet --list-runtimes).' }
    $lock = Get-Content (Join-Path $repo 'src\DeskSlot.Data\packages.lock.json') -Raw | ConvertFrom-Json
    $pdf = $lock.dependencies.'net10.0'.'PDFsharp-MigraDoc'.resolved
    # The ADFS script for the ADFS administrator travels with the package (tools\Adfs, INSTRUCTIES-ADFS 10); not its tests.
    $adfsSource = Join-Path $repo 'tools\Adfs'
    $adfsTarget = Join-Path $staging 'tools\Adfs'
    New-Item -ItemType Directory -Force -Path $adfsTarget | Out-Null
    $tools = @()
    foreach ($f in Get-ChildItem -LiteralPath $adfsSource -File -Filter '*.ps*1') {
        Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $adfsTarget $f.Name) -Force
        $tools += "tools/Adfs/$($f.Name)"
    }
    $files = @(Get-ChildItem -LiteralPath $staging -Recurse -File).Count + 1
    $manifest = New-PackageManifest -Version $version -Commit $commit -CommitDate $commitDate -Built (Get-Date) `
        -TargetRuntime $target -TestedRuntime $tested.ToString() -PdfLibrary "PDFsharp-MigraDoc $pdf" -FileCount $files -Tools $tools -Package $name
    $json = $manifest | ConvertTo-Json -Depth 4
    [System.IO.File]::WriteAllText((Join-Path $staging 'manifest.json'), $json, (New-Object System.Text.UTF8Encoding($false)))
    $json.Split("`n") | ForEach-Object { Info $_.TrimEnd() }

    Step 'Is de publicatie compleet?'
    $relative = @(Get-ChildItem -LiteralPath $staging -Recurse -File | ForEach-Object { Get-RelativePath $staging $_.FullName })
    $problems = @(Test-PackageFiles -RelativePaths $relative -RequireManifest)
    if ($problems.Count -gt 0) { $problems | ForEach-Object { Info $_ }; Fail 'De publicatie is niet compleet.' }
    Info "Compleet: $($relative.Count) bestanden, met web.config, e_sqlite3.dll, wwwroot (Quill) en licenses\LICENSE-LiberationSans.txt."

    Step 'Zip, scripts en controlesom'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = Join-Path $OutputFolder "$name.zip"
    if (Test-Path -LiteralPath $zip) { Remove-Item $zip -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($staging, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    # Nothing that does not belong in a package: no database, keys, settings or secrets of an environment, no test files.
    $zipProblems = @(Test-PackageZip -ZipPath $zip)
    if ($zipProblems.Count -gt 0) { Remove-Item -LiteralPath $zip -Force; $zipProblems | ForEach-Object { Info $_ }; Fail 'De zip bevat bestanden die er niet in horen; de zip is weer verwijderd.' }
    Info 'De zip bevat geen database, sleutels, instellingen of geheimen van een omgeving en geen testbestanden.'
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add((Format-ChecksumLine (Get-Sha256 $zip) "$name.zip"))
    foreach ($script in 'Install-DeskSlot.ps1', 'DeskSlot.Deploy.psm1') {
        Copy-Item (Join-Path $PSScriptRoot $script) (Join-Path $OutputFolder $script) -Force
        $lines.Add((Format-ChecksumLine (Get-Sha256 (Join-Path $OutputFolder $script)) $script))
    }
    foreach ($script in 'Configure-AdfsDeskSlot.ps1', 'DeskSlot.Adfs.psm1') {
        # for the ADFS server: next to the zip as well, with a checksum (they are also in the zip under tools\Adfs)
        Copy-Item -LiteralPath (Join-Path $adfsSource $script) -Destination (Join-Path $OutputFolder $script) -Force
        $lines.Add((Format-ChecksumLine (Get-Sha256 (Join-Path $OutputFolder $script)) $script))
    }
    # the example of a settings file for -SettingsFile, next to the zip as well, with a checksum
    $example = 'instellingen.voorbeeld.psd1'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $example) -Destination (Join-Path $OutputFolder $example) -Force
    $lines.Add((Format-ChecksumLine (Get-Sha256 (Join-Path $OutputFolder $example)) $example))
    $sha = "$zip.sha256"
    [System.IO.File]::WriteAllLines($sha, $lines, (New-Object System.Text.UTF8Encoding($false)))

    Step 'Klaar'
    Info "Pakket:        $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
    Info "Controlesom:   $sha"
    Info "Testuitslag:   $testResults"
    $lines | ForEach-Object { Info "   $_" }
    Info "Uitrolscript:  $(Join-Path $OutputFolder 'Install-DeskSlot.ps1') (met DeskSlot.Deploy.psm1)"
    Info "ADFS-script:   $(Join-Path $OutputFolder 'Configure-AdfsDeskSlot.ps1') (met DeskSlot.Adfs.psm1; voor de ADFS-server, INSTRUCTIES-ADFS 10)"
    Info "Voorbeeld:     $(Join-Path $OutputFolder 'instellingen.voorbeeld.psd1') (een instellingenbestand voor -SettingsFile)"
    Info 'Breng de zip, het .sha256-bestand en de twee uitrolscripts via het interne kanaal naar de IIS-server, in één map,'
    Info 'en de twee ADFS-scripts naar de ADFS-server (of geef ze aan de ADFS-beheerder). Noteer de controlesom van de zip'
    Info 'apart (bijvoorbeeld in het wijzigingsverzoek), zodat de beheerder op de server kan zien dat het hetzelfde bestand is.'
    exit 0
}
finally {
    Pop-Location
}
