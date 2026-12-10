<#
.SYNOPSIS
    Kopieert de site van DeskSlot (de map site, met site\media) naar een lokale kloon van de repository van de site.

.DESCRIPTION
    Alleen op de ontwikkel-pc. Het script beheert precies de bestanden die het uit site\ kopieert:
    het voegt toe en vervangt, en het verwijdert alleen bestanden in media\ van het doel die niet meer in
    site\media staan. Het raakt .git, CNAME en README.md van het doel nooit aan, en ook niets anders buiten
    media\ dat niet uit site\ komt. Eerst toont het wat er verandert; met -WhatIf blijft het daarbij.
    Committen en pushen in de kloon doe je zelf.

.PARAMETER Target
    De lokale kloon van de repository van de site (met een map .git), bijvoorbeeld C:\Dev\deskslot-site.

.PARAMETER Source
    De map met de site. Standaard de map site van deze repository.

.EXAMPLE
    .\tools\Screenshots\Publish-Site.ps1 -Target C:\Dev\deskslot-site -WhatIf
#>
[CmdletBinding(SupportsShouldProcess = $true, PositionalBinding = $false)]
param(
    [Parameter(Mandatory = $true)][string]$Target,
    [string]$Source
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
# -WhatIf in an own flag: with $WhatIfPreference on, even reading cmdlets do nothing.
$script:WhatIfMode = [bool]$WhatIfPreference
$WhatIfPreference = $false

function Stop-WithError([string]$Message) {
    Write-Host "FOUT: $Message" -ForegroundColor Red
    exit 1
}

function Get-FullPath([string]$Path) {
    if (-not [System.IO.Path]::IsPathRooted($Path)) { $Path = [System.IO.Path]::Combine((Get-Location).ProviderPath, $Path) }
    return [System.IO.Path]::GetFullPath($Path).TrimEnd('\')
}

function Get-Sha256([string]$File) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead($File)
    try { return [System.BitConverter]::ToString($sha.ComputeHash($stream)) } finally { $stream.Dispose(); $sha.Dispose() }
}

function Get-RelativeFiles([string]$Root) {
    # All files under Root as relative paths with backslashes, sorted.
    $prefix = $Root.Length + 1
    return @([System.IO.Directory]::GetFiles($Root, '*', [System.IO.SearchOption]::AllDirectories) |
        ForEach-Object { $_.Substring($prefix) } | Sort-Object)
}

# Names in the root of the site repository that are never touched.
$protected = @('CNAME', 'README.md')
function Test-Protected([string]$Relative) {
    $first = $Relative.Split('\')[0]
    return ($protected -contains $Relative) -or $first -eq '.git'
}

if (-not $Source) { $Source = [System.IO.Path]::Combine($PSScriptRoot, '..', '..', 'site') }
$Source = Get-FullPath $Source
$Target = Get-FullPath $Target

if (-not [System.IO.File]::Exists([System.IO.Path]::Combine($Source, 'index.html'))) {
    Stop-WithError "In $Source staat geen index.html."
}
if (-not [System.IO.Directory]::Exists($Target)) { Stop-WithError "De doelmap $Target bestaat niet." }
$gitPath = [System.IO.Path]::Combine($Target, '.git')
if (-not ([System.IO.Directory]::Exists($gitPath) -or [System.IO.File]::Exists($gitPath))) {
    Stop-WithError "De doelmap $Target is geen kloon van een repository (er is geen .git)."
}
$sourceRepo = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($Source, '..')).TrimEnd('\')
if ($Target -eq $Source -or $Target.StartsWith($sourceRepo + '\', [System.StringComparison]::OrdinalIgnoreCase) -or $Target -eq $sourceRepo) {
    Stop-WithError "De doelmap $Target ligt in deze repository; kies de kloon van de site."
}

$sourceFiles = Get-RelativeFiles $Source
$bad = @($sourceFiles | Where-Object { Test-Protected $_ })
if ($bad.Count -gt 0) { Stop-WithError "site\ bevat bestanden die het doel beschermt: $($bad -join ', ')" }

# Everything the page refers to (css, js, media) must be there; otherwise the tool has not run yet.
$html = [System.IO.File]::ReadAllText([System.IO.Path]::Combine($Source, 'index.html'))
$missing = @([regex]::Matches($html, '(?:src|href|poster|content)="(?:https://deskslot\.nl/)?((?:css|js|media)/[^"]+)"') |
    ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique |
    Where-Object { -not [System.IO.File]::Exists([System.IO.Path]::Combine($Source, $_.Replace('/', '\'))) })
if ($missing.Count -gt 0) {
    Stop-WithError ("Deze bestanden ontbreken in site\: $($missing -join ', '). " +
        "Maak ze eerst met: dotnet run --project tools/Screenshots -- --videos")
}

$add = New-Object System.Collections.Generic.List[string]
$replace = New-Object System.Collections.Generic.List[string]
$same = New-Object System.Collections.Generic.List[string]
foreach ($rel in $sourceFiles) {
    $to = [System.IO.Path]::Combine($Target, $rel)
    if (-not [System.IO.File]::Exists($to)) { $add.Add($rel) }
    elseif ((Get-Sha256 ([System.IO.Path]::Combine($Source, $rel))) -ne (Get-Sha256 $to)) { $replace.Add($rel) }
    else { $same.Add($rel) }
}
$remove = New-Object System.Collections.Generic.List[string]
$targetMedia = [System.IO.Path]::Combine($Target, 'media')
if ([System.IO.Directory]::Exists($targetMedia)) {
    foreach ($rel in (Get-RelativeFiles $targetMedia)) {
        $r = 'media\' + $rel
        if ($sourceFiles -notcontains $r) { $remove.Add($r) }
    }
}
$stays = @(Get-RelativeFiles $Target | Where-Object {
    -not ($_.Split('\')[0] -eq '.git') -and ($sourceFiles -notcontains $_) -and ($remove -notcontains $_) })

Write-Host "Van:  $Source"
Write-Host "Naar: $Target"
Write-Host ''
function Show-List([string]$Title, $Items) {
    $list = @($Items)
    Write-Host "${Title}: $($list.Count)"
    foreach ($i in $list) { Write-Host "    $i" }
}
Show-List 'Toevoegen' $add.ToArray()
Show-List 'Vervangen' $replace.ToArray()
Show-List 'Verwijderen (alleen in media\)' $remove.ToArray()
Write-Host "Ongewijzigd: $($same.Count)"
Show-List 'Blijft staan (niet van dit script)' $stays
Write-Host ''

if ($script:WhatIfMode) {
    Write-Host 'Met -WhatIf is niets gewijzigd.'
    exit 0
}
if (($add.Count + $replace.Count + $remove.Count) -eq 0) {
    Write-Host 'Er is niets te doen: de site in de kloon is al gelijk.'
    exit 0
}

foreach ($rel in ($add.ToArray() + $replace.ToArray())) {
    $to = [System.IO.Path]::Combine($Target, $rel)
    [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($to))
    [System.IO.File]::Copy([System.IO.Path]::Combine($Source, $rel), $to, $true)
}
foreach ($rel in $remove) {
    $full = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($Target, $rel))
    # Only inside media\ of the target, never elsewhere.
    if (-not $full.StartsWith($targetMedia + '\', [System.StringComparison]::OrdinalIgnoreCase)) { Stop-WithError "Weigert te verwijderen buiten media\: $full" }
    [System.IO.File]::Delete($full)
}
Write-Host "Klaar: $($add.Count) toegevoegd, $($replace.Count) vervangen, $($remove.Count) verwijderd."
Write-Host "Bekijk de wijzigingen in $Target met: git status. Committen en pushen doe je daar zelf."
exit 0
