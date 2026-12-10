<#
    Tests for tools/Release (New-Release.ps1 and DeskSlot.Release.psm1) in Windows PowerShell 5.1, with a fake gh
    (GhFake.ps1), a fake publish script (FakePublish.ps1) and a temporary Git repository with a local bare "origin".
    The real gh, GitHub and the real repository are never touched. Run by dotnet test (ReleaseScriptTests), one xUnit
    test per "Test '<name>'". By hand:  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Release\tests\Release.Tests.ps1
    Neutral example values only.
#>
param([string]$ResultFile)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$releaseFolder = Split-Path $PSScriptRoot -Parent
$script = Join-Path $releaseFolder 'New-Release.ps1'
$fakePublish = Join-Path $PSScriptRoot 'FakePublish.ps1'
Import-Module (Join-Path $releaseFolder 'DeskSlot.Release.psm1') -Force
. (Join-Path $PSScriptRoot 'GhFake.ps1')

$script:Results = New-Object System.Collections.Generic.List[object]
function Test([string]$Name, [scriptblock]$Body) {
    Reset-FakeGh
    $env:DESKSLOT_FAKE_PUBLISH = ''
    $global:FakeAnswer = ''
    try { & $Body; $r = [pscustomobject]@{ name = $Name; ok = $true; message = '' } }
    catch { $r = [pscustomobject]@{ name = $Name; ok = $false; message = "$($_.Exception.Message) (regel $($_.InvocationInfo.ScriptLineNumber))" } }
    $script:Results.Add($r)
}
function Should-Be($Expected, $Actual, [string]$What = '') { if (-not ("$Expected" -ceq "$Actual")) { throw "verwacht <$Expected>, gevonden <$Actual> $What" } }
function Should-BeTrue($Value, [string]$What = '') { if (-not $Value) { throw "verwacht waar: $What" } }
function Should-BeFalse($Value, [string]$What = '') { if ($Value) { throw "verwacht onwaar: $What" } }
function Should-Match([string]$Pattern, $Actual) { if (-not ("$Actual" -match $Pattern)) { throw "<$(("$Actual").Substring(0, [Math]::Min(1500, "$Actual".Length)))> past niet bij /$Pattern/" } }
function Should-Count([int]$Expected, $Items, [string]$What = '') { $n = 0; if ($null -ne $Items) { $n = @($Items).Count }; if ($n -ne $Expected) { throw "verwacht $Expected, gevonden ${n} $What" } }

# The confirmation the user types: the script calls Read-Host, which this function replaces.
function global:Read-Host { param([Parameter(Position = 0)]$Prompt) $global:FakeAnswerAsked = $true; return $global:FakeAnswer }

$tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('deskslot-releasetest-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
$notes = Join-Path $tmp 'notities.md'
[System.IO.File]::WriteAllText($notes, "DeskSlot`n`n## Nieuw`n- iets`n`n## Getest`n- in het lab`n`n## Niet getest`n- iets anders`n", (New-Object System.Text.UTF8Encoding($false)))

function G([string]$Repo) { $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'; try { return @(& git -C $Repo @args 2>&1 | ForEach-Object { "$_" }) } finally { $ErrorActionPreference = $old } }
function New-TestRepo([string]$Version = '0.1.0') {
    # A repository with one commit on main, pushed to a local bare "origin".
    $root = Join-Path $tmp ([guid]::NewGuid().ToString('N').Substring(0, 8))
    $repo = Join-Path $root 'repo'; $origin = Join-Path $root 'origin.git'
    New-Item -ItemType Directory -Force -Path $repo | Out-Null
    G $repo init -q | Out-Null
    G $repo checkout -q -b main | Out-Null
    G $repo config user.email 'test@voorbeeld.nl' | Out-Null
    G $repo config user.name 'Test' | Out-Null
    G $repo config commit.gpgsign false | Out-Null
    G $repo config tag.gpgsign false | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $repo 'Directory.Build.props'), "<Project><PropertyGroup><Version>$Version</Version></PropertyGroup></Project>")
    G $repo add -A | Out-Null
    G $repo commit -q -m 'Start' | Out-Null
    G $root init -q --bare $origin | Out-Null
    G $repo remote add origin $origin | Out-Null
    G $repo push -q origin main | Out-Null
    [pscustomobject]@{ Root = $root; Repo = $repo; Origin = $origin }
}
function Run-Release($R, [hashtable]$Extra = @{}) {
    $p = @{ Repository = $R.Repo; PublishScript = $fakePublish; Gh = 'Invoke-FakeGh'; Notities = $notes; OutputFolder = (Join-Path $R.Root ('out-' + [guid]::NewGuid().ToString('N').Substring(0, 6))) }
    foreach ($k in $Extra.Keys) { if ($null -eq $Extra[$k]) { $p.Remove($k) } else { $p[$k] = $Extra[$k] } }
    $global:FakeAnswerAsked = $false
    $text = (& $script @p *>&1 | Out-String -Width 4096)
    [pscustomobject]@{ Code = $LASTEXITCODE; Text = $text; Out = $p['OutputFolder']; Asked = $global:FakeAnswerAsked }
}
function Get-Tags($R) { [pscustomobject]@{ Local = @(G $R.Repo tag --list | Where-Object { $_ }); Origin = @(G $R.Origin tag --list | Where-Object { $_ }) } }
function Should-HaveNothingCreated($R, $Run) {
    Should-Count 0 (Get-FakeGhWrites) "wijzigende gh-opdrachten: $((Get-FakeGhWrites) -join ' | ')"
    $t = Get-Tags $R
    Should-Count 0 $t.Local 'lokale tags'
    Should-Count 0 $t.Origin 'tags bij origin'
}

# ------------------------------------------------------------------ the logic (module)

Test 'Tag en versie: v plus MAJOR.MINOR.PATCH, andere tags tellen niet mee' {
    Should-Be 'v0.1.0' (Get-ReleaseTag '0.1.0')
    Should-Be '0.10.2' (ConvertFrom-ReleaseTag 'v0.10.2')
    foreach ($t in '0.1.0', 'v0.1', 'v0.1.0-beta', 'release-1', 'v01.0.0') { Should-Be '' "$(ConvertFrom-ReleaseTag $t)" $t }
}
Test 'Een nieuwe versie moet hoger zijn dan elke bestaande versietag (0.10.0 is hoger dan 0.9.0)' {
    Should-Be $null (Test-NewerThanTags -Version '0.10.0' -Tags @('v0.9.0', 'v0.2.1', 'oud'))
    Should-Match 'niet hoger dan de hoogste bestaande tag v0\.9\.0' (Test-NewerThanTags -Version '0.9.0' -Tags @('v0.9.0'))
    Should-Match 'v0\.10\.0' (Test-NewerThanTags -Version '0.2.0' -Tags @('v0.10.0'))
    Should-Be $null (Test-NewerThanTags -Version '0.1.0' -Tags @())
}
Test 'Notities: de drie kopjes zijn nodig, en een token of sleutel wordt geweigerd' {
    Should-Count 0 (Test-ReleaseNotes ([System.IO.File]::ReadAllText($notes)))
    Should-Count 0 (Test-ReleaseNotes ([System.IO.File]::ReadAllText((Join-Path $releaseFolder 'notities-voorbeeld.md'))))
    Should-Count 1 (Test-ReleaseNotes '')
    Should-Count 3 (Test-ReleaseNotes 'alleen tekst')
    Should-Count 1 (Test-ReleaseNotes "## Nieuw`n## Getest`n## Niet getest`nghp_NEPNEPNEPNEPNEPNEPNEPNEP1234")
}
Test 'Opruimen (logica): de nieuwste 5 en de versie in productie blijven, andere tags worden niet beoordeeld' {
    $rel = @('v0.1.0', 'v0.2.0', 'v0.3.0', 'v0.4.0', 'v0.5.0', 'v0.6.0', 'v0.7.0', 'v0.10.0', 'proef') | ForEach-Object { [pscustomobject]@{ tagName = $_ } }
    $plan = @(Select-ReleasesToRemove -Releases $rel -InProduction '0.2.0')
    Should-Be 'v0.3.0,v0.1.0' ((@($plan | Where-Object { $_.Action -eq 'Verwijderen' }) | ForEach-Object { $_.Tag }) -join ',')
    Should-Be 'in productie' (@($plan | Where-Object { $_.Tag -eq 'v0.2.0' })[0].Reason)
    Should-Be 'Bewaren' (@($plan | Where-Object { $_.Tag -eq 'v0.10.0' })[0].Action)
    Should-Be 'Bewaren' (@($plan | Where-Object { $_.Tag -eq 'proef' })[0].Action)
    Should-Count 0 @(Select-ReleasesToRemove -Releases @($rel | Select-Object -First 5) -InProduction '0.1.0' | Where-Object { $_.Action -eq 'Verwijderen' })
}

# ------------------------------------------------------------------ a release

Test 'Alles in orde en de versie letterlijk ingetypt: tag op de geteste commit en een release met de zeven bestanden en de notities' {
    $r = New-TestRepo
    $global:FakeAnswer = '0.1.0'
    $run = Run-Release $r
    Should-Be 0 $run.Code $run.Text
    Should-BeTrue $run.Asked 'de versie is gevraagd'
    $head = "$(@(G $r.Repo rev-parse HEAD)[0])".Trim()
    Should-Match "Commit:\s+$head" $run.Text
    Should-Be 'v0.1.0' ((Get-Tags $r).Local -join ',')
    Should-Be 'v0.1.0' ((Get-Tags $r).Origin -join ',')
    Should-Be $head "$(@(G $r.Repo rev-list -n 1 v0.1.0)[0])".Trim()
    $create = @(Get-FakeGhWrites)
    Should-Count 1 $create
    $zipName = "deskslot-0.1.0-$("$(@(G $r.Repo rev-parse --short HEAD)[0])".Trim()).zip"
    Should-Match ('^release create v0\.1\.0 --verify-tag --title DeskSlot 0\.1\.0 --notes-file ' + [regex]::Escape($notes)) $create[0]
    foreach ($f in $zipName, "$zipName.sha256", 'Install-DeskSlot.ps1', 'DeskSlot.Deploy.psm1', 'Configure-AdfsDeskSlot.ps1', 'DeskSlot.Adfs.psm1', 'instellingen.voorbeeld.psd1') { Should-Match ([regex]::Escape((Join-Path $run.Out $f))) $create[0] }
    # Every file in the .sha256 file is a file of the release, and the other way round.
    $named = @([System.IO.File]::ReadAllLines((Join-Path $run.Out "$zipName.sha256")) | ForEach-Object { ($_ -split '\s+', 2)[1] })
    Should-Count 6 $named
    foreach ($n in $named) { Should-Match ([regex]::Escape((Join-Path $run.Out $n))) $create[0] }
}
Test 'De bestanden van een release volgen het .sha256-bestand; zonder de ADFS-scripts stopt het script' {
    $h = 'a' * 64
    $set = Get-ReleaseFileNames -ZipName 'p.zip' -ChecksumLines @("$h  p.zip", "$h  Install-DeskSlot.ps1", "$h  DeskSlot.Deploy.psm1", "$h  Configure-AdfsDeskSlot.ps1", "$h *DeskSlot.Adfs.psm1", "$h  instellingen.voorbeeld.psd1", '')
    Should-Be 'p.zip|p.zip.sha256|Install-DeskSlot.ps1|DeskSlot.Deploy.psm1|Configure-AdfsDeskSlot.ps1|DeskSlot.Adfs.psm1|instellingen.voorbeeld.psd1' ($set.Files -join '|')
    Should-Count 0 $set.Missing; Should-Count 0 $set.Extra; Should-BeTrue $set.HasZip
    $old = Get-ReleaseFileNames -ZipName 'p.zip' -ChecksumLines @("$h  p.zip", "$h  Install-DeskSlot.ps1", "$h  DeskSlot.Deploy.psm1")
    Should-Be 'Configure-AdfsDeskSlot.ps1,DeskSlot.Adfs.psm1,instellingen.voorbeeld.psd1' ($old.Missing -join ',')
    Should-Be 'onbekend.txt' ((Get-ReleaseFileNames -ZipName 'p.zip' -ChecksumLines @("$h  p.zip", "$h  onbekend.txt")).Extra -join ',')
    Should-BeFalse (Get-ReleaseFileNames -ZipName 'p.zip' -ChecksumLines @("$h  ander.zip")).HasZip 'zip niet genoemd'

    $r = New-TestRepo
    $global:FakeAnswer = '0.1.0'
    $env:DESKSLOT_FAKE_PUBLISH = 'noadfs'
    try { $run = Run-Release $r } finally { Remove-Item Env:DESKSLOT_FAKE_PUBLISH }
    Should-Be 1 $run.Code
    Should-Match 'noemt Configure-AdfsDeskSlot\.ps1, DeskSlot\.Adfs\.psm1 niet' $run.Text
    Should-HaveNothingCreated $r $run
}
Test 'Weigert een vuile werkmap, zonder te bouwen of iets te maken' {
    $r = New-TestRepo
    [System.IO.File]::WriteAllText((Join-Path $r.Repo 'los.txt'), 'x')
    $global:FakeAnswer = '0.1.0'
    $run = Run-Release $r
    Should-Be 1 $run.Code
    Should-Match 'MISLUKT\s+werkmap: niet schoon' $run.Text
    Should-BeFalse (Test-Path -LiteralPath $run.Out) 'niets gebouwd'
    Should-BeFalse $run.Asked 'geen bevestiging gevraagd'
    Should-HaveNothingCreated $r $run
}
Test 'Weigert een andere branch dan main' {
    $r = New-TestRepo
    G $r.Repo checkout -q -b proef | Out-Null
    $run = Run-Release $r
    Should-Be 1 $run.Code; Should-Match 'MISLUKT\s+branch: je staat op proef' $run.Text
    Should-HaveNothingCreated $r $run
}
Test 'Weigert main die niet gelijk is aan origin/main' {
    $r = New-TestRepo
    [System.IO.File]::WriteAllText((Join-Path $r.Repo 'nieuw.txt'), 'x'); G $r.Repo add -A | Out-Null; G $r.Repo commit -q -m 'Niet gepusht' | Out-Null
    $run = Run-Release $r
    Should-Be 1 $run.Code; Should-Match 'MISLUKT\s+origin/main: HEAD' $run.Text
    Should-HaveNothingCreated $r $run
}
Test 'Weigert een bestaande tag, ook als alleen de release bestaat, en een lagere versie' {
    $r = New-TestRepo
    G $r.Repo tag v0.1.0 | Out-Null; G $r.Repo push -q origin v0.1.0 | Out-Null
    $run = Run-Release $r
    Should-Be 1 $run.Code; Should-Match 'MISLUKT\s+tag: v0\.1\.0 bestaat al' $run.Text
    Should-Count 0 (Get-FakeGhWrites)
    $r = New-TestRepo
    Add-FakeGhReleases @('v0.1.0')
    $run = Run-Release $r
    Should-Be 1 $run.Code; Should-Match 'MISLUKT\s+tag: v0\.1\.0 bestaat al' $run.Text
    $r = New-TestRepo '0.1.0'
    G $r.Repo tag v0.2.0 | Out-Null; G $r.Repo push -q origin v0.2.0 | Out-Null
    $run = Run-Release $r
    Should-Be 1 $run.Code; Should-Match 'MISLUKT\s+hoger: Versie 0\.1\.0 is niet hoger' $run.Text
}
Test 'Weigert een gh die niet is geïnstalleerd of niet is aangemeld' {
    $r = New-TestRepo
    $run = Run-Release $r @{ Gh = 'gh-bestaat-niet-voor-de-test' }
    Should-Be 1 $run.Code; Should-Match 'MISLUKT\s+gh: gh \(GitHub CLI\) is niet geïnstalleerd.*winget install GitHub\.cli' $run.Text
    $global:FakeGh.LoggedIn = $false
    $run = Run-Release $r
    Should-Be 1 $run.Code; Should-Match 'MISLUKT\s+gh aangemeld: .*gh auth login' $run.Text
    Should-HaveNothingCreated $r $run
}
Test 'Weigert een versie die geen MAJOR.MINOR.PATCH is, en een -Versie die niet in Directory.Build.props staat' {
    $r = New-TestRepo '0.1'
    $run = Run-Release $r
    Should-Be 1 $run.Code; Should-Match 'MISLUKT\s+versie: De versie "0\.1"' $run.Text
    $r = New-TestRepo '0.1.0'
    $run = Run-Release $r @{ Versie = '0.2.0' }
    Should-Be 1 $run.Code; Should-Match 'Directory\.Build\.props zegt 0\.1\.0, je gaf -Versie 0\.2\.0' $run.Text
    Should-HaveNothingCreated $r $run
}
Test 'Weigert zonder notities of met notities zonder de kopjes' {
    $r = New-TestRepo
    $run = Run-Release $r @{ Notities = $null }
    Should-Be 1 $run.Code; Should-Match 'MISLUKT\s+notities: geef het bestand' $run.Text
    $bad = Join-Path $tmp 'slecht.md'; [System.IO.File]::WriteAllText($bad, 'iets')
    $run = Run-Release $r @{ Notities = $bad }
    Should-Be 1 $run.Code; Should-Match 'kopje "## Nieuw"' $run.Text
    Should-HaveNothingCreated $r $run
}
Test 'Zonder de letterlijke versie (bevestiging) geen tag en geen release' {
    foreach ($answer in '', 'ja', 'v0.1.0', '0.1', ' 0.1.0') {
        Reset-FakeGh
        $r = New-TestRepo
        $global:FakeAnswer = $answer
        $run = Run-Release $r
        Should-Be 1 $run.Code "antwoord <$answer>"
        Should-BeTrue $run.Asked 'de versie is gevraagd'
        Should-Match 'Samenvatting' $run.Text
        Should-Match 'Niet bevestigd' $run.Text
        Should-HaveNothingCreated $r $run
    }
}
Test 'Een zip met een geplante database, een mislukte bouw of een ander manifest stopt vóór de bevestiging' {
    foreach ($case in @(@('plant', 'app\.db'), @('fail', 'Het pakket is niet gebouwd'), @('commit', 'manifest in de zip hoort niet bij'))) {
        Reset-FakeGh
        $r = New-TestRepo
        $env:DESKSLOT_FAKE_PUBLISH = $case[0]
        $global:FakeAnswer = '0.1.0'
        $run = Run-Release $r
        Should-Be 1 $run.Code $case[0]
        Should-Match $case[1] $run.Text
        Should-BeFalse $run.Asked "geen bevestiging gevraagd ($($case[0]))"
        Should-HaveNothingCreated $r $run
    }
}
Test '-WhatIf: de controles en de samenvatting, en geen tag, geen release en geen enkel wijzigend gh-commando' {
    $r = New-TestRepo
    $global:FakeAnswer = '0.1.0'
    $run = Run-Release $r @{ WhatIf = $true }
    Should-Be 0 $run.Code $run.Text
    Should-BeFalse $run.Asked 'geen bevestiging gevraagd'
    Should-Match 'GESLAAGD\s+werkmap' $run.Text
    Should-Match 'Samenvatting' $run.Text
    Should-Match 'Install-DeskSlot\.ps1' $run.Text
    Should-Match '\(WhatIf\) Er is geen tag en geen release gemaakt' $run.Text
    Should-HaveNothingCreated $r $run
    Should-BeTrue (@($global:FakeGh.Calls | Where-Object { $_ -eq 'auth status' }).Count -gt 0) 'wel gh auth status gelezen'
    # also with a failing check: everything shown, nothing created, exit 1
    G $r.Repo checkout -q -b proef | Out-Null
    $run = Run-Release $r @{ WhatIf = $true }
    Should-Be 1 $run.Code
    Should-Match 'zonder -WhatIf zou het script hier stoppen' $run.Text
    Should-Match 'Samenvatting' $run.Text
    Should-HaveNothingCreated $r $run
}

# ------------------------------------------------------------------ clean-up

Test 'Opruimen: toont de lijst en verwijdert niets zonder de letterlijke bevestiging' {
    $r = New-TestRepo
    Add-FakeGhReleases @('v0.1.0', 'v0.2.0', 'v0.3.0', 'v0.4.0', 'v0.5.0', 'v0.6.0', 'v0.7.0', 'v0.8.0')
    foreach ($answer in '', 'ja', 'verwijderen') {
        $global:FakeAnswer = $answer
        $run = Run-Release $r @{ Opruimen = $true; InProductie = '0.2.0' }
        Should-Be 1 $run.Code $answer
        Should-Match 'Verwijderen\s+v0\.3\.0' $run.Text
        Should-Match 'Verwijderen\s+v0\.1\.0' $run.Text
        Should-Match 'Bewaren\s+v0\.2\.0\s+in productie' $run.Text
        Should-Count 0 (Get-FakeGhWrites)
        Should-Count 8 @($global:FakeGh.Releases)
    }
}
Test 'Opruimen met bevestiging: alleen oud en niet in productie, de nieuwste 5 en de versie in productie blijven, de tags ook' {
    $r = New-TestRepo
    Add-FakeGhReleases @('v0.1.0', 'v0.2.0', 'v0.3.0', 'v0.4.0', 'v0.5.0', 'v0.6.0', 'v0.7.0', 'v0.8.0')
    $global:FakeAnswer = 'VERWIJDEREN'
    $run = Run-Release $r @{ Opruimen = $true; InProductie = '0.2.0' }
    Should-Be 0 $run.Code $run.Text
    Should-Be 'release delete v0.3.0 --yes,release delete v0.1.0 --yes' ((Get-FakeGhWrites) -join ',')
    Should-Be 'v0.2.0,v0.4.0,v0.5.0,v0.6.0,v0.7.0,v0.8.0' ((@($global:FakeGh.Releases) | ForEach-Object { $_.tagName }) -join ',')
    Should-BeFalse ((@($global:FakeGh.Calls) -join ' ') -match 'cleanup-tag') 'nooit --cleanup-tag'
}
Test 'Opruimen met -WhatIf of zonder -InProductie verwijdert niets' {
    $r = New-TestRepo
    Add-FakeGhReleases @('v0.1.0', 'v0.2.0', 'v0.3.0', 'v0.4.0', 'v0.5.0', 'v0.6.0', 'v0.7.0')
    $global:FakeAnswer = 'VERWIJDEREN'
    $run = Run-Release $r @{ Opruimen = $true; InProductie = '0.7.0'; WhatIf = $true }
    Should-Be 0 $run.Code; Should-Match '\(WhatIf\) zou deze releases verwijderen: v0\.2\.0, v0\.1\.0' $run.Text
    Should-BeFalse $run.Asked 'geen bevestiging gevraagd'
    Should-Count 0 (Get-FakeGhWrites)
    foreach ($bad in @(@{ Opruimen = $true; InProductie = $null }, @{ Opruimen = $true; InProductie = 'v0.1' })) {
        $run = Run-Release $r $bad
        Should-Be 1 $run.Code; Should-Match '-InProductie' $run.Text
    }
    Should-Count 0 (Get-FakeGhWrites)
}

# ------------------------------------------------------------------ the scripts themselves

Test 'Het releasescript vraagt of bewaart nooit een token, en roept gh alleen op twee gemarkeerde plaatsen wijzigend aan' {
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($script, [ref]$null, [ref]$null)
    foreach ($n in @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })) { Should-BeFalse ($n -match '(?i)token|secret|password|wachtwoord|credential') $n }
    $text = [System.IO.File]::ReadAllText($script)
    Should-BeFalse ($text -match "'auth', '(login|token|refresh)'|GH_TOKEN|GITHUB_TOKEN") 'geen token of aanmelden in het script'
    Should-Count 1 @([regex]::Matches($text, "@\('release', 'create'"))
    Should-Count 1 @([regex]::Matches($text, "@\('release', 'delete'"))
    Should-Count 2 @([regex]::Matches($text, '>>> CHANGING CALL'))
    Should-BeFalse ($text -match 'cleanup-tag') 'nooit een tag verwijderen'
}
Test 'De scripts in tools\Release zijn geldig in Windows PowerShell 5.1' {
    foreach ($f in @(Get-ChildItem -LiteralPath $releaseFolder -Recurse -File | Where-Object { $_.Extension -eq '.ps1' -or $_.Extension -eq '.psm1' })) {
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
