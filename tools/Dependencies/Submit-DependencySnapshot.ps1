#Requires -Version 5.1
<#
.SYNOPSIS
    Stuurt de volledige lijst met onderdelen (alle packages.lock.json en Quill) naar de dependency graph van GitHub,
    zodat Dependabot ook de indirecte pakketten ziet.

.DESCRIPTION
    Alleen op de ontwikkel-pc, in Windows PowerShell 5.1, in de repository. GitHub leest zelf alleen de .csproj-bestanden:
    zonder de versie van EF Core (die staat in Directory.Build.props) en zonder de indirecte pakketten. Dit script leest
    alle packages.lock.json-bestanden die in Git staan (net10.0 en net10.0/win-x64, zonder dubbele pakketten en zonder
    projecten), plus Quill (de versie uit quill.js zelf), en stuurt die lijst met de dependency submission API.

      1. Controles: gh is geïnstalleerd en aangemeld (gh auth status; het script vraagt nooit om een token en bewaart er
         nooit een), de werkmap is schoon, je staat op main en main is gelijk aan origin/main (een lijst hoort bij een
         commit die op GitHub staat).
      2. De lijst maken en naar een bestand buiten de repository schrijven, met een samenvatting.
      3. Versturen met gh api (POST .../dependency-graph/snapshots) en de uitkomst van GitHub tonen.
    Met -WhatIf doet het alles behalve het versturen (ook bij een mislukte controle gaat het door, om alles te tonen).
    Er gaan alleen namen en versies van pakketten en de paden van de lockbestanden naar GitHub.

    Wanneer: na elke merge naar main die een packages.lock.json verandert (zoals een pakketronde). De echte controle op
    lekken blijft dotnet list DeskSlot.slnx package --vulnerable --include-transitive (ONDERHOUD-EN-BEVEILIGING 1).
    Afsluitcode 0 = gelukt (of WhatIf zonder mislukte controle), 1 = gestopt of een controle mislukt.

.PARAMETER OutputFile   Het bestand voor het verzoek, buiten de repository (standaard in de tijdelijke map van Windows).
.PARAMETER Repository, Gh   Alleen voor de tests (een tijdelijke repository en een nagebootste gh). Laat ze weg.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\Dependencies\Submit-DependencySnapshot.ps1 -WhatIf
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\Dependencies\Submit-DependencySnapshot.ps1
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$OutputFile,
    [string]$Repository,
    [string]$Gh = 'gh'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
# -WhatIf in an own flag; the preference off, so reading still works.
$script:WhatIfMode = [bool]$WhatIfPreference
$WhatIfPreference = $false
Import-Module (Join-Path $PSScriptRoot 'DeskSlot.Dependencies.psm1') -Force

if (-not $Repository) { $Repository = Join-Path $PSScriptRoot '..\..' }
$Repository = [System.IO.Path]::GetFullPath($Repository)

function Step([string]$Text) { Write-Host ''; Write-Host ">> $Text" -ForegroundColor Cyan }
function Info([string]$Text) { Write-Host "   $Text" }
function Stop-Submit([string]$Text) { Write-Host "   $Text" -ForegroundColor Red; Write-Host ''; Write-Host 'Er is niets naar GitHub gestuurd.' -ForegroundColor Red; exit 1 }

$script:Checks = New-Object System.Collections.Generic.List[object]
function Add-Check([string]$Name, [bool]$Ok, [string]$Message) {
    $script:Checks.Add([pscustomobject]@{ Name = $Name; Ok = $Ok; Message = $Message })
    if ($Ok) { Write-Host ("   GESLAAGD  {0}: {1}" -f $Name, $Message) } else { Write-Host ("   MISLUKT   {0}: {1}" -f $Name, $Message) -ForegroundColor Red }
}

function Invoke-Git {
    # git in the repository; returns the output lines (stderr included) and sets $LASTEXITCODE.
    param([string[]]$Arguments)
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { return @(& git -C $Repository @Arguments 2>&1 | ForEach-Object { "$_" }) } finally { $ErrorActionPreference = $old }
}

function Invoke-Gh {
    # gh (or the fake of the tests); returns the output lines and sets $LASTEXITCODE. Read-only, except the one marked call.
    param([string[]]$Arguments)
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    Push-Location -LiteralPath $Repository
    try { return @(& $Gh @Arguments 2>&1 | ForEach-Object { "$_" }) } finally { Pop-Location; $ErrorActionPreference = $old }
}

Write-Host "DeskSlot: de lijst met onderdelen naar GitHub$(if ($script:WhatIfMode) { ' (WhatIf: alles behalve het versturen)' })"
Step 'Controles'

# gh installed and signed in. Never asks for a token and never shows the output of gh auth status.
$ghReady = $false
if (-not (Get-Command $Gh -ErrorAction SilentlyContinue)) {
    Add-Check 'gh' $false 'gh (GitHub CLI) is niet geïnstalleerd. Installeer het zelf met: winget install GitHub.cli'
} else {
    Add-Check 'gh' $true 'geïnstalleerd'
    [void](Invoke-Gh @('auth', 'status'))
    if ($LASTEXITCODE -ne 0) { Add-Check 'gh aangemeld' $false 'gh is niet aangemeld. Meld je zelf aan met: gh auth login (het script vraagt en bewaart nooit een token).' }
    else { Add-Check 'gh aangemeld' $true 'gh auth status is in orde'; $ghReady = $true }
}

$dirty = @(Invoke-Git @('status', '--porcelain'))
if ($LASTEXITCODE -ne 0) { Stop-Submit "$Repository is geen Git-repository." }
$dirty = @($dirty | Where-Object { "$_".Trim() })
Add-Check 'werkmap' ($dirty.Count -eq 0) $(if ($dirty.Count -eq 0) { 'schoon' } else { "niet schoon (aantal wijzigingen: $($dirty.Count), bijvoorbeeld $($dirty[0].Trim())); leg ze eerst vast of zet ze terug" })

$branch = "$(@(Invoke-Git @('rev-parse', '--abbrev-ref', 'HEAD'))[0])".Trim()
Add-Check 'branch' ($branch -eq 'main') $(if ($branch -eq 'main') { 'main' } else { "je staat op $branch; de lijst hoort bij main" })

[void](Invoke-Git @('fetch', 'origin', '--quiet'))
$fetched = ($LASTEXITCODE -eq 0)
$sha = "$(@(Invoke-Git @('rev-parse', 'HEAD'))[0])".Trim()
$remoteMain = "$(@(Invoke-Git @('rev-parse', 'origin/main'))[0])".Trim()
$same = $fetched -and ($LASTEXITCODE -eq 0) -and ($sha -eq $remoteMain)
Add-Check 'origin/main' $same $(if ($same) { "gelijk aan origin/main ($sha)" } elseif (-not $fetched) { 'git fetch origin is mislukt; is er verbinding met GitHub?' } else { "HEAD ($sha) is niet gelijk aan origin/main ($remoteMain); push of pull eerst" })

# The repository on GitHub comes from origin (gh reads the remote); never a fixed name in the script.
$repoName = $null; $repoUrl = $null
if ($ghReady) {
    $view = (Invoke-Gh @('repo', 'view', '--json', 'nameWithOwner,url')) -join "`n"
    if ($LASTEXITCODE -eq 0) {
        try { $v = $view | ConvertFrom-Json; $repoName = "$($v.nameWithOwner)"; $repoUrl = "$($v.url)" } catch { $repoName = $null }
    }
    Add-Check 'repository' ([bool]$repoName) $(if ($repoName) { "$repoName (uit origin)" } else { 'gh repo view gaf geen repository; staat origin op GitHub?' })
}

# ---------------------------------------------------------------- the list

Step 'De lijst maken'
$lockPaths = @(Invoke-Git @('ls-files', '--', '*packages.lock.json') | Where-Object { "$_".Trim() } | Sort-Object)
if ($lockPaths.Count -eq 0) { Stop-Submit 'Er staat geen enkele packages.lock.json in Git; er is niets om te sturen.' }
$lockFiles = @(foreach ($p in $lockPaths) {
    [pscustomobject]@{ Path = $p.Trim(); Text = [System.IO.File]::ReadAllText([System.IO.Path]::Combine($Repository, $p.Trim())) }
})
$quill = $null
$quillPath = @(Invoke-Git @('ls-files', '--', '*lib/quill/quill.js') | Where-Object { "$_".Trim() })
if ($quillPath.Count -gt 0) {
    try { $quill = [pscustomobject]@{ Path = $quillPath[0].Trim(); Version = (Get-QuillVersion ([System.IO.File]::ReadAllText([System.IO.Path]::Combine($Repository, $quillPath[0].Trim())))) } }
    catch { Stop-Submit $_.Exception.Message }
} else { Info 'Let op: quill.js staat niet in Git; Quill komt niet in de lijst.' }

$detectorUrl = $(if ($repoUrl) { "$repoUrl/tree/main/tools/Dependencies" } else { 'https://github.com' })
try {
    $snapshot = New-DependencySnapshot -LockFiles $lockFiles -Quill $quill -Sha $sha -Scanned ((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')) -JobId ((Get-Date).ToUniversalTime().ToString('yyyyMMddHHmmss')) -DetectorUrl $detectorUrl
} catch { Stop-Submit "Een lockbestand is niet te lezen: $($_.Exception.Message)" }

if (-not $OutputFile) { $OutputFile = Join-Path ([System.IO.Path]::GetTempPath()) "deskslot-dependency-snapshot-$($sha.Substring(0, [Math]::Min(7, $sha.Length))).json" }
$OutputFile = [System.IO.Path]::GetFullPath($OutputFile)
if (Test-InsideFolder -Path $OutputFile -Folder $Repository) { Stop-Submit "Het bestand $OutputFile ligt in de repository; kies een plek erbuiten (-OutputFile)." }
[System.IO.File]::WriteAllText($OutputFile, (ConvertTo-Json -InputObject $snapshot -Depth 10), (New-Object System.Text.UTF8Encoding($false)))

$sum = Get-SnapshotSummary $snapshot
Info "Lockbestanden: $($lockPaths.Count) ($($lockPaths -join ', '))"
Info "Manifesten: $($sum.Manifests); vermeldingen: $($sum.Entries) ($($sum.Direct) rechtstreeks, $($sum.Indirect) indirect); verschillende pakketten: $($sum.Distinct)"
$efWanted = Get-EfCoreVersion ([System.IO.File]::ReadAllText([System.IO.Path]::Combine($Repository, 'Directory.Build.props')))
if ($sum.EfCore.Count -eq 0) { Info 'EF Core (Microsoft.EntityFrameworkCore.Sqlite): niet in de lijst.' }
elseif ($efWanted -and @($sum.EfCore).Count -eq 1 -and $sum.EfCore[0] -eq $efWanted) { Info "EF Core: Microsoft.EntityFrameworkCore.Sqlite $($sum.EfCore[0]), gelijk aan EfCoreVersion in Directory.Build.props." }
else { Write-Host "   Let op: EF Core in de lijst: $($sum.EfCore -join ', '); EfCoreVersion in Directory.Build.props: $efWanted." -ForegroundColor Yellow }
Info "Quill: $(if ($sum.Quill.Count) { $sum.Quill -join ', ' } else { 'niet in de lijst' })"
Info "Commit: $sha (refs/heads/main); correlator: $(Get-SnapshotCorrelator)"
Info "Het verzoek staat in: $OutputFile"

$failed = @($script:Checks | Where-Object { -not $_.Ok })
if ($script:WhatIfMode) {
    if ($failed.Count -gt 0) { Write-Host "   (WhatIf) Mislukte controles: $($failed.Count). Zonder -WhatIf zou het script stoppen." -ForegroundColor Yellow }
    Write-Host ''
    Write-Host "(WhatIf) zou de lijst naar GitHub sturen$(if ($repoName) { " ($repoName)" }). Er is niets verstuurd."
    if ($failed.Count -gt 0) { exit 1 }
    exit 0
}
if ($failed.Count -gt 0) { Stop-Submit "Mislukte controles: $($failed.Count)." }

Step 'Versturen'
# >>> CHANGING CALL (1 of 1): the snapshot to the dependency graph of the repository.
$answer = (Invoke-Gh @('api', '--method', 'POST', '-H', 'Accept: application/vnd.github+json', "repos/$repoName/dependency-graph/snapshots", '--input', $OutputFile)) -join "`n"
if ($LASTEXITCODE -ne 0) { Stop-Submit "GitHub weigerde de lijst: $answer" }
Info (Format-SubmitResult $answer)
Info 'Na een paar minuten staat de lijst op GitHub onder Insights › Dependency graph; meldingen onder Security › Dependabot.'
exit 0
