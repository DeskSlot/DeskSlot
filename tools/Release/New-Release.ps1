#Requires -Version 5.1
<#
.SYNOPSIS
    Zet een geteste versie van DeskSlot als GitHub Release neer, of ruimt oude releases op.

.DESCRIPTION
    Alleen op de ontwikkel-pc, in Windows PowerShell 5.1, in de repository. Een release alleen als de stap in main staat,
    op een testserver is getest EN de beheerder van de repository het opdraagt; een release komt nooit vanzelf.

    Een release maken (zonder -Opruimen):
      1. Controles: gh is geïnstalleerd en aangemeld (gh auth status; het script vraagt nooit om een token en bewaart er
         nooit een), de werkmap is schoon, je staat op main en main is gelijk aan origin/main, de versie in
         Directory.Build.props is MAJOR.MINOR.PATCH (en gelijk aan -Versie als je die opgeeft), de tag v<versie> bestaat
         nog niet (lokaal, bij origin en als release) en is hoger dan elke bestaande versietag, en de notities kloppen.
      2. Het pakket bouwen met tools\Deploy\Publish-DeskSlot.ps1 (met alle tests) en de zip controleren: controlesom,
         manifest (versie en commit) en geen database, sleutels, geheimen of testbestanden.
      3. Een samenvatting: versie, tag, commit, de zeven bestanden en de notities.
      4. Pas als je de versie letterlijk intypt: de tag v<versie> op de geteste commit maken en pushen, en de release met
         gh release create, met de zip, het .sha256-bestand en de bestanden die daarin staan: Install-DeskSlot.ps1,
         DeskSlot.Deploy.psm1, Configure-AdfsDeskSlot.ps1 en DeskSlot.Adfs.psm1.
    Met -WhatIf doet het alles behalve de tag en de release (ook bij een mislukte controle gaat het door, om alles te tonen).

    Opruimen (-Opruimen -InProductie <versie>): bewaart altijd de nieuwste 5 releases en de versie in productie, toont
    eerst de lijst en verwijdert alleen na het letterlijk intypen van VERWIJDEREN. Alleen de release (met zijn bestanden)
    wordt verwijderd; de tag blijft altijd staan.

    Geen GitHub Actions en geen automatische uitrol: de server heeft geen internet; het pakket wordt op de ontwikkel-pc
    gedownload (gh release download <tag>) en via het interne kanaal naar de server gekopieerd. Afsluitcode 0 = gelukt,
    1 = gestopt.

.PARAMETER Notities       Markdown-bestand met de notities, buiten de repository, met de kopjes "## Nieuw", "## Getest" en
                          "## Niet getest" (voorbeeld: tools\Release\notities-voorbeeld.md).
.PARAMETER Versie         Optioneel: de versie die je verwacht; moet gelijk zijn aan Directory.Build.props.
.PARAMETER Opruimen       Oude releases opruimen in plaats van een release maken.
.PARAMETER InProductie    Bij -Opruimen verplicht: de versie die in productie draait (bijvoorbeeld 0.1.0); die blijft altijd staan.
.PARAMETER OutputFolder   Map voor het pakket (standaard <map boven de repository>\publish\release-<versie>-<datum-tijd>).
.PARAMETER Repository, PublishScript, Gh   Alleen voor de tests (een tijdelijke repository, een nagebootst publicatiescript
                          en een nagebootste gh). Laat ze weg.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\Release\New-Release.ps1 -Notities ..\publish\notities-0.1.0.md -WhatIf
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\Release\New-Release.ps1 -Notities ..\publish\notities-0.1.0.md -Versie 0.1.0
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\Release\New-Release.ps1 -Opruimen -InProductie 0.1.0
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$Notities,
    [string]$Versie,
    [switch]$Opruimen,
    [string]$InProductie,
    [string]$OutputFolder,
    [string]$Repository,
    [string]$PublishScript,
    [string]$Gh = 'gh'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
# -WhatIf in an own flag; the preference off, so reading still works.
$script:WhatIfMode = [bool]$WhatIfPreference
$WhatIfPreference = $false
Import-Module (Join-Path $PSScriptRoot 'DeskSlot.Release.psm1') -Force
Import-Module (Join-Path $PSScriptRoot '..\Deploy\DeskSlot.Deploy.psm1') -Force

if (-not $Repository) { $Repository = Join-Path $PSScriptRoot '..\..' }
$Repository = [System.IO.Path]::GetFullPath($Repository)
if (-not $PublishScript) { $PublishScript = Join-Path $PSScriptRoot '..\Deploy\Publish-DeskSlot.ps1' }

function Step([string]$Text) { Write-Host ''; Write-Host ">> $Text" -ForegroundColor Cyan }
function Info([string]$Text) { Write-Host "   $Text" }
function Stop-Release([string]$Text) { Write-Host "   $Text" -ForegroundColor Red; Write-Host ''; Write-Host 'Er is geen tag en geen release gemaakt of verwijderd.' -ForegroundColor Red; exit 1 }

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
    # gh (or the fake of the tests); returns the output lines and sets $LASTEXITCODE. Only read-only calls outside the
    # two marked places (release create, release delete).
    param([string[]]$Arguments)
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    Push-Location $Repository
    try { return @(& $Gh @Arguments 2>&1 | ForEach-Object { "$_" }) } finally { Pop-Location; $ErrorActionPreference = $old }
}

function Test-GhReady {
    # gh installed and signed in. Never asks for a token: the user signs in himself with gh auth login.
    if (-not (Get-Command $Gh -ErrorAction SilentlyContinue)) {
        Add-Check 'gh' $false 'gh (GitHub CLI) is niet geïnstalleerd. Installeer het zelf met: winget install GitHub.cli (TECHNISCHE-NASLAG 8.1b).'
        return $false
    }
    Add-Check 'gh' $true 'geïnstalleerd'
    [void](Invoke-Gh @('auth', 'status'))
    if ($LASTEXITCODE -ne 0) { Add-Check 'gh aangemeld' $false 'gh is niet aangemeld. Meld je zelf aan met: gh auth login (het script vraagt en bewaart nooit een token).'; return $false }
    Add-Check 'gh aangemeld' $true 'gh auth status is in orde'
    return $true
}

# ================================================================ opruimen

if ($Opruimen) {
    Write-Host "DeskSlot: oude releases opruimen$(if ($script:WhatIfMode) { ' (WhatIf: alleen tonen)' })"
    Step 'Controles'
    if (-not $InProductie -or -not (Test-SemanticVersion $InProductie)) { Stop-Release 'Geef met -InProductie de versie op die in productie draait, als MAJOR.MINOR.PATCH (bijvoorbeeld -InProductie 0.1.0); die blijft altijd staan.' }
    if (-not (Test-GhReady)) { Stop-Release 'gh is niet klaar.' }
    $json = (Invoke-Gh @('release', 'list', '--limit', '1000', '--json', 'tagName,name,createdAt')) -join "`n"
    if ($LASTEXITCODE -ne 0) { Stop-Release "gh release list is mislukt: $json" }
    # Windows PowerShell 5.1 gives a JSON array as one object; foreach unpacks it.
    $releases = @()
    foreach ($x in ($json | ConvertFrom-Json)) { $releases += $x }
    $plan = @(Select-ReleasesToRemove -Releases $releases -InProduction $InProductie)
    Step "Releases ($($releases.Count)); bewaard: de nieuwste $(Get-ReleaseKeepCount) en versie $InProductie (in productie)"
    if (-not @($plan | Where-Object { $_.Version -eq $InProductie })) { Write-Host "   Let op: er is geen release van versie $InProductie (in productie). Controleer de versie." -ForegroundColor Yellow }
    foreach ($p in $plan) { Info ('{0,-12} {1,-12} {2}' -f $p.Action, $p.Tag, $p.Reason) }
    $remove = @($plan | Where-Object { $_.Action -eq 'Verwijderen' })
    if ($remove.Count -eq 0) { Info 'Er is niets op te ruimen.'; exit 0 }
    Info ''
    Info "Verwijderd worden alleen de releases met hun bestanden; de tags blijven staan."
    if ($script:WhatIfMode) { Info "(WhatIf) zou deze releases verwijderen: $(@($remove | ForEach-Object { $_.Tag }) -join ', '). Er is niets verwijderd."; exit 0 }
    $answer = "$(Read-Host "   Aantal releases om te verwijderen: $($remove.Count). Typ VERWIJDEREN om ze te verwijderen (iets anders = stoppen)")"
    if ($answer -cne 'VERWIJDEREN') { Stop-Release 'Niet bevestigd.' }
    foreach ($r in $remove) {
        # >>> CHANGING CALL (2 of 2): the release and its files; never with the option that also removes the tag, so the tag stays.
        $out = Invoke-Gh @('release', 'delete', $r.Tag, '--yes')
        if ($LASTEXITCODE -ne 0) { Stop-Release "Verwijderen van $($r.Tag) is mislukt: $($out -join ' ')" }
        Info "Verwijderd: release $($r.Tag) (de tag blijft staan)"
    }
    exit 0
}

# ================================================================ een release maken

Write-Host "DeskSlot: een release maken$(if ($script:WhatIfMode) { ' (WhatIf: alles behalve de tag en de release)' })"
Info 'Alleen een versie die in main staat, op een testserver is getest en waarvoor opdracht is gegeven.'
Step 'Controles'
$ghReady = Test-GhReady

$dirty = @(Invoke-Git @('status', '--porcelain'))
if ($LASTEXITCODE -ne 0) { Stop-Release "$Repository is geen Git-repository." }
Add-Check 'werkmap' ($dirty.Count -eq 0) $(if ($dirty.Count -eq 0) { 'schoon' } else { "niet schoon (aantal wijzigingen: $($dirty.Count), bijvoorbeeld $($dirty[0].Trim())); leg ze eerst vast of zet ze terug" })

$branch = "$(@(Invoke-Git @('rev-parse', '--abbrev-ref', 'HEAD'))[0])".Trim()
Add-Check 'branch' ($branch -eq 'main') $(if ($branch -eq 'main') { 'main' } else { "je staat op $branch; een release komt alleen van main" })

[void](Invoke-Git @('fetch', 'origin', '--tags', '--quiet'))
$fetched = ($LASTEXITCODE -eq 0)
$commit = "$(@(Invoke-Git @('rev-parse', 'HEAD'))[0])".Trim()
$remoteMain = "$(@(Invoke-Git @('rev-parse', 'origin/main'))[0])".Trim()
$same = $fetched -and ($LASTEXITCODE -eq 0) -and ($commit -eq $remoteMain)
Add-Check 'origin/main' $same $(if ($same) { "gelijk aan origin/main ($commit)" } elseif (-not $fetched) { 'git fetch origin is mislukt; is er verbinding met GitHub?' } else { "HEAD ($commit) is niet gelijk aan origin/main ($remoteMain); push of pull eerst" })

$version = $null
try {
    $version = Get-ProjectVersion -PropsText ([System.IO.File]::ReadAllText((Join-Path $Repository 'Directory.Build.props')))
    if ($Versie -and $Versie -ne $version) { Add-Check 'versie' $false "Directory.Build.props zegt $version, je gaf -Versie $Versie op"; }
    else { Add-Check 'versie' $true "$version (Directory.Build.props)" }
}
catch { Add-Check 'versie' $false $_.Exception.Message }

$tag = $null
if ($version) {
    $tag = Get-ReleaseTag $version
    $local = @(Invoke-Git @('tag', '--list', $tag))
    $remote = @(Invoke-Git @('ls-remote', '--tags', 'origin', "refs/tags/$tag"))
    $exists = (@($local | Where-Object { "$_".Trim() }).Count -gt 0) -or (@($remote | Where-Object { "$_" -match "refs/tags/$([regex]::Escape($tag))" }).Count -gt 0)
    if (-not $exists -and $ghReady) { [void](Invoke-Gh @('release', 'view', $tag)); $exists = ($LASTEXITCODE -eq 0) }
    Add-Check 'tag' (-not $exists) $(if ($exists) { "$tag bestaat al; een versie wordt nooit twee keer uitgebracht. Verhoog de versie in Directory.Build.props." } else { "$tag bestaat nog niet" })
    $newer = Test-NewerThanTags -Version $version -Tags @(Invoke-Git @('tag', '--list', 'v*'))
    Add-Check 'hoger' ($null -eq $newer) $(if ($newer) { $newer } else { 'hoger dan elke bestaande versietag' })
}

$notesText = ''
if (-not $Notities) { Add-Check 'notities' $false 'geef het bestand met de notities op met -Notities <pad> (voorbeeld: tools\Release\notities-voorbeeld.md)' }
elseif (-not [System.IO.File]::Exists([System.IO.Path]::GetFullPath($Notities))) { Add-Check 'notities' $false "het bestand $Notities bestaat niet" }
else {
    $Notities = [System.IO.Path]::GetFullPath($Notities)
    $notesText = [System.IO.File]::ReadAllText($Notities)
    $np = @(Test-ReleaseNotes $notesText)
    Add-Check 'notities' ($np.Count -eq 0) $(if ($np.Count -eq 0) { $Notities } else { $np -join ' ' })
}

$failed = @($script:Checks | Where-Object { -not $_.Ok })
if ($failed.Count -gt 0) {
    if (-not $script:WhatIfMode) { Stop-Release "Mislukte controles: $($failed.Count). Er is niets gebouwd." }
    Write-Host "   (WhatIf) Mislukte controles: $($failed.Count). Zonder -WhatIf zou het script hier stoppen; het gaat door om de rest te tonen." -ForegroundColor Yellow
}
if (-not $version) { Stop-Release 'Zonder geldige versie kan het pakket niet worden gebouwd.' }

Step "Pakket bouwen (Publish-DeskSlot.ps1, met alle tests)"
if (-not $OutputFolder) { $OutputFolder = Join-Path (Split-Path $Repository -Parent) ('publish\release-{0}-{1:yyyyMMdd-HHmmss}' -f $version, (Get-Date)) }
$OutputFolder = [System.IO.Path]::GetFullPath($OutputFolder)
$old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
Push-Location $Repository
try { & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PublishScript -OutputFolder $OutputFolder 2>&1 | ForEach-Object { Write-Host "   | $_" } }
finally { Pop-Location; $ErrorActionPreference = $old }
if ($LASTEXITCODE -ne 0) { Stop-Release "Het pakket is niet gebouwd (zie hierboven). Mislukte een test, dan staat de foutmelding in de map testuitslag-… in $OutputFolder." }

Step 'Het pakket controleren'
$zips = @(Get-ChildItem -LiteralPath $OutputFolder -Filter "deskslot-$version-*.zip" -File)
if ($zips.Count -ne 1) { Stop-Release "In $OutputFolder staat niet precies één deskslot-$version-*.zip." }
$zip = $zips[0].FullName
# The files of the release are exactly the zip, its .sha256 file and every file named in it: the ADFS
# scripts are in the checksum file, so they are a separate file of the release too.
if (-not [System.IO.File]::Exists("$zip.sha256")) { Stop-Release "Het bestand $zip.sha256 ontbreekt." }
$zipName = [System.IO.Path]::GetFileName($zip)
$set = Get-ReleaseFileNames -ZipName $zipName -ChecksumLines ([System.IO.File]::ReadAllLines("$zip.sha256"))
if (-not $set.HasZip) { Stop-Release "Het .sha256-bestand noemt $zipName niet." }
if ($set.Missing.Count -gt 0) { Stop-Release "Het .sha256-bestand noemt $($set.Missing -join ', ') niet." }
if ($set.Extra.Count -gt 0) { Stop-Release "Het .sha256-bestand noemt onbekende bestanden: $($set.Extra -join ', ')." }
$files = @($set.Files | ForEach-Object { Join-Path $OutputFolder $_ })
foreach ($f in $files) { if (-not [System.IO.File]::Exists($f)) { Stop-Release "Het bestand $f ontbreekt." } }
foreach ($n in @($set.Files | Select-Object -Skip 2)) {
    $c = Test-Checksum -Expected (Get-ChecksumFromFile -Lines ([System.IO.File]::ReadAllLines("$zip.sha256")) -FileName $n) -Actual (Get-Sha256 (Join-Path $OutputFolder $n)) -FileName $n
    if (-not $c.Ok) { Stop-Release $c.Message }
}
$sum = Test-Checksum -Expected (Get-ChecksumFromFile -Lines ([System.IO.File]::ReadAllLines("$zip.sha256")) -FileName ([System.IO.Path]::GetFileName($zip))) -Actual (Get-Sha256 $zip) -FileName ([System.IO.Path]::GetFileName($zip))
if (-not $sum.Ok) { Stop-Release $sum.Message }
Info "Controlesom klopt: $($sum.Message)"
$manifest = Get-ZipManifest $zip
if (-not $manifest -or $manifest.version -ne $version -or $manifest.commit -ne $commit) { Stop-Release "Het manifest in de zip hoort niet bij versie $version en commit $commit." }
Info "Manifest: versie $($manifest.version), commit $($manifest.commit)"
$zipProblems = @(Test-PackageZip -ZipPath $zip)
if ($zipProblems.Count -gt 0) { $zipProblems | ForEach-Object { Info $_ }; Stop-Release 'De zip bevat bestanden die er niet in horen.' }
Info 'Geen database, sleutels, geheimen of testbestanden in de zip.'

Step 'Samenvatting'
$subject = "$(@(Invoke-Git @('show', '-s', '--format=%s', $commit))[0])"
Info "Versie:     $version"
Info "Tag:        $tag (op deze commit)"
Info "Commit:     $commit  $subject"
Info 'Bestanden:'
foreach ($f in $files) { Info ('  {0}  ({1:N1} MB)' -f [System.IO.Path]::GetFileName($f), ((Get-Item -LiteralPath $f).Length / 1MB)) }
Info "Notities:   $Notities"
foreach ($l in "$notesText".Replace("`r`n", "`n").Split("`n")) { Info "  | $l" }
Info 'Downloaden: gh release download <tag>, of op de pagina Releases van de repository.'

if ($script:WhatIfMode) {
    Info ''
    Info "(WhatIf) zou de tag $tag maken op $commit en naar origin pushen."
    Info "(WhatIf) zou de release $tag maken met gh release create en de $($files.Count) bestanden hierboven."
    Info '(WhatIf) Er is geen tag en geen release gemaakt.'
    if ($failed.Count -gt 0) { exit 1 }
    exit 0
}

Info ''
$answer = "$(Read-Host "   Typ de versie ($version) om de tag en de release te maken (iets anders = stoppen)")"
if ($answer -cne $version) { Stop-Release 'Niet bevestigd.' }

Step "Tag $tag"
$out = Invoke-Git @('tag', '-a', $tag, '-m', "DeskSlot $version", $commit)
if ($LASTEXITCODE -ne 0) { Stop-Release "De tag is niet gemaakt: $($out -join ' ')" }
$out = Invoke-Git @('push', 'origin', $tag)
if ($LASTEXITCODE -ne 0) {
    Write-Host "   De tag $tag staat lokaal, maar is niet gepusht: $($out -join ' ')" -ForegroundColor Red
    Write-Host "   Push hem later zelf met: git push origin $tag   (of verwijder hem zelf met: git tag -d $tag)" -ForegroundColor Red
    exit 1
}
Info "Gemaakt en gepusht: $tag op $commit"

Step "Release $tag"
# >>> CHANGING CALL (1 of 2): the release with the files of the checksum file and the notes.
$out = Invoke-Gh (@('release', 'create', $tag, '--verify-tag', '--title', "DeskSlot $version", '--notes-file', $Notities) + $files)
if ($LASTEXITCODE -ne 0) {
    Write-Host "   De release is niet gemaakt: $($out -join ' ')" -ForegroundColor Red
    Write-Host "   De tag $tag staat wel bij GitHub. Probeer de release opnieuw met gh release create." -ForegroundColor Red
    exit 1
}
$out | ForEach-Object { Info $_ }
Info "Klaar: release $tag. Downloaden: gh release download $tag, of op de pagina Releases van de repository."
exit 0
