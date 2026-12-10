<#
    Tests for tools/Screenshots/Publish-Site.ps1 in Windows PowerShell 5.1, with a temporary source and a temporary
    target (with a fake .git, CNAME and README.md that must stay). The real site and its clone are never touched.
    Run by dotnet test (SiteScriptTests), one xUnit test per "Test '<name>'". By hand:
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\Screenshots\tests\Publish-Site.Tests.ps1
#>
param([string]$ResultFile)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$script = [System.IO.Path]::Combine((Split-Path $PSScriptRoot -Parent), 'Publish-Site.ps1')

$script:Results = New-Object System.Collections.Generic.List[object]
function Test([string]$Name, [scriptblock]$Body) {
    try { & $Body; $r = [pscustomobject]@{ name = $Name; ok = $true; message = '' } }
    catch { $r = [pscustomobject]@{ name = $Name; ok = $false; message = "$($_.Exception.Message) (regel $($_.InvocationInfo.ScriptLineNumber))" } }
    $script:Results.Add($r)
}
function Should-Be($Expected, $Actual, [string]$What = '') { if (-not ("$Expected" -ceq "$Actual")) { throw "verwacht <$Expected>, gevonden <$Actual> $What" } }
function Should-BeTrue($Value, [string]$What = '') { if (-not $Value) { throw "verwacht waar: $What" } }
function Should-BeFalse($Value, [string]$What = '') { if ($Value) { throw "verwacht onwaar: $What" } }
function Should-Match([string]$Pattern, $Actual) { if (-not ("$Actual" -match $Pattern)) { throw "<$Actual> past niet bij /$Pattern/" } }

$tmp = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), 'deskslot-sitetest-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
[void][System.IO.Directory]::CreateDirectory($tmp)
$utf8 = New-Object System.Text.UTF8Encoding($false)
function Write-File([string]$Path, [string]$Text) {
    [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path))
    [System.IO.File]::WriteAllText($Path, $Text, $utf8)
}
function Read-File([string]$Path) { return [System.IO.File]::ReadAllText($Path) }

function New-Case {
    # A source like site\ and a target like the clone of the site, each in its own folder.
    $root = [System.IO.Path]::Combine($tmp, [guid]::NewGuid().ToString('N').Substring(0, 8))
    $src = [System.IO.Path]::Combine($root, 'repo', 'site')
    $dst = [System.IO.Path]::Combine($root, 'clone')
    Write-File ([System.IO.Path]::Combine($src, 'index.html')) '<link href="css/site.css"><img src="media/a.png" alt="a"><meta property="og:image" content="https://deskslot.nl/media/og.png">'
    Write-File ([System.IO.Path]::Combine($src, 'css', 'site.css')) 'body{}'
    Write-File ([System.IO.Path]::Combine($src, 'media', 'a.png')) 'nieuw a'
    Write-File ([System.IO.Path]::Combine($src, 'media', 'og.png')) 'og'
    Write-File ([System.IO.Path]::Combine($dst, '.git', 'HEAD')) 'ref: refs/heads/main'
    Write-File ([System.IO.Path]::Combine($dst, 'CNAME')) 'deskslot.nl'
    Write-File ([System.IO.Path]::Combine($dst, 'README.md')) '# site'
    Write-File ([System.IO.Path]::Combine($dst, 'index.html')) 'oud'
    Write-File ([System.IO.Path]::Combine($dst, 'screens', 'screen-1.png')) 'oude afbeelding'
    Write-File ([System.IO.Path]::Combine($dst, 'media', 'a.png')) 'oud a'
    Write-File ([System.IO.Path]::Combine($dst, 'media', 'weg.webm')) 'oude video'
    Write-File ([System.IO.Path]::Combine($dst, 'media', 'sub', 'weg.vtt')) 'oud'
    [pscustomobject]@{ Src = $src; Dst = $dst }
}
function Invoke-Publish([hashtable]$Arguments) {
    $global:LASTEXITCODE = 0
    $out = & $script @Arguments 6>&1 2>&1 | Out-String -Width 1000
    [pscustomobject]@{ Out = $out; Code = $global:LASTEXITCODE }
}
function P([string]$Root, [string]$Rel) { return [System.IO.Path]::Combine($Root, $Rel) }

Test 'WhatIf toont het overzicht en verandert niets' {
    $c = New-Case
    $r = Invoke-Publish @{ Source = $c.Src; Target = $c.Dst; WhatIf = $true }
    Should-Be 0 $r.Code
    Should-Match 'Toevoegen: 2' $r.Out
    Should-Match 'Vervangen: 2' $r.Out
    Should-Match 'Verwijderen \(alleen in media\\\): 2' $r.Out
    Should-Match 'media\\weg\.webm' $r.Out
    Should-Match 'media\\sub\\weg\.vtt' $r.Out
    Should-Match 'Blijft staan \(niet van dit script\): 3' $r.Out
    Should-Match 'screens\\screen-1\.png' $r.Out
    Should-Match 'Met -WhatIf is niets gewijzigd' $r.Out
    Should-Be 'oud' (Read-File (P $c.Dst 'index.html'))
    Should-BeTrue ([System.IO.File]::Exists((P $c.Dst 'media\weg.webm'))) 'weg.webm staat er nog'
    Should-BeFalse ([System.IO.File]::Exists((P $c.Dst 'css\site.css'))) 'css nog niet gekopieerd'
}

Test 'Publiceren voegt toe, vervangt en verwijdert alleen in media' {
    $c = New-Case
    $r = Invoke-Publish @{ Source = $c.Src; Target = $c.Dst }
    Should-Be 0 $r.Code $r.Out
    Should-Match 'Klaar: 2 toegevoegd, 2 vervangen, 2 verwijderd' $r.Out
    Should-Be (Read-File (P $c.Src 'index.html')) (Read-File (P $c.Dst 'index.html'))
    Should-Be 'nieuw a' (Read-File (P $c.Dst 'media\a.png'))
    Should-Be 'body{}' (Read-File (P $c.Dst 'css\site.css'))
    Should-BeFalse ([System.IO.File]::Exists((P $c.Dst 'media\weg.webm'))) 'weg.webm verwijderd'
    Should-BeFalse ([System.IO.File]::Exists((P $c.Dst 'media\sub\weg.vtt'))) 'weg.vtt verwijderd'
}

Test '.git, CNAME, README.md en bestanden buiten media blijven staan' {
    $c = New-Case
    [void](Invoke-Publish @{ Source = $c.Src; Target = $c.Dst })
    Should-Be 'ref: refs/heads/main' (Read-File (P $c.Dst '.git\HEAD'))
    Should-Be 'deskslot.nl' (Read-File (P $c.Dst 'CNAME'))
    Should-Be '# site' (Read-File (P $c.Dst 'README.md'))
    Should-Be 'oude afbeelding' (Read-File (P $c.Dst 'screens\screen-1.png'))
}

Test 'Een tweede keer is er niets te doen' {
    $c = New-Case
    [void](Invoke-Publish @{ Source = $c.Src; Target = $c.Dst })
    $r = Invoke-Publish @{ Source = $c.Src; Target = $c.Dst }
    Should-Be 0 $r.Code
    Should-Match 'Ongewijzigd: 4' $r.Out
    Should-Match 'Er is niets te doen' $r.Out
}

Test 'Zonder .git in het doel stopt het script' {
    $c = New-Case
    [System.IO.Directory]::Delete((P $c.Dst '.git'), $true)
    $r = Invoke-Publish @{ Source = $c.Src; Target = $c.Dst }
    Should-Be 1 $r.Code
    Should-Match 'geen kloon' $r.Out
    Should-Be 'oud' (Read-File (P $c.Dst 'index.html'))
}

Test 'Een ontbrekend mediabestand stopt het script' {
    $c = New-Case
    [System.IO.File]::Delete((P $c.Src 'media\og.png'))
    $r = Invoke-Publish @{ Source = $c.Src; Target = $c.Dst }
    Should-Be 1 $r.Code
    Should-Match 'media/og\.png' $r.Out
    Should-Match '--videos' $r.Out
    Should-Be 'oud' (Read-File (P $c.Dst 'index.html'))
}

Test 'Een CNAME in de bron wordt geweigerd' {
    $c = New-Case
    Write-File (P $c.Src 'CNAME') 'iets anders'
    $r = Invoke-Publish @{ Source = $c.Src; Target = $c.Dst }
    Should-Be 1 $r.Code
    Should-Match 'beschermt' $r.Out
    Should-Be 'deskslot.nl' (Read-File (P $c.Dst 'CNAME'))
}

Test 'Een doel in de eigen repository wordt geweigerd' {
    $c = New-Case
    $inRepo = [System.IO.Path]::GetFullPath((P $c.Src '..\kloon'))
    Write-File (P $inRepo '.git\HEAD') 'x'
    $r = Invoke-Publish @{ Source = $c.Src; Target = $inRepo }
    Should-Be 1 $r.Code
    Should-Match 'ligt in deze repository' $r.Out
}

Test 'Een parameter zonder streepje wordt niet als doel gelezen' {
    $c = New-Case
    $failed = $false
    try { & $script $c.Dst 6>&1 2>&1 | Out-Null } catch { $failed = $true }
    Should-BeTrue $failed 'positionele parameter geweigerd'
}

try { [System.IO.Directory]::Delete($tmp, $true) } catch { }
if ($ResultFile) { [System.IO.File]::WriteAllText($ResultFile, (ConvertTo-Json $script:Results.ToArray() -Depth 3), $utf8) }
else { $script:Results | Format-Table -AutoSize | Out-String -Width 200 | Write-Host }
