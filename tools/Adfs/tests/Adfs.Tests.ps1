<#
    Tests for tools/Adfs (Configure-AdfsDeskSlot.ps1 and DeskSlot.Adfs.psm1) in Windows PowerShell 5.1, with fake
    ADFS cmdlets (AdfsFakes.ps1) that record their calls. No real ADFS needed. Run by dotnet test
    (tests/DeskSlot.Tests/DeployScriptTests.cs, AdfsScriptTests), one xUnit test per "Test '<name>'".
    By hand:  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Adfs\tests\Adfs.Tests.ps1
    Neutral example values only (deskslot.example.nl, http://schemas.voorbeeld.nl/claims).
#>
param([string]$ResultFile)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$adfsFolder = Split-Path $PSScriptRoot -Parent
$configure = Join-Path $adfsFolder 'Configure-AdfsDeskSlot.ps1'
Import-Module (Join-Path $adfsFolder 'DeskSlot.Adfs.psm1') -Force
. (Join-Path $PSScriptRoot 'AdfsFakes.ps1')

$script:Results = New-Object System.Collections.Generic.List[object]
function Test([string]$Name, [scriptblock]$Body) {
    Reset-FakeAdfs
    try { & $Body; $r = [pscustomobject]@{ name = $Name; ok = $true; message = '' } }
    catch { $r = [pscustomobject]@{ name = $Name; ok = $false; message = "$($_.Exception.Message) (regel $($_.InvocationInfo.ScriptLineNumber))" } }
    $script:Results.Add($r)
}
function Should-Be($Expected, $Actual, [string]$What = '') { if (-not ("$Expected" -ceq "$Actual")) { throw "verwacht <$Expected>, gevonden <$Actual> $What" } }
function Should-BeTrue($Value, [string]$What = '') { if (-not $Value) { throw "verwacht waar: $What" } }
function Should-BeFalse($Value, [string]$What = '') { if ($Value) { throw "verwacht onwaar: $What" } }
function Should-Match([string]$Pattern, $Actual) { if (-not ("$Actual" -match $Pattern)) { throw "<$(("$Actual").Substring(0, [Math]::Min(600, "$Actual".Length)))> past niet bij /$Pattern/" } }
function Should-Count([int]$Expected, $Items, [string]$What = '') { $n = 0; if ($null -ne $Items) { $n = @($Items).Count }; if ($n -ne $Expected) { throw "verwacht $Expected, gevonden ${n} $What" } }

$base = @{ HostNaam = 'deskslot.example.nl'; Namespace = 'http://schemas.voorbeeld.nl/claims'; JaOpAlles = $true }
function Run-Configure([hashtable]$Extra = @{}) {
    $p = @{}
    foreach ($k in $base.Keys) { $p[$k] = $base[$k] }
    foreach ($k in $Extra.Keys) { $p[$k] = $Extra[$k] }
    if (-not $p.ContainsKey('Modus') -and -not $p.ContainsKey('Controleren')) { $p['Modus'] = 'Uitvoeren' }
    $text = (& $configure @p *>&1 | Out-String -Width 4096)
    [pscustomobject]@{ Code = $LASTEXITCODE; Text = $text }
}
function Input-Default { [ordered]@{ HostNaam = 'deskslot.example.nl'; ClientId = 'deskslot-web'; GroepNaam = 'DeskSlot (deskslot-web)'; GroepId = 'deskslot-web-groep'
        ServerNaam = 'DeskSlot webapplicatie (deskslot-web)'; ApiNaam = 'DeskSlot API (deskslot-web)'; GroepNaamGekozen = $false; ServerNaamGekozen = $false; ApiNaamGekozen = $false; Namespace = 'http://schemas.voorbeeld.nl/claims'; Autoriteit = ''
        Scopes = @('openid', 'profile', 'email', 'allatclaims'); Beleid = 'Permit everyone'; ExtraRedirectUri = @(); ClaimBeschrijvingen = $true; RegelsToevoegen = $false; NieuwGeheim = $false } }
function Get-RulesFromSteps($Invoer) {
    $code = (@(Get-AdfsSteps -Invoer $Invoer)[0]).Code
    $sb = [scriptblock]::Create($code + "`r`n" + 'return $regels')
    return (& $sb)
}
function Set-CompleteState {
    # Everything already in ADFS exactly as the script would create it.
    $i = Input-Default
    $rules = Get-RulesFromSteps $i
    [void]$global:FakeAdfs.Groups.Add([pscustomobject]@{ Name = $i.GroepNaam; ApplicationGroupIdentifier = $i.GroepId })
    [void]$global:FakeAdfs.ServerApps.Add([pscustomobject]@{ Name = $i.ServerNaam; ApplicationGroupIdentifier = $i.GroepId; Identifier = $i.ClientId; RedirectUri = @('https://deskslot.example.nl/signin-oidc', 'https://deskslot.example.nl/'); ClientSecret = $null })
    [void]$global:FakeAdfs.WebApis.Add([pscustomobject]@{ Name = $i.ApiNaam; ApplicationGroupIdentifier = $i.GroepId; Identifier = @($i.ClientId); AccessControlPolicyName = $i.Beleid; IssuanceTransformRules = $rules })
    [void]$global:FakeAdfs.Permissions.Add([pscustomobject]@{ ClientRoleIdentifier = $i.ClientId; ServerRoleIdentifier = $i.ClientId; ScopeNames = @($i.Scopes) })
    foreach ($t in 'samaccountname', 'company', 'department', 'givenname', 'objectguid', 'consistencyguid') { [void]$global:FakeAdfs.Claims.Add([pscustomobject]@{ Name = $t; ClaimType = "$($i.Namespace)/$t" }) }
}
$tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('deskslot-adfstest-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null

# ------------------------------------------------------------------ claim rules

Test 'Claimregels: geen $, acht @RuleName-blokken, param = c.Value bij elke regel met een query' {
    $rules = Get-RulesFromSteps (Input-Default)
    Should-BeFalse ($rules -match '\$') 'een $ in de regels'
    Should-Count 8 @([regex]::Matches($rules, '@RuleName'))
    Should-Be (@([regex]::Matches($rules, 'query\s*=')).Count) (@([regex]::Matches($rules, 'param = c\.Value\b')).Count)
    Should-Count 6 @([regex]::Matches($rules, 'param = c\.Value\b'))
    Should-Match '@RuleName = "Voornaam \(givenName\)"' $rules
    Should-Match 'types = \("http://schemas\.voorbeeld\.nl/claims/givenname"\), query = ";givenName;\{0\}", param = c\.Value\);' $rules
    foreach ($b in ($rules -split '(?m)^(?=@RuleName)' | Where-Object { $_.Trim() })) { Should-BeTrue ($b.Trim().EndsWith(';')) "regel eindigt niet op ;" }
    Should-Match 'http://schemas\.voorbeeld\.nl/claims/objectguid' $rules
}
Test 'Claimregels: elke voorwaarde en elke issue staat op één regel van de gegenereerde code' {
    $code = (@(Get-AdfsSteps -Invoer (Input-Default))[0]).Code
    foreach ($line in ($code -split "`r`n" | Where-Object { $_ -match 'c:\[' -or $_ -match '=> issue' })) { Should-Match '^\s+\(?''.*''( \+ \$ns \+ ''.*'')*\)?,?$' $line }
}

# ------------------------------------------------------------------ input

Test 'Invoer: een goede invoer heeft geen problemen' { Should-Count 0 (Test-AdfsInput (Input-Default)) }
Test 'Invoer: foute hostnamen worden geweigerd' {
    foreach ($bad in 'https://deskslot.example.nl', 'deskslot.example.nl/admin', '192.0.2.10', 'deskslot', 'service plein.example.nl', '') {
        $i = Input-Default; $i.HostNaam = $bad
        Should-BeTrue (@(Test-AdfsInput $i).Count -gt 0) "<$bad>"
    }
    $i = Input-Default; $i.HostNaam = 'deskslot.example.nl:5444'; Should-Count 0 (Test-AdfsInput $i)
}
Test 'Invoer: namespace met slash aan het eind of zonder URL wordt geweigerd' {
    foreach ($bad in 'http://schemas.voorbeeld.nl/claims/', 'schemas.voorbeeld.nl/claims', 'http://schemas voorbeeld.nl') {
        $i = Input-Default; $i.Namespace = $bad
        Should-BeTrue (@(Test-AdfsInput $i).Count -gt 0) "<$bad>"
    }
}
Test 'Invoer: spaties of aanhalingstekens in identifiers worden geweigerd' {
    foreach ($k in 'ClientId', 'GroepId') { foreach ($bad in 'deskslot web', 'a''b', 'a$b') { $i = Input-Default; $i[$k] = $bad; Should-BeTrue (@(Test-AdfsInput $i).Count -gt 0) "$k <$bad>" } }
}
Test 'Invoer: de namespace wordt afgeleid van de hostnaam' {
    Should-Be 'http://schemas.example.nl/claims' (Get-DefaultNamespace 'deskslot.example.nl')
    Should-Be 'http://schemas.example.nl/claims' (Get-DefaultNamespace 'deskslot.example.nl:5444')
}
Test 'Invoer: een client-ID van een andere toepassing stopt het script zonder wijziging' {
    [void]$global:FakeAdfs.ServerApps.Add([pscustomobject]@{ Name = 'Andere app'; ApplicationGroupIdentifier = 'andere-groep'; Identifier = 'deskslot-web'; RedirectUri = @('https://andere.example.nl/'); ClientSecret = $null })
    $r = Run-Configure
    Should-Be 1 $r.Code
    Should-Match 'al in gebruik buiten de groep' $r.Text
    Should-Count 0 (Get-FakeWrites)
}
Test 'Invoer: een foute invoer stopt vóór ADFS wordt aangeraakt' {
    $r = Run-Configure @{ HostNaam = 'https://deskslot.example.nl/' }
    Should-Be 1 $r.Code; Should-Match 'zonder https://' $r.Text
    Should-Count 0 @($global:FakeAdfs.Calls)
}

# ------------------------------------------------------------------ existing things stay

Test 'Vanaf nul: alles wordt aangemaakt in de goede volgorde' {
    $r = Run-Configure
    Should-Be 0 $r.Code $r.Text
    $writes = @(Get-FakeWrites | ForEach-Object { $_.Name })
    Should-Be 'Add-AdfsClaimDescription,Add-AdfsClaimDescription,Add-AdfsClaimDescription,Add-AdfsClaimDescription,Add-AdfsClaimDescription,Add-AdfsClaimDescription,New-AdfsApplicationGroup,Add-AdfsServerApplication,Add-AdfsWebApiApplication,Grant-AdfsApplicationPermission' ($writes -join ',')
    $web = @(Get-FakeWrites | Where-Object { $_.Name -eq 'Add-AdfsWebApiApplication' })[0].Params
    Should-Be 'deskslot-web' (@($web.Identifier) -join ','); Should-Be 'Permit everyone' $web.AccessControlPolicyName
    Should-Count 8 @([regex]::Matches($web.IssuanceTransformRules, '@RuleName'))
    $srv = @(Get-FakeWrites | Where-Object { $_.Name -eq 'Add-AdfsServerApplication' })[0].Params
    Should-Be 'https://deskslot.example.nl/signin-oidc,https://deskslot.example.nl/' (@($srv.RedirectUri) -join ',')
    Should-BeTrue $srv.GenerateClientSecret 'GenerateClientSecret'
    Should-Match 'autoriteit|Autoriteit\s+https://adfs\.voorbeeld\.nl/adfs' $r.Text
}
Test 'Alles bestaat al: geen enkele schrijvende opdracht, en de uitvoer zegt het' {
    Set-CompleteState
    $r = Run-Configure
    Should-Be 0 $r.Code $r.Text
    Should-Count 0 (Get-FakeWrites) ((Get-FakeWrites | ForEach-Object { $_.Name }) -join ',')
    Should-Match 'Bestaat al, niet aangeraakt: Application Group deskslot-web-groep' $r.Text
    Should-Match 'alle acht regels aanwezig' $r.Text
    Should-Match 'geheim niet aangeraakt' $r.Text
}
Test 'De groep bestaat, de Web API niet: alleen de ontbrekende stappen' {
    Set-CompleteState
    $global:FakeAdfs.WebApis.Clear(); $global:FakeAdfs.Permissions.Clear()
    $r = Run-Configure
    Should-Be 0 $r.Code $r.Text
    Should-Be 'Add-AdfsWebApiApplication,Grant-AdfsApplicationPermission' ((Get-FakeWrites | ForEach-Object { $_.Name }) -join ',')
}
Test 'Afwijkende namen of beleid worden getoond en niet gewijzigd' {
    Set-CompleteState
    $global:FakeAdfs.Groups[0].Name = 'Andere naam'
    $global:FakeAdfs.WebApis[0].AccessControlPolicyName = 'Permit specific group'
    $r = Run-Configure @{ GroepNaam = 'DeskSlot (deskslot-web)' }
    Should-Count 0 (Get-FakeWrites)
    Should-Match 'Afwijking: Application Group deskslot-web-groep heet ''Andere naam'', opgegeven' $r.Text
    Should-Match 'beleid ''Permit specific group''' $r.Text
}
Test 'Een andere groepsnaam zonder -GroepNaam is geen afwijking, alleen een melding' {
    Set-CompleteState
    $global:FakeAdfs.Groups[0].Name = 'Reserveringssysteem DeskSlot'
    $global:FakeAdfs.ServerApps[0].Name = 'DeskSlot webapplicatie'
    $global:FakeAdfs.WebApis[0].Name = 'DeskSlot API'
    $r = Run-Configure
    Should-Be 0 $r.Code $r.Text
    Should-Count 0 (Get-FakeWrites)
    Should-BeFalse ($r.Text -match 'Afwijking') 'geen afwijking'
    Should-Match 'Bestaat al, niet aangeraakt: Application Group deskslot-web-groep \(naam ''Reserveringssysteem DeskSlot''\)' $r.Text
}
Test 'Namen: de standaardnamen komen van het client-ID' {
    $n = Get-AdfsDefaultNames -ClientId 'deskslot-scripttest2'
    Should-Be 'deskslot-scripttest2-groep' $n.GroepId
    Should-Be 'DeskSlot webapplicatie (deskslot-scripttest2)' $n.ServerNaam
    Should-Be 'DeskSlot API (deskslot-scripttest2)' $n.ApiNaam
    Should-Be 'deskslot-web-groep' (Get-AdfsDefaultNames -ClientId 'deskslot-web').GroepId
    $r = Run-Configure @{ ClientId = 'deskslot-scripttest2' }
    Should-Be 0 $r.Code $r.Text
    $srv = @(Get-FakeWrites | Where-Object { $_.Name -eq 'Add-AdfsServerApplication' })[0].Params
    Should-Be 'DeskSlot webapplicatie (deskslot-scripttest2)' $srv.Name
    Should-Be 'deskslot-scripttest2-groep' $srv.ApplicationGroupIdentifier
}
Test 'Namen: een bezette naam stopt het script in de controle vooraf, vóór er iets wordt aangemaakt' {
    [void]$global:FakeAdfs.ServerApps.Add([pscustomobject]@{ Name = 'DeskSlot webapplicatie'; ApplicationGroupIdentifier = 'oude-groep'; Identifier = 'oude-app'; RedirectUri = @(); ClientSecret = $null })
    [void]$global:FakeAdfs.WebApis.Add([pscustomobject]@{ Name = 'DeskSlot API'; ApplicationGroupIdentifier = 'oude-groep'; Identifier = @('oude-app'); AccessControlPolicyName = 'Permit everyone'; IssuanceTransformRules = '' })
    $r = Run-Configure @{ ClientId = 'deskslot-scripttest2'; ServerNaam = 'DeskSlot webapplicatie'; ApiNaam = 'DeskSlot API' }
    Should-Be 1 $r.Code
    Should-Count 0 (Get-FakeWrites)
    Should-Match 'al in gebruik door de client oude-app; kies een andere naam met -ServerNaam' $r.Text
    Should-Match 'kies een andere naam met -ApiNaam' $r.Text
    Should-Match 'niets aangemaakt, gewijzigd of verwijderd' $r.Text
    # -Controleren meldt het ook
    Reset-FakeAdfs
    [void]$global:FakeAdfs.ServerApps.Add([pscustomobject]@{ Name = 'DeskSlot webapplicatie'; ApplicationGroupIdentifier = 'oude-groep'; Identifier = 'oude-app'; RedirectUri = @(); ClientSecret = $null })
    $r = Run-Configure @{ Controleren = $true; ClientId = 'deskslot-scripttest2'; ServerNaam = 'DeskSlot webapplicatie' }
    Should-Be 1 $r.Code
    Should-Match 'kies een andere naam met -ServerNaam' $r.Text
    # a native client with that name also counts
    Reset-FakeAdfs
    [void]$global:FakeAdfs.NativeApps.Add([pscustomobject]@{ Name = 'DeskSlot webapplicatie (deskslot-web)'; Identifier = 'mobiel' })
    $r = Run-Configure
    Should-Be 1 $r.Code; Should-Match 'door de client mobiel' $r.Text
}
Test 'Fout van ADFS (MSIS7605): begrijpelijke melding met de oplossing, wat al is aangemaakt, en de ruwe tekst alleen in het log' {
    $global:FakeAdfs.FailOn['Add-AdfsServerApplication'] = 'MSIS7605: The client name must be unique. RUWE-TEKST-123'
    $r = Run-Configure @{ GeenClaimBeschrijvingen = $true }
    Should-Be 1 $r.Code
    Should-Match 'Fout in Stap 4: Servertoepassing \(client\) met redirect-URI''s, bij het commando Add-AdfsServerApplication' $r.Text
    Should-Match 'al in gebruik door een andere client \(MSIS7605' $r.Text
    Should-Match '-ServerNaam' $r.Text
    Should-Match 'Wel gedaan voor de fout:\s+aangemaakt: Application Group deskslot-web-groep' $r.Text
    Should-Match 'Opnieuw draaien is veilig' $r.Text
    Should-BeFalse ($r.Text -match 'RUWE-TEKST-123') 'de ruwe tekst hoort niet op het scherm'
    $log = [regex]::Match($r.Text, 'logbestand: (\S+\.log)').Groups[1].Value
    Should-Match 'RUWE-TEKST-123' (Get-Content -LiteralPath $log -Raw)
    Remove-Item -LiteralPath $log
    Should-Be 'New-AdfsApplicationGroup,Add-AdfsServerApplication' ((Get-FakeWrites | ForEach-Object { $_.Name }) -join ',')
}
Test 'Fout in het gegenereerde bestand: dezelfde begrijpelijke melding' {
    $gen = Join-Path $tmp 'fout.ps1'
    Run-Configure @{ Modus = 'Genereren'; UitvoerBestand = $gen; GeenClaimBeschrijvingen = $true } | Out-Null
    $text = (Get-Content -LiteralPath $gen -Raw).Replace('$script:AllConfirmed = $false', '$script:AllConfirmed = $true')
    [System.IO.File]::WriteAllText($gen, $text, (New-Object System.Text.UTF8Encoding($true)))
    $global:FakeAdfs.FailOn['Add-AdfsWebApiApplication'] = 'MSIS7605: The name must be unique. RUWE-TEKST-456'
    $fakes = Join-Path $PSScriptRoot 'AdfsFakes.ps1'
    $out = (& powershell.exe -NoProfile -ExecutionPolicy Bypass -Command ". '$fakes'; `$global:FakeAdfs.FailOn['Add-AdfsWebApiApplication'] = 'MSIS7605: The name must be unique. RUWE-TEKST-456'; & '$gen'; exit `$LASTEXITCODE" 2>&1 | Out-String -Width 4096)
    Should-Be 1 $LASTEXITCODE $out
    Should-Match 'bij het commando Add-AdfsWebApiApplication' $out
    Should-Match '-ApiNaam' $out
    Should-Match 'aangemaakt: Servertoepassing deskslot-web' $out
    Should-BeFalse ($out -match 'RUWE-TEKST-456') 'de ruwe tekst hoort niet op het scherm'
}
Test 'Enkelvoud en meervoud: één ontbrekende regel als hele zin, nergens (en) of (s)' {
    Set-CompleteState
    $rules = $global:FakeAdfs.WebApis[0].IssuanceTransformRules
    $global:FakeAdfs.WebApis[0].IssuanceTransformRules = (($rules -split '(?=@RuleName)') | Where-Object { $_ -notmatch 'Afdeling' }) -join ''
    $r = Run-Configure
    Should-Match 'Web API deskslot-web: 1 ontbrekende regel: Afdeling \(department\)' $r.Text
    Should-BeFalse ($r.Text -match '1 ontbrekende regels') 'geen "1 ontbrekende regels"'
    $r = Run-Configure @{ RegelsToevoegen = $true }
    Should-Match 'De ontbrekende regel achter de bestaande zetten \(Afdeling' $r.Text
    Get-ChildItem -LiteralPath $adfsFolder -Filter 'adfs-regels-*.txt' | Sort-Object LastWriteTime | Select-Object -Last 1 | ForEach-Object { Remove-Item -LiteralPath $_.FullName }
    foreach ($s in @(Get-AdfsSteps -Invoer (Input-Default)) + @(Get-AdfsSteps -Invoer (Input-Default) -Remove)) { Should-BeFalse ($s.Code -match '\((en|s)\)') "(en) of (s) in stap $($s.Number)" }
    Should-BeFalse ((Get-AdfsHelperCode) -match '\w\((en|s)\)') '(en) of (s) in de hulpfuncties'
}
Test 'Voornaam: een bestaande Web API met de zeven oude regels krijgt met -RegelsToevoegen alleen de regel Voornaam' {
    Set-CompleteState
    $rules = $global:FakeAdfs.WebApis[0].IssuanceTransformRules
    $old = (($rules -split '(?=@RuleName)') | Where-Object { $_ -notmatch 'Voornaam' }) -join ''
    $global:FakeAdfs.WebApis[0].IssuanceTransformRules = $old
    $r = Run-Configure
    Should-Match 'Web API deskslot-web: 1 ontbrekende regel: Voornaam \(givenName\)' $r.Text
    Should-Count 0 (Get-FakeWrites)
    $r = Run-Configure @{ RegelsToevoegen = $true }
    $set = @(Get-FakeWrites | Where-Object { $_.Name -eq 'Set-AdfsWebApiApplication' })
    Should-Count 1 $set
    $new = $set[0].Params.IssuanceTransformRules
    Should-BeTrue ($new.StartsWith($old.TrimEnd())) 'de oude regels staan vooraan, ongewijzigd'
    Should-Count 8 @([regex]::Matches($new, '@RuleName'))
    Should-Count 1 @([regex]::Matches($new, '@RuleName = "Voornaam \(givenName\)"'))
    Should-BeFalse ($new -match '\$') 'een $ in de regels'
    Get-ChildItem -LiteralPath $adfsFolder -Filter 'adfs-regels-*.txt' | Sort-Object LastWriteTime | Select-Object -Last 1 | ForEach-Object { Remove-Item -LiteralPath $_.FullName }
}
Test 'Redirect-URI''s: ontbrekende worden toegevoegd, bestaande nooit verwijderd' {
    Set-CompleteState
    $global:FakeAdfs.ServerApps[0].RedirectUri = @('https://deskslot.example.nl/signin-oidc', 'https://localhost:5443/signin-oidc')
    $r = Run-Configure @{ ExtraRedirectUri = @('https://localhost:5443/') }
    $set = @(Get-FakeWrites)
    Should-Count 1 $set
    Should-Be 'Set-AdfsServerApplication' $set[0].Name
    Should-Be 'https://deskslot.example.nl/signin-oidc,https://localhost:5443/signin-oidc,https://deskslot.example.nl/,https://localhost:5443/' (@($set[0].Params.RedirectUri) -join ',')
    Should-BeFalse $set[0].Params.ContainsKey('ResetClientSecret') 'geen nieuw geheim'
}
Test 'Claimregels: een bestaande Web API met andere regels wordt zonder -RegelsToevoegen niet gewijzigd' {
    Set-CompleteState
    $old = "@RuleName = ""objectGUID""`r`nc:[Type == ""x""] => issue(claim = c);`r`n`r`n@RuleName = ""Eigen regel""`r`nc:[Type == ""y""] => issue(claim = c);"
    $global:FakeAdfs.WebApis[0].IssuanceTransformRules = $old
    $r = Run-Configure
    Should-Count 0 (Get-FakeWrites)
    Should-Match 'ontbrekende regels: Kern: upn, e-mail, naam en samaccountname; Organisatie \(company\)' $r.Text
    Should-Be $old $global:FakeAdfs.WebApis[0].IssuanceTransformRules
}
Test 'Claimregels: met -RegelsToevoegen eerst een back-up, dan alleen de ontbrekende regels erachter' {
    Set-CompleteState
    $old = "@RuleName = ""objectGUID""`r`nc:[Type == ""x""] => issue(claim = c);`r`n`r`n@RuleName = ""Eigen regel""`r`nc:[Type == ""y""] => issue(claim = c);"
    $global:FakeAdfs.WebApis[0].IssuanceTransformRules = $old
    $before = @(Get-ChildItem -LiteralPath $adfsFolder -Filter 'adfs-regels-*.txt').Count
    $r = Run-Configure @{ RegelsToevoegen = $true }
    $set = @(Get-FakeWrites)
    Should-Be 'Set-AdfsWebApiApplication' (($set | ForEach-Object { $_.Name }) -join ',')
    $new = $set[0].Params.IssuanceTransformRules
    Should-BeTrue ($new.StartsWith($old)) 'de oude regels staan vooraan, ongewijzigd'
    Should-Count 9 @([regex]::Matches($new, '@RuleName'))
    Should-Count 1 @([regex]::Matches($new, '@RuleName = "objectGUID"'))
    $backups = @(Get-ChildItem -LiteralPath $adfsFolder -Filter 'adfs-regels-*.txt')
    Should-Be ($before + 1) $backups.Count
    $latest = $backups | Sort-Object LastWriteTime | Select-Object -Last 1
    Should-Be $old ([System.IO.File]::ReadAllText($latest.FullName))
    Remove-Item -LiteralPath $latest.FullName
}

# ------------------------------------------------------------------ the client secret

Test 'Geheim: een nieuw geheim alleen met -NieuwGeheim, en alleen voor een bestaande servertoepassing in de eigen groep' {
    Set-CompleteState
    Run-Configure | Out-Null
    Should-Count 0 @(Get-FakeWrites | Where-Object { $_.Params.ContainsKey('ResetClientSecret') })
    Reset-FakeAdfs; Set-CompleteState
    Run-Configure @{ NieuwGeheim = $true } | Out-Null
    $reset = @(Get-FakeWrites | Where-Object { $_.Name -eq 'Set-AdfsServerApplication' -and $_.Params.ContainsKey('ResetClientSecret') })
    Should-Count 1 $reset
    Should-Be 'deskslot-web' $reset[0].Params.TargetIdentifier
}
Test 'Geheim: niet in het gegenereerde bestand, niet in het log en niet in een transcript; eenmalig op het scherm' {
    $gen = Join-Path $tmp 'gegenereerd.ps1'
    Run-Configure @{ Modus = 'Genereren'; UitvoerBestand = $gen } | Out-Null
    Should-BeFalse ((Get-Content -LiteralPath $gen -Raw) -match [regex]::Escape($global:FakeSecret)) 'geheim in het bestand'
    # a real process, so that the console output (where the secret goes) can be read; with a transcript running
    $transcript = Join-Path $tmp 'transcript.txt'
    $fakes = Join-Path $PSScriptRoot 'AdfsFakes.ps1'
    $cmd = ". '$fakes'; Start-Transcript -Path '$transcript' | Out-Null; & '$configure' -Modus Uitvoeren -HostNaam deskslot.example.nl -Namespace http://schemas.voorbeeld.nl/claims -JaOpAlles; Stop-Transcript | Out-Null"
    $out = (& powershell.exe -NoProfile -ExecutionPolicy Bypass -Command $cmd 2>&1 | Out-String)
    Should-Count 1 @([regex]::Matches($out, [regex]::Escape($global:FakeSecret))) 'keer het geheim in de uitvoer'
    Should-Match 'verschijnt eenmalig' $out
    Should-BeFalse ((Get-Content -LiteralPath $transcript -Raw) -match [regex]::Escape($global:FakeSecret)) 'geheim in het transcript'
    $log = [regex]::Match($out, 'Logbestand: (\S+\.log)').Groups[1].Value
    Should-BeTrue (Test-Path -LiteralPath $log) "logbestand $log"
    Should-BeFalse ((Get-Content -LiteralPath $log -Raw) -match [regex]::Escape($global:FakeSecret)) 'geheim in het log'
    Remove-Item -LiteralPath $log
}

# ------------------------------------------------------------------ option 1 and option 2

Test 'Optie 1 en optie 2 gebruiken dezelfde stappen en dezelfde commandotekst' {
    $gen = Join-Path $tmp 'zelfde.ps1'
    Run-Configure @{ Modus = 'Genereren'; UitvoerBestand = $gen } | Out-Null
    $text = (Get-Content -LiteralPath $gen -Raw).Replace("`r`n", "`n")
    $steps = @(Get-AdfsSteps -Invoer (Input-Default))
    Should-Count 8 $steps
    $pos = 0
    foreach ($s in $steps) {
        $i = $text.IndexOf($s.Code.Replace("`r`n", "`n"), $pos)
        Should-BeTrue ($i -ge 0) "de code van stap $($s.Number) staat niet (in volgorde) in het bestand"
        $pos = $i
    }
}
Test 'Optie 2 uitgevoerd geeft dezelfde ADFS-opdrachten als optie 1' {
    Run-Configure | Out-Null
    $one = @(Get-FakeWrites | ForEach-Object { $_.Name + ' ' + (($_.Params.Keys | Sort-Object) -join ',') })
    Reset-FakeAdfs
    $gen = Join-Path $tmp 'uitvoeren.ps1'
    Run-Configure @{ Modus = 'Genereren'; UitvoerBestand = $gen } | Out-Null
    Should-Count 0 @($global:FakeAdfs.Calls) 'genereren raakt ADFS niet'
    $text = (Get-Content -LiteralPath $gen -Raw).Replace('$script:AllConfirmed = $false', '$script:AllConfirmed = $true')
    [System.IO.File]::WriteAllText($gen, $text, (New-Object System.Text.UTF8Encoding($true)))
    & $gen *>&1 | Out-Null
    $two = @(Get-FakeWrites | ForEach-Object { $_.Name + ' ' + (($_.Params.Keys | Sort-Object) -join ',') })
    Should-Be ($one -join ' | ') ($two -join ' | ')
}
Test 'Het gegenereerde bestand parseert zonder fouten, ook zonder ADFS-module, en heeft een BOM' {
    foreach ($remove in $false, $true) {
        $gen = Join-Path $tmp "parse-$remove.ps1"
        $p = @{ Modus = 'Genereren'; UitvoerBestand = $gen }
        if ($remove) { $p['Verwijderen'] = $true }
        Run-Configure $p | Out-Null
        $errors = $null
        [void][System.Management.Automation.Language.Parser]::ParseFile($gen, [ref]$null, [ref]$errors)
        Should-Count 0 @($errors) "parse $remove"
        $bytes = [System.IO.File]::ReadAllBytes($gen)
        Should-BeTrue ($bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) 'BOM'
        Should-Match 'ADFS-server' (Get-Content -LiteralPath $gen -Raw)
        Should-Match '# Wat en waarom:' (Get-Content -LiteralPath $gen -Raw)
    }
}
Test 'Het gegenereerde bestand: regelsToevoegen en nieuwGeheim staan standaard uit' {
    $gen = Join-Path $tmp 'uit.ps1'
    Run-Configure @{ Modus = 'Genereren'; UitvoerBestand = $gen; RegelsToevoegen = $true; NieuwGeheim = $true } | Out-Null
    $text = Get-Content -LiteralPath $gen -Raw
    Should-Match '(?m)^\$regelsToevoegen = \$false' $text
    Should-Match '(?m)^\$nieuwGeheim = \$false' $text
    Should-Match 'BLOK REGELS TOEVOEGEN' $text
}

# ------------------------------------------------------------------ -Kort

function Get-WriteSignature {
    # Every changing call with all its parameters and values, in order.
    @(Get-FakeWrites | ForEach-Object { $p = $_.Params; $_.Name + ' ' + ((@($p.Keys) | Sort-Object | ForEach-Object { "$_=" + (@($p[$_]) -join ',') }) -join ' ') })
}
function Get-FakeState {
    $s = $global:FakeAdfs
    @(@($s.Groups | ForEach-Object { "groep $($_.ApplicationGroupIdentifier) $($_.Name)" }) + @($s.ServerApps | ForEach-Object { "server $($_.Identifier) $($_.Name) $(@($_.RedirectUri) -join ',')" }) +
        @($s.WebApis | ForEach-Object { "api $(@($_.Identifier) -join ',') $($_.Name) $($_.AccessControlPolicyName) $($_.IssuanceTransformRules)" }) +
        @($s.Permissions | ForEach-Object { "recht $($_.ClientRoleIdentifier) $($_.ServerRoleIdentifier) $(@($_.ScopeNames) -join ',')" }) + @($s.Claims | ForEach-Object { "claim $($_.ClaimType) $($_.Name)" })) -join "`n"
}
function New-ShortFile([hashtable]$Extra = @{}, [string]$Name = 'kort.ps1') {
    $gen = Join-Path $tmp $Name
    $p = @{ Modus = 'Genereren'; Kort = $true; UitvoerBestand = $gen }
    foreach ($k in $Extra.Keys) { $p[$k] = $Extra[$k] }
    $r = Run-Configure $p
    if ($r.Code -ne 0) { throw "genereren mislukt: $($r.Text)" }
    return $gen
}
function Get-ShortRegions([string]$Path) {
    # The lines of the file, and the lines of the claim rules (between $regels = @' and '@).
    $lines = @([System.IO.File]::ReadAllLines($Path))
    $start = [array]::IndexOf($lines, '$regels = @''')
    $end = [array]::IndexOf($lines, '''@')
    if ($start -lt 0 -or $end -le $start) { throw 'geen blok met claimregels gevonden' }
    [pscustomobject]@{ All = $lines; Rules = @($lines[($start + 1)..($end - 1)]); Outside = $lines.Count - ($end - $start - 1) }
}

Test 'Kort: het bestand wordt gemaakt, is een geldig PowerShell-script met een BOM en raakt ADFS niet' {
    $gen = New-ShortFile
    Should-Count 0 @($global:FakeAdfs.Calls) 'genereren raakt ADFS niet'
    $errors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($gen, [ref]$null, [ref]$errors)
    Should-Count 0 @($errors) 'parse'
    $bytes = [System.IO.File]::ReadAllBytes($gen)
    Should-BeTrue ($bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) 'BOM'
    # the default name
    Push-Location $tmp
    try { $r = Run-Configure @{ Modus = 'Genereren'; Kort = $true }; Should-Be 0 $r.Code $r.Text; Should-BeTrue (Test-Path -LiteralPath (Join-Path $tmp 'adfs-deskslot-deskslot-web-kort.ps1')) 'standaardnaam' }
    finally { Pop-Location }
}
Test 'Kort: dezelfde schrijvende opdrachten, in dezelfde volgorde en met dezelfde waarden, en dezelfde eindstand als Uitvoeren op een lege ADFS' {
    foreach ($extra in @(@{}, @{ ClientId = 'deskslot-kort'; ExtraRedirectUri = @('https://localhost:5443/signin-oidc'); Scopes = @('openid', 'email', 'allatclaims') }, @{ GeenClaimBeschrijvingen = $true })) {
        Reset-FakeAdfs
        $r = Run-Configure $extra
        Should-Be 0 $r.Code $r.Text
        $long = @(Get-WriteSignature); $longState = Get-FakeState
        Reset-FakeAdfs
        $gen = New-ShortFile $extra
        & $gen *>&1 | Out-Null
        Should-Be ($long -join "`n") (@(Get-WriteSignature) -join "`n") "opdrachten ($(($extra.Keys) -join ','))"
        Should-Be $longState (Get-FakeState) 'eindstand'
    }
}
Test 'Kort: elke schrijvende opdracht staat letterlijk in de stappen van de lange versie, ook die van het opruimblok' {
    $gen = New-ShortFile
    $create = (@(Get-AdfsSteps -Invoer (Input-Default)) | ForEach-Object { $_.Code }) -join "`n"
    $remove = (@(Get-AdfsSteps -Invoer (Input-Default) -Remove) | ForEach-Object { $_.Code }) -join "`n"
    $pattern = '(\$app = )?(Add|New|Grant|Set|Remove|Revoke)-Adfs\w+[^;}\r\n]*'
    $lines = @([System.IO.File]::ReadAllLines($gen))
    # code (not a comment): the five commands to create
    $code = @($lines | Where-Object { -not $_.TrimStart().StartsWith('#') -and $_ -match '(Add|New|Grant|Set|Remove|Revoke)-Adfs' })
    Should-Count 5 $code 'opdrachten om aan te maken'
    foreach ($l in $code) { $t = [regex]::Match($l, $pattern).Value.Trim(); Should-BeTrue ($create.Contains($t)) $t }
    Should-BeFalse (($code -join "`n") -match '(Remove|Revoke|Set)-Adfs') 'geen verwijder- of wijzigopdracht buiten het opruimblok'
    # the cleanup block (commented out): the five commands to remove
    $cleanup = @($lines | Where-Object { $_ -match '^# ((Remove|Revoke)-Adfs|foreach )' })
    Should-Count 5 $cleanup 'opdrachten in het opruimblok'
    foreach ($l in $cleanup) { $t = [regex]::Match($l, $pattern).Value.Trim(); Should-BeTrue ($remove.Contains($t)) "opruimblok: $t" }
}
Test 'Kort: de claimregels in het bestand hebben geen $ en zijn na invullen gelijk aan die van de lange versie' {
    $gen = New-ShortFile
    $parts = Get-ShortRegions $gen
    Should-Count 31 $parts.Rules 'regels in het blok (acht regels van drie regels, met een lege regel ertussen)'
    Should-BeFalse (($parts.Rules -join "`n") -match '\$') 'een $ in de regeltekst'
    Should-BeFalse (($parts.All -join "`n") -match '@"') 'een here-string met dubbele aanhalingstekens'
    Should-Count 6 @($parts.Rules | Where-Object { $_ -match 'param = c\.Value\);$' })
    & $gen *>&1 | Out-Null
    $short = @(Get-FakeWrites | Where-Object { $_.Name -eq 'Add-AdfsWebApiApplication' })[0].Params.IssuanceTransformRules
    Should-Be (Get-RulesFromSteps (Input-Default)) $short
    Should-Match 'http://schemas\.voorbeeld\.nl/claims/objectguid' $short
}
Test 'Kort: geen geheim in het bestand; het geheim eenmalig op het scherm en niet in een transcript' {
    $gen = New-ShortFile
    $text = Get-Content -LiteralPath $gen -Raw
    Should-BeFalse ($text -match [regex]::Escape($global:FakeSecret)) 'geheim in het bestand'
    Should-BeFalse ($text -match '(?i)Start-Transcript\s+-|Out-File|Set-Content|Add-Content|WriteAll') 'het bestand schrijft niets weg'
    $transcript = Join-Path $tmp 'transcript-kort.txt'
    $fakes = Join-Path $PSScriptRoot 'AdfsFakes.ps1'
    $out = (& powershell.exe -NoProfile -ExecutionPolicy Bypass -Command ". '$fakes'; Start-Transcript -Path '$transcript' | Out-Null; & '$gen'; Stop-Transcript | Out-Null" 2>&1 | Out-String)
    Should-Count 1 @([regex]::Matches($out, [regex]::Escape($global:FakeSecret))) 'keer het geheim in de uitvoer'
    Should-Match 'CLIENTGEHEIM' $out
    Should-BeFalse ((Get-Content -LiteralPath $transcript -Raw) -match [regex]::Escape($global:FakeSecret)) 'geheim in het transcript'
    Should-Match 'Autoriteit\s+https://adfs\.voorbeeld\.nl/adfs' $out
}
Test 'Kort: elk onderdeel heeft een kopje met uitleg, in de goede volgorde' {
    $lines = @([System.IO.File]::ReadAllLines((New-ShortFile)))
    $pos = -1
    foreach ($part in '(a)', '(b)', '(c)', '(d)', '(e)', '(f)', '(g)', 'Opruimen:') {
        $i = -1
        for ($j = 0; $j -lt $lines.Count; $j++) { if ($lines[$j].StartsWith("# ---- $part ")) { $i = $j; break } }
        Should-BeTrue ($i -gt $pos) "kopje $part ontbreekt of staat niet op zijn plaats"
        Should-BeTrue ($lines[$i].Length -gt 40) "uitleg bij $part"
        $pos = $i
    }
    Should-Match 'eenmalig op het scherm' ($lines -join "`n")
    Should-Match 'NIET gecontroleerd' ($lines -join "`n")
    # every variable of (a) has its explanation
    foreach ($v in 'hostnaam', 'clientId', 'groepId', 'groepNaam', 'serverNaam', 'apiNaam', 'redirectUri', 'terugkeer', 'extraRedirect', 'beleid', 'scopes', 'ns', 'autoriteit') {
        Should-Count 1 @($lines | Where-Object { $_ -match ('^\$' + $v + '\s*=.*\S\s+# \S') }) "uitleg bij `$$v"
    }
}
Test 'Kort: hooguit 100 regels buiten de claimregels' {
    $parts = Get-ShortRegions (New-ShortFile @{ ExtraRedirectUri = @('https://localhost:5443/signin-oidc') })
    Should-BeTrue ($parts.Outside -le 100) "$($parts.Outside) regels buiten de claimregels"
}
Test 'Kort: zonder -Modus Genereren (of met -Verwijderen) een duidelijke fout, zonder ADFS aan te raken' {
    foreach ($p in @(@{ Kort = $true }, @{ Kort = $true; Modus = 'Uitvoeren' }, @{ Kort = $true; Controleren = $true })) {
        Reset-FakeAdfs
        $r = Run-Configure $p
        Should-Be 1 $r.Code $r.Text
        Should-Match '-Kort kan alleen met -Modus Genereren' $r.Text
        Should-Count 0 @($global:FakeAdfs.Calls)
    }
    $r = Run-Configure @{ Kort = $true; Modus = 'Genereren'; Verwijderen = $true; UitvoerBestand = (Join-Path $tmp 'nee.ps1') }
    Should-Be 1 $r.Code; Should-Match 'opruimblok' $r.Text
    Should-BeFalse (Test-Path -LiteralPath (Join-Path $tmp 'nee.ps1')) 'geen bestand'
}
Test 'Kort: het opruimblok onderaan, met de waarden uit (a) en (b), haalt alles weer weg' {
    $gen = New-ShortFile
    & $gen *>&1 | Out-Null
    Should-BeTrue ((Get-FakeState).Length -gt 0) 'eerst aangemaakt'
    $lines = @([System.IO.File]::ReadAllLines($gen))
    $values = @($lines | Where-Object { $_ -match '^\$(hostnaam|clientId|groepId|ns) ' })
    $types = @($lines[([array]::IndexOf($lines, '$claimTypen = @(')) .. ([array]::IndexOf($lines, ')'))])
    $start = @(0..($lines.Count - 1) | Where-Object { $lines[$_].StartsWith('# ---- Opruimen:') })[0]
    $cleanup = @($lines[($start + 2)..($lines.Count - 1)] | ForEach-Object { $_.Substring(2) })
    Should-Count 5 $cleanup
    & ([scriptblock]::Create((($values + $types + $cleanup) -join "`r`n")))
    Should-Be '' (Get-FakeState) 'alles weg'
    Should-Be 'Revoke-AdfsApplicationPermission,Remove-AdfsWebApiApplication,Remove-AdfsServerApplication,Remove-AdfsApplicationGroup' ((@(Get-FakeWrites | Where-Object { $_.Name -match '^(Revoke|Remove)' -and $_.Name -ne 'Remove-AdfsClaimDescription' }) | ForEach-Object { $_.Name }) -join ',')
}

# ------------------------------------------------------------------ -WhatIf, -Controleren, -Verwijderen

Test '-WhatIf voert niets uit, maar leest wel (de leesopdrachten vallen niet stil)' {
    Set-CompleteState
    $global:FakeAdfs.WebApis.Clear()
    $r = Run-Configure @{ WhatIf = $true }
    Should-Be 0 $r.Code $r.Text
    Should-Count 0 (Get-FakeWrites)
    Should-BeTrue (@($global:FakeAdfs.Calls | Where-Object { $_.Name -eq 'Get-AdfsApplicationGroup' }).Count -gt 0) 'gelezen'
    Should-Match 'Bestaat al, niet aangeraakt: Application Group' $r.Text
    Should-Match '\(WhatIf\) zou uitvoeren: Web API deskslot-web aanmaken' $r.Text
}
Test '-Controleren leest alleen en toont de stand' {
    Set-CompleteState
    $global:FakeAdfs.Permissions.Clear()
    $r = Run-Configure @{ Controleren = $true }
    Should-Be 0 $r.Code $r.Text
    Should-Count 0 (Get-FakeWrites)
    Should-Match 'Stand in ADFS' $r.Text
    Should-Match 'Toestemming deskslot-web\s+bestaat niet' $r.Text
}
Test '-Controleren: het totaal van de claimbeschrijvingen komt uit dezelfde lijst (ontbrekend en compleet)' {
    $total = @(Get-AdfsClaimTypeLines | Where-Object { $_ -match '^\s+@\{ Naam = ' }).Count
    Should-Be 6 $total 'claimtypen in de lijst'
    Set-CompleteState
    foreach ($c in @($global:FakeAdfs.Claims | Where-Object { $_.Name -eq 'givenname' })) { $global:FakeAdfs.Claims.Remove($c) }
    # A description of another application under the same namespace does not count.
    [void]$global:FakeAdfs.Claims.Add([pscustomobject]@{ Name = 'Ander'; ClaimType = 'http://schemas.voorbeeld.nl/claims/iets-anders' })
    $r = Run-Configure @{ Controleren = $true }
    Should-Be 0 $r.Code $r.Text
    Should-Match "Claimbeschrijvingen onder http://schemas\.voorbeeld\.nl/claims\s+5 van de $total \(optioneel\)" $r.Text
    Reset-FakeAdfs
    Set-CompleteState
    $r = Run-Configure @{ Controleren = $true }
    Should-Match "Claimbeschrijvingen onder http://schemas\.voorbeeld\.nl/claims\s+$total van de $total \(optioneel\)" $r.Text
}
Test '-Verwijderen: alleen de eigen groep, en claimbeschrijvingen alleen als niets ze gebruikt' {
    Set-CompleteState
    [void]$global:FakeAdfs.WebApis.Add([pscustomobject]@{ Name = 'Andere API'; ApplicationGroupIdentifier = 'andere-groep'; Identifier = @('andere-app'); AccessControlPolicyName = 'Permit everyone'; IssuanceTransformRules = '@RuleName = "x" c:[Type == "a"] => issue(store = "Active Directory", types = ("http://schemas.voorbeeld.nl/claims/company"), query = ";company;{0}", param = c.Value);' })
    [void]$global:FakeAdfs.Groups.Add([pscustomobject]@{ Name = 'Andere groep'; ApplicationGroupIdentifier = 'andere-groep' })
    $r = Run-Configure @{ Verwijderen = $true }
    Should-Be 0 $r.Code $r.Text
    $names = @(Get-FakeWrites | ForEach-Object { $_.Name })
    Should-Be 'Revoke-AdfsApplicationPermission,Remove-AdfsWebApiApplication,Remove-AdfsServerApplication,Remove-AdfsApplicationGroup' ((@($names | Where-Object { $_ -ne 'Remove-AdfsClaimDescription' })) -join ',')
    Should-Count 5 @($names | Where-Object { $_ -eq 'Remove-AdfsClaimDescription' }) 'claimbeschrijvingen verwijderd (company blijft)'
    Should-Match 'company blijft staan \(gebruikt door Andere API\)' $r.Text
    Should-Count 1 @($global:FakeAdfs.WebApis)
    Should-Count 1 @($global:FakeAdfs.Groups)
}
Test 'Nep-ADFS: een object via de pijplijn naar Revoke-AdfsApplicationPermission faalt, zoals bij de echte opdracht' {
    $p = [pscustomobject]@{ ClientRoleIdentifier = 'deskslot-web'; ServerRoleIdentifier = 'deskslot-web'; ScopeNames = @('openid') }
    $err = $null
    try { $p | Revoke-AdfsApplicationPermission } catch { $err = "$_" }
    Should-BeTrue ($null -ne $err) 'de pijplijn had moeten falen'
    Should-Match 'cannot be bound|kan niet worden gebonden' $err
    $err = $null
    try { Revoke-AdfsApplicationPermission -TargetClientRoleIdentifier 'deskslot-web' } catch { $err = "$_" }
    Should-Match 'zowel' $err
    # the real parameter is plural (-ClientRoleIdentifiers); an unknown parameter fails like the real cmdlet
    Should-BeTrue ((Get-Command Get-AdfsApplicationPermission).Parameters.ContainsKey('ClientRoleIdentifiers')) 'meervoud -ClientRoleIdentifiers'
    $err = $null
    try { Get-AdfsApplicationPermission -ClientId 'deskslot-web' | Out-Null } catch { $err = "$_" }
    Should-BeTrue ($null -ne $err) 'een onbekende parameter moet falen'
    $err = $null
    try { Add-AdfsServerApplication -Name 'x' -Identifier 'y' | Out-Null } catch { $err = "$_" }
    Should-BeTrue ($null -ne $err) 'zonder de verplichte -ApplicationGroupIdentifier moet het falen'
}
Test '-Verwijderen trekt de toestemming in met -TargetClientRoleIdentifier en -TargetServerRoleIdentifier, niet via de pijplijn' {
    Set-CompleteState
    [void]$global:FakeAdfs.Permissions.Add([pscustomobject]@{ ClientRoleIdentifier = 'andere-app'; ServerRoleIdentifier = 'andere-app'; ScopeNames = @('openid') })
    $r = Run-Configure @{ Verwijderen = $true }
    Should-Be 0 $r.Code $r.Text
    $rev = @(Get-FakeWrites | Where-Object { $_.Name -eq 'Revoke-AdfsApplicationPermission' })
    Should-Count 1 $rev
    Should-Be 'TargetClientRoleIdentifier,TargetServerRoleIdentifier' (($rev[0].Params.Keys | Sort-Object) -join ',')
    Should-Be 'deskslot-web' $rev[0].Params.TargetClientRoleIdentifier
    Should-Be 'deskslot-web' $rev[0].Params.TargetServerRoleIdentifier
    Should-Be 'andere-app' ((@($global:FakeAdfs.Permissions) | ForEach-Object { $_.ClientRoleIdentifier }) -join ',')
}
Test 'Geen enkele schrijvende ADFS-opdracht krijgt iets via de pijplijn, en elke verwijderopdracht noemt zijn doel' {
    foreach ($remove in $false, $true) {
        foreach ($s in @(Get-AdfsSteps -Invoer (Input-Default) -Remove:$remove)) {
            Should-BeFalse ($s.Code -match '\|\s*(Add|Set|Remove|Revoke|Grant|New)-Adfs') "pijplijn in stap $($s.Number)"
            foreach ($m in [regex]::Matches($s.Code, '(Remove|Revoke)-Adfs\w+[^;}\r\n]*')) {
                Should-Match '-Target(Identifier|ApplicationGroupIdentifier|ClaimType|ClientRoleIdentifier)\b' $m.Value
            }
        }
    }
}
Test 'Zonder ADFS-module of zonder rechten: een duidelijke melding' {
    $r = Run-Configure
    Should-Be 0 $r.Code
    # remove the fake for one run: the module is missing
    $saved = ${function:global:Get-AdfsApplicationGroup}
    Remove-Item -LiteralPath 'function:\Get-AdfsApplicationGroup'; Should-BeFalse ([bool](Get-Command Get-AdfsApplicationGroup -ErrorAction SilentlyContinue)) 'nepfunctie nog aanwezig'
    try { $r = Run-Configure; Should-Be 1 $r.Code; Should-Match 'module ADFS is niet beschikbaar.*ADFS-server' $r.Text }
    finally { Set-Item function:global:Get-AdfsApplicationGroup $saved }
    $savedProps = ${function:global:Get-AdfsProperties}
    Set-Item function:global:Get-AdfsProperties { throw 'Toegang geweigerd' }
    try { $r = Run-Configure; Should-Be 1 $r.Code; Should-Match 'kan ADFS niet lezen.*Toegang geweigerd' $r.Text }
    finally { Set-Item function:global:Get-AdfsProperties $savedProps }
}

# ------------------------------------------------------------------ the scripts themselves

Test 'De scripts in tools\Adfs zijn geldig in Windows PowerShell 5.1' {
    foreach ($f in Get-ChildItem -LiteralPath $adfsFolder -Recurse -File -Include '*.ps1', '*.psm1') {
        $tokens = $null; $errors = $null
        [void][System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$tokens, [ref]$errors)
        if (@($errors).Count -gt 0) { throw "$($f.Name): $(@($errors)[0].Message) (regel $(@($errors)[0].Extent.StartLineNumber))" }
    }
}
Test 'Het script heeft geen parameter voor een geheim en gebruikt geen Start-Transcript' {
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($configure, [ref]$null, [ref]$null)
    foreach ($n in @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })) { Should-BeFalse ($n -match '(?i)secret|password|wachtwoord|credential') $n }
    foreach ($f in Get-ChildItem -LiteralPath $adfsFolder -Filter '*.ps*1') { Should-BeFalse ((Get-Content -LiteralPath $f.FullName -Raw) -match 'Start-Transcript\s+-') "$($f.Name): Start-Transcript" }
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
