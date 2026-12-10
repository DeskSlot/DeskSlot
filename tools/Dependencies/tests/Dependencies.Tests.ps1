<#
    Tests for tools/Dependencies (Submit-DependencySnapshot.ps1 and DeskSlot.Dependencies.psm1) in Windows PowerShell
    5.1, with a fake gh (GhFake.ps1) and a temporary Git repository with a local bare "origin". The real gh, GitHub and
    the real repository are never changed (one test only reads the lock files and quill.js of this repository). Run by
    dotnet test (DependencySnapshotScriptTests), one xUnit test per "Test '<name>'". By hand:
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\Dependencies\tests\Dependencies.Tests.ps1
    Neutral example values only.
#>
param([string]$ResultFile)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$folder = Split-Path $PSScriptRoot -Parent
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $folder '..\..'))
$script = Join-Path $folder 'Submit-DependencySnapshot.ps1'
Import-Module (Join-Path $folder 'DeskSlot.Dependencies.psm1') -Force
. (Join-Path $PSScriptRoot 'GhFake.ps1')

$script:Results = New-Object System.Collections.Generic.List[object]
function Test([string]$Name, [scriptblock]$Body) {
    Reset-FakeDepGh
    try { & $Body; $r = [pscustomobject]@{ name = $Name; ok = $true; message = '' } }
    catch { $r = [pscustomobject]@{ name = $Name; ok = $false; message = "$($_.Exception.Message) (regel $($_.InvocationInfo.ScriptLineNumber))" } }
    $script:Results.Add($r)
}
function Should-Be($Expected, $Actual, [string]$What = '') { if (-not ("$Expected" -ceq "$Actual")) { throw "verwacht <$Expected>, gevonden <$Actual> $What" } }
function Should-BeTrue($Value, [string]$What = '') { if (-not $Value) { throw "verwacht waar: $What" } }
function Should-BeFalse($Value, [string]$What = '') { if ($Value) { throw "verwacht onwaar: $What" } }
function Should-Match([string]$Pattern, $Actual) { if (-not ("$Actual" -match $Pattern)) { throw "<$(("$Actual").Substring(0, [Math]::Min(1500, "$Actual".Length)))> past niet bij /$Pattern/" } }
function Should-Count([int]$Expected, $Items, [string]$What = '') { $n = 0; if ($null -ne $Items) { $n = @($Items).Count }; if ($n -ne $Expected) { throw "verwacht $Expected, gevonden ${n} $What" } }

$tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('deskslot-deptest-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)

# A small lock file: a direct package, an indirect one (in both targets, so a duplicate), and a project reference.
function Get-LockText([string]$Direct = 'Voorbeeld.Pakket', [string]$Version = '1.2.3') {
    return @"
{
  "version": 2,
  "dependencies": {
    "net10.0": {
      "$Direct": { "type": "Direct", "requested": "[$Version, )", "resolved": "$Version", "contentHash": "x" },
      "Voorbeeld.Indirect": { "type": "Transitive", "resolved": "2.0.1", "contentHash": "y" },
      "DeskSlot.Core": { "type": "Project" }
    },
    "net10.0/win-x64": {
      "Voorbeeld.Indirect": { "type": "Transitive", "resolved": "2.0.1", "contentHash": "y" }
    }
  }
}
"@
}

function G([string]$Repo) { $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'; try { return @(& git -C $Repo @args 2>&1 | ForEach-Object { "$_" }) } finally { $ErrorActionPreference = $old } }
function New-TestRepo([string[]]$LockPaths = @('src/App/packages.lock.json', 'tests/App.Tests/packages.lock.json'), [switch]$NoQuill) {
    $root = Join-Path $tmp ([guid]::NewGuid().ToString('N').Substring(0, 8))
    $repo = Join-Path $root 'repo'; $origin = Join-Path $root 'origin.git'
    New-Item -ItemType Directory -Force -Path $repo | Out-Null
    G $repo init -q | Out-Null
    G $repo checkout -q -b main | Out-Null
    G $repo config user.email 'test@voorbeeld.nl' | Out-Null
    G $repo config user.name 'Test' | Out-Null
    G $repo config commit.gpgsign false | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $repo 'Directory.Build.props'), '<Project><PropertyGroup><EfCoreVersion>10.0.15</EfCoreVersion></PropertyGroup></Project>', $utf8)
    foreach ($p in $LockPaths) {
        $f = [System.IO.Path]::Combine($repo, $p.Replace('/', '\'))
        New-Item -ItemType Directory -Force -Path (Split-Path $f -Parent) | Out-Null
        $text = $(if ($p.StartsWith('src/')) { Get-LockText 'Microsoft.EntityFrameworkCore.Sqlite' '10.0.15' } else { Get-LockText })
        [System.IO.File]::WriteAllText($f, $text, $utf8)
    }
    # An ignored lock file in bin: not in Git, so never in the list.
    New-Item -ItemType Directory -Force -Path (Join-Path $repo 'bin') | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $repo '.gitignore'), "bin/`n", $utf8)
    [System.IO.File]::WriteAllText((Join-Path $repo 'bin\packages.lock.json'), (Get-LockText 'Niet.In.Git'), $utf8)
    if (-not $NoQuill) {
        $q = Join-Path $repo 'src\Web\wwwroot\lib\quill'
        New-Item -ItemType Directory -Force -Path $q | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $q 'quill.js'), '!function(){var e;e.version="2.0.3";}();', $utf8)
    }
    G $repo add -A | Out-Null
    G $repo commit -q -m 'Start' | Out-Null
    G $root init -q --bare $origin | Out-Null
    G $repo remote add origin $origin | Out-Null
    G $repo push -q origin main | Out-Null
    [pscustomobject]@{ Root = $root; Repo = $repo; Head = "$(@(G $repo rev-parse HEAD)[0])".Trim() }
}
function Run-Submit($R, [switch]$WhatIf, [string]$OutputFile) {
    $out = $(if ($OutputFile) { $OutputFile } else { Join-Path $R.Root ('snapshot-' + [guid]::NewGuid().ToString('N').Substring(0, 6) + '.json') })
    $p = @{ Repository = $R.Repo; Gh = 'Invoke-FakeDepGh'; OutputFile = $out }
    if ($WhatIf) { $p['WhatIf'] = $true }
    $text = (& $script @p *>&1 | Out-String -Width 4096)
    [pscustomobject]@{ Code = $LASTEXITCODE; Text = $text; File = $out }
}
function Read-Snapshot([string]$Json) { $Json | ConvertFrom-Json }
function Get-Entries($Snapshot) { @(foreach ($m in @($Snapshot.manifests.PSObject.Properties)) { foreach ($r in @($m.Value.resolved.PSObject.Properties)) { [pscustomobject]@{ Manifest = $m.Name; Url = $r.Value.package_url; Relationship = $r.Value.relationship; Scope = $r.Value.scope } } }) }

# ------------------------------------------------------------------ the logic (module)

Test 'Een lockbestand: beide doelen zonder dubbele pakketten, zonder projecten, Direct wordt rechtstreeks' {
    $p = @(Get-LockPackages (Get-LockText))
    Should-Count 2 $p
    Should-Be 'Voorbeeld.Indirect|2.0.1|False' "$($p[0].Name)|$($p[0].Version)|$($p[0].Direct)"
    Should-Be 'Voorbeeld.Pakket|1.2.3|True' "$($p[1].Name)|$($p[1].Version)|$($p[1].Direct)"
}
Test 'Purl, relatie en scope: nuget en npm, src is runtime, tests en tools zijn development' {
    Should-Be 'pkg:nuget/Voorbeeld.Pakket@1.2.3' (ConvertTo-PackageUrl 'nuget' 'Voorbeeld.Pakket' '1.2.3')
    Should-Be 'pkg:npm/quill@2.0.3' (ConvertTo-PackageUrl 'npm' 'quill' '2.0.3')
    Should-Be 'runtime' (Get-DependencyScope 'src/DeskSlot.Web/packages.lock.json')
    Should-Be 'development' (Get-DependencyScope 'tests/DeskSlot.Tests/packages.lock.json')
    Should-Be 'development' (Get-DependencyScope 'tools\MakePdf\packages.lock.json')
}
Test 'De versie van Quill komt uit quill.js zelf; geen of twee versies is een fout' {
    Should-Be '2.0.3' (Get-QuillVersion 'a;e.version="2.0.3";b')
    $threw = $false; try { [void](Get-QuillVersion 'geen versie') } catch { $threw = $true }; Should-BeTrue $threw 'geen versie'
    $threw = $false; try { [void](Get-QuillVersion 'version="2.0.3" version="2.1.0"') } catch { $threw = $true }; Should-BeTrue $threw 'twee versies'
}
Test 'De echte repository: Quill in quill.js gelijk aan THIRD-PARTY.md, EF Core met de versie van Directory.Build.props, SQLitePCLRaw.core indirect' {
    $quill = Get-QuillVersion ([System.IO.File]::ReadAllText((Join-Path $repoRoot 'src\DeskSlot.Web\wwwroot\lib\quill\quill.js')))
    Should-Match ("\| Quill \(rich-text-editor\) \| " + [regex]::Escape($quill) + " \|") ([System.IO.File]::ReadAllText((Join-Path $repoRoot 'THIRD-PARTY.md')))
    $locks = @(Get-ChildItem -LiteralPath (Join-Path $repoRoot 'src') -Recurse -Filter 'packages.lock.json' | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } | ForEach-Object {
        [pscustomobject]@{ Path = 'src/' + $_.Directory.Name + '/packages.lock.json'; Text = [System.IO.File]::ReadAllText($_.FullName) } })
    $s = New-DependencySnapshot -LockFiles $locks -Quill $null -Sha 'abc' -Scanned '2026-12-06T12:00:00Z' -JobId '1' -DetectorUrl 'https://github.com'
    $sum = Get-SnapshotSummary $s
    $ef = Get-EfCoreVersion ([System.IO.File]::ReadAllText((Join-Path $repoRoot 'Directory.Build.props')))
    Should-Be $ef "$($sum.EfCore -join ',')" 'EF Core'
    $e = @(Get-Entries (Read-Snapshot (ConvertTo-Json -InputObject $s -Depth 10)))
    Should-BeTrue (@($e | Where-Object { $_.Url -like 'pkg:nuget/SQLitePCLRaw.core@*' -and $_.Relationship -eq 'indirect' -and $_.Scope -eq 'runtime' }).Count -gt 0) 'SQLitePCLRaw.core indirect'
    Should-BeFalse (@($e | Where-Object { $_.Url -like 'pkg:nuget/DeskSlot.*' }).Count -gt 0) 'geen eigen projecten'
}
Test 'De samenvatting telt manifesten, rechtstreeks en indirect, en vindt EF Core' {
    $s = New-DependencySnapshot -LockFiles @([pscustomobject]@{ Path = 'src/A/packages.lock.json'; Text = (Get-LockText 'Microsoft.EntityFrameworkCore.Sqlite' '10.0.15') }) -Quill ([pscustomobject]@{ Path = 'src/W/lib/quill/quill.js'; Version = '2.0.3' }) -Sha 'abc' -Scanned 'x' -JobId '1' -DetectorUrl 'u'
    $sum = Get-SnapshotSummary $s
    Should-Be '2|3|2|1' "$($sum.Manifests)|$($sum.Entries)|$($sum.Direct)|$($sum.Indirect)"
    Should-Be '10.0.15' "$($sum.EfCore -join ',')"
    Should-Be 'pkg:npm/quill@2.0.3' "$($sum.Quill -join ',')"
}
Test 'Een pad in de repository telt als binnen, een pad ernaast niet' {
    Should-BeTrue (Test-InsideFolder -Path 'C:\a\repo\x.json' -Folder 'C:\a\repo')
    Should-BeFalse (Test-InsideFolder -Path 'C:\a\repo2\x.json' -Folder 'C:\a\repo')
}

# ------------------------------------------------------------------ the script

Test 'Versturen: een keer gh api met de vaste correlator, de sha van HEAD, refs/heads/main, Quill en de purls' {
    $r = New-TestRepo
    $run = Run-Submit $r
    Should-Be 0 $run.Code $run.Text
    Should-Count 1 (Get-FakeDepGhWrites)
    Should-Match '^api --method POST .* repos/voorbeeld/deskslot/dependency-graph/snapshots --input ' @(Get-FakeDepGhWrites)[0]
    $s = Read-Snapshot $global:FakeDepGh.Bodies[0]
    Should-Be (Get-SnapshotCorrelator) $s.job.correlator
    Should-Be 'deskslot-lockfiles' $s.job.correlator
    Should-Be (Get-SnapshotDetectorName) $s.detector.name
    Should-Be $r.Head $s.sha
    Should-Be 'refs/heads/main' $s.ref
    Should-Match '^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$' $s.scanned
    $e = @(Get-Entries $s)
    Should-Count 1 @($e | Where-Object { $_.Url -eq 'pkg:npm/quill@2.0.3' -and $_.Relationship -eq 'direct' -and $_.Scope -eq 'runtime' }) 'Quill'
    Should-Count 1 @($e | Where-Object { $_.Url -eq 'pkg:nuget/Microsoft.EntityFrameworkCore.Sqlite@10.0.15' -and $_.Relationship -eq 'direct' -and $_.Scope -eq 'runtime' }) 'EF Core'
    Should-Count 1 @($e | Where-Object { $_.Url -eq 'pkg:nuget/Voorbeeld.Pakket@1.2.3' -and $_.Scope -eq 'development' -and $_.Manifest -eq 'tests/App.Tests/packages.lock.json' }) 'test'
    Should-Count 2 @($e | Where-Object { $_.Url -eq 'pkg:nuget/Voorbeeld.Indirect@2.0.1' -and $_.Relationship -eq 'indirect' }) 'indirect, een keer per manifest'
    Should-Count 0 @($e | Where-Object { $_.Url -like '*Niet.In.Git*' -or $_.Url -like '*DeskSlot.Core*' })
    Should-Be 'src/App/packages.lock.json' ($s.manifests.'src/App/packages.lock.json'.file.source_location)
    Should-Match 'Uitkomst: SUCCESS' $run.Text
}
Test 'Het token van gh auth status staat nergens in de uitvoer of het bestand' {
    $r = New-TestRepo
    $run = Run-Submit $r
    Should-BeFalse ($run.Text.Contains((Get-FakeDepGhToken))) 'uitvoer'
    Should-BeFalse ([System.IO.File]::ReadAllText($run.File).Contains((Get-FakeDepGhToken))) 'bestand'
    Should-BeFalse ($run.Text -match 'gho_') 'geen token'
}
Test 'WhatIf: alles behalve het versturen, met de samenvatting en het bestand buiten de repository' {
    $r = New-TestRepo
    $run = Run-Submit $r -WhatIf
    Should-Be 0 $run.Code $run.Text
    Should-Count 0 (Get-FakeDepGhWrites)
    Should-BeTrue (Test-Path -LiteralPath $run.File) 'bestand'
    Should-Match 'Manifesten: 3; vermeldingen: 5 \(3 rechtstreeks, 2 indirect\)' $run.Text
    Should-Match 'EF Core: Microsoft\.EntityFrameworkCore\.Sqlite 10\.0\.15, gelijk aan EfCoreVersion' $run.Text
    Should-Match 'Er is niets verstuurd' $run.Text
}
Test 'Een vuile werkmap: gestopt, niets verstuurd (ook met WhatIf niet)' {
    $r = New-TestRepo
    [System.IO.File]::WriteAllText((Join-Path $r.Repo 'nieuw.txt'), 'x', $utf8)
    $run = Run-Submit $r
    Should-Be 1 $run.Code; Should-Match 'werkmap: niet schoon' $run.Text; Should-Count 0 (Get-FakeDepGhWrites)
    $run = Run-Submit $r -WhatIf
    Should-Be 1 $run.Code; Should-Count 0 (Get-FakeDepGhWrites)
}
Test 'Een andere branch: gestopt, niets verstuurd' {
    $r = New-TestRepo
    G $r.Repo checkout -q -b iets-anders | Out-Null
    $run = Run-Submit $r
    Should-Be 1 $run.Code; Should-Match 'je staat op iets-anders' $run.Text; Should-Count 0 (Get-FakeDepGhWrites)
}
Test 'HEAD niet gelijk aan origin/main: gestopt, niets verstuurd' {
    $r = New-TestRepo
    [System.IO.File]::WriteAllText((Join-Path $r.Repo 'later.txt'), 'x', $utf8)
    G $r.Repo add -A | Out-Null
    G $r.Repo commit -q -m 'Niet gepusht' | Out-Null
    $run = Run-Submit $r
    Should-Be 1 $run.Code; Should-Match 'niet gelijk aan origin/main' $run.Text; Should-Count 0 (Get-FakeDepGhWrites)
}
Test 'gh niet aangemeld: gestopt, nooit om een token gevraagd' {
    $r = New-TestRepo
    $global:FakeDepGh.LoggedIn = $false
    $run = Run-Submit $r
    Should-Be 1 $run.Code; Should-Match 'gh auth login' $run.Text; Should-Count 0 (Get-FakeDepGhWrites)
    Should-Count 0 @($global:FakeDepGh.Calls | Where-Object { $_ -match '^auth (login|token)' })
}
Test 'Nul lockbestanden: gestopt, niets verstuurd' {
    $r = New-TestRepo -LockPaths @()
    $run = Run-Submit $r
    Should-Be 1 $run.Code; Should-Match 'geen enkele packages\.lock\.json' $run.Text; Should-Count 0 (Get-FakeDepGhWrites)
}
Test 'Een lockbestand: een manifest plus Quill' {
    $r = New-TestRepo -LockPaths @('src/App/packages.lock.json')
    $run = Run-Submit $r
    Should-Be 0 $run.Code $run.Text
    $s = Read-Snapshot $global:FakeDepGh.Bodies[0]
    Should-Count 2 @($s.manifests.PSObject.Properties)
}
Test 'Meerdere lockbestanden: een manifest per lockbestand, met zijn pad' {
    $r = New-TestRepo -LockPaths @('src/A/packages.lock.json', 'src/B/packages.lock.json', 'tests/C/packages.lock.json', 'tools/D/packages.lock.json') -NoQuill
    $run = Run-Submit $r
    Should-Be 0 $run.Code $run.Text
    $s = Read-Snapshot $global:FakeDepGh.Bodies[0]
    Should-Be 'src/A/packages.lock.json,src/B/packages.lock.json,tests/C/packages.lock.json,tools/D/packages.lock.json' (@($s.manifests.PSObject.Properties | ForEach-Object { $_.Name }) -join ',')
    Should-Match 'quill\.js staat niet in Git' $run.Text
}
Test 'Een bestand in de repository wordt geweigerd' {
    $r = New-TestRepo
    $run = Run-Submit $r -OutputFile (Join-Path $r.Repo 'snapshot.json')
    Should-Be 1 $run.Code; Should-Match 'ligt in de repository' $run.Text; Should-Count 0 (Get-FakeDepGhWrites)
}
Test 'GitHub weigert: een Nederlandse melding en afsluitcode 1' {
    $r = New-TestRepo
    $global:FakeDepGh.Refuse = $true
    $run = Run-Submit $r
    Should-Be 1 $run.Code; Should-Match 'GitHub weigerde de lijst' $run.Text
}
Test 'Het bestand bevat alleen pakketten, paden en de commit (geen gegevens van een organisatie)' {
    $r = New-TestRepo
    $run = Run-Submit $r -WhatIf
    $s = Read-Snapshot ([System.IO.File]::ReadAllText($run.File))
    Should-Be 'version,sha,ref,job,detector,scanned,manifests' (@($s.PSObject.Properties | ForEach-Object { $_.Name }) -join ',')
    foreach ($e in @(Get-Entries $s)) { Should-Match '^pkg:(nuget|npm)/[A-Za-z0-9._-]+@[0-9][0-9A-Za-z.+-]*$' $e.Url }
}
Test 'Het script heeft een gemarkeerde wijzigende aanroep en vraagt nooit om een token' {
    $text = [System.IO.File]::ReadAllText($script)
    Should-Count 1 @([regex]::Matches($text, '>>> CHANGING CALL'))
    Should-BeFalse ($text -match "'auth',\s*'(login|token)'") 'geen auth login of token'
    Should-BeFalse ($text -match 'Read-Host') 'geen vraag'
}
Test 'De scripts in tools\Dependencies zijn geldig in Windows PowerShell 5.1' {
    foreach ($f in @(Get-ChildItem -LiteralPath $folder -Recurse -File | Where-Object { $_.Extension -eq '.ps1' -or $_.Extension -eq '.psm1' })) {
        $errors = $null
        [void][System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$null, [ref]$errors)
        if (@($errors).Count -gt 0) { throw "$($f.Name): $(@($errors)[0].Message)" }
    }
}

# ------------------------------------------------------------------ result

Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
if ($ResultFile) {
    $json = ConvertTo-Json -InputObject $script:Results.ToArray() -Depth 3
    [System.IO.File]::WriteAllText($ResultFile, $json, (New-Object System.Text.UTF8Encoding($false)))
}
$failed = @($script:Results | Where-Object { -not $_.ok })
foreach ($r in $script:Results) {
    if ($r.ok) { Write-Host "geslaagd  $($r.name)" } else { Write-Host "MISLUKT   $($r.name): $($r.message)" -ForegroundColor Red }
}
Write-Host "$($script:Results.Count - $failed.Count) van de $($script:Results.Count) geslaagd."
if ($failed.Count -gt 0) { exit 1 }
exit 0
