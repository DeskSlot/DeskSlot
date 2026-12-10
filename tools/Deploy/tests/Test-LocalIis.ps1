#Requires -Version 5.1
<#
.SYNOPSIS
    Proef van het uitrolscript op de IIS van een eigen pc (Windows 10/11 met IIS), onder een eigen testnaam, en daarna
    alles weer weg. Alleen voor ontwikkeling; niet op de server.

.DESCRIPTION
    Doorloopt met het pakket van Publish-DeskSlot.ps1: -WhatIf, installeren, opnieuw installeren (herhaalbaar),
    -Verify, een opzettelijk kapotte datamap (Verify moet het zien, installeren herstelt het), -Update en -Remove met
    -RemoveProgramFiles. Daarna ruimt het de proefmap op. De uitvoer van elke stap komt in een tekstbestand in
    -ReportFolder, met onderaan een samenvatting.
    Verwacht op een pc: de controles Certificaat, Https en (zonder IIS-ApplicationInit) Application Initialization
    zijn MISLUKT, omdat het testcertificaat niet vertrouwd is. Alle andere controles horen OK (of LET OP) te zijn.
    Raakt geen andere sites of app pools; de site heet DeskSlotIisProef, de hostnaam deskslot-proef.voorbeeld.nl
    (alleen lokaal gebruikt, via curl --resolve; geen DNS of hosts-bestand nodig).

.EXAMPLE
    (PowerShell als administrator, in de projectmap)
    powershell -ExecutionPolicy Bypass -File tools\Deploy\tests\Test-LocalIis.ps1 -Package ..\publish\deskslot-<versie>.zip
#>
param(
    [Parameter(Mandatory = $true)][string]$Package,
    [string]$WorkFolder = (Join-Path $env:SystemDrive 'deskslot-iisproef'),
    [string]$ReportFolder = (Join-Path $env:TEMP 'deskslot-iisproef-verslag'),
    [int]$Port = 443
)
$ErrorActionPreference = 'Continue'
$install = Join-Path (Split-Path $PSScriptRoot -Parent) 'Install-DeskSlot.ps1'
$site = 'DeskSlotIisProef'
$hostName = 'deskslot-proef.voorbeeld.nl'
$appcmd = Join-Path $env:windir 'System32\inetsrv\appcmd.exe'
Import-Module (Join-Path (Split-Path $PSScriptRoot -Parent) 'DeskSlot.Deploy.psm1') -Force
$folder = Test-FolderPath $WorkFolder 'proefmap'
if (-not $folder.Ok) { Write-Host $folder.Message -ForegroundColor Red; exit 1 }
$WorkFolder = $folder.Message
$p = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { Write-Host 'Start PowerShell als administrator.' -ForegroundColor Red; exit 1 }
if (Test-Path -LiteralPath $WorkFolder) { Write-Host "De proefmap $WorkFolder bestaat al; kies een andere met -WorkFolder of ruim hem eerst op." -ForegroundColor Red; exit 1 }
$Package = (Resolve-Path -LiteralPath $Package).Path
New-Item -ItemType Directory -Force $ReportFolder | Out-Null
$common = @('-SiteName', $site, '-HostName', $hostName, '-Port', "$Port", '-ProgramFolder', "$WorkFolder\app", '-AppPoolIdentity', 'ApplicationPoolIdentity',
    '-AdminNetwork', '192.0.2.0/24', '-CreateTestCertificate', '-AllowClientWindows', '-SkipFirstAdmin')
$summary = New-Object System.Collections.ArrayList

function Run([string]$Name, [string[]]$Arguments, [int[]]$Expected, [string]$Answer = '') {
    # -Command, so that -Confirm:$false reaches the script as a switch (with -File it would be text)
    $line = ($Arguments | ForEach-Object { if ($_ -like '-*') { $_ } else { "'" + $_.Replace("'", "''") + "'" } }) -join ' '
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', "& '$install' $line; exit `$LASTEXITCODE")
    if ($Answer) { $text = ($Answer | & powershell.exe @all 2>&1 | Out-String) } else { $text = (& powershell.exe @all 2>&1 | Out-String) }
    $code = $LASTEXITCODE
    Set-Content -Path (Join-Path $ReportFolder "$Name.txt") -Value ($text + "`r`nAfsluitcode: $code") -Encoding UTF8
    $ok = $Expected -contains $code
    [void]$summary.Add(('{0}  {1}  (afsluitcode {2}, verwacht {3})' -f $(if ($ok) { 'GOED ' } else { 'FOUT ' }), $Name, $code, ($Expected -join ' of ')))
    Write-Host "$Name : afsluitcode $code"
    if (-not $ok) { Stop-Proof $Name $text }
    return $text
}

function Invoke-ProofIcacls([string]$Path, [string[]]$Arguments) {
    # icacls only on a checked folder inside the proof folder: on a missing path, /t would search the whole drive.
    $check = Test-RightsTarget -Path $Path -AllowedRoots @($WorkFolder)
    if (-not $check.Ok) { Write-Host "   $($check.Message)" -ForegroundColor Yellow; return }
    & icacls.exe (@($check.Message) + $Arguments) 2>&1 | Out-Null
}

function Remove-Proof {
    # Best effort: the site, the app pool and the test certificate via the script, then the proof folder.
    if ((& $appcmd list site /name:$site) -match $site) {
        $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', "& '$install' -Remove -SiteName '$site' -Confirm:`$false; exit `$LASTEXITCODE")
        & powershell.exe @all 2>&1 | Out-Null
    }
    if (Test-Path -LiteralPath $WorkFolder) {
        Invoke-ProofIcacls $WorkFolder @('/reset', '/t', '/c', '/q')
        Remove-Item -LiteralPath $WorkFolder -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Stop-Proof([string]$Name, [string]$Text) {
    # Stop at the first step that fails unexpectedly, so one error does not cause seven follow-up errors.
    Write-Host ''
    Write-Host "De stap $Name faalde onverwacht; de proef stopt hier. De eerste 30 regels van het verslag:" -ForegroundColor Red
    @($Text -split "`r?`n") | Select-Object -First 30 | ForEach-Object { Write-Host "   $_" }
    $summary | Set-Content -Path (Join-Path $ReportFolder '00-samenvatting.txt') -Encoding UTF8
    Write-Host ''
    Write-Host 'Opruimen (site, app pool, testcertificaat en proefmap) ...'
    Remove-Proof
    Write-Host "Proefmap nog aanwezig: $(Test-Path -LiteralPath $WorkFolder). Verslag per stap: $ReportFolder"
    exit 1
}
function Expect([string]$Name, [bool]$Ok, [string]$Detail = '') {
    [void]$summary.Add(('{0}  {1}  {2}' -f $(if ($Ok) { 'GOED ' } else { 'FOUT ' }), $Name, $Detail))
}

$t = Run '01-whatif' (@('-Package', $Package, '-WhatIf') + $common) @(0)
Expect '01-whatif wijzigt niets' (-not (Test-Path -LiteralPath $WorkFolder) -and -not ((& $appcmd list site /name:$site) -match $site))
$t = Run '02-installeren' (@('-Package', $Package, '-Confirm:$false') + $common) @(0, 2)
Expect '02 alleen de verwachte controles mislukt' (-not ($t -match '(?m)^\s+(App pool|Site|Bindings|Rechten [a-z]+|Opstartfouten|Sleutels|Eén proces|Licenties|Database|IP-beperking): ')) 'Certificaat, Https en Application Initialization mogen MISLUKT zijn'
$t = Run '03-opnieuw-installeren' (@('-Package', $Package, '-Confirm:$false') + $common) @(0, 2)
Expect '03 herhaalbaar: niets opnieuw gedaan' ($t -match 'Er is niets te wijzigen\.') 'de tweede keer "Er is niets te wijzigen."'
$t = Run '04-verify' @('-Verify', '-SiteName', $site) @(0, 2)
Invoke-ProofIcacls "$WorkFolder\app\data" @('/grant', '*S-1-5-32-545:(OI)(CI)R', '/q')
$t = Run '05-verify-kapotte-datamap' @('-Verify', '-SiteName', $site) @(2)
Expect '05 Verify ziet Users op de datamap' ($t -match '\] Rechten datamap \.+ MISLUKT')
$t = Run '06-installeren-herstelt' (@('-Package', $Package, '-Confirm:$false') + $common) @(0, 2)
Expect '06 de rechten worden hersteld' ($t -match '\] Strenge rechten instellen .*\.+ OK')
$t = Run '06b-verify' @('-Verify', '-SiteName', $site) @(0, 2)
Expect '06b datamap weer volgens het model' ($t -match '\] Rechten datamap \.+ OK')
$t = Run '07-update' @('-Update', '-Package', $Package, '-SiteName', $site, '-Confirm:$false', '-AllowClientWindows') @(0, 2)
Expect '07 kopie van de database vóór de update' (@(Get-ChildItem -LiteralPath "$WorkFolder\app\data\backup" -Filter 'app-before-update-*.db' -ErrorAction SilentlyContinue).Count -eq 1)
Expect '07 data en sleutels nog aanwezig' ((Test-Path -LiteralPath "$WorkFolder\app\data\app.db") -and @(Get-ChildItem -LiteralPath "$WorkFolder\app\data\keys" -Filter 'key-*.xml').Count -gt 0)
$t = Run '08-verwijderen' @('-Remove', '-SiteName', $site, '-RemoveProgramFiles', '-Confirm:$false') @(0) 'J'
Expect '08 site en app pool weg' (-not ((& $appcmd list site /name:$site) -match $site) -and -not ((& $appcmd list apppool /name:$site) -match $site))
Expect '08 certificaatkoppeling weg' (-not ((& netsh http show sslcert hostnameport="${hostName}:$Port") -match 'Certificate Hash'))
Expect '08 testcertificaat weg' (@(Get-ChildItem Cert:\LocalMachine\My | Where-Object FriendlyName -like 'DeskSlot-testcertificaat*').Count -eq 0)
Expect '08 programma weg, data en logs blijven' ((-not (Test-Path -LiteralPath "$WorkFolder\app\DeskSlot.Web.dll")) -and (Test-Path -LiteralPath "$WorkFolder\app\data\app.db") -and (Test-Path -LiteralPath "$WorkFolder\app\logs"))

# clean up the proof folder (own test data; the script itself never removes data)
Remove-Proof
Expect '09 proefmap opgeruimd' (-not (Test-Path -LiteralPath $WorkFolder))

$summary | Set-Content -Path (Join-Path $ReportFolder '00-samenvatting.txt') -Encoding UTF8
Write-Host ''
$summary | ForEach-Object { if ($_ -like 'FOUT*') { Write-Host $_ -ForegroundColor Red } else { Write-Host $_ -ForegroundColor Green } }
Write-Host "Verslag per stap: $ReportFolder"
if (@($summary | Where-Object { $_ -like 'FOUT*' }).Count -gt 0) { exit 1 }
exit 0
