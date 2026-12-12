<#
    Tests for the pure logic of the deployment scripts (DeskSlot.Deploy.psm1) and a parse check of the scripts,
    in Windows PowerShell 5.1 (the PowerShell of Windows Server). No Pester needed: a small runner below.
    Run by dotnet test (tests/DeskSlot.Tests/DeployScriptTests.cs), one xUnit test per "Test '<name>'".
    By hand:  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Deploy\tests\Deploy.Tests.ps1
    Neutral example values only (voorbeeld.nl, 192.0.2.0/24, VOORBEELD\...).
#>
param([string]$ResultFile)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$deploy = Split-Path $PSScriptRoot -Parent
Import-Module (Join-Path $deploy 'DeskSlot.Deploy.psm1') -Force

$script:Results = New-Object System.Collections.Generic.List[object]
function Test([string]$Name, [scriptblock]$Body) {
    try { & $Body; $script:Results.Add([pscustomobject]@{ name = $Name; ok = $true; message = '' }) }
    catch { $script:Results.Add([pscustomobject]@{ name = $Name; ok = $false; message = "$($_.Exception.Message) (regel $($_.InvocationInfo.ScriptLineNumber))" }) }
}
function Should-Be($Expected, $Actual) { if (-not ("$Expected" -ceq "$Actual")) { throw "verwacht <$Expected>, gevonden <$Actual>" } }
function Should-BeTrue($Value, [string]$What = '') { if (-not $Value) { throw "verwacht waar: $What" } }
function Should-BeFalse($Value, [string]$What = '') { if ($Value) { throw "verwacht onwaar: $What" } }
function Should-Match([string]$Pattern, $Actual) { if (-not ("$Actual" -match $Pattern)) { throw "<$Actual> past niet bij /$Pattern/" } }
function Should-Count([int]$Expected, $Items) { $n = 0; if ($null -ne $Items) { $n = @($Items).Count }; if ($n -ne $Expected) { throw "verwacht $Expected, gevonden ${n}: $(@($Items) -join ' | ')" } }

$now = [datetime]'2026-10-22T10:00:00'
function Cert([string[]]$Names, [int]$Days = 365, [bool]$Key = $true, [string[]]$Ekus = @('1.3.6.1.5.5.7.3.1')) {
    [pscustomobject]@{ Subject = "CN=$($Names[0])"; DnsNames = $Names; NotBefore = $now.AddDays(-10); NotAfter = $now.AddDays($Days); HasPrivateKey = $Key; Ekus = $Ekus }
}
$layout = Resolve-DeployLayout -ProgramFolder 'D:\DeskSlot\app' -DataFolder '' -LogFolder ''
function Model { Get-ExpectedRights -Layout $layout -PoolAccount 'IIS AppPool\DeskSlot' }
function DataModel { @(Model)[1] }

# ------------------------------------------------------------------ operating system and runtime

Test 'Windows Server 2022 en 2025 zijn toegestaan' {
    Should-BeTrue (Test-SupportedOs -ProductType 3 -Build 20348).Ok
    Should-BeTrue (Test-SupportedOs -ProductType 3 -Build 26100).Ok
}
Test 'Windows Server 2019 is te oud' { $r = Test-SupportedOs -ProductType 3 -Build 17763; Should-BeFalse $r.Ok; Should-Match '2022' $r.Message }
Test 'Een domeincontroller wordt geweigerd' { Should-BeFalse (Test-SupportedOs -ProductType 2 -Build 26100).Ok }
Test 'Windows 11 alleen met AllowClientWindows' {
    Should-BeFalse (Test-SupportedOs -ProductType 1 -Build 26200).Ok
    Should-BeTrue (Test-SupportedOs -ProductType 1 -Build 26200 -AllowClient).Ok
}

$runtimes = @(
    'Microsoft.AspNetCore.App 9.0.10 [C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App]',
    'Microsoft.AspNetCore.App 10.0.12 [C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App]',
    'Microsoft.NETCore.App 9.0.10 [C:\Program Files\dotnet\shared\Microsoft.NETCore.App]',
    'Microsoft.NETCore.App 10.0.12 [C:\Program Files\dotnet\shared\Microsoft.NETCore.App]'
)
Test 'Hosting Bundle met dezelfde of nieuwere patchversie is goed' {
    Should-BeTrue (Test-HostingRuntime -ListRuntimes $runtimes -Minimum '10.0.12').Ok
    Should-BeTrue (Test-HostingRuntime -ListRuntimes $runtimes -Minimum '10.0.3').Ok
}
Test 'Hosting Bundle ouder dan de geteste versie wordt geweigerd' {
    $r = Test-HostingRuntime -ListRuntimes $runtimes -Minimum '10.0.13'
    Should-BeFalse $r.Ok; Should-Match '10\.0\.13' $r.Message
}
Test 'Pakket getest met 10.0.14 op een server met 10.0.12: een duidelijke melding met het installatiebestand' {
    $r = Test-HostingRuntime -ListRuntimes $runtimes -Minimum '10.0.14'
    Should-BeFalse $r.Ok
    Should-BeTrue ($r.Message.Contains('Microsoft.AspNetCore.App 10.0.12 is ouder dan de versie waarmee de app is getest (10.0.14)')) $r.Message
    Should-BeTrue ($r.Message.Contains('Hosting Bundle 10.0.14 of nieuwer (het offline installatiebestand dotnet-hosting-10.0.14-win.exe)')) $r.Message
    Should-Match 'er is nog niets gewijzigd' $r.Message
}
Test 'Zonder ASP.NET Core 10 geen installatie, ook niet met alleen 9.0' {
    $r = Test-HostingRuntime -ListRuntimes @($runtimes[0], $runtimes[2], $runtimes[3]) -Minimum '10.0.0'
    Should-BeFalse $r.Ok; Should-Match 'Microsoft\.AspNetCore\.App' $r.Message
    Should-BeFalse (Test-HostingRuntime -ListRuntimes @($runtimes[1]) -Minimum '10.0.0').Ok   # NETCore.App missing
}
Test 'Een previewversie telt als haar basisversie' {
    Should-Be '10.0.0' (ConvertTo-PlainVersion '10.0.0-rc.2.25502.107')
    $null = Get-HighestRuntime -ListRuntimes @('Microsoft.AspNetCore.App 10.0.0-rc.2.25502.107 [x]') -Framework 'Microsoft.AspNetCore.App'
}

# ------------------------------------------------------------------ host name and certificate

Test 'Hostnaam: geldig, kleine letters, punt aan het eind weg' {
    $r = Test-HostName 'DeskSlot.Voorbeeld.nl.'
    Should-BeTrue $r.Ok; Should-Be 'deskslot.voorbeeld.nl' $r.Message
}
Test 'Hostnaam: geen IP-adres, geen naam zonder domein, geen vreemde tekens' {
    Should-BeFalse (Test-HostName '192.0.2.10').Ok
    Should-BeFalse (Test-HostName '2001:db8::1').Ok
    Should-BeFalse (Test-HostName 'deskslot').Ok
    Should-BeFalse (Test-HostName 'service_plein.voorbeeld.nl').Ok
    Should-BeFalse (Test-HostName '-deskslot.voorbeeld.nl').Ok
    Should-BeFalse (Test-HostName '').Ok
}
Test 'Certificaatnaam: exact of één niveau jokerteken' {
    Should-BeTrue (Test-HostMatchesName 'deskslot.voorbeeld.nl' 'DeskSlot.voorbeeld.nl')
    Should-BeTrue (Test-HostMatchesName 'deskslot.voorbeeld.nl' '*.voorbeeld.nl')
    Should-BeFalse (Test-HostMatchesName 'a.deskslot.voorbeeld.nl' '*.voorbeeld.nl')
    Should-BeFalse (Test-HostMatchesName 'voorbeeld.nl' '*.voorbeeld.nl')
    Should-BeFalse (Test-HostMatchesName 'deskslot.voorbeeld.nl' 'andere.voorbeeld.nl')
}
Test 'Een goed certificaat heeft geen problemen' {
    $r = Test-CertificateChoice -Certificate (Cert @('deskslot.voorbeeld.nl')) -HostName 'deskslot.voorbeeld.nl' -Now $now
    Should-Count 0 $r.Problems; Should-Count 0 $r.Warnings
}
Test 'Certificaat zonder sleutel, verlopen, voor een andere naam of zonder serververificatie wordt geweigerd' {
    Should-Count 1 (Test-CertificateChoice -Certificate (Cert @('deskslot.voorbeeld.nl') -Key $false) -HostName 'deskslot.voorbeeld.nl' -Now $now).Problems
    Should-Count 1 (Test-CertificateChoice -Certificate (Cert @('deskslot.voorbeeld.nl') -Days -1) -HostName 'deskslot.voorbeeld.nl' -Now $now).Problems
    $wrong = Test-CertificateChoice -Certificate (Cert @('andere.voorbeeld.nl')) -HostName 'deskslot.voorbeeld.nl' -Now $now
    Should-Count 1 $wrong.Problems; Should-Match 'andere\.voorbeeld\.nl' $wrong.Problems[0]
    Should-Count 1 (Test-CertificateChoice -Certificate (Cert @('deskslot.voorbeeld.nl') -Ekus @('1.3.6.1.5.5.7.3.2')) -HostName 'deskslot.voorbeeld.nl' -Now $now).Problems
}
Test 'Certificaat zonder EKU-lijst mag; bijna verlopen is een waarschuwing' {
    Should-Count 0 (Test-CertificateChoice -Certificate (Cert @('deskslot.voorbeeld.nl') -Ekus @()) -HostName 'deskslot.voorbeeld.nl' -Now $now).Problems
    $soon = Test-CertificateChoice -Certificate (Cert @('deskslot.voorbeeld.nl') -Days 10) -HostName 'deskslot.voorbeeld.nl' -Now $now
    Should-Count 0 $soon.Problems; Should-Count 1 $soon.Warnings
}

# ------------------------------------------------------------------ identity

Test 'Identiteit: standaard, gMSA en domeinaccount' {
    Should-Be 'ApplicationPoolIdentity' (Get-PoolIdentityKind 'applicationpoolidentity').Kind
    Should-Be 'Gmsa' (Get-PoolIdentityKind 'VOORBEELD\svc-deskslot$').Kind
    Should-Be 'DomainAccount' (Get-PoolIdentityKind 'VOORBEELD\svc-deskslot').Kind
}
Test 'Identiteit: geen systeem- of beheeraccount en geen losse naam' {
    foreach ($bad in 'LocalSystem', 'NT AUTHORITY\SYSTEM', 'NetworkService', 'VOORBEELD\Administrator', 'svc-deskslot', 'VOORBEELD\a\b', '') {
        Should-Be 'Invalid' (Get-PoolIdentityKind $bad).Kind
    }
}
Test 'Het account met de mapsrechten volgt de identiteit' {
    Should-Be 'IIS AppPool\DeskSlot' (Get-PoolAccountName 'DeskSlot' (Get-PoolIdentityKind 'ApplicationPoolIdentity'))
    Should-Be 'VOORBEELD\svc-deskslot$' (Get-PoolAccountName 'DeskSlot' (Get-PoolIdentityKind 'VOORBEELD\svc-deskslot$'))
}

# ------------------------------------------------------------------ folders and settings

Test 'Mappen: alleen een volledig pad op een lokale schijf, niet de hoofdmap, niet in Windows of een profiel' {
    Should-BeTrue (Test-FolderPath 'D:\DeskSlot\app' 'programmamap' -WindowsFolder 'C:\Windows').Ok
    foreach ($bad in '\\server\share\app', 'app', 'D:\', 'C:\Windows\DeskSlot', 'C:\Users\beheerder\app', 'D:\Service*plein') {
        Should-BeFalse (Test-FolderPath $bad 'programmamap' -WindowsFolder 'C:\Windows').Ok $bad
    }
}
Test 'Indeling zonder aparte datamap: data, backup, keys en logs in de programmamap' {
    Should-BeTrue $layout.Ok
    Should-Be 'D:\DeskSlot\app\data\app.db' $layout.Database
    Should-Be 'D:\DeskSlot\app\data\keys' $layout.Keys
    Should-Be 'D:\DeskSlot\app\data\backup' $layout.Backup
    Should-Be 'D:\DeskSlot\app\logs' $layout.Logs
    Should-Be 'D:\DeskSlot\app-vorige' $layout.Previous
    Should-BeFalse $layout.SeparateData
}
Test 'Indeling met aparte datamap en eigen logmap' {
    $l = Resolve-DeployLayout -ProgramFolder 'D:\DeskSlot\app' -DataFolder 'E:\DeskSlot\data\' -LogFolder 'E:\DeskSlot\logs'
    Should-BeTrue $l.Ok; Should-BeTrue $l.SeparateData
    Should-Be 'E:\DeskSlot\data\app.db' $l.Database
    Should-Be 'E:\DeskSlot\data\keys' $l.Keys
    Should-Be 'E:\DeskSlot\logs' $l.Logs
}
Test 'De datamap mag niet de programmamap zijn of de programmamap bevatten' {
    Should-BeFalse (Resolve-DeployLayout -ProgramFolder 'D:\DeskSlot\app' -DataFolder 'D:\DeskSlot\app').Ok
    Should-BeFalse (Resolve-DeployLayout -ProgramFolder 'D:\DeskSlot\app' -DataFolder 'D:\DeskSlot').Ok
}
Test 'appsettings.Production.json bevat alleen het absolute databasepad en is terug te lezen' {
    $json = New-ProductionSettings 'E:\DeskSlot\data\app.db'
    Should-Be 'E:\DeskSlot\data\app.db' (Get-ProductionDatabasePath $json)
    $o = $json | ConvertFrom-Json
    Should-Count 1 @($o.PSObject.Properties)
    Should-Be $null (Get-ProductionDatabasePath '{ "Logging": {} }')
    Should-Be $null (Get-ProductionDatabasePath 'geen json')
}
Test 'De kopie vóór een update heeft een eigen naam naast die van de migratiekopie' {
    Should-Be 'app-before-update-20261022-100000.db' (Get-UpdateBackupName $now)
}

# ------------------------------------------------------------------ IP ranges

Test 'IP-ranges van het beheernetwerk: één of meer, IPv4 en IPv6' {
    Should-Be '192.0.2.0/24' (Test-AdminRanges '192.0.2.0/24').Message
    Should-Be '192.0.2.0/24,198.51.100.10,2001:db8::/32' (Test-AdminRanges '192.0.2.0/24, 198.51.100.10;2001:db8::/32').Message
}
Test 'Geen IP-beperking (0.0.0.0) of een lege waarde wordt nooit ingesteld' {
    foreach ($bad in '0.0.0.0', '0.0.0.0/0', '192.0.2.0/24,0.0.0.0', '', ' , ') { Should-BeFalse (Test-AdminRanges $bad).Ok $bad }
}
Test 'Ongeldige ranges worden geweigerd' {
    foreach ($bad in '192.0.2.0/33', '192.0.2', '2001:db8::/129', 'deskslot.voorbeeld.nl', '192.0.2.0/24/8') { Should-BeFalse (Test-AdminRanges $bad).Ok $bad }
}

# ------------------------------------------------------------------ rights model and icacls

Test 'Rechtenmodel: Administrators en SYSTEM volledig, de app pool lezen op het programma en wijzigen op data en logs' {
    $m = @(Model)
    Should-Count 3 $m
    Should-Be 'D:\DeskSlot\app' $m[0].Path; Should-Be 'RX' (@($m[0].Entries)[2].Rights)
    Should-Be 'D:\DeskSlot\app\data' $m[1].Path; Should-Be 'M' (@($m[1].Entries)[2].Rights); Should-BeTrue $m[1].CheckChildren
    Should-Be 'D:\DeskSlot\app\logs' $m[2].Path; Should-Be 'M' (@($m[2].Entries)[2].Rights)
    foreach ($f in $m) {
        Should-Count 3 $f.Entries
        Should-Be 'F' (@($f.Entries)[0].Rights); Should-Be 'S-1-5-32-544' (@($f.Entries)[0].Sid)
        Should-Be 'F' (@($f.Entries)[1].Rights); Should-Be 'S-1-5-18' (@($f.Entries)[1].Sid)
    }
}

$good = @(
    'D:\DeskSlot\app\data IIS APPPOOL\DeskSlot:(OI)(CI)(M)',
    '                         BUILTIN\Administrators:(OI)(CI)(F)',
    '                         NT AUTHORITY\SYSTEM:(OI)(CI)(F)',
    '',
    'Successfully processed 1 files; Failed processing 0 files'
)
Test 'icacls-uitvoer lezen: account, rechten en overerving' {
    $e = @(ConvertFrom-IcaclsOutput -Lines $good -Path 'D:\DeskSlot\app\data')
    Should-Count 3 $e
    Should-Be 'IIS APPPOOL\DeskSlot' $e[0].Account; Should-Be 'M' $e[0].Rights
    Should-BeFalse $e[0].Inherited; Should-BeTrue $e[0].ThisFolder; Should-BeTrue $e[0].Children
}
Test 'icacls-uitvoer met spaties in het pad en een overgeërfde weigerregel' {
    $lines = @('D:\Service plein\data Iemand Anders:(I)(DENY)(W)', '                      BUILTIN\Users:(I)(OI)(CI)(RX)')
    $e = @(ConvertFrom-IcaclsOutput -Lines $lines -Path 'D:\Service plein\data')
    Should-Count 2 $e
    Should-Be 'Iemand Anders' $e[0].Account; Should-BeTrue $e[0].Deny; Should-BeTrue $e[0].Inherited; Should-Be 'W' $e[0].Rights
    Should-Be 'RX' $e[1].Rights
}
Test 'De strenge datamap volgens het model geeft geen problemen' {
    Should-Count 0 (Compare-FolderRights -Entries (ConvertFrom-IcaclsOutput -Lines $good -Path 'D:\DeskSlot\app\data') -Expected (DataModel))
}
Test 'Een gesplitste regel (M) plus (OI)(CI)(IO)(M) betekent hetzelfde' {
    $split = @('D:\DeskSlot\app\data IIS APPPOOL\DeskSlot:(M)', '  IIS APPPOOL\DeskSlot:(OI)(CI)(IO)(M)',
        '  BUILTIN\Administrators:(OI)(CI)(F)', '  NT AUTHORITY\SYSTEM:(OI)(CI)(F)')
    Should-Count 0 (Compare-FolderRights -Entries (ConvertFrom-IcaclsOutput -Lines $split -Path 'D:\DeskSlot\app\data') -Expected (DataModel))
}
Test 'Overerving, Users, een persoonlijk account of een weigerregel op de datamap worden gemeld' {
    $bad = @('D:\DeskSlot\app\data IIS APPPOOL\DeskSlot:(OI)(CI)(M)', '  BUILTIN\Administrators:(OI)(CI)(F)',
        '  NT AUTHORITY\SYSTEM:(OI)(CI)(F)', '  BUILTIN\Users:(I)(OI)(CI)(RX)', '  VOORBEELD\beheerder:(OI)(CI)(F)', '  Everyone:(DENY)(D)')
    $p = @(Compare-FolderRights -Entries (ConvertFrom-IcaclsOutput -Lines $bad -Path 'D:\DeskSlot\app\data') -Expected (DataModel))
    Should-Count 3 $p
    Should-Match 'bovenliggende map' $p[0]
    Should-Match 'weigerregel voor Everyone' $p[1]
    Should-Match 'VOORBEELD\\beheerder' $p[2]
}
Test 'Ontbrekende app pool of te veel rechten voor de app pool worden gemeld' {
    $noPool = @('D:\DeskSlot\app\data BUILTIN\Administrators:(OI)(CI)(F)', '  NT AUTHORITY\SYSTEM:(OI)(CI)(F)')
    $p = @(Compare-FolderRights -Entries (ConvertFrom-IcaclsOutput -Lines $noPool -Path 'D:\DeskSlot\app\data') -Expected (DataModel))
    Should-Count 1 $p; Should-Match 'moet M hebben' $p[0]
    $tooMuch = @('D:\DeskSlot\app\data IIS APPPOOL\DeskSlot:(OI)(CI)(F)', '  BUILTIN\Administrators:(OI)(CI)(F)', '  NT AUTHORITY\SYSTEM:(OI)(CI)(F)')
    $p = @(Compare-FolderRights -Entries (ConvertFrom-IcaclsOutput -Lines $tooMuch -Path 'D:\DeskSlot\app\data') -Expected (DataModel))
    Should-Count 1 $p; Should-Match 'in plaats van \(OI\)\(CI\)\(M\)' $p[0]
    $onlyFolder = @('D:\DeskSlot\app\data IIS APPPOOL\DeskSlot:(M)', '  BUILTIN\Administrators:(OI)(CI)(F)', '  NT AUTHORITY\SYSTEM:(OI)(CI)(F)')
    Should-Count 1 (Compare-FolderRights -Entries (ConvertFrom-IcaclsOutput -Lines $onlyFolder -Path 'D:\DeskSlot\app\data') -Expected (DataModel))
}
Test 'Namen in een andere Windows-taal worden vergeleken met de namen die de server zelf geeft' {
    $m = @(Get-ExpectedRights -Layout $layout -PoolAccount 'IIS AppPool\DeskSlot' -AdministratorsName 'BUILTIN\Administrators' -SystemName 'NT INSTANTIE\SYSTEM')[1]
    $nl = @('D:\DeskSlot\app\data IIS APPPOOL\DeskSlot:(OI)(CI)(M)', '  BUILTIN\Administrators:(OI)(CI)(F)', '  NT INSTANTIE\SYSTEM:(OI)(CI)(F)')
    Should-Count 0 (Compare-FolderRights -Entries (ConvertFrom-IcaclsOutput -Lines $nl -Path 'D:\DeskSlot\app\data') -Expected $m)
}
Test 'icacls-opdracht: overerving weg, rechten vervangen, Administrators en SYSTEM als SID' {
    $a = @(Get-IcaclsGrantArguments (DataModel))
    Should-Be 'D:\DeskSlot\app\data /inheritance:r /grant:r *S-1-5-32-544:(OI)(CI)F /grant:r *S-1-5-18:(OI)(CI)F /grant:r IIS AppPool\DeskSlot:(OI)(CI)M /q' ($a -join ' ')
}

# ------------------------------------------------------------------ checksum, manifest, package

$hash = ('AB' * 32)
Test 'Controlesom lezen in de gebruikelijke vormen' {
    Should-Be $hash (Get-ChecksumFromFile -Lines @("$($hash.ToLower())  deskslot-1.zip") -FileName 'deskslot-1.zip')
    Should-Be $hash (Get-ChecksumFromFile -Lines @('', "$hash *deskslot-1.zip", "$('CD' * 32)  Install-DeskSlot.ps1") -FileName 'DESKSLOT-1.zip')
    Should-Be $null (Get-ChecksumFromFile -Lines @("$hash  ander.zip") -FileName 'deskslot-1.zip')
    Should-Be "$($hash.ToLower())  deskslot-1.zip" (Format-ChecksumLine $hash 'deskslot-1.zip')
}
Test 'Een afwijkende of ontbrekende controlesom stopt de installatie' {
    Should-BeTrue (Test-Checksum -Expected $hash.ToLower() -Actual $hash -FileName 'x.zip').Ok
    $r = Test-Checksum -Expected $hash -Actual ('CD' * 32) -FileName 'x.zip'
    Should-BeFalse $r.Ok; Should-Match 'niets gewijzigd' $r.Message
    Should-BeFalse (Test-Checksum -Expected $null -Actual $hash -FileName 'x.zip').Ok
}
Test 'Manifest: aanmaken, als JSON bewaren en weer controleren' {
    $m = New-PackageManifest -Version '2026.10.22-abc1234' -Commit ('a' * 40) -CommitDate '2026-10-22T09:00:00+02:00' -Built $now `
        -TargetRuntime '10.0.0' -TestedRuntime '10.0.12' -PdfLibrary 'PDFsharp-MigraDoc 6.2.4' -FileCount 120
    $back = ($m | ConvertTo-Json -Depth 4) | ConvertFrom-Json
    Should-Count 0 (Test-PackageManifest $back)
    Should-Be '10.0.12' $back.runtime.tested
    Should-Be 'PDFsharp-MigraDoc 6.2.4' $back.pdfLibrary
    Should-Match '^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$' $back.built
}
Test 'Manifest: de meegeleverde ADFS-scripts staan erin' {
    $m = New-PackageManifest -Version '1' -Commit 'a' -CommitDate 'x' -Built $now -TargetRuntime '10.0.0' -TestedRuntime '10.0.12' -PdfLibrary 'p' -FileCount 1 `
        -Tools @('tools/Adfs/Configure-AdfsDeskSlot.ps1', 'tools/Adfs/DeskSlot.Adfs.psm1')
    $back = ($m | ConvertTo-Json -Depth 4) | ConvertFrom-Json
    Should-Be 'tools/Adfs/Configure-AdfsDeskSlot.ps1,tools/Adfs/DeskSlot.Adfs.psm1' (@($back.tools) -join ',')
    Should-Count 0 (Test-PackageManifest $back)
}
Test 'Manifest zonder versie of van een ander product wordt geweigerd' {
    Should-Count 1 (Test-PackageManifest $null)
    $o = '{"product":"Iets anders","version":"1","commit":"a","built":"x","runtime":{"tested":"10.0.12"},"pdfLibrary":"p"}' | ConvertFrom-Json
    Should-Count 1 (Test-PackageManifest $o)
    $o = '{"product":"DeskSlot","commit":"a","built":"x","runtime":{"tested":"geen"},"pdfLibrary":"p"}' | ConvertFrom-Json
    Should-Count 2 (Test-PackageManifest $o)
}
$complete = @('DeskSlot.Web.exe', 'DeskSlot.Web.dll', 'DeskSlot.Web.runtimeconfig.json', 'web.config', 'appsettings.json',
    'e_sqlite3.dll', 'wwwroot\index.html', 'wwwroot\admin\index.html', 'wwwroot\lib\quill\quill.js', 'licenses\LICENSE-LiberationSans.txt', 'manifest.json')
Test 'Een complete publicatie' { Should-Count 0 (Test-PackageFiles -RelativePaths $complete -RequireManifest) }
Test 'Zonder licenties, Quill of web.config is de publicatie niet compleet' {
    $p = @(Test-PackageFiles -RelativePaths @($complete | Where-Object { $_ -notmatch 'licenses|quill|web\.config' }) -RequireManifest)
    Should-Count 3 $p
    Should-Match 'LICENSE-LiberationSans' ($p -join ' ')
}
Test 'Een database, sleutels of instellingen van een omgeving horen niet in het pakket' {
    $p = @(Test-PackageFiles -RelativePaths ($complete + @('data\app.db', 'keys\key-1.xml', 'appsettings.Production.json')) -RequireManifest)
    Should-Count 3 $p
}

# ------------------------------------------------------------------ version, package name and a clean zip

Test 'Versie: alleen MAJOR.MINOR.PATCH wordt geaccepteerd' {
    foreach ($ok in '0.1.0', '1.0.0', '0.10.2', '12.345.6789') { Should-BeTrue (Test-SemanticVersion $ok) $ok }
    foreach ($bad in '', '0.1', '1', 'v0.1.0', '01.1.0', '0.01.0', '0.1.0-beta', '0.1.0+abc', '0.1.0.1234', ' 0.1.0', "0.1.0`n", 'a.b.c') { Should-BeFalse (Test-SemanticVersion $bad) "<$bad>" }
}
Test 'Versie: Get-ProjectVersion leest Directory.Build.props en weigert een ontbrekende, dubbele of ongeldige versie' {
    Should-Be '0.4.2' (Get-ProjectVersion '<Project><PropertyGroup><Version>0.4.2</Version><X>1</X></PropertyGroup></Project>')
    foreach ($bad in @('<Project><PropertyGroup><Version>0.4</Version></PropertyGroup></Project>', '<Project><PropertyGroup><Version>v0.4.2</Version></PropertyGroup></Project>')) {
        $err = $null; try { Get-ProjectVersion $bad | Out-Null } catch { $err = "$($_.Exception.Message)" }
        Should-Match 'geen MAJOR\.MINOR\.PATCH' $err
    }
    foreach ($bad in @('<Project><PropertyGroup></PropertyGroup></Project>', '<Project><PropertyGroup><Version>0.1.0</Version></PropertyGroup><PropertyGroup><Version>0.2.0</Version></PropertyGroup></Project>')) {
        $err = $null; try { Get-ProjectVersion $bad | Out-Null } catch { $err = "$($_.Exception.Message)" }
        Should-Match 'niet precies één <Version>' $err
    }
}
Test 'Versie: Directory.Build.props van de repository heeft een geldige versie' {
    $props = [System.IO.File]::ReadAllText((Join-Path (Split-Path (Split-Path $deploy -Parent) -Parent) 'Directory.Build.props'))
    Should-BeTrue (Test-SemanticVersion (Get-ProjectVersion $props)) 'versie'
}
Test 'Pakketnaam: versie en korte commit, en het publicatiescript gebruikt de versie uit Directory.Build.props' {
    Should-Be 'deskslot-0.1.0-abc1234' (Get-PackageName -Version '0.1.0' -ShortCommit 'abc1234')
    $publish = [System.IO.File]::ReadAllText((Join-Path $deploy 'Publish-DeskSlot.ps1'))
    Should-Match 'Get-ProjectVersion -PropsText' $publish
    Should-Match '\$name = Get-PackageName -Version \$version -ShortCommit \$short' $publish
    Should-Match '"\$name\.zip"' $publish
    Should-Match 'Test-PackageZip -ZipPath \$zip' $publish
    Should-BeFalse ($publish -match "yyyy\.MM\.dd") 'geen datum meer als versie'
}
Test 'Testuitslag: een map met datum en tijd naast het pakket, en de eindregel noemt hem' {
    $folder = Get-TestResultsFolder -OutputFolder 'C:\Uitvoer' -Now ([datetime]'2026-12-12 09:05:07')
    Should-Be 'C:\Uitvoer\testuitslag-20261212-090507' $folder
    Should-Match ([regex]::Escape($folder)) (Get-TestFailedText -TestResults $folder)
    $publish = [System.IO.File]::ReadAllText((Join-Path $deploy 'Publish-DeskSlot.ps1'))
    Should-Match ([regex]::Escape("'--logger', 'trx', '--results-directory', `$testResults")) $publish
    Should-Match ([regex]::Escape('Fail (Get-TestFailedText -TestResults $testResults)')) $publish
}
Test 'Manifest: de versie en de pakketnaam staan erin' {
    $m = New-PackageManifest -Version '0.1.0' -Commit ('a' * 40) -CommitDate 'x' -Built $now -TargetRuntime '10.0.0' -TestedRuntime '10.0.12' -PdfLibrary 'p' -FileCount 1 -Package 'deskslot-0.1.0-aaaaaaa'
    $back = ($m | ConvertTo-Json -Depth 4) | ConvertFrom-Json
    Should-Be '0.1.0' $back.version
    Should-Be 'deskslot-0.1.0-aaaaaaa' $back.package
    Should-Be ('a' * 40) $back.commit
    Should-Count 0 (Test-PackageManifest $back)
}

$zipTmp = Join-Path ([System.IO.Path]::GetTempPath()) ('deskslot-ziptest-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $zipTmp | Out-Null
function New-ZipWith([hashtable]$Extra = @{}) {
    # A zip with the files of a complete publication (as in a real package) plus $Extra (path = content).
    Add-Type -AssemblyName System.IO.Compression
    $zip = Join-Path $zipTmp ([guid]::NewGuid().ToString('N') + '.zip')
    $files = [ordered]@{}
    foreach ($f in $complete) { $files[$f] = 'x' }
    $files['appsettings.json'] = '{ "ConnectionStrings": { "Default": "Data Source=data/app.db" }, "Oidc": { "ClientSecret": "" } }'
    $files['tools\Adfs\DeskSlot.Adfs.psm1'] = [System.IO.File]::ReadAllText((Join-Path (Split-Path (Split-Path $deploy -Parent) -Parent) 'tools\Adfs\DeskSlot.Adfs.psm1'))
    foreach ($k in $Extra.Keys) { $files[$k] = $Extra[$k] }
    $stream = [System.IO.File]::Create($zip)
    $archive = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($k in $files.Keys) {
            $w = New-Object System.IO.StreamWriter($archive.CreateEntry($k.Replace('\', '/')).Open())
            try { $w.Write($files[$k]) } finally { $w.Dispose() }
        }
    }
    finally { $archive.Dispose(); $stream.Dispose() }
    return $zip
}
Test 'Zip: een schone zip heeft geen problemen' { Should-Count 0 (Test-PackageZip (New-ZipWith)) }
Test 'Zip: een geplante database faalt' {
    $p = @(Test-PackageZip (New-ZipWith @{ 'app.db' = 'SQLite format 3' }))
    Should-Count 1 $p; Should-Match 'app\.db' ($p -join ' ')
    Should-Count 1 (Test-PackageZip (New-ZipWith @{ 'data\app.db-wal' = 'x' }))
}
Test 'Zip: een bestand met een geheim faalt' {
    $p = @(Test-PackageZip (New-ZipWith @{ 'appsettings.json' = '{ "Oidc": { "ClientSecret": "NEP-geheim-123" } }' }))
    Should-Count 1 $p; Should-Match 'appsettings\.json.*geheime instelling' ($p -join ' ')
    Should-Count 1 (Test-PackageZip (New-ZipWith @{ 'web.config' = '<add name="x" connectionString="Server=s;User Id=u;Password=NEP123" />' }))
    Should-Count 1 (Test-PackageZip (New-ZipWith @{ 'notes.txt' = "-----BEGIN RSA PRIVATE KEY-----`nNEP`n" }))
    Should-Count 1 (Test-PackageZip (New-ZipWith @{ 'readme.md' = 'token ghp_NEPNEPNEPNEPNEPNEPNEPNEP1234' }))
    # an empty secret setting is not a secret
    Should-Count 0 (Test-PackageZip (New-ZipWith @{ 'appsettings.json' = '{ "Oidc": { "ClientSecret": "" } }' }))
}
Test 'Zip: user-secrets, instellingen van een omgeving, sleutels en testbestanden horen er niet in' {
    foreach ($f in 'secrets.json', 'appsettings.Development.json', 'appsettings.Production.json', 'keys\key-0000.xml', 'server.pfx', 'DeskSlot.Tests.dll', 'xunit.core.dll',
        'TestResults\run.trx', 'Samples\Ews\CreateItem.xml', 'tools\Adfs\tests\Adfs.Tests.ps1') {
        Should-Count 1 (Test-PackageZip (New-ZipWith @{ $f = 'x' })) $f
    }
}

Test 'Onveilige namen (ZS): .. als mapnaam, een stationsletter en een pad vanaf de hoofdmap worden geweigerd' {
    foreach ($n in '..\x.txt', 'a\..\..\x.txt', 'C:\x.txt', '\x.txt', '../x.txt', 'a/../../x.txt', 'c:/x.txt', '/x.txt', '\server\share\x.txt', 'wwwroot\...\x.txt', 'a\.\x.txt') {
        $p = @(Find-UnsafeEntryNames @($n))
        Should-Count 1 $p
        Should-BeTrue ($p[0].Contains('"' + $n + '"')) "de melding noemt $n"
    }
}
Test 'Onveilige namen (ZS): een gewone naam met .. als deel van een woord mag' {
    Should-Count 0 @(Find-UnsafeEntryNames @('a..b.txt', 'wwwroot/lib/quill/quill.js', 'licenses\LICENSE-LiberationSans.txt', 'versie..2\x.txt', '.well-known/x', 'wwwroot/'))
    Should-Count 0 @(Find-UnsafeEntryNames @())
}
Test 'Zip (ZS): een zip met een onveilige naam faalt in Test-PackageZip, een schone zip niet' {
    foreach ($n in '..\x.txt', 'a\..\..\x.txt', 'C:\x.txt', '\x.txt') {
        $p = @(Test-PackageZip (New-ZipWith @{ $n = 'x' }))
        Should-BeTrue (@($p | Where-Object { $_ -match 'onveilige bestandsnaam' }).Count -eq 1) "$n : $($p -join ' | ')"
    }
    Should-Count 0 (Test-PackageZip (New-ZipWith @{ 'a..b.txt' = 'x' }))
}

# ------------------------------------------------------------------ offline check

Test 'Offline-controle: de beoordeelde uitzonderingen in quill.js tellen niet' {
    Should-Count 0 (Find-ExternalReferences -Text 'placeholder:"https://quilljs.com" x="//www.youtube.com/embed/" y="//player.vimeo.com/video/"' -RelativePath 'lib\quill\quill.js')
}
Test 'Offline-controle: een CDN, een webfont of een adres buiten de uitzonderingen wordt gevonden' {
    Should-Count 1 (Find-ExternalReferences -Text '<script src="https://cdn.voorbeeld.nl/x.js">' -RelativePath 'index.html')
    Should-Count 1 (Find-ExternalReferences -Text '@import url(x.css)' -RelativePath 'css\site.css')
    Should-Count 1 (Find-ExternalReferences -Text 'see https://quilljs.com' -RelativePath 'js\app.js')
}

# ------------------------------------------------------------------ IIS settings

Test 'App pool volgens het model heeft geen verschillen' {
    $want = Get-ExpectedPoolSettings (Get-PoolIdentityKind 'ApplicationPoolIdentity')
    $have = [ordered]@{ ManagedRuntimeVersion = ''; ManagedPipelineMode = 'Integrated'; StartMode = 'AlwaysRunning'; IdleTimeoutMinutes = 0
        MaxProcesses = 1; DisallowOverlappingRotation = $true; IdentityType = 'ApplicationPoolIdentity'; UserName = '' }
    Should-Count 0 (Compare-Settings -Current $have -Expected $want)
}
Test 'App pool met de IIS-standaard (overlappende recycle, OnDemand, 20 minuten) geeft de verschillen' {
    $want = Get-ExpectedPoolSettings (Get-PoolIdentityKind 'ApplicationPoolIdentity')
    $iis = [ordered]@{ ManagedRuntimeVersion = 'v4.0'; ManagedPipelineMode = 'Integrated'; StartMode = 'OnDemand'; IdleTimeoutMinutes = 20
        MaxProcesses = 1; DisallowOverlappingRotation = $false; IdentityType = 'ApplicationPoolIdentity'; UserName = '' }
    $d = @(Compare-Settings -Current $iis -Expected $want)
    Should-Be 'ManagedRuntimeVersion,StartMode,IdleTimeoutMinutes,DisallowOverlappingRotation' (($d | ForEach-Object { $_.Name }) -join ',')
    Should-Match 'DisallowOverlappingRotation is False, moet True' $d[3].Text
}
Test 'Met een gMSA verwacht de app pool een eigen account zonder wachtwoord in het model' {
    $want = Get-ExpectedPoolSettings (Get-PoolIdentityKind 'VOORBEELD\svc-deskslot$')
    Should-Be 'SpecificUser' $want.IdentityType; Should-Be 'VOORBEELD\svc-deskslot$' $want.UserName
    Should-BeFalse ($want.Keys -contains 'Password')
    Should-Count 1 (Compare-Settings -Current @{ IdentityType = 'SpecificUser'; UserName = 'VOORBEELD\ander$' } -Expected ([ordered]@{ IdentityType = 'SpecificUser'; UserName = 'VOORBEELD\svc-deskslot$' }))
}
$thumb = 'A' * 40
Test 'Bindings: alleen https met SNI op de hostnaam is goed' {
    $b = @([pscustomobject]@{ Protocol = 'https'; Information = '*:443:deskslot.voorbeeld.nl'; SslFlags = 1; CertificateHash = $thumb })
    Should-Count 0 (Test-SiteBindings -Bindings $b -HostName 'deskslot.voorbeeld.nl' -Port 443 -Thumbprint $thumb)
}
Test 'Bindings: http, geen SNI, een ander certificaat of een extra binding worden gemeld' {
    $b = @(
        [pscustomobject]@{ Protocol = 'https'; Information = '*:443:deskslot.voorbeeld.nl'; SslFlags = 0; CertificateHash = ('B' * 40) },
        [pscustomobject]@{ Protocol = 'http'; Information = '*:80:deskslot.voorbeeld.nl'; SslFlags = 0; CertificateHash = '' },
        [pscustomobject]@{ Protocol = 'https'; Information = '*:8443:'; SslFlags = 0; CertificateHash = $thumb })
    $p = @(Test-SiteBindings -Bindings $b -HostName 'deskslot.voorbeeld.nl' -Port 443 -Thumbprint $thumb)
    Should-Count 4 $p
    Should-Match 'onversleutelde toegang' ($p -join ' ')
    Should-Count 1 (Test-SiteBindings -Bindings @() -HostName 'deskslot.voorbeeld.nl' -Port 443 -Thumbprint $thumb)
}

# ------------------------------------------------------------------ report

Test 'Rapport: alles geslaagd geeft afsluitcode 0 en genummerde regels met OK' {
    $r = Format-VerifyReport @([pscustomobject]@{ Name = 'App pool'; Ok = $true; Detail = 'goed' }, [pscustomobject]@{ Name = 'Site'; Ok = $true; Detail = '' })
    Should-Be 0 $r.ExitCode
    Should-Match '^\[1/2\] App pool \.{3,}$' $r.Lines[0].Text
    Should-Be 'OK' $r.Lines[0].Status
    Should-Be 'goed' $r.Lines[0].Detail
    Should-Be $r.Lines[0].Text.Length $r.Lines[1].Text.Length   # the status words stand in one column
    Should-Be 'Resultaat: geslaagd (2 van 2).' $r.Summary
}
Test 'Rapport: één mislukte controle geeft afsluitcode 2' {
    $r = Format-VerifyReport @([pscustomobject]@{ Name = 'Https'; Ok = $false; Detail = 'geen antwoord' }, [pscustomobject]@{ Name = 'Site'; Ok = $true; Detail = '' })
    Should-Be 2 $r.ExitCode
    Should-Be 'MISLUKT' $r.Lines[0].Status
    Should-Be 'Resultaat: mislukt (1 keer MISLUKT van de 2 controles).' $r.Summary
}
Test 'Rapport: LET OP laat het resultaat geslaagd (afsluitcode 0), met het aantal erbij; samen met MISLUKT afsluitcode 2' {
    $ok = [pscustomobject]@{ Name = 'Site'; Ok = $true; Detail = '' }
    $warn = [pscustomobject]@{ Name = 'Directory browsing'; Ok = $true; Warn = $true; Detail = 'rol geïnstalleerd' }
    $bad = [pscustomobject]@{ Name = 'Https'; Ok = $false; Detail = 'geen antwoord' }
    $r = Format-VerifyReport @($ok, $warn)
    Should-Be 0 $r.ExitCode; Should-Be 'LET OP' $r.Lines[1].Status
    Should-Be 'Resultaat: geslaagd (1 van 2 OK, 1 keer LET OP).' $r.Summary
    $r = Format-VerifyReport @($ok, $warn, $bad)
    Should-Be 2 $r.ExitCode
    Should-Be 'Resultaat: mislukt (1 keer MISLUKT en 1 keer LET OP van de 3 controles).' $r.Summary
    Should-Count 1 (Format-VerifyReport @($ok)).Lines   # one result: still a list
}
Test 'Directory browsing: aan is MISLUKT, uit met de rol geïnstalleerd of onleesbaar is LET OP, uit zonder rol OK' {
    $r = Get-DirectoryBrowseCheck -Enabled $true -FeatureInstalled $true; Should-BeFalse $r.Ok; Should-Match 'staat AAN' $r.Detail
    $r = Get-DirectoryBrowseCheck -Enabled $false -FeatureInstalled $true; Should-BeTrue $r.Ok; Should-BeTrue $r.Warn; Should-Match 'Uninstall-WindowsFeature Web-Dir-Browsing' $r.Detail
    $r = Get-DirectoryBrowseCheck -Enabled $null -FeatureInstalled $false; Should-BeTrue $r.Ok; Should-BeTrue $r.Warn
    $r = Get-DirectoryBrowseCheck -Enabled $false -FeatureInstalled $false; Should-BeTrue $r.Ok; Should-BeFalse $r.Warn
}
Test 'Uitvoer: alleen J of j gaat door; N, Enter, ja, Y en niets stoppen' {
    Should-BeTrue (Test-YesAnswer 'J'); Should-BeTrue (Test-YesAnswer 'j'); Should-BeTrue (Test-YesAnswer ' j ')
    foreach ($a in 'N', 'n', '', 'ja', 'Y', 'y', 'JJ', 'Ja') { Should-BeFalse (Test-YesAnswer $a) "<$a>" }
    Should-BeFalse (Test-YesAnswer $null)
}
Test 'Uitvoer: koptekst, genummerde lijst, stippellijnen, kleuren en de versie met de korte commit' {
    $h = @(Format-Header 'DeskSlot bijwerken' ([ordered]@{ 'Huidige versie' = '0.1.0 (3e4842d)'; 'Site' = 'DeskSlot (https://deskslot.voorbeeld.nl)' }))
    Should-Be 'DeskSlot bijwerken' $h[0]
    Should-Be '  Huidige versie : 0.1.0 (3e4842d)' $h[1]
    Should-Be '  Site           : DeskSlot (https://deskslot.voorbeeld.nl)' $h[2]
    Should-Count 0 @(Format-PlanList @())
    Should-Be '  1. Een' (@(Format-PlanList @('Een'))[0])
    Should-Be '  2. Twee' (@(Format-PlanList @('Een', 'Twee'))[1])
    Should-Be '[3/6] App pool stoppen ........' (Format-DottedLine '[3/6] App pool stoppen' 31)
    Should-Be 'Green' (Get-StatusColor 'OK'); Should-Be 'Red' (Get-StatusColor 'MISLUKT')
    Should-Be 'Yellow' (Get-StatusColor 'LET OP'); Should-Be 'Yellow' (Get-StatusColor 'OVERGESLAGEN')
    Should-Be '0.1.1 (abc1234)' (Format-ManifestVersion ([pscustomobject]@{ version = '0.1.1'; commit = ('abc1234' + 'a' * 33) }))
    Should-Be '(onbekend)' (Format-ManifestVersion $null)
}
Test 'Hosting Bundle: een nieuwere versie dan getest krijgt één regel eronder, een gelijke niet' {
    Should-Be '' (Get-HostingRuntimeNote -ListRuntimes $runtimes -Minimum '10.0.12')
    Should-Be 'Microsoft.AspNetCore.App 10.0.12 is nieuwer dan de geteste versie 10.0.3; dat is goed.' (Get-HostingRuntimeNote -ListRuntimes $runtimes -Minimum '10.0.3')
}
Test 'Update: gewijzigde bestanden van het pakket ten opzichte van de programmamap (nul, één en meerdere)' {
    $root = Join-Path ([System.IO.Path]::GetTempPath()) ('deskslot-verschil-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path "$root\pakket\wwwroot", "$root\app\wwwroot" | Out-Null
    try {
        Set-Content -LiteralPath "$root\pakket\a.dll" 'een'; Set-Content -LiteralPath "$root\pakket\wwwroot\app.js" 'twee'
        Set-Content -LiteralPath "$root\app\a.dll" 'een'; Set-Content -LiteralPath "$root\app\wwwroot\app.js" 'twee'
        Set-Content -LiteralPath "$root\app\extra.txt" 'blijft'   # a file only in the program folder is no change
        # In the form of the real call in Install-DeskSlot.ps1: @() around it, then .Count and the log lines
        # ("return, $changed" gives Count 1 with nothing changed).
        $c = @(Get-ChangedPackageFiles -Source "$root\pakket" -Target "$root\app")
        Should-Be 0 $c.Count "nul verschillen: $($c.Count)"
        Should-Be 'Bestanden die anders zijn dan in de programmamap: 0' ((Get-ChangedFilesLogLines $c) -join '|')
        Set-Content -LiteralPath "$root\app\wwwroot\app.js" 'tweE'   # same size, other content
        $c = @(Get-ChangedPackageFiles -Source "$root\pakket" -Target "$root\app")
        Should-Be 1 $c.Count; Should-Be 'wwwroot\app.js' $c[0]; Should-Be 'System.String' $c[0].GetType().FullName
        Should-Be 'Bestanden die anders zijn dan in de programmamap: 1|   wwwroot\app.js' ((Get-ChangedFilesLogLines $c) -join '|')
        Remove-Item -LiteralPath "$root\app\a.dll"
        $c = @(Get-ChangedPackageFiles -Source "$root\pakket" -Target "$root\app")
        Should-Be 2 $c.Count
        Should-Be 'Bestanden die anders zijn dan in de programmamap: 2|   a.dll|   wwwroot\app.js' ((Get-ChangedFilesLogLines @($c | Sort-Object)) -join '|')
    }
    finally { Remove-Item -LiteralPath $root -Recurse -Force }
}

Test 'Stapnummers even breed, zodat de stippellijn vanaf [10/19] niet opschuift' {
    Should-Be '[ 9/19] Https' (Format-StepLabel 9 19 'Https')
    Should-Be '[10/19] Https' (Format-StepLabel 10 19 'Https')
    Should-Be '[1/3] App pool stoppen' (Format-StepLabel 1 3 'App pool stoppen')
    $r = Format-VerifyReport @(1..19 | ForEach-Object { [pscustomobject]@{ Name = "Controle $_"; Ok = $true; Warn = $false; Detail = '' } })
    $pos = @(@($r.Lines | ForEach-Object { $_.Text.Length }) | Sort-Object -Unique)
    Should-Be 1 $pos.Count "alle regels even lang: $($pos -join ', ')"
}
Test 'Eindregel met het aantal LET OP uit de stappen' {
    Should-Be 'Resultaat: geslaagd. DeskSlot draait nu versie 0.1.0.' (Add-ResultWarnings 'Resultaat: geslaagd. DeskSlot draait nu versie 0.1.0.' 0)
    Should-Be 'Resultaat: geslaagd (1 keer LET OP). DeskSlot draait nu versie 0.1.0.' (Add-ResultWarnings 'Resultaat: geslaagd. DeskSlot draait nu versie 0.1.0.' 1)
    Should-Be 'Resultaat: geslaagd (2 keer LET OP).' (Add-ResultWarnings 'Resultaat: geslaagd.' 2)
}

# ------------------------------------------------------------------ the deployment script itself (main block and its functions)
# ------------------------------------------------------------------ first admin and -Package (12a-1 and 12a-2)

Test 'Eerste beheerder: geslaagd is klaar, een geweigerd wachtwoord geeft een nieuwe poging met de reden' {
    $done = Get-AdminAttemptOutcome -Code 0 -Lines @('Database: D:\x\app.db') -Attempt 1 -User 'beheer'
    Should-Be 'Done' $done.Action
    $short = Get-AdminAttemptOutcome -Code 1 -Lines @('Database: D:\x\app.db', 'Wachtwoord (minimaal 14 tekens): ', 'Herhaal het wachtwoord: ', 'Het wachtwoord moet minimaal 14 tekens hebben.') -Attempt 1 -User 'beheer'
    Should-Be 'Retry' $short.Action
    Should-Be 'Het wachtwoord is niet geaccepteerd: Het wachtwoord moet minimaal 14 tekens hebben. Probeer het opnieuw (poging 2 van 3).' $short.Message
    $differ = Get-AdminAttemptOutcome -Code 1 -Lines @('De wachtwoorden zijn niet gelijk.') -Attempt 2 -User 'beheer'
    Should-Be 'Retry' $differ.Action; Should-Match 'niet gelijk\. Probeer het opnieuw \(poging 3 van 3\)' $differ.Message
}
Test 'Eerste beheerder: na drie geweigerde wachtwoorden stopt het script met een duidelijke melding' {
    $r = Get-AdminAttemptOutcome -Code 1 -Lines @('De wachtwoorden zijn niet gelijk.') -Attempt 3 -User 'beheer'
    Should-Be 'Stop' $r.Action
    Should-Be 'De beheerder is niet aangemaakt: het wachtwoord is 3 keer niet geaccepteerd (De wachtwoorden zijn niet gelijk). Draai het script opnieuw, of later als administrator: DeskSlot.Web.exe --create-admin beheer' $r.Message
}
Test 'Eerste beheerder: een naam met een dubbele punt of haakjes wordt geweigerd, met de zin van de app (LN)' {
    foreach ($n in 'sso:jan', 'jan (id 1a2b)', 'beheer)') { Should-Be 'Een gebruikersnaam mag geen dubbele punt of haakjes bevatten (: ( of )). Kies een andere naam.' (Test-AdminName $n) "<$n>" }
    foreach ($n in 'beheer', 'beheer-nood_2', 'nood@voorbeeld.nl') { Should-Be $null (Test-AdminName $n) "<$n>" }
}
Test 'Eerste beheerder: een andere fout (geen wachtwoordprobleem) stopt meteen, zonder nieuwe poging' {
    $r = Get-AdminAttemptOutcome -Code 1 -Lines @('Er zijn al 10 lokale accounts.') -Attempt 1 -User 'beheer'
    Should-Be 'Stop' $r.Action; Should-Be 'De beheerder is niet aangemaakt (zie de melding hierboven).' $r.Message
    Should-Be 'Stop' (Get-AdminAttemptOutcome -Code 1 -Lines @() -Attempt 1 -User 'beheer').Action
}
Test 'Eerste beheerder: het script vraagt het wachtwoord nooit zelf en geeft het niet door' {
    $text = Get-Content (Join-Path $deploy 'Install-DeskSlot.ps1') -Raw
    Should-BeTrue ($text.Contains('Get-AdminAttemptOutcome -Code $r.Code -Lines $r.Lines -Attempt $attempt -User $user')) 'de aanroep in het script'
    Should-Be 1 ([regex]::Matches($text, 'AsSecureString').Count)   # only the password of the app pool account, never of the admin
}
$pkgProbe = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), 'deskslot-pakketnaam-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $pkgProbe | Out-Null
Test '-Package zonder .zip: Bedoelde je <naam>.zip?, alleen als dat bestand bestaat' {
    Set-Content -LiteralPath (Join-Path $pkgProbe 'deskslot-0.1.0-abc1234.zip') 'x'
    $full = Join-Path $pkgProbe 'deskslot-0.1.0-abc1234'
    Should-Be '.\deskslot-0.1.0-abc1234.zip' (Get-PackageSuggestion -Typed '.\deskslot-0.1.0-abc1234' -FullPath $full)
    Should-Be $null (Get-PackageSuggestion -Typed '.\anders' -FullPath (Join-Path $pkgProbe 'anders'))
    Should-Be $null (Get-PackageSuggestion -Typed 'x.zip' -FullPath (Join-Path $pkgProbe 'x.zip'))
    Should-Be $null (Get-PackageSuggestion -Typed '.\deskslot-0.1.0-abc1234.zip' -FullPath "$full.zip")   # exists: nothing to suggest
    Should-Be 'Het pakket .\p bestaat niet. Bedoelde je .\p.zip?' (Get-DeployText PackageDidYouMean @('.\p', '.\p.zip'))
}

# The tests above cover only the module. The main block and the functions inside Install-DeskSlot.ps1 also run
# under Set-StrictMode 2.0 in Windows PowerShell 5.1, where a pipeline with no or one result is $null or a single object.
# These tests run them with zero, one and several results (the first real run failed on exactly this).

$installScript = Join-Path $deploy 'Install-DeskSlot.ps1'
function Invoke-InstallScript([string]$Arguments, [string]$Answer = '') {
    # Always something on standard input, so a question can never wait for a keyboard in a test.
    $out = ($Answer | & powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& '$installScript' $Arguments; exit `$LASTEXITCODE" 2>&1 | Out-String)
    [pscustomobject]@{ Code = $LASTEXITCODE; Text = $out }
}
function Get-LogPathOf([string]$Text) {
    # The log file of a run: the row "Logbestand : <path>" of the header, or the line after "De details staan in het logbestand:".
    $m = [regex]::Match($Text, 'Logbestand\s*:\s*(\S.*?\.log)')
    if (-not $m.Success) { $m = [regex]::Match($Text, 'logbestand:\s*\r?\n\s*(\S.*?\.log)') }
    if (-not $m.Success) { throw "geen logbestand in de uitvoer: $Text" }
    return $m.Groups[1].Value.Trim()
}
function Get-LogOf([string]$Text) { return [System.IO.File]::ReadAllText((Get-LogPathOf $Text)) }
Test 'Uitrolscript: zonder schakelaar (-WhatIf) geen onverwachte fout in het hoofddeel' {
    $r = Invoke-InstallScript "-WhatIf -Package 'D:\bestaat-niet\deskslot.zip'"
    Should-BeFalse ($r.Text -match 'Onverwachte fout') $r.Text
    Should-Be 1 $r.Code
    Should-Match 'administrator|bestaat niet|Windows Server|PowerShell 5\.1' $r.Text
}
Test 'Uitrolscript: -Verify, -Update en -Remove geven geen onverwachte fout in het hoofddeel' {
    foreach ($a in '-Verify -SiteName DeskSlotNietBestaand', "-Update -Package 'D:\bestaat-niet\x.zip' -WhatIf", '-Remove -SiteName DeskSlotNietBestaand -WhatIf') {
        $r = Invoke-InstallScript $a
        Should-BeFalse ($r.Text -match 'Onverwachte fout') "$a : $($r.Text)"
    }
}
Test 'Uitrolscript: -CheckPackage met een pakket zonder .zip noemt de naam met .zip' {
    Set-Content -LiteralPath (Join-Path $pkgProbe 'deskslot-0.1.0-abc1234.zip') 'x'
    $r = Invoke-InstallScript "-CheckPackage -Package '$pkgProbe\deskslot-0.1.0-abc1234'"
    Should-BeFalse ($r.Text -match 'Onverwachte fout') $r.Text
    Should-Be 1 $r.Code
    Should-Match 'Bedoelde je .*deskslot-0\.1\.0-abc1234\.zip\?' $r.Text
}
# ------------------------------------------------------------------ settings file and calls from the handbooks

Test 'Instellingenbestand: ontbreekt, ongeldig, onbekende naam, verkeerde poort, lege waarde en hoofdletters' {
    $dir = Join-Path $pkgProbe 'instellingen'
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $r = Read-DeploySettings -Path (Join-Path $dir 'bestaat-niet.psd1')
    Should-BeFalse $r.Ok; Should-Match 'bestaat niet' $r.Message
    $bad = Join-Path $dir 'ongeldig.psd1'; Set-Content -LiteralPath $bad 'dit is geen psd1 {'
    $r = Read-DeploySettings -Path $bad; Should-BeFalse $r.Ok; Should-Match 'geen geldig \.psd1-bestand' $r.Message
    $code = Join-Path $dir 'code.psd1'; Set-Content -LiteralPath $code '@{ HostName = (Get-Date) }'
    $r = Read-DeploySettings -Path $code; Should-BeFalse $r.Ok   # data only: no commands
    $pw = Join-Path $dir 'wachtwoord.psd1'; Set-Content -LiteralPath $pw "@{ HostName = 'a.example.nl'; Password = 'x' }"
    $r = Read-DeploySettings -Path $pw; Should-BeFalse $r.Ok; Should-Match 'onbekende naam Password' $r.Message; Should-Match 'nooit in dit bestand' $r.Message
    $port = Join-Path $dir 'poort.psd1'; Set-Content -LiteralPath $port "@{ Port = 'abc' }"
    $r = Read-DeploySettings -Path $port; Should-BeFalse $r.Ok; Should-Match 'Port' $r.Message
    $ok = Join-Path $dir 'goed.psd1'; Set-Content -LiteralPath $ok "@{ hostname = ' a.example.nl '; ProgramFolder = ''; Port = '8443' }"
    $r = Read-DeploySettings -Path $ok
    Should-BeTrue $r.Ok $r.Message
    Should-Be 'a.example.nl' $r.Values['HostName']
    Should-BeFalse $r.Values.ContainsKey('ProgramFolder') 'een lege waarde telt als niet opgegeven'
    Should-Be 8443 $r.Values['Port']
}
Test 'Instellingenbestand: het voorbeeld naast het script is geldig en bevat geen wachtwoord' {
    $r = Read-DeploySettings -Path (Join-Path $deploy 'instellingen.voorbeeld.psd1')
    Should-BeTrue $r.Ok $r.Message
    Should-BeTrue ($r.Values.Count -ge 5) 'het voorbeeld vult de gewone waarden in'
    foreach ($k in $r.Values.Keys) { Should-BeFalse ($k -match '(?i)password|wachtwoord|secret|geheim') $k }
}
Test 'Uitrolscript -SettingsFile: een ontbrekend bestand stopt; de opdrachtregel gaat voor op het bestand' {
    $r = Invoke-InstallScript "-CheckPackage -SettingsFile '$pkgProbe\geen-instellingen.psd1'"
    Should-Be 1 $r.Code; Should-Match 'instellingenbestand .* bestaat niet' $r.Text
    $file = Join-Path $pkgProbe 'instellingen-pakket.psd1'
    Set-Content -LiteralPath $file "@{ Package = '$pkgProbe\uit-bestand.zip' }"
    $r = Invoke-InstallScript "-CheckPackage -SettingsFile '$file'"
    Should-Match 'uit-bestand\.zip' $r.Text
    $r = Invoke-InstallScript "-CheckPackage -SettingsFile '$file' -Package '$pkgProbe\van-de-opdrachtregel.zip'"
    Should-Match 'van-de-opdrachtregel\.zip' $r.Text
    Should-BeFalse ($r.Text -match 'uit-bestand\.zip') 'de opdrachtregel gaat voor'
    Should-BeFalse ($r.Text -match 'Onverwachte fout') $r.Text
}
Test 'Uitrolscript: een parameter zonder streepje geeft een fout van PowerShell, geen melding over de controlesom' {
    # The binding error of PowerShell comes on stderr, wrapped at the width of the console (with a long path even in the
    # middle of a word); so all lines are collected and the words are compared without white space.
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $r = Invoke-InstallScript "-CheckPackage -Package '$pkgProbe\x.zip' ProgramFolder 'D:\DeskSlot\app'"; $text = $r.Text; $code = $r.Code }
    finally { $ErrorActionPreference = $old }
    # The binding error is the failure: the script itself never runs (the exit code of -Command stays 0 after it).
    Should-Match '(?i)positionalparameter|positioneleparameter' ($text -replace '\s+', '')
    Should-BeFalse ($text -match '(?i)Controles vooraf') 'het script mag niet zijn gestart'
    Should-BeFalse ($text -match '(?i)controlesom') $text
}
Test 'Uitrolscript: de bestaande aanroepen met benoemde parameters binden nog, met dezelfde standaardwaarden' {
    $cmd = Get-Command $installScript
    $types = @{
        Package = 'String'; ExpectedSha256 = 'String'; ProgramFolder = 'String'; DataFolder = 'String'; LogFolder = 'String'; SiteName = 'String'
        AppPoolName = 'String'; HostName = 'String'; Port = 'Int32'; CertificateThumbprint = 'String'; CreateTestCertificate = 'SwitchParameter'
        AppPoolIdentity = 'String'; AdminNetwork = 'String'; AdminUser = 'String'; SkipFirstAdmin = 'SwitchParameter'; AllowClientWindows = 'SwitchParameter'
        Verify = 'SwitchParameter'; Update = 'SwitchParameter'; Remove = 'SwitchParameter'; RemoveProgramFiles = 'SwitchParameter'; CheckPackage = 'SwitchParameter'
    }
    foreach ($name in $types.Keys) {
        Should-BeTrue $cmd.Parameters.ContainsKey($name) "parameter -$name bestaat nog"
        Should-Be $types[$name] $cmd.Parameters[$name].ParameterType.Name
    }
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($installScript, [ref]$null, [ref]$null)
    $defaults = @{}
    foreach ($p in $ast.ParamBlock.Parameters) { if ($p.DefaultValue) { $defaults[$p.Name.VariablePath.UserPath] = $p.DefaultValue.Extent.Text } }
    Should-Be "'DeskSlot'" $defaults['SiteName']; Should-Be '443' $defaults['Port']
    # The calls of the handbooks, the technical reference and earlier test plans (with -WhatIf and a package that
    # does not exist): they bind and stop at a check of the script, never at a binding error.
    $calls = @(
        "-Package 'D:\bestaat-niet\p.zip' -WhatIf",
        "-Package 'D:\bestaat-niet\p.zip' -ProgramFolder 'D:\DeskSlot\app' -HostName 'deskslot.example.nl' -CertificateThumbprint 'AB12' -AppPoolIdentity 'VOORBEELD\svc-deskslot' -AdminNetwork '192.0.2.0/24' -AdminUser 'beheer-nood' -WhatIf",
        "-Package 'D:\bestaat-niet\p.zip' -ProgramFolder 'D:\DeskSlot\app' -HostName 'deskslot.example.nl' -SiteName DeskSlot -AppPoolIdentity 'VOORBEELD\svc-deskslot' -SkipFirstAdmin -WhatIf",
        "-Update -Package 'D:\bestaat-niet\p.zip' -WhatIf",
        "-Update -Package 'D:\bestaat-niet\p.zip' -SiteName DeskSlot -WhatIf",
        "-Verify -SiteName DeskSlotNietBestaand",
        "-CheckPackage -Package 'D:\bestaat-niet\p.zip'",
        "-Remove -SiteName DeskSlotNietBestaand -WhatIf"
    )
    foreach ($a in $calls) {
        $r = Invoke-InstallScript $a
        Should-BeFalse ($r.Text -match '(?i)positional parameter|ParameterBindingException|A parameter cannot be found') "$a : $($r.Text)"
        Should-BeFalse ($r.Text -match 'Onverwachte fout') "$a : $($r.Text)"
    }
}
Test 'Uitrolscript: twee soorten tegelijk en -RemoveProgramFiles zonder -Remove worden geweigerd' {
    $r = Invoke-InstallScript '-Verify -Update'
    Should-Be 1 $r.Code; Should-Match 'Kies één van -Verify, -Update, -Remove of -CheckPackage' $r.Text
    $r = Invoke-InstallScript '-RemoveProgramFiles'
    Should-Be 1 $r.Code; Should-Match 'hoort bij -Remove' $r.Text
}

# Functions of the script, loaded into this (strict) scope; IIS and Windows are replaced by fakes.
$script:Log = New-Object System.Collections.Generic.List[string]
$script:TempFolder = $null
$script:TestCertificateName = 'DeskSlot-testcertificaat (alleen voor een testomgeving)'
$script:RightsRoots = @()
$inetsrv = Join-Path $env:windir 'System32\inetsrv'
$installAst = [System.Management.Automation.Language.Parser]::ParseFile($installScript, [ref]$null, [ref]$null)
foreach ($f in $installAst.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.FunctionDefinitionAst] }) {
    . ([scriptblock]::Create($f.Extent.Text))
}
$script:WhatIfMode = $false; $script:ConfirmEach = $false; $script:AssumeYes = $false
Initialize-RunState

function New-FakeBinding([string]$Info, [string]$Protocol = 'https') {
    [pscustomobject]@{ Protocol = $Protocol; BindingInformation = $Info; SslFlags = 1; CertificateHash = [byte[]](0xAB, 0xCD); Host = 'deskslot.voorbeeld.nl' }
}
function New-FakeSite($Bindings) {
    $app = [pscustomobject]@{ ApplicationPoolName = 'DeskSlot'; VirtualDirectories = @{ '/' = [pscustomobject]@{ PhysicalPath = 'D:\DeskSlot\app' } } }
    $app | Add-Member -MemberType ScriptMethod -Name GetAttributeValue -Value { param($n) $true }
    [pscustomobject]@{ Applications = @{ '/' = $app }; Bindings = $Bindings; State = 'Started' }
}
$script:FakeWorkers = @()
$script:FakeSite = $null
function Get-ServerManager { [pscustomobject]@{ Sites = @{ DeskSlot = $script:FakeSite }; ApplicationPools = @{}; WorkerProcesses = $script:FakeWorkers } }

$b1 = New-FakeBinding '*:443:deskslot.voorbeeld.nl'
$b2 = New-FakeBinding '*:80:deskslot.voorbeeld.nl' 'http'
Test 'Bindings van een site: nul, één (een los object) en meerdere' {
    Should-Count 0 (Get-Bindings (New-FakeSite @()))
    Should-Count 1 (Get-Bindings (New-FakeSite $b1))
    Should-Count 2 (Get-Bindings (New-FakeSite @($b1, $b2)))
}
Test 'De stand van een site met nul, één en meerdere bindings' {
    foreach ($case in @(@{ B = @(); N = 0 }, @{ B = $b1; N = 1 }, @{ B = @($b1, $b2); N = 2 })) {
        $script:FakeSite = New-FakeSite $case.B
        $s = Get-SiteState 'DeskSlot'
        Should-Count $case.N $s.Bindings
        Should-Be 'D:\DeskSlot\app' $s.PhysicalPath
    }
    Should-Be 'ABCD' (Get-SiteState 'DeskSlot').Bindings[0].CertificateHash
    Should-Be $null (Get-SiteState 'BestaatNiet')
}
Test 'Wachten tot de app pool gestopt is, met geen werkproces' {
    $script:FakeWorkers = @(); Wait-PoolStopped 'DeskSlot'
    $script:FakeWorkers = [pscustomobject]@{ AppPoolName = 'Ander'; ProcessId = 1 }; Wait-PoolStopped 'DeskSlot'   # one object of another pool
}
Test 'IIS-onderdelen: nul, één en twee resultaten van Get-WindowsFeature' {
    function Get-WindowsFeature { if ($null -ne $script:FakeFeatures) { $script:FakeFeatures } }   # like a cmdlet: nothing, one or more
    $script:FakeFeatures = $null
    $r = Get-IisFeatures; Should-BeFalse $r.WebServer; Should-BeFalse $r.AppInit; Should-BeFalse $r.DirBrowsing
    $script:FakeFeatures = [pscustomobject]@{ Name = 'Web-Server'; Installed = $true }
    $r = Get-IisFeatures; Should-BeTrue $r.WebServer; Should-BeFalse $r.AppInit
    $script:FakeFeatures = @([pscustomobject]@{ Name = 'Web-Server'; Installed = $true }, [pscustomobject]@{ Name = 'Web-AppInit'; Installed = $true })
    $r = Get-IisFeatures; Should-BeTrue $r.WebServer; Should-BeTrue $r.AppInit; Should-BeFalse $r.DirBrowsing
    $script:FakeFeatures = @([pscustomobject]@{ Name = 'Web-Server'; Installed = $true }, [pscustomobject]@{ Name = 'Web-Dir-Browsing'; Installed = $true }, [pscustomobject]@{ Name = 'Web-AppInit'; Installed = $false })
    $r = Get-IisFeatures; Should-BeTrue $r.DirBrowsing; Should-BeFalse $r.AppInit
}
Test 'Uitvoer van een programma: nul, één en meerdere regels, ook op stderr' {
    Should-Count 0 (Invoke-NativeCapture 'cmd.exe' @('/c', 'exit 0')).Lines
    Should-Count 1 (Invoke-NativeCapture 'cmd.exe' @('/c', 'echo een')).Lines
    $r = Invoke-NativeCapture 'cmd.exe' @('/c', 'echo een& echo twee& echo fout 1>&2& exit 3')
    Should-Count 3 $r.Lines; Should-Be 3 $r.Code
}
Test 'De databaseregel van een commando: geen, één en meerdere regels' {
    Should-BeFalse (Test-DatabaseLine ([pscustomobject]@{ Lines = @() }) 'D:\x\app.db')
    Should-BeTrue (Test-DatabaseLine ([pscustomobject]@{ Lines = @('Database: D:\x\app.db') }) 'D:\x\app.db')
    Should-BeTrue (Test-DatabaseLine ([pscustomobject]@{ Lines = @('Database: D:\x\app.db', 'meer') }) 'D:\x\app.db')
}

# Rights commands only on a checked path (after the run of 22 October: icacls /t on a missing folder searched all of C:\)
$proof = Join-Path ([System.IO.Path]::GetTempPath()) ('deskslot-rechtentest-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$proof\app\data" -Force | Out-Null
Test 'Rechtenopdracht: geweigerd op een leeg pad, een stationsroot, een jokerteken, een ontbrekende map of buiten de toegestane mappen' {
    foreach ($bad in '', '  ', 'C:\', 'C:', 'D:\', "$proof\app\*", "$proof\bestaat-niet", 'relatief\pad') {
        $r = Test-RightsTarget -Path $bad -AllowedRoots @("$proof\app")
        Should-BeFalse $r.Ok "<$bad>"
    }
    Should-BeFalse (Test-RightsTarget -Path $proof -AllowedRoots @("$proof\app")).Ok 'boven de programmamap'
    Should-BeFalse (Test-RightsTarget -Path "$proof\app" -AllowedRoots @()).Ok 'zonder toegestane mappen'
    Should-BeFalse (Test-RightsTarget -Path "$proof\app" -AllowedRoots @('C:\')).Ok 'een stationsroot als toegestane map'
    Should-BeTrue (Test-RightsTarget -Path "$proof\app\data" -AllowedRoots @("$proof\app")).Ok
}
Test 'Het uitrolscript roept icacls nooit aan op een pad dat niet is gecontroleerd' {
    $script:RightsRoots = @("$proof\app")
    try { Invoke-Icacls -Path "$proof\bestaat-niet" -Arguments @('/reset', '/t'); throw 'niet geweigerd' } catch [System.OperationCanceledException] { }
    try { Invoke-Icacls -Path 'C:\' -Arguments @('/reset', '/t'); throw 'niet geweigerd' } catch [System.OperationCanceledException] { }
    Should-Be 0 (Invoke-Icacls -Path "$proof\app\data" -Arguments @()).Code
    $text = Get-Content $installScript -Raw
    Should-Be 1 ([regex]::Matches($text, "Invoke-NativeCapture\s+'icacls").Count)   # only inside Invoke-Icacls
    Should-BeFalse ($text -match '&\s*icacls') 'icacls alleen via Invoke-Icacls'
    $local = Get-Content (Join-Path $deploy 'tests\Test-LocalIis.ps1') -Raw
    Should-Be 1 ([regex]::Matches($local, '&\s*icacls').Count)   # only inside Invoke-ProofIcacls, after Test-RightsTarget
}
Test 'Rechten van een map met nul, één en meerdere bestanden; een ontbrekende map zonder icacls' {
    $model = [pscustomobject]@{ Path = "$proof\app\data"; Role = 'datamap'; CheckChildren = $true
        Entries = @([pscustomobject]@{ Account = 'BUILTIN\Administrators'; Sid = 'S-1-5-32-544'; Rights = 'F' }) }
    $script:RightsRoots = @("$proof\app")
    Should-BeTrue (@(Get-FolderRightsProblems $model).Count -gt 0) 'erft rechten, dus problemen'
    Set-Content "$proof\app\data\een.txt" 'x'
    $null = @(Get-FolderRightsProblems $model)
    Set-Content "$proof\app\data\twee.txt" 'x'
    $null = @(Get-FolderRightsProblems $model)
    $missing = [pscustomobject]@{ Path = "$proof\app\weg"; Role = 'logmap'; CheckChildren = $false; Entries = $model.Entries }
    Should-Count 1 (Get-FolderRightsProblems $missing)
}
Remove-Item $proof -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $pkgProbe -Recurse -Force -ErrorAction SilentlyContinue

# ------------------------------------------------------------------ opening a package (after the first run on Windows Server)
# On the server %TEMP% was a short 8.3 path (ADMINI~1): Get-ChildItem returns the long name, so cutting a fixed number
# of characters off every path gave wrong names and "everything missing". And under -WhatIf, Get-FileHash returned
# nothing. These tests build a small package and open it in such folders, also with $WhatIfPreference = $true.

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$packageFiles = @('DeskSlot.Web.exe', 'DeskSlot.Web.dll', 'DeskSlot.Web.runtimeconfig.json', 'web.config', 'appsettings.json',
    'e_sqlite3.dll', 'wwwroot\index.html', 'wwwroot\admin\index.html', 'wwwroot\lib\quill\quill.js', 'licenses\LICENSE-LiberationSans.txt')
function New-TestPackage([string]$Folder, [string]$Separator = '/', [string[]]$RawNames = @()) {
    # $RawNames: extra entries with exactly this name (no separator conversion), for the check on unsafe names.
    New-Item -ItemType Directory -Force -Path $Folder | Out-Null
    $zip = [System.IO.Path]::Combine($Folder, 'deskslot-2026.10.23-test.zip')
    $manifest = (New-PackageManifest -Version '2026.10.23-test' -Commit ('a' * 40) -CommitDate '2026-10-23T09:00:00+02:00' -Built $now `
        -TargetRuntime '10.0.0' -TestedRuntime '10.0.12' -PdfLibrary 'PDFsharp-MigraDoc 6.2.4' -FileCount 11) | ConvertTo-Json -Depth 4
    $stream = [System.IO.File]::Create($zip)
    $archive = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($f in @($packageFiles) + @('manifest.json')) {
            $entry = $archive.CreateEntry($f.Replace('\', $Separator))
            $w = New-Object System.IO.StreamWriter($entry.Open())
            try { if ($f -eq 'manifest.json') { $w.Write($manifest) } else { $w.Write('x') } } finally { $w.Dispose() }
        }
        foreach ($n in @($RawNames)) {
            $w = New-Object System.IO.StreamWriter($archive.CreateEntry($n).Open())
            try { $w.Write('x') } finally { $w.Dispose() }
        }
    }
    finally { $archive.Dispose(); $stream.Dispose() }
    [System.IO.File]::WriteAllLines("$zip.sha256", @(Format-ChecksumLine ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash) 'deskslot-2026.10.23-test.zip'))
    return $zip
}
function Get-ShortPath([string]$Path) { (& cmd.exe /c "for %I in (`"$Path`") do @echo %~sI").Trim() }
function Open-TestPackage([string]$Zip, [string]$TempPath) {
    $oldTemp = $env:TEMP; $oldTmp = $env:TMP
    if ($TempPath) { $env:TEMP = $TempPath; $env:TMP = $TempPath }
    $script:Log.Clear()
    try {
        $m = Open-Package $Zip ''
        Should-Be '2026.10.23-test' $m.version
    }
    catch [System.OperationCanceledException] { throw "Open-Package stopte: $(@($script:Log | Select-Object -Last 14) -join ' | ')" }
    finally {
        $env:TEMP = $oldTemp; $env:TMP = $oldTmp
        if ($script:TempFolder -and (Test-Path -LiteralPath $script:TempFolder)) { Remove-Item -LiteralPath $script:TempFolder -Recurse -Force }
        $script:TempFolder = $null
    }
}
$pkgRoot = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), 'deskslot pakkettest (lange naam) ' + [guid]::NewGuid().ToString('N').Substring(0, 8))

Test 'Pakket openen: de tijdelijke map is een korte 8.3-naam (zoals ADMINI~1 op de server)' {
    $zip = New-TestPackage "$pkgRoot\zip"
    New-Item -ItemType Directory -Force -Path "$pkgRoot\temp met lange naam" | Out-Null
    $short = Get-ShortPath "$pkgRoot\temp met lange naam"
    Should-BeTrue ($short -match '~') "geen korte naam beschikbaar voor $pkgRoot (8.3-namen uit op deze schijf?)"
    Open-TestPackage (Get-ShortPath $zip) $short
}
Test 'Pakket openen in een map met spaties, haakjes en [ ]' {
    $zip = New-TestPackage "$pkgRoot\map met spaties (en haakjes) [proef]"
    Open-TestPackage $zip ''
}
Test 'Pakket openen: namen in het zip-bestand met / en met \, alles in de hoofdmap en in submappen' {
    Open-TestPackage (New-TestPackage "$pkgRoot\slash" '/') ''
    Open-TestPackage (New-TestPackage "$pkgRoot\backslash" '\') ''
}
Test 'Pakket openen met -WhatIf (WhatIfPreference aan) en een relatief pad' {
    $zip = New-TestPackage "$pkgRoot\whatif"
    Push-Location -LiteralPath "$pkgRoot\whatif"
    try {
        & { $WhatIfPreference = $true; Open-TestPackage '.\deskslot-2026.10.23-test.zip' '' }
    }
    finally { Pop-Location }
}
Test 'Lijst van het pakket: / en \ gelijk, mappen overgeslagen, per verwacht bestand de reden' {
    $names = @(ConvertTo-PackageEntryNames @('wwwroot/', 'wwwroot/index.html', 'licenses\LICENSE-LiberationSans.txt', '/web.config', 'manifest.json'))
    Should-Be 'wwwroot\index.html|licenses\LICENSE-LiberationSans.txt|web.config|manifest.json' ($names -join '|')
    $report = @(Get-PackageFileReport -EntryNames $names -ExtractedRoot '')
    Should-BeTrue (@($report | Where-Object { $_.File -eq 'web.config' })[0].Ok) 'web.config gevonden'
    $missing = @($report | Where-Object { $_.File -eq 'e_sqlite3.dll' })[0]
    Should-BeFalse $missing.Ok; Should-Match 'niet in het zip-bestand' $missing.Reason
    Should-Count 0 @(ConvertTo-PackageEntryNames @())
}
Test 'SHA-256 zonder Get-FileHash, ook met WhatIfPreference aan' {
    $f = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), 'deskslot-hashtest.txt')
    [System.IO.File]::WriteAllText($f, 'abc')
    try {
        Should-Be 'BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD' (& { $WhatIfPreference = $true; Get-Sha256 $f })
    }
    finally { [System.IO.File]::Delete($f) }
}
Test 'Uitrolscript -CheckPackage: alleen lezen, zonder administratorrechten, ook met -WhatIf en een relatief pad' {
    $zip = New-TestPackage "$pkgRoot\check [map]"
    Push-Location -LiteralPath "$pkgRoot\check [map]"
    $oldCwd = [Environment]::CurrentDirectory; [Environment]::CurrentDirectory = (Get-Location).ProviderPath   # the child process starts here
    try {
        foreach ($extra in '', '-WhatIf') {
            $r = Invoke-InstallScript "-CheckPackage -Package '.\deskslot-2026.10.23-test.zip' $extra"
            Should-Be 0 $r.Code "$extra : $($r.Text)"
            Should-Match 'Pakket en controlesom \.+ OK' $r.Text
            Should-Match 'Resultaat: geslaagd\. Het pakket is in orde\.' $r.Text
            Should-BeFalse ($r.Text -match 'Onverwachte fout') $r.Text
            # The details only in the log file: the list of files and the temporary folder.
            Should-BeFalse ($r.Text -match 'Uitgepakt naar|gevonden\s+web\.config') 'details op het scherm'
            $log = Get-LogOf $r.Text
            Should-Match 'Uitgepakt naar' $log
            Should-Match 'gevonden\s+web\.config' $log
            Should-Match 'Pakket compleet' $log
        }
        [System.IO.File]::WriteAllText([System.IO.Path]::Combine("$pkgRoot\check [map]", 'deskslot-2026.10.23-test.zip.sha256'), (('0' * 64) + '  deskslot-2026.10.23-test.zip'))
        $r = Invoke-InstallScript "-CheckPackage -Package '.\deskslot-2026.10.23-test.zip'"
        Should-Be 1 $r.Code; Should-Match 'klopt niet' $r.Text
        Should-Match 'Pakket en controlesom \.+ MISLUKT' $r.Text
        Should-Match 'Resultaat: mislukt; er is niets gewijzigd\. De details staan in het logbestand:' $r.Text
        Should-BeTrue (Test-Path -LiteralPath (Get-LogPathOf $r.Text)) 'het logbestand uit de eindregel bestaat'
    }
    finally { [Environment]::CurrentDirectory = $oldCwd; Pop-Location }
}
Test 'Uitrolscript -CheckPackage (ZS): een pakket met een onveilige naam wordt geweigerd vóór het uitpakken' {
    $i = 0
    foreach ($n in '..\x.txt', 'a\..\..\x.txt', 'C:\x.txt', '\x.txt') {
        $i++
        $zip = New-TestPackage "$pkgRoot\zs$i" '/' @($n)
        $r = Invoke-InstallScript "-CheckPackage -Package '$zip'"
        Should-Be 1 $r.Code "$n : $($r.Text)"
        Should-BeTrue ($r.Text.Contains('onveilige bestandsnaam: "' + $n + '"')) "melding met $n : $($r.Text)"
        Should-Match 'niet veilig en wordt niet uitgepakt' $r.Text
        Should-BeFalse ((Get-LogOf $r.Text) -match 'Uitgepakt naar') "$n werd toch uitgepakt"
    }
    $zip = New-TestPackage "$pkgRoot\zs-gewoon" '/' @('wwwroot/a..b.txt')
    $r = Invoke-InstallScript "-CheckPackage -Package '$zip'"
    Should-Be 0 $r.Code $r.Text; Should-Match 'Pakket compleet' (Get-LogOf $r.Text)
}
if (Test-Path -LiteralPath $pkgRoot) { Remove-Item -LiteralPath $pkgRoot -Recurse -Force }

# ------------------------------------------------------------------ the scripts themselves

Test 'De scripts zijn geldig in Windows PowerShell 5.1' {
    foreach ($f in Get-ChildItem $deploy -Recurse -Include '*.ps1', '*.psm1') {
        $tokens = $null; $errors = $null
        [void][System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$tokens, [ref]$errors)
        if (@($errors).Count -gt 0) { throw "$($f.Name): $(@($errors)[0].Message) (regel $(@($errors)[0].Extent.StartLineNumber))" }
    }
}
Test 'Het uitrolscript heeft geen parameter voor een wachtwoord of geheim en zet nooit een wachtwoord in platte tekst om' {
    $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $deploy 'Install-DeskSlot.ps1'), [ref]$null, [ref]$null)
    $names = @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })
    foreach ($n in $names) { Should-BeFalse ($n -match '(?i)password|wachtwoord|secret|geheim|credential') $n }
    $text = Get-Content (Join-Path $deploy 'Install-DeskSlot.ps1') -Raw
    Should-BeFalse ($text -match 'ConvertTo-SecureString') 'ConvertTo-SecureString'
    Should-BeFalse ($text -match '(?i)Start-Transcript') 'Start-Transcript (zou alles vastleggen)'
    Should-Match 'Read-Host[^\r\n]*Wachtwoord[^\r\n]*-AsSecureString' $text
    Should-Match '(?s)appcmd' $text   # appcmd only in the printed instructions, the password goes via the API
    Should-BeFalse ($text -match 'appcmd[^\r\n]*processModel\.password') 'wachtwoord op de opdrachtregel van appcmd'
}
Test 'Geen Engelse vraag van PowerShell: -WhatIf en -Confirm bestaan, maar het script vraagt zelf' {
    $text = Get-Content (Join-Path $deploy 'Install-DeskSlot.ps1') -Raw
    Should-Match 'SupportsShouldProcess = \$true, PositionalBinding = \$false' $text
    Should-BeFalse ($text -match 'ConfirmImpact') 'ConfirmImpact'
    Should-BeFalse ($text -match '\.ShouldProcess\(|\.ShouldContinue\(') 'ShouldProcess of ShouldContinue'
    Should-Match '\$ConfirmPreference = ''None''' $text
    $cmd = Get-Command (Join-Path $deploy 'Install-DeskSlot.ps1')
    Should-BeTrue $cmd.Parameters.ContainsKey('WhatIf') '-WhatIf'
    Should-BeTrue $cmd.Parameters.ContainsKey('Confirm') '-Confirm'
    Should-Be 'SwitchParameter' $cmd.Parameters['Yes'].ParameterType.Name
    # -Yes does not clash with a common parameter or start the same as another parameter (PowerShell accepts a short unique start).
    foreach ($n in @($cmd.Parameters.Keys)) { if ($n -ne 'Yes') { Should-BeFalse ($n -like 'Y*') "parameter $n begint ook met Y" } }
}

# ------------------------------------------------------------------ health and event source

$hu = 'https://deskslot.voorbeeld.nl:443/health'
Test 'Gezondheid: alleen 200 met precies "ok" is geslaagd' {
    Should-BeTrue (Test-HealthAnswer -CurlCode 0 -Lines @('ok', '200') -Url $hu).Ok
    $r = Test-HealthAnswer -CurlCode 0 -Lines @('fout', '503') -Url $hu
    Should-BeFalse $r.Ok; Should-Match '503' $r.Message; Should-Match '1003' $r.Message
    Should-BeFalse (Test-HealthAnswer -CurlCode 0 -Lines @('OK', '200') -Url $hu).Ok
    Should-BeFalse (Test-HealthAnswer -CurlCode 0 -Lines @('ok extra', '200') -Url $hu).Ok
    Should-BeFalse (Test-HealthAnswer -CurlCode 0 -Lines @('', '200') -Url $hu).Ok
}
Test 'Gezondheid: geen antwoord, een certificaatfout of geen regels is mislukt (nul, één en meerdere regels)' {
    $r = Test-HealthAnswer -CurlCode 7 -Lines @('curl: (7) Failed to connect') -Url $hu
    Should-BeFalse $r.Ok; Should-Match 'curl 7' $r.Message
    Should-BeFalse (Test-HealthAnswer -CurlCode 60 -Lines @() -Url $hu).Ok
    Should-BeFalse (Test-HealthAnswer -CurlCode 0 -Lines $null -Url $hu).Ok
    Should-BeFalse (Test-HealthAnswer -CurlCode 0 -Lines 'ok' -Url $hu).Ok
}
Test 'Gebeurtenisbron: alleen in het logboek Application is geslaagd' {
    Should-BeTrue (Test-EventSourceState -Log 'Application').Ok
    $r = Test-EventSourceState -Log $null; Should-BeFalse $r.Ok; Should-Match '-Update' $r.Message
    Should-BeFalse (Test-EventSourceState -Log '').Ok
    $r = Test-EventSourceState -Log 'System'; Should-BeFalse $r.Ok; Should-Match 'System' $r.Message
    Should-Be 'DeskSlot' (Get-EventSourceName); Should-Be 'Application' (Get-EventLogName)
}
Test 'Uitrolscript: de bron komt alleen in de lijst als hij ontbreekt, en wordt nooit verplaatst' {
    # The .NET calls of the script are replaced here: a test never makes a real event source.
    function Info([string]$Text) { }
    function Warn([string]$Text) { $script:Warned = $Text }
    function Get-EventSourceLog([string]$Source) { 'Application' }
    Should-BeFalse (Test-EventSourceNeeded)
    function Get-EventSourceLog([string]$Source) { 'System' }
    $script:Warned = ''; Should-BeFalse (Test-EventSourceNeeded); Should-Match 'System' $script:Warned
    function Get-EventSourceLog([string]$Source) { $null }
    Should-BeTrue (Test-EventSourceNeeded)
    $text = Get-Content (Join-Path $deploy 'Install-DeskSlot.ps1') -Raw
    Should-Match 'if \(\$eventNeeded\) \{ \$steps\.Add\(\(New-Step \(T StepEventSource\) \{ Register-EventSource' $text
}
Test 'Uitrolscript: -Verify heeft de controles Gezondheid en Gebeurtenisbron, en -Remove laat de bron staan' {
    $text = Get-Content (Join-Path $deploy 'Install-DeskSlot.ps1') -Raw
    Should-Match "Add-Result 'Beveiligingskoppen'" $text
    Should-Match "Add-Result 'Gezondheid'" $text
    Should-Match "Add-Result 'Gebeurtenisbron'" $text
    Should-Match "Add-Result 'Directory browsing'" $text
    Should-Match '/health' $text
    Should-Match 'Remove-EventLog -Source' $text           # only as advice in the text
    Should-BeFalse ($text -match '(?m)^\s*Remove-EventLog') 'Remove-EventLog als opdracht'
    Should-BeFalse ($text -match '(?m)^\s*\[System\.Diagnostics\.EventLog\]::Delete') 'EventLog Delete'
}

# ------------------------------------------------------------------ security headers
$goodHeaders = @(
    'HTTP/1.1 200 OK',
    'Content-Type: application/json; charset=utf-8',
    'Cache-Control: no-store',
    "content-security-policy: default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'; report-uri /api/csp-report",
    'Reporting-Endpoints: csp="/api/csp-report"',
    'X-Content-Type-Options: nosniff',
    'Referrer-Policy: no-referrer',
    'X-Frame-Options: DENY',
    'Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=(), usb=()',
    'Cross-Origin-Opener-Policy: same-origin',
    'Cross-Origin-Resource-Policy: same-origin',
    'Strict-Transport-Security: max-age=2592000',
    ''
)
Test 'Beveiligingskoppen: alles goed geeft OK met het aantal' {
    $r = Test-SecurityHeaders -CurlCode 0 -Lines $goodHeaders
    Should-BeTrue $r.Ok $r.Message
    Should-Be 'alle 8 beveiligingskoppen met de juiste waarde (ook de afgedwongen CSP), geen Server of X-Powered-By' $r.Message
}
Test 'Beveiligingskoppen: een ontbrekende kop of een andere waarde geeft MISLUKT met de naam' {
    $r = Test-SecurityHeaders -CurlCode 0 -Lines @($goodHeaders | Where-Object { $_ -notmatch '^X-Frame-Options' })
    Should-BeFalse $r.Ok 'ontbrekend'; Should-Be 'X-Frame-Options ontbreekt' $r.Message
    $r = Test-SecurityHeaders -CurlCode 0 -Lines @($goodHeaders | ForEach-Object { $_ -replace '^X-Content-Type-Options: nosniff$', 'X-Content-Type-Options: iets' })
    Should-BeFalse $r.Ok 'andere waarde'; Should-Be 'X-Content-Type-Options heeft een andere waarde (iets)' $r.Message
}
Test 'Beveiligingskoppen: report-only in plaats van de afgedwongen CSP geeft MISLUKT' {
    $ro = @($goodHeaders | ForEach-Object { $_ -replace '^content-security-policy:', 'Content-Security-Policy-Report-Only:' })
    $r = Test-SecurityHeaders -CurlCode 0 -Lines $ro
    Should-BeFalse $r.Ok 'report-only'
    Should-Match 'report-only' $r.Message
    Should-Match 'Content-Security-Policy ontbreekt' $r.Message
}
Test 'Beveiligingskoppen: een Server- of X-Powered-By-kop geeft MISLUKT' {
    $r = Test-SecurityHeaders -CurlCode 0 -Lines (@($goodHeaders) + @('Server: Microsoft-IIS/10.0'))
    Should-BeFalse $r.Ok 'Server'; Should-Match '^de kop Server hoort er niet te zijn' $r.Message
    $r = Test-SecurityHeaders -CurlCode 0 -Lines (@($goodHeaders) + @('x-powered-by: ASP.NET'))
    Should-BeFalse $r.Ok 'X-Powered-By'; Should-Match 'X-Powered-By hoort er niet te zijn' $r.Message
}
Test 'Beveiligingskoppen: geen antwoord geeft MISLUKT; alleen het laatste antwoordblok telt' {
    $r = Test-SecurityHeaders -CurlCode 60 -Lines @()
    Should-BeFalse $r.Ok 'geen antwoord'; Should-Be 'geen antwoord om de koppen te controleren (zie Https)' $r.Message
    $r = Test-SecurityHeaders -CurlCode 0 -Lines (@('HTTP/1.1 100 Continue', 'Server: oud', '') + @($goodHeaders))
    Should-BeTrue $r.Ok $r.Message
}

# ------------------------------------------------------------------ the run: list, question, steps and result
# A run of the real Invoke-Main with the real output functions, in its own powershell.exe, so the answer comes from
# standard input like at a keyboard. Only the mode itself is a fake (IIS is not there): it builds checks and steps.

$scenarioHarness = @'
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$installScript = '__SCRIPT__'
Import-Module (Join-Path (Split-Path $installScript -Parent) 'DeskSlot.Deploy.psm1') -Force
$ast = [System.Management.Automation.Language.Parser]::ParseFile($installScript, [ref]$null, [ref]$null)
foreach ($f in $ast.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.FunctionDefinitionAst] }) { . ([scriptblock]::Create($f.Extent.Text)) }
$script:Started = Get-Date
$script:Log = New-Object System.Collections.Generic.List[string]
$script:TempFolder = $null
$script:RightsRoots = @()
$script:Bound = @{}
$script:TestCertificateName = 'x'
$inetsrv = 'C:\Windows\System32\inetsrv'
__FLAGS__
Initialize-RunState
$script:LogFile = '__LOG__'
$marker = '__MARKER__'
$Verify = $false; $Update = $false; $Remove = $false; $CheckPackage = $false; $RemoveProgramFiles = $false; $SettingsFile = ''
$Yes = $script:AssumeYes -and -not $script:ConfirmFalse
function Install-DeskSlot {
__SCENARIO__
}
exit (Invoke-Main)
'@

function Invoke-RunScenario([string]$Scenario, [string]$Answer = '', [string]$Flags = '', [switch]$NonInteractive) {
    $dir = Join-Path ([System.IO.Path]::GetTempPath()) ('deskslot-run-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $f = $Flags; if (-not $f) { $f = $defaultFlags }
    $file = Join-Path $dir 'run.ps1'; $log = Join-Path $dir 'run.log'; $marker = Join-Path $dir 'uitgevoerd.txt'
    $text = $scenarioHarness.Replace('__SCRIPT__', $installScript).Replace('__LOG__', $log).Replace('__MARKER__', $marker).Replace('__FLAGS__', $f).Replace('__SCENARIO__', $Scenario)
    [System.IO.File]::WriteAllText($file, $text, (New-Object System.Text.UTF8Encoding($true)))
    $args = @('-NoProfile')
    if ($NonInteractive) { $args += '-NonInteractive' }
    $args += @('-ExecutionPolicy', 'Bypass', '-File', $file)
    $out = ($Answer | & powershell.exe @args 2>&1 | Out-String)
    $code = $LASTEXITCODE
    $logText = ''; if (Test-Path -LiteralPath $log) { $logText = [System.IO.File]::ReadAllText($log) }
    $ran = @(); if (Test-Path -LiteralPath $marker) { $ran = @(Get-Content -LiteralPath $marker) }
    Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue
    [pscustomobject]@{ Code = $code; Text = $out; Log = $logText; Ran = $ran; LogPath = $log }
}

$defaultFlags = '$script:WhatIfMode = $false; $script:ConfirmEach = $false; $script:AssumeYes = $false; $script:ConfirmFalse = $false'
$three = @'
    $script:Title = 'DeskSlot bijwerken'
    $script:HeaderRows['Huidige versie'] = '0.1.0 (3e4842d)'
    $script:HeaderRows['Nieuwe versie'] = '0.1.1 (abc1234)'
    $script:HeaderRows['Site'] = 'DeskSlot (https://deskslot.voorbeeld.nl)'
    Start-Check 'Pakket en controlesom'
    Info 'DETAIL-pakket: 312 bestanden in C:\Temp\deskslot-uitrol-123'
    Complete-Check
    Start-Check 'Hosting Bundle'
    Note 'Microsoft.AspNetCore.App 10.0.15 is nieuwer dan de geteste versie 10.0.14; dat is goed.'
    Complete-Check
    $steps = @(
        (New-Step 'App pool stoppen' { Info 'DETAIL-stap-1 Uitgevoerd: appcmd stop'; Add-Content -LiteralPath $marker '1' }),
        (New-Step 'Programma vervangen' { Add-Content -LiteralPath $marker '2' }),
        (New-Step 'App pool starten en wachten op de app' { Add-Content -LiteralPath $marker '3' })
    )
    return (Invoke-Run $steps 'Resultaat: geslaagd. DeskSlot draait nu versie 0.1.1.' @('NA-DE-EINDREGEL'))
'@

Test 'Run: koptekst, controles, alleen de echte wijzigingen in de lijst, één vraag, J gaat door, genummerde stappen en de eindregel' {
    $r = Invoke-RunScenario $three 'J'
    Should-Be 0 $r.Code $r.Text
    $t = $r.Text
    foreach ($want in 'DeskSlot bijwerken', '  Huidige versie : 0.1.0 (3e4842d)', '  Nieuwe versie  : 0.1.1 (abc1234)', '  Logbestand     : ',
        'Controles vooraf:', 'Dit gaat er gebeuren:', '  1. App pool stoppen', '  3. App pool starten en wachten op de app', 'Doorgaan? (J/N): ',
        'Resultaat: geslaagd. DeskSlot draait nu versie 0.1.1.', 'NA-DE-EINDREGEL') { Should-BeTrue ($t.Contains($want)) "<$want> in: $t" }
    Should-Match 'Pakket en controlesom \.+ OK' $t
    Should-Match '\r?\n      Microsoft\.AspNetCore\.App 10\.0\.15 is nieuwer' $t
    Should-Match '\[1/3\] App pool stoppen \.+ OK' $t
    Should-Match '\[3/3\] App pool starten en wachten op de app \.+ OK' $t
    Should-Be '1|2|3' ($r.Ran -join '|')
    Should-BeTrue ($t.IndexOf('Doorgaan?') -lt $t.IndexOf('[1/3]')) 'eerst de vraag, dan de stappen'
    Should-BeFalse ($t -match 'Are you sure|\[Y\] Yes|Yes to All') 'geen Engelse vraag'
    # the details only in the log
    Should-BeFalse ($t -match 'DETAIL-') 'details op het scherm'
    Should-Match 'DETAIL-pakket: 312 bestanden' $r.Log
    Should-Match 'DETAIL-stap-1 Uitgevoerd: appcmd stop' $r.Log
    Should-Match 'Uitgevoerd: Programma vervangen' $r.Log
    Should-Match 'Resultaat: geslaagd' $r.Log
    Should-Match '\[2/3\] Programma vervangen: OK' $r.Log
}
Test 'Run: j (kleine letter) gaat ook door' { $r = Invoke-RunScenario $three 'j'; Should-Be 0 $r.Code; Should-Be '1|2|3' ($r.Ran -join '|') }
Test 'Run: N, Enter, ja, Y en iets anders stoppen met "Niet bevestigd. Er is niets gewijzigd." en afsluitcode 1' {
    foreach ($a in 'N', '', 'ja', 'Y', 'doorgaan') {
        $r = Invoke-RunScenario $three $a
        Should-Be 1 $r.Code "<$a>"
        Should-Count 0 $r.Ran
        Should-BeTrue ($r.Text.Contains('Niet bevestigd. Er is niets gewijzigd.')) "<$a>: $($r.Text)"
        Should-BeTrue ($r.Text.Contains('Resultaat: niets gewijzigd.')) "<$a>"
        Should-BeFalse ($r.Text -match '\[1/3\]') "<$a>: een stap uitgevoerd"
    }
}
Test 'Run: -WhatIf toont koptekst en lijst, vraagt niets en verandert niets' {
    $r = Invoke-RunScenario $three '' ($defaultFlags + '; $script:WhatIfMode = $true')
    Should-Be 0 $r.Code $r.Text
    Should-Count 0 $r.Ran
    Should-BeTrue ($r.Text.Contains('  2. Programma vervangen')) $r.Text
    Should-BeTrue ($r.Text.Contains('Resultaat: niets gewijzigd (WhatIf).')) $r.Text
    Should-BeFalse ($r.Text.Contains('Doorgaan?')) 'geen vraag bij -WhatIf'
    Should-Match '  3\. App pool starten en wachten op de app\r?\n\r?\nResultaat: niets gewijzigd \(WhatIf\)\.' $r.Text
}
Test 'Run: het log heeft de kop "Controles vooraf:" niet los onder de controles' {
    $r = Invoke-RunScenario $three 'J'
    Should-BeFalse ($r.Log -match '(?m)^\d\d:\d\d:\d\d Controles vooraf:') $r.Log
    Should-Match '>> Controle vooraf: Pakket en controlesom' $r.Log
    Should-BeTrue ($r.Text.Contains('Controles vooraf:')) 'de kop op het scherm'
}
Test 'Run: een LET OP in een stap staat in de eindregel; -Confirm vraagt niet bij een stap die alleen leest' {
    $sc = $three.Replace("(New-Step 'App pool starten en wachten op de app' { Add-Content -LiteralPath `$marker '3' })",
        "(New-Step 'Controleren met de controles van -Verify' { Warn 'Directory browsing: de rol is geïnstalleerd'; Add-Content -LiteralPath `$marker '3' } -ReadOnly)")
    $r = Invoke-RunScenario $sc 'J'
    Should-Be 0 $r.Code $r.Text
    Should-BeTrue ($r.Text.Contains('Resultaat: geslaagd (1 keer LET OP). DeskSlot draait nu versie 0.1.1.')) $r.Text
    $r = Invoke-RunScenario $sc "J`nJ" ($defaultFlags + '; $script:ConfirmEach = $true')
    Should-Be 0 $r.Code $r.Text
    Should-Be '1|2|3' ($r.Ran -join '|')
    Should-BeFalse ($r.Text.Contains('[3/3] Controleren met de controles van -Verify. Doorgaan?')) $r.Text
    Should-Match '\[3/3\] Controleren met de controles van -Verify \.+ LET OP' $r.Text
}
Test 'Run: -Yes (en -Confirm:$false) draait zonder vraag, ook zonder interactieve sessie' {
    $r = Invoke-RunScenario $three '' ($defaultFlags + '; $script:AssumeYes = $true') -NonInteractive
    Should-Be 0 $r.Code $r.Text; Should-Be '1|2|3' ($r.Ran -join '|'); Should-BeFalse ($r.Text.Contains('Doorgaan?')) 'geen vraag'
    $r = Invoke-RunScenario $three '' ($defaultFlags + '; $script:AssumeYes = $true; $script:ConfirmFalse = $true') -NonInteractive
    Should-Be 0 $r.Code $r.Text; Should-Be '1|2|3' ($r.Ran -join '|')
}
Test 'Run: zonder interactieve sessie en zonder -Yes een duidelijke melding, geen wachten en niets gewijzigd' {
    $r = Invoke-RunScenario $three 'J' $defaultFlags -NonInteractive
    Should-Be 1 $r.Code $r.Text
    Should-Count 0 $r.Ran
    Should-BeTrue ($r.Text.Contains('Er kan niet om een bevestiging worden gevraagd (geen interactieve sessie). Gebruik -Yes')) $r.Text
    Should-BeTrue ($r.Text.Contains('Resultaat: mislukt; er is niets gewijzigd.')) $r.Text
    Should-BeFalse ($r.Text -match 'NonInteractive mode') 'de Engelse fout van Read-Host'
}
$adminName = @'
    $script:Title = 'DeskSlot installeren'
    $u = Read-AdminUser '__GIVEN__'
    Add-Content -LiteralPath $marker "naam=$u"
    return (Invoke-Run @() 'Resultaat: geslaagd.' @())
'@
Test 'Run: een geweigerde naam voor de eerste beheerder wordt opnieuw gevraagd, met de reden (LN)' {
    $r = Invoke-RunScenario $adminName.Replace('__GIVEN__', '') "sso:jan`nbeheer"
    Should-Be 0 $r.Code $r.Text
    Should-Be 'naam=beheer' ($r.Ran -join '|')
    Should-BeTrue ($r.Text.Contains('Een gebruikersnaam mag geen dubbele punt of haakjes bevatten (: ( of )). Kies een andere naam. Probeer het opnieuw (poging 2 van 3).')) $r.Text
}
Test 'Run: Enter bij de naam slaat de eerste beheerder over' {
    $r = Invoke-RunScenario $adminName.Replace('__GIVEN__', '') ''
    Should-Be 0 $r.Code $r.Text; Should-Be 'naam=' ($r.Ran -join '|')
}
Test 'Run: na drie geweigerde namen stopt het script en is er niets gewijzigd' {
    $r = Invoke-RunScenario $adminName.Replace('__GIVEN__', '') "a:b`n(c)`nd:e"
    Should-Be 1 $r.Code $r.Text
    Should-Count 0 $r.Ran
    Should-BeTrue ($r.Text.Contains('De naam van de eerste beheerder is 3 keer niet geaccepteerd.')) $r.Text
    Should-BeTrue ($r.Text.Contains('Resultaat: mislukt; er is niets gewijzigd.')) $r.Text
}
Test 'Run: een geweigerde naam met -AdminUser stopt vóór de lijst, een goede gaat door' {
    $r = Invoke-RunScenario $adminName.Replace('__GIVEN__', 'sso:nood') ''
    Should-Be 1 $r.Code $r.Text; Should-Count 0 $r.Ran
    Should-BeTrue ($r.Text.Contains('Kies een andere naam. (-AdminUser sso:nood)')) $r.Text
    $r = Invoke-RunScenario $adminName.Replace('__GIVEN__', 'beheer-nood') ''
    Should-Be 0 $r.Code $r.Text; Should-Be 'naam=beheer-nood' ($r.Ran -join '|')
}
Test 'Run: -Confirm vraagt per stap in het Nederlands; N bij een stap stopt daar' {
    $r = Invoke-RunScenario $three "J`nN" ($defaultFlags + '; $script:ConfirmEach = $true')
    Should-Be 1 $r.Code $r.Text
    Should-Be '1' ($r.Ran -join '|')
    Should-BeTrue ($r.Text.Contains('[1/3] App pool stoppen. Doorgaan? (J/N): ')) $r.Text
    Should-BeTrue ($r.Text.Contains('[2/3] Programma vervangen. Doorgaan? (J/N): ')) $r.Text
    Should-BeFalse ($r.Text -match '(?m)^Doorgaan\? \(J/N\)') 'geen vraag vooraf bij -Confirm'
    Should-BeTrue ($r.Text.Contains('Resultaat: gestopt bij stap 2 (niet bevestigd); stap 1 tot en met 1 zijn uitgevoerd.')) $r.Text
    $r = Invoke-RunScenario $three "J`nJ`nJ" ($defaultFlags + '; $script:ConfirmEach = $true')
    Should-Be 0 $r.Code $r.Text; Should-Be '1|2|3' ($r.Ran -join '|')
    $r = Invoke-RunScenario $three 'N' ($defaultFlags + '; $script:ConfirmEach = $true')
    Should-Be 1 $r.Code; Should-Count 0 $r.Ran; Should-BeTrue ($r.Text.Contains('Resultaat: gestopt bij stap 1 (niet bevestigd); er is niets gewijzigd.')) $r.Text
}
Test 'Run: een optionele stap die bij -Confirm niet wordt bevestigd, is OVERGESLAGEN en de rest gaat door' {
    $sc = $three.Replace("(New-Step 'Programma vervangen' { Add-Content -LiteralPath `$marker '2' })", "(New-Step 'Kopie opruimen' { Add-Content -LiteralPath `$marker '2' } -Optional)")
    $r = Invoke-RunScenario $sc "J`nN`nJ" ($defaultFlags + '; $script:ConfirmEach = $true')
    Should-Be 0 $r.Code $r.Text
    Should-Be '1|3' ($r.Ran -join '|')
    Should-Match '\[2/3\] Kopie opruimen \.+ OVERGESLAGEN' $r.Text
}
Test 'Run: niets te wijzigen zegt dat en vraagt niets (nul stappen); één stap werkt ook' {
    $none = $three.Replace("return (Invoke-Run `$steps", "return (Invoke-Run @()")
    $r = Invoke-RunScenario $none ''
    Should-Be 0 $r.Code $r.Text
    Should-BeTrue ($r.Text.Contains('Er is niets te wijzigen.')) $r.Text
    Should-BeTrue ($r.Text.Contains('Resultaat: niets gewijzigd.')) $r.Text
    Should-BeFalse ($r.Text.Contains('Doorgaan?')) 'geen vraag'
    Should-BeFalse ($r.Text.Contains('Dit gaat er gebeuren:')) 'geen lijst'
    $one = $three.Replace("return (Invoke-Run `$steps", "return (Invoke-Run @(`$steps[0])")
    $r = Invoke-RunScenario $one 'J'
    Should-Be 0 $r.Code $r.Text; Should-Be '1' ($r.Ran -join '|'); Should-Match '\[1/1\] App pool stoppen \.+ OK' $r.Text
}
Test 'Run: een mislukte stap geeft MISLUKT met de reden, stopt de rest en noemt het logbestand' {
    $sc = $three.Replace("(New-Step 'Programma vervangen' { Add-Content -LiteralPath `$marker '2' })",
        "(New-Step 'Programma vervangen' { Info 'DETAIL-robocopy code 9'; Stop-Script 'Kopiëren mislukt (robocopy, code 9).' } -OnFailure @('De app pool staat stil; teruggaan: handleiding installatie.'))")
    $r = Invoke-RunScenario $sc 'J'
    Should-Be 1 $r.Code $r.Text
    Should-Be '1' ($r.Ran -join '|')
    Should-Match '\[2/3\] Programma vervangen \.+ MISLUKT' $r.Text
    Should-Match '(?m)^      Kopiëren mislukt \(robocopy, code 9\)\.' $r.Text
    Should-Match '(?m)^      De app pool staat stil; teruggaan' $r.Text
    Should-BeFalse ($r.Text -match '\[3/3\]') 'stap 3 na een fout'
    Should-BeTrue ($r.Text.Contains('Resultaat: mislukt bij stap 2. De details staan in het logbestand:')) $r.Text
    Should-BeTrue ($r.Text.Contains("  $($r.LogPath)")) 'het pad van het logbestand onder de eindregel'
    Should-BeFalse ($r.Text -match 'DETAIL-') 'details op het scherm'
    Should-Match 'DETAIL-robocopy code 9' $r.Log
}
Test 'Run: een mislukte controle van -Verify in een stap geeft afsluitcode 2; LET OP in een stap laat de run doorgaan' {
    $sc = $three.Replace("(New-Step 'Programma vervangen' { Add-Content -LiteralPath `$marker '2' })",
        "(New-Step 'Programma vervangen' { Warn 'Directory browsing: de rol is geïnstalleerd'; Add-Content -LiteralPath `$marker '2' })").Replace(
        "(New-Step 'App pool starten en wachten op de app' { Add-Content -LiteralPath `$marker '3' })",
        "(New-Step 'Controleren' { `$script:FailCode = 2; Stop-Script '1 van de 19 controles zijn mislukt:' -Detail @('Https: geen antwoord') })")
    $r = Invoke-RunScenario $sc 'J'
    Should-Be 2 $r.Code $r.Text
    Should-Match '\[2/3\] Programma vervangen \.+ LET OP' $r.Text
    Should-Match '(?m)^      Directory browsing: de rol is geïnstalleerd' $r.Text
    Should-Match '\[3/3\] Controleren \.+ MISLUKT' $r.Text
    Should-Match '(?m)^      Https: geen antwoord' $r.Text
}
Test 'Run: een onverwachte fout in een stap is MISLUKT met één regel; de stack staat alleen in het logbestand' {
    $sc = $three.Replace("(New-Step 'Programma vervangen' { Add-Content -LiteralPath `$marker '2' })", "(New-Step 'Programma vervangen' { throw 'kapot-in-de-stap' })")
    $r = Invoke-RunScenario $sc 'J'
    Should-Be 1 $r.Code $r.Text
    Should-Match '(?m)^      Onverwachte fout: kapot-in-de-stap' $r.Text
    Should-BeFalse ($r.Text -match '(?m)^\s*bij ') 'de stack op het scherm'
    Should-Match 'bij ' $r.Log
}
Test 'Run: een mislukte controle vooraf toont de koptekst, MISLUKT met de reden en wijzigt niets' {
    $sc = $three.Replace("    Start-Check 'Hosting Bundle'", "    Start-Check 'Hosting Bundle'`n    Stop-Script 'Microsoft.AspNetCore.App 10.0.12 is ouder dan de versie waarmee de app is getest (10.0.14).'")
    $r = Invoke-RunScenario $sc 'J'
    Should-Be 1 $r.Code $r.Text
    Should-Count 0 $r.Ran
    Should-BeTrue ($r.Text.Contains('DeskSlot bijwerken')) $r.Text
    Should-Match 'Pakket en controlesom \.+ OK' $r.Text
    Should-Match 'Hosting Bundle \.+ MISLUKT' $r.Text
    Should-Match '(?m)^      Microsoft\.AspNetCore\.App 10\.0\.12 is ouder' $r.Text
    Should-BeFalse ($r.Text.Contains('Dit gaat er gebeuren:')) 'geen lijst na een mislukte controle'
    Should-BeTrue ($r.Text.Contains('Resultaat: mislukt; er is niets gewijzigd. De details staan in het logbestand:')) $r.Text
}
Test 'Run: een stap waarin de app iets vraagt (de eerste beheerder) krijgt zijn regel na de vraag' {
    $sc = $three.Replace("(New-Step 'Programma vervangen' { Add-Content -LiteralPath `$marker '2' })", "(New-Step 'Eerste beheerder beheer aanmaken' { Write-Host 'Wachtwoord (minimaal 14 tekens): '; Add-Content -LiteralPath `$marker '2' } -Interactive)")
    $r = Invoke-RunScenario $sc 'J'
    Should-Be 0 $r.Code $r.Text
    Should-Match '\[2/3\] Eerste beheerder beheer aanmaken:\r?\nWachtwoord \(minimaal 14 tekens\): \r?\n\[2/3\] Eerste beheerder beheer aanmaken \.+ OK' $r.Text
}
Test 'Uitrolscript: de recycle-proef alleen na een eerste installatie, als één regel; het oude blok is weg' {
    $text = Get-Content $installScript -Raw
    Should-Be 1 ([regex]::Matches($text, 'T RecycleTodo').Count)
    Should-Match 'if \(\$first\) \{ \$after \+= \(T RecycleTodo\) \}' $text
    Should-BeFalse ($text -match 'Handmatige controle') 'het oude blok'
    Should-Be 'Nog doen met de hand: de recycle-proef (handleiding installatie, kopje 7. Controleren, stap 2).' (Get-DeployText RecycleTodo)
    $handbook = [System.IO.File]::ReadAllText((Join-Path (Split-Path (Split-Path $deploy -Parent) -Parent) 'docs\HANDLEIDING-INSTALLATIE.md'))
    Should-Match '(?m)^## 7\. Controleren\r?$' $handbook
    Should-Match '(?m)^2\. \*\*Ingelogd blijven na een recycle\.\*\*' $handbook
}
Test 'Uitrolscript: -Yes samen met -Confirm wordt geweigerd; -Confirm:$false samen met -Yes niet' {
    $r = Invoke-InstallScript '-Verify -SiteName DeskSlotNietBestaand -Yes -Confirm'
    Should-Be 1 $r.Code; Should-BeTrue ($r.Text.Contains('Kies -Yes (geen vragen) of -Confirm (een vraag per stap), niet allebei.')) $r.Text
    $r = Invoke-InstallScript '-Verify -SiteName DeskSlotNietBestaand -Yes -Confirm:$false'
    Should-BeFalse ($r.Text.Contains('niet allebei')) $r.Text
    Should-BeFalse ($r.Text -match 'Onverwachte fout') $r.Text
}

# ------------------------------------------------------------------ result

Remove-Item -LiteralPath $zipTmp -Recurse -Force -ErrorAction SilentlyContinue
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
